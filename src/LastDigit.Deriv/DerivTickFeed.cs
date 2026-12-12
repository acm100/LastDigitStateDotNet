using System.Text.RegularExpressions;
using LastDigit.Core;
using LastDigit.Deriv.Protocol;
using LastDigit.Deriv.Transport;
using Microsoft.Extensions.Logging;

namespace LastDigit.Deriv;

/// <summary>
/// <see cref="ITickFeed"/> over Deriv's public WebSocket API.
/// One background loop owns the connection: connect → load history + subscribe → stream,
/// pinging to stay alive; on any failure it waits (1, 2, 4, 8, 16, then 30 s) and starts over,
/// which reloads the full history so no gap is ever stitched over.
/// </summary>
public sealed partial class DerivTickFeed : ITickFeed
{
    private readonly DerivOptions _options;
    private readonly IDerivTransportFactory _transports;
    private readonly TimeProvider _time;
    private readonly ILogger<DerivTickFeed> _logger;

    private readonly object _gate = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    // Guarded by _gate.
    private Symbol _requested = Symbol.Default;
    private Symbol? _streaming;            // symbol whose history arrived, with Deriv's pip size
    private string? _subscriptionId;       // id of the live stream that belongs to _streaming
    private IDerivTransport? _transport;   // the open connection, if any
    private string? _historyRequestedFor;  // symbol already requested on the open connection
    private bool _awaitingForgetReply;     // a switch sent forget_all; the new history waits for Deriv's reply
    private ConnectionState _state = ConnectionState.Disconnected;

    private int _nextReqId;
    private int _failedAttempts;
    private CancellationTokenSource? _stop;
    private Task? _loop;

    public DerivTickFeed(
        DerivOptions options,
        IDerivTransportFactory transports,
        TimeProvider time,
        ILogger<DerivTickFeed> logger)
    {
        _options = options;
        _transports = transports;
        _time = time;
        _logger = logger;
    }

    public event EventHandler<ConnectionState>? ConnectionStateChanged;

    public event EventHandler<HistoryLoaded>? HistoryLoaded;

    public event EventHandler<TickReceived>? TickReceived;

    public ConnectionState State
    {
        get { lock (_gate) return _state; }
    }

