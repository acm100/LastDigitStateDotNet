using LastDigit.Core;
using LastDigit.Deriv.Protocol;
using LastDigit.Deriv.Transport;
using Microsoft.Extensions.Logging;

namespace LastDigit.Deriv.Trading;

/// <summary>
/// Trade Mode's own WebSocket to the Active Account (docs/adr/0003): connect with a fresh one-time-password URL,
/// subscribe to the balance, ping to stay alive. On any failure it waits (1, 2, 4, 8, 16, then 30 s), fetches a new
/// one-time password and reconnects; if Deriv refuses the Login, it raises <see cref="LoginExpired"/> and stops.
/// </summary>
internal sealed partial class DerivTradeConnection : ITradeConnection
{
    /// <summary>Error codes on the WebSocket that mean the Login is no longer accepted.</summary>
    private static readonly HashSet<string> LoginErrorCodes =
        new(StringComparer.OrdinalIgnoreCase) { "AuthorizationRequired", "InvalidToken", "InvalidOTP", "PermissionDenied" };

    private readonly Func<CancellationToken, Task<Uri>> _otpUrl;
    private readonly IDerivTransportFactory _transports;
    private readonly DerivOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<DerivTradeConnection> _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private int _nextReqId;
    private Task? _loop;

    public DerivTradeConnection(Account account, Func<CancellationToken, Task<Uri>> otpUrl, IDerivTransportFactory transports,
        DerivOptions options, TimeProvider time, ILogger<DerivTradeConnection> logger)
    {
        Account = account;
        _otpUrl = otpUrl;
        _transports = transports;
        _options = options;
        _time = time;
        _logger = logger;
    }

    public Account Account { get; }

    public event EventHandler<decimal>? BalanceChanged;

    public event EventHandler<LoginExpiredException>? LoginExpired;

    /// <summary>Makes the first connection (errors reach the caller), then keeps it up in the background.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var transport = await ConnectAsync(linked.Token).ConfigureAwait(false);
        _loop = Task.Run(() => RunAsync(transport, _stop.Token), CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
            return;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        Log.Closed(_logger, Account.Id);
        _stop.Dispose();
        _sendLock.Dispose();
    }

    // ---- connection loop -------------------------------------------------------------------

    private async Task<IDerivTransport> ConnectAsync(CancellationToken cancellationToken)
    {
        var url = await _otpUrl(cancellationToken).ConfigureAwait(false);   // LoginExpiredException passes through
        var transport = _transports.Create();
        try
        {
            await transport.ConnectAsync(url, cancellationToken).ConfigureAwait(false);
            await SendAsync(transport, DerivRequests.BalanceAndSubscribe(NextReqId()), cancellationToken).ConfigureAwait(false);
            Log.Connected(_logger, Account.Id, Account.Kind);
            return transport;
        }
        catch
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task RunAsync(IDerivTransport first, CancellationToken stop)
    {
        var transport = first;
        var failedAttempts = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (transport is null)
                {
                    transport = await ConnectAsync(stop).ConfigureAwait(false);
                    failedAttempts = 0;
                }

                using var connection = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var pinging = PingLoopAsync(transport, connection.Token);
                try
                {
                    await ReceiveLoopAsync(transport, stop).ConfigureAwait(false);
                    Log.ClosedByServer(_logger);
                }
                finally
                {
                    await connection.CancelAsync().ConfigureAwait(false);
                    await pinging.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            catch (LoginExpiredException ex)
            {
                Log.LoginExpired(_logger, ex.Message);
                Raise(LoginExpired, ex);
                break;
            }
            catch (Exception ex)
            {
                Log.ConnectionFailed(_logger, ex);
            }
            finally
            {
                if (transport is not null)
                    await transport.DisposeAsync().ConfigureAwait(false);
                transport = null;
            }

            if (stop.IsCancellationRequested)
                break;
            var delay = _options.ReconnectDelays[Math.Min(failedAttempts, _options.ReconnectDelays.Count - 1)];
            failedAttempts++;
            Log.Reconnecting(_logger, delay.TotalSeconds);
            try
            {
                await Task.Delay(delay, _time, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ReceiveLoopAsync(IDerivTransport transport, CancellationToken stop)
    {
        while (true)
        {
            string? json;
            using (var silence = new CancellationTokenSource(_options.SilenceTimeout, _time))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, silence.Token))
            {
                try
                {
                    json = await transport.ReceiveAsync(linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (silence.IsCancellationRequested && !stop.IsCancellationRequested)
                {
                    throw new TimeoutException($"Nothing received from Deriv for {_options.SilenceTimeout.TotalSeconds:0} s.");
                }
            }

            if (json is null)
                return;

            DerivMessage message;
            try
            {
                message = DerivMessageParser.Parse(json);
            }
            catch (FormatException ex)
            {
                Log.UnparsableMessage(_logger, ex);
                continue;
            }

            switch (message)
            {
                case BalanceMessage balance:
                    Raise(BalanceChanged, balance.Balance);
                    break;
                case ErrorMessage error when LoginErrorCodes.Contains(error.Code):
                    throw new LoginExpiredException($"Deriv refused the Login ({error.Message}). Please log in again.");
                case ErrorMessage error:
                    Log.RequestRejected(_logger, error.RequestType, error.Code, error.Message);
                    break;
            }
        }
    }

    private async Task PingLoopAsync(IDerivTransport transport, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_options.PingInterval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                await SendAsync(transport, DerivRequests.Ping(NextReqId()), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.PingFailed(_logger, ex);
        }
    }

    private async Task SendAsync(IDerivTransport transport, string message, CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await transport.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private int NextReqId() => Interlocked.Increment(ref _nextReqId);

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        try
        {
            handler?.Invoke(this, args);
        }
        catch (Exception ex)
        {
            Log.SubscriberFailed(_logger, ex);
        }
    }

    private static partial class Log
    {
        // Never log the connection URL: it carries the one-time password.
        [LoggerMessage(Level = LogLevel.Information, Message = "Trade connection up for account {Account} ({Kind})")]
        public static partial void Connected(ILogger logger, string account, AccountKind kind);

        [LoggerMessage(Level = LogLevel.Information, Message = "Trade connection for account {Account} closed")]
        public static partial void Closed(ILogger logger, string account);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv closed the trade connection")]
        public static partial void ClosedByServer(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Trade connection failed")]
        public static partial void ConnectionFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Trade connection stopped: {Message}")]
        public static partial void LoginExpired(ILogger logger, string message);

        [LoggerMessage(Level = LogLevel.Information, Message = "Reconnecting the trade connection in {Seconds} s")]
        public static partial void Reconnecting(ILogger logger, double seconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv rejected {RequestType}: {Code} {Message}")]
        public static partial void RequestRejected(ILogger logger, string requestType, string code, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Unparsable message on the trade connection")]
        public static partial void UnparsableMessage(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Trade connection ping failed")]
        public static partial void PingFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "A trade connection subscriber threw")]
        public static partial void SubscriberFailed(ILogger logger, Exception exception);
    }
}
