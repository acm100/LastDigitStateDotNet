using System.Collections.Concurrent;
using LastDigit.Core;
using LastDigit.Deriv.Protocol;
using LastDigit.Deriv.Transport;
using Microsoft.Extensions.Logging;

namespace LastDigit.Deriv.Trading;

/// <summary>
/// Trade Mode's own WebSocket to the Active Account (docs/adr/0003): connect with a fresh one-time-password URL,
/// subscribe to the balance, ping to stay alive. On any failure it waits (1, 2, 4, 8, 16, then 30 s), fetches a new
/// one-time password and reconnects; if Deriv refuses the Login, it raises <see cref="LoginExpired"/> and stops.
/// Contracts are bought as proposal → buy by proposal id → open-contract updates until sold; bought Contracts are
/// followed again after every reconnect.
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

    /// <summary>Requests waiting for their answer, by req_id.</summary>
    private readonly ConcurrentDictionary<int, TaskCompletionSource<DerivMessage>> _replies = new();

    /// <summary>Bought Contracts not settled yet, by contract id.</summary>
    private readonly ConcurrentDictionary<long, OpenContract> _open = new();

    private volatile IDerivTransport? _current;
    private int _nextReqId;
    private Task? _loop;
    private int _disposed;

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

    public async Task<PriceQuote> QuoteAsync(ContractOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (DerivRequests.ToDerivContractType(order.Type) is not { } contractType)
            return new PriceQuote(null, null, $"The contract type {order.Type} is not supported.");
        var (price, refusal) = await PriceAsync(order, contractType, cancellationToken).ConfigureAwait(false);
        return price is null ? new PriceQuote(null, null, refusal) : new PriceQuote(price.AskPrice, price.Payout, null);
    }

    /// <summary>Deriv's proposal for <paramref name="order"/>, or why there is none (refused, or no answer).</summary>
    private async Task<(ProposalMessage? Price, string? Refusal)> PriceAsync(ContractOrder order, string contractType,
        CancellationToken cancellationToken)
    {
        try
        {
            var reply = await RequestAsync(id => DerivRequests.DigitProposal(order.SymbolCode, contractType, order.Digit,
                order.Duration, order.Stake, Account.Currency, id), cancellationToken).ConfigureAwait(false);
            return reply switch
            {
                ProposalMessage price => (price, null),
                ErrorMessage refused => (null, refused.Message),
                _ => (null, "Unexpected answer from Deriv."),
            };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            return (null, $"No price from Deriv: {ex.Message}");
        }
    }

    public async Task<ContractOutcome> BuyAsync(ContractOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (DerivRequests.ToDerivContractType(order.Type) is not { } contractType)
            return Rejected(order, $"The contract type {order.Type} is not supported.");

        var (proposal, refusal) = await PriceAsync(order, contractType, cancellationToken).ConfigureAwait(false);
        if (proposal is null)
            return Rejected(order, refusal!);

        DerivMessage reply;
        try
        {
            reply = await RequestAsync(id => DerivRequests.Buy(proposal.Id, proposal.AskPrice, id), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            // The buy was sent, so it may have gone through: say so instead of calling it rejected.
            return Unknown(order, null, $"No answer to the purchase ({ex.Message}); check the statement on Deriv.");
        }
        if (reply is ErrorMessage refusedBuy)
            return Rejected(order, refusedBuy.Message);
        var bought = (BuyMessage)reply;
        Log.Bought(_logger, bought.ContractId, contractType, order.Digit, bought.BuyPrice);

        var open = new OpenContract();
        _open[bought.ContractId] = open;
        try
        {
            if (_current is { } transport)
                await TrySendAsync(transport, DerivRequests.OpenContractAndSubscribe(bought.ContractId, NextReqId())).ConfigureAwait(false);
            // If the connection is down, the reconnect asks for the Contract again (_current is set before it does).
            OpenContractMessage settled;
            try
            {
                settled = await open.Settled.Task.WaitAsync(_options.SettleTimeout, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"no result within {_options.SettleTimeout.TotalMinutes:0} minutes");
            }
            return Settled(bought, settled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Unknown(order with { Stake = bought.BuyPrice }, bought.ContractId,
                $"The result did not arrive ({ex.Message}); check the statement on Deriv.");
        }
        finally
        {
            _open.TryRemove(bought.ContractId, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        // Give bought Contracts a chance to settle (a few ticks) before the connection goes.
        var pending = _open.Values.Select(o => (Task)o.Settled.Task).ToArray();
        if (pending.Length > 0)
        {
            try
            {
                await Task.WhenAll(pending).WaitAsync(_options.SettleGrace, _time).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Timed out or failed: the Contracts are reported unknown below.
            }
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        FailOpen(new IOException("The trade connection was closed before the result arrived."));
        Log.Closed(_logger, Account.Id);
        _stop.Dispose();
        _sendLock.Dispose();
    }

    // ---- requests ------------------------------------------------------------------------------

    /// <summary>Sends a request and waits for the answer with the same req_id (an <see cref="ErrorMessage"/> included).</summary>
    private async Task<DerivMessage> RequestAsync(Func<int, string> build, CancellationToken cancellationToken)
    {
        var reqId = NextReqId();
        var reply = new TaskCompletionSource<DerivMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _replies[reqId] = reply;
        try
        {
            var transport = _current ?? throw new IOException("The trade connection is not up.");
            await SendAsync(transport, build(reqId), cancellationToken).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(_options.RequestTimeout, _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                return await reply.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Deriv did not answer within {_options.RequestTimeout.TotalSeconds:0} s.");
            }
        }
        finally
        {
            _replies.TryRemove(reqId, out _);
        }
    }

    private ContractOutcome Rejected(ContractOrder order, string reason)
    {
        Log.Rejected(_logger, order.Digit, reason);
        return new ContractOutcome(ContractResult.Rejected, order.Stake, null, 0m, null, _time.GetUtcNow(), reason);
    }

    private ContractOutcome Unknown(ContractOrder order, long? contractId, string reason)
    {
        Log.ResultUnknown(_logger, contractId, reason);
        return new ContractOutcome(ContractResult.Unknown, order.Stake, null, 0m, contractId, _time.GetUtcNow(), reason);
    }

    private ContractOutcome Settled(BuyMessage bought, OpenContractMessage settled)
    {
        var stake = settled.BuyPrice ?? bought.BuyPrice;
        var payout = settled.SellPrice ?? 0m;
        var profit = settled.Profit ?? payout - stake;
        var result = settled.Status switch
        {
            "won" => ContractResult.Won,
            "lost" => ContractResult.Lost,
            _ => profit > 0 ? ContractResult.Won : ContractResult.Lost,
        };
        var settledAt = settled.SellTime is { } t ? DateTimeOffset.FromUnixTimeSeconds(t) : _time.GetUtcNow();
        Log.Settled(_logger, bought.ContractId, result, profit);
        return new ContractOutcome(result, stake, payout, profit, bought.ContractId, settledAt);
    }

    private void FailOpen(Exception error)
    {
        foreach (var open in _open.Values)
            open.Settled.TrySetException(error);
    }

    // ---- connection loop -------------------------------------------------------------------

    private async Task<IDerivTransport> ConnectAsync(CancellationToken cancellationToken)
    {
        var url = await _otpUrl(cancellationToken).ConfigureAwait(false);   // LoginExpiredException passes through
        var transport = _transports.Create();
        try
        {
            await transport.ConnectAsync(url, cancellationToken).ConfigureAwait(false);
            // Up before asking for open Contracts: a Contract bought meanwhile either is in _open by the loop below,
            // or finds _current set and asks for itself, so none is missed.
            _current = transport;
            await SendAsync(transport, DerivRequests.BalanceAndSubscribe(NextReqId()), cancellationToken).ConfigureAwait(false);
            foreach (var contractId in _open.Keys)   // bought before the drop: ask for their results again
                await SendAsync(transport, DerivRequests.OpenContractAndSubscribe(contractId, NextReqId()), cancellationToken).ConfigureAwait(false);
            Log.Connected(_logger, Account.Id, Account.Kind);
            return transport;
        }
        catch
        {
            DropConnection(transport);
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
                DropConnection(transport);
                FailOpen(ex);
                Raise(LoginExpired, ex);
                if (transport is not null)
                    await transport.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                Log.ConnectionFailed(_logger, ex);
            }

            DropConnection(transport);
            if (transport is not null)
                await transport.DisposeAsync().ConfigureAwait(false);
            transport = null;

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

        DropConnection(transport);
        if (transport is not null)
            await transport.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>The connection is gone: requests waiting on it fail; bought Contracts wait for the next one.</summary>
    private void DropConnection(IDerivTransport? transport)
    {
        if (transport is not null && ReferenceEquals(_current, transport))
            _current = null;
        foreach (var reply in _replies.Values)
            reply.TrySetException(new IOException("The trade connection dropped."));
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

            await HandleAsync(transport, message).ConfigureAwait(false);
        }
    }

    private async Task HandleAsync(IDerivTransport transport, DerivMessage message)
    {
        switch (message)
        {
            case ErrorMessage error when LoginErrorCodes.Contains(error.Code):
                throw new LoginExpiredException($"Deriv refused the Login ({error.Message}). Please log in again.");
            case BalanceMessage balance:
                Raise(BalanceChanged, balance.Balance);
                break;
            case OpenContractMessage update:
                if (_open.TryGetValue(update.ContractId, out var open) && update.IsSold)
                {
                    open.Settled.TrySetResult(update);
                    if (update.SubscriptionId is { } subscription)
                        await TrySendAsync(transport, DerivRequests.Forget(subscription, NextReqId())).ConfigureAwait(false);
                }
                break;
            case { ReqId: { } reqId } when _replies.TryGetValue(reqId, out var reply) && message is ProposalMessage or BuyMessage or ErrorMessage:
                reply.TrySetResult(message);
                break;
            case ErrorMessage error:
                Log.RequestRejected(_logger, error.RequestType, error.Code, error.Message);
                break;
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

    /// <summary>Best effort: a failure means the connection is breaking, which the loop handles.</summary>
    private async Task TrySendAsync(IDerivTransport transport, string message)
    {
        try
        {
            await SendAsync(transport, message, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.SendFailed(_logger, ex);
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

    private sealed class OpenContract
    {
        public TaskCompletionSource<OpenContractMessage> Settled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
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

        [LoggerMessage(Level = LogLevel.Information, Message = "Bought contract {ContractId}: {Type} {Digit} for {Price}")]
        public static partial void Bought(ILogger logger, long contractId, string type, int digit, decimal price);

        [LoggerMessage(Level = LogLevel.Information, Message = "Contract {ContractId} settled: {Result}, profit {Profit}")]
        public static partial void Settled(ILogger logger, long contractId, ContractResult result, decimal profit);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv refused the contract on digit {Digit}: {Reason}")]
        public static partial void Rejected(ILogger logger, int digit, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Result of contract {ContractId} unknown: {Reason}")]
        public static partial void ResultUnknown(ILogger logger, long? contractId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv rejected {RequestType}: {Code} {Message}")]
        public static partial void RequestRejected(ILogger logger, string requestType, string code, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Unparsable message on the trade connection")]
        public static partial void UnparsableMessage(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Trade connection ping failed")]
        public static partial void PingFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sending on the trade connection failed")]
        public static partial void SendFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "A trade connection subscriber threw")]
        public static partial void SubscriberFailed(ILogger logger, Exception exception);
    }
}