    public Task StartAsync(Symbol symbol, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if (_loop is not null)
            throw new InvalidOperationException("The feed is already started.");

        lock (_gate) _requested = symbol;
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        _loop = Task.Run(() => RunAsync(stop), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task SwitchSymbolAsync(Symbol symbol, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        IDerivTransport? transport;
        bool mustForget;
        lock (_gate)
        {
            if (_requested.Equals(symbol))
                return;
            _requested = symbol;
            _streaming = null;        // from now on, every tick of the old stream is dropped
            _subscriptionId = null;
            transport = _transport;
            if (_awaitingForgetReply)
                return;               // an earlier switch is already waiting; the reply requests the latest symbol
            mustForget = transport is not null && _historyRequestedFor is not null;
            _awaitingForgetReply = mustForget;
        }

        Log.SwitchingSymbol(_logger, symbol.Code);
        if (transport is null)
            return; // the loop requests the new symbol when it (re)connects

        try
        {
            SetState(ConnectionState.LoadingHistory);
            // Deriv answers InternalServerError if the new ticks_history follows forget_all before forget_all
            // is acknowledged, so the history request is sent when the forget_all reply arrives (see OnForgetAll).
            if (mustForget)
                await SendAsync(transport, DerivRequests.ForgetAllTicks(NextReqId()), cancellationToken).ConfigureAwait(false);
            else
                await RequestHistoryAsync(transport, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The connection is broken; the loop will notice and reconnect with the new symbol.
            Log.SwitchSendFailed(_logger, ex);
        }
    }

    public async Task<IReadOnlyList<Symbol>> GetSymbolsAsync(CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(_options.RequestTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var ct = linked.Token;

        await using var transport = _transports.Create();
        await transport.ConnectAsync(_options.Endpoint, ct).ConfigureAwait(false);
        var reqId = NextReqId();
        await transport.SendAsync(DerivRequests.ActiveSymbols(reqId), ct).ConfigureAwait(false);

        while (true)
        {
            var json = await transport.ReceiveAsync(ct).ConfigureAwait(false)
                       ?? throw new IOException("Deriv closed the connection before sending the symbol list.");
            switch (DerivMessageParser.Parse(json))
            {
                case ActiveSymbolsMessage list:
                    return ToObservableSymbols(list.Symbols);
                case ErrorMessage error when error.ReqId == reqId:
                    throw new DerivApiException(error.RequestType, error.Code, error.Message);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop is null)
            return;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _stop.Dispose();
        _sendLock.Dispose();
    }

    // ---- connection loop -------------------------------------------------------------------

    private async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var transport = _transports.Create();
            try
            {
                SetState(ConnectionState.Connecting);
                await transport.ConnectAsync(_options.Endpoint, stop).ConfigureAwait(false);
                Log.Connected(_logger, _options.Endpoint);
                lock (_gate)
                {
                    _transport = transport;
                    _historyRequestedFor = null;
                }

                await RequestHistoryAsync(transport, stop).ConfigureAwait(false);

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
            catch (Exception ex)
            {
                Log.ConnectionFailed(_logger, ex);
            }
            finally
            {
                lock (_gate)
                {
                    _transport = null;
                    _historyRequestedFor = null;
                    _awaitingForgetReply = false;
                    _subscriptionId = null;
                    _streaming = null;
                }
                await transport.DisposeAsync().ConfigureAwait(false);
            }

            if (stop.IsCancellationRequested)
                break;

            SetState(ConnectionState.Disconnected);
            var delay = _options.ReconnectDelays[Math.Min(_failedAttempts, _options.ReconnectDelays.Count - 1)];
            _failedAttempts++;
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

        SetState(ConnectionState.Disconnected);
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

            await HandleAsync(transport, message, stop).ConfigureAwait(false);
        }
    }

    private async Task HandleAsync(IDerivTransport transport, DerivMessage message, CancellationToken stop)
    {
        switch (message)
        {
            case HistoryMessage history:
                OnHistory(history);
                break;
            case TickMessage tick:
                OnTick(tick);
                break;
            case ForgetAllMessage:
                await OnForgetAllAsync(transport, stop).ConfigureAwait(false);
                break;
            case ErrorMessage { RequestType: "ticks_history", Code: "AlreadySubscribed" }:
                break; // harmless: the stream we want is already running
            case ErrorMessage { RequestType: "ticks_history" } error:
                throw new DerivApiException(error.RequestType, error.Code, error.Message);
            case ErrorMessage error:
                Log.RequestRejected(_logger, error.RequestType, error.Code, error.Message);
                break;
        }
    }

    private void OnHistory(HistoryMessage history)
    {
        Symbol symbol;
        lock (_gate)
        {
            if (history.SymbolCode != _requested.Code)
            {
                Log.StaleHistoryDropped(_logger, history.SymbolCode);
                return;
            }
            symbol = history.PipDecimals is { } decimals && decimals != _requested.PipSize.Decimals
                ? _requested with { PipSize = new PipSize(decimals) }
                : _requested;
            _streaming = symbol;
            _subscriptionId = history.SubscriptionId;
        }

        var ticks = new Tick[history.Points.Count];
        for (var i = 0; i < ticks.Length; i++)
            ticks[i] = Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(history.Points[i].Epoch), history.Points[i].Price);

        _failedAttempts = 0;
        Log.HistoryLoaded(_logger, ticks.Length, symbol.Code, symbol.PipSize.Decimals);
        Raise(HistoryLoaded, new HistoryLoaded(symbol, ticks, _time.GetUtcNow()));
        SetState(ConnectionState.Streaming);
    }

    /// <summary>The old stream is gone: now it is safe to request the symbol switched to.</summary>
    private async Task OnForgetAllAsync(IDerivTransport transport, CancellationToken stop)
    {
        lock (_gate)
        {
            if (!_awaitingForgetReply)
                return;
            _awaitingForgetReply = false;
            _historyRequestedFor = null;
        }
        await RequestHistoryAsync(transport, stop).ConfigureAwait(false);
    }

    private void OnTick(TickMessage message)
    {
        Symbol? symbol;
        lock (_gate)
        {
            symbol = _streaming;
            if (symbol is null || message.SymbolCode != symbol.Code || message.SubscriptionId != _subscriptionId)
                symbol = null;
        }

        if (symbol is null)
        {
            Log.ForeignTickDropped(_logger, message.SymbolCode, message.Epoch);
            return;
        }

        var tick = Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(message.Epoch), message.Quote);
        Raise(TickReceived, new TickReceived(tick, _time.GetUtcNow()));
    }

    private async Task RequestHistoryAsync(IDerivTransport transport, CancellationToken cancellationToken)
    {
        string code;
        lock (_gate)
        {
            code = _requested.Code;
            if (!ReferenceEquals(transport, _transport) || _historyRequestedFor == code)
                return; // stale connection, or this symbol is already requested on it
            _historyRequestedFor = code;
        }

        SetState(ConnectionState.LoadingHistory);
        await SendAsync(transport, DerivRequests.TicksHistoryAndSubscribe(code, _options.HistoryCount, NextReqId()), cancellationToken)
            .ConfigureAwait(false);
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
            Log.PingFailed(_logger, ex); // the receive loop will detect the broken connection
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

    // ---- helpers ---------------------------------------------------------------------------

    private int NextReqId() => Interlocked.Increment(ref _nextReqId);

    private void SetState(ConnectionState state)
    {
        lock (_gate)
        {
            if (_state == state)
                return;
            _state = state;
        }
        Log.StateChanged(_logger, state);
        Raise(ConnectionStateChanged, state);
    }

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        try
        {
            handler?.Invoke(this, args);
        }
        catch (Exception ex)
        {
            // A faulty subscriber must not take the connection down.
            Log.SubscriberFailed(_logger, ex);
        }
    }

    private IReadOnlyList<Symbol> ToObservableSymbols(IEnumerable<DerivSymbolInfo> symbols) =>
        symbols
            .Where(s => s.Submarket == _options.Submarket)
            .Select(s => new Symbol(s.Code, s.Name, PipSize.FromPipValue(s.PipValue)))
            .OrderBy(s => s.DisplayName.Contains("(1s)", StringComparison.Ordinal))
            .ThenBy(s => VolatilityOf(s.DisplayName))
            .ThenBy(s => s.Code, StringComparer.Ordinal)
            .ToList();

    private static int VolatilityOf(string name) =>
        FirstNumber().Match(name) is { Success: true } m ? int.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) : int.MaxValue;

    [GeneratedRegex(@"\d+")]
    private static partial Regex FirstNumber();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Connected to {Endpoint}")]
        public static partial void Connected(ILogger logger, Uri endpoint);

        [LoggerMessage(Level = LogLevel.Information, Message = "Feed state: {State}")]
        public static partial void StateChanged(ILogger logger, ConnectionState state);

        [LoggerMessage(Level = LogLevel.Information, Message = "History loaded: {Count} ticks of {Symbol} ({Decimals} decimals)")]
        public static partial void HistoryLoaded(ILogger logger, int count, string symbol, int decimals);

        [LoggerMessage(Level = LogLevel.Information, Message = "Switching to {Symbol}")]
        public static partial void SwitchingSymbol(ILogger logger, string symbol);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv closed the connection")]
        public static partial void ClosedByServer(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Connection failed")]
        public static partial void ConnectionFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "Reconnecting in {Seconds} s")]
        public static partial void Reconnecting(ILogger logger, double seconds);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Dropped tick of {Symbol} at {Epoch}: not the current stream")]
        public static partial void ForeignTickDropped(ILogger logger, string symbol, long epoch);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Dropped history of {Symbol}: symbol was switched")]
        public static partial void StaleHistoryDropped(ILogger logger, string symbol);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv rejected {RequestType}: {Code} {Message}")]
        public static partial void RequestRejected(ILogger logger, string requestType, string code, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Unparsable message from Deriv")]
        public static partial void UnparsableMessage(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sending the symbol switch failed")]
        public static partial void SwitchSendFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Ping failed")]
        public static partial void PingFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "A feed subscriber threw")]
        public static partial void SubscriberFailed(ILogger logger, Exception exception);
    }
}
