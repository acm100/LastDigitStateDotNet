using LastDigit.Core;
using LastDigit.Deriv.Protocol;
using LastDigit.Deriv.Transport;
using Microsoft.Extensions.Logging;

namespace LastDigit.Deriv;

/// <summary>
/// <see cref="ITickHistorySource"/> over Deriv's public WebSocket API, on its own short-lived connection.
/// </summary>
/// <remarks>
/// Deriv answers one <c>ticks_history</c> with at most <see cref="DerivOptions.HistoryPageSize"/> ticks: the newest ones
/// before <c>end</c>. So the range is cut into <see cref="DerivOptions.HistoryChunk"/>-long pieces, all requested at
/// once (a day takes about a second this way, against 8–15 s paging one by one); a piece whose answer comes back full
/// is asked again for what lies before its oldest tick.
/// </remarks>
public sealed partial class DerivTickHistory : ITickHistorySource
{
    private readonly DerivOptions _options;
    private readonly IDerivTransportFactory _transports;
    private readonly TimeProvider _time;
    private readonly ILogger<DerivTickHistory> _logger;

    public DerivTickHistory(
        DerivOptions options,
        IDerivTransportFactory transports,
        TimeProvider time,
        ILogger<DerivTickHistory> logger)
    {
        _options = options;
        _transports = transports;
        _time = time;
        _logger = logger;
    }

    public async Task<IReadOnlyList<Tick>> GetTicksAsync(
        Symbol symbol,
        DateTimeOffset from,
        DateTimeOffset to,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if (to < from)
            throw new ArgumentException("The range ends before it starts.", nameof(to));

        using var timeout = new CancellationTokenSource(_options.DownloadTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var ct = linked.Token;

        var started = _time.GetTimestamp();
        await using var transport = _transports.Create();
        await transport.ConnectAsync(_options.Endpoint, ct).ConfigureAwait(false);

        var pending = new Dictionary<int, (long Start, long End)>();
        var reqId = 0;
        async Task RequestAsync(long start, long end)
        {
            pending[++reqId] = (start, end);
            await transport.SendAsync(DerivRequests.TicksHistoryRange(symbol.Code, start, end, _options.HistoryPageSize, reqId), ct)
                .ConfigureAwait(false);
        }

        long first = from.ToUnixTimeSeconds(), last = to.ToUnixTimeSeconds();
        var chunk = Math.Max(1, (long)_options.HistoryChunk.TotalSeconds);
        for (var start = first; start <= last; start += chunk)
            await RequestAsync(start, Math.Min(start + chunk - 1, last)).ConfigureAwait(false);

        var points = new List<HistoryPoint>();
        int? pipDecimals = null;
        while (pending.Count > 0)
        {
            var json = await transport.ReceiveAsync(ct).ConfigureAwait(false)
                       ?? throw new IOException("Deriv closed the connection during the history download.");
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
                case HistoryMessage history when history.ReqId is { } id && pending.Remove(id, out var range):
                    pipDecimals ??= history.PipDecimals;
                    points.AddRange(history.Points);
                    progress?.Report(points.Count);
                    // A full answer may have left out older ticks of this piece: ask for the part before its oldest.
                    if (history.Points.Count >= _options.HistoryPageSize)
                    {
                        var before = history.Points.Min(p => p.Epoch) - 1;
                        if (before >= range.Start)
                            await RequestAsync(range.Start, before).ConfigureAwait(false);
                    }
                    break;
                case ErrorMessage error when error.ReqId is { } id && pending.ContainsKey(id):
                    throw new DerivApiException(error.RequestType, error.Code, error.Message);
            }
        }

        var source = pipDecimals is { } decimals && decimals != symbol.PipSize.Decimals
            ? symbol with { PipSize = new PipSize(decimals) }
            : symbol;
        var ticks = points
            .Where(p => p.Epoch >= first && p.Epoch <= last)
            .DistinctBy(p => p.Epoch)
            .OrderBy(p => p.Epoch)
            .Select(p => Tick.Create(source, DateTimeOffset.FromUnixTimeSeconds(p.Epoch), p.Price))
            .ToList();

        Log.Downloaded(_logger, ticks.Count, symbol.Code, reqId, _time.GetElapsedTime(started).TotalSeconds);
        return ticks;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Downloaded {Count} ticks of {Symbol} in {Requests} requests ({Seconds:0.0} s)")]
        public static partial void Downloaded(ILogger logger, int count, string symbol, int requests, double seconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Unparsable message from Deriv during a history download")]
        public static partial void UnparsableMessage(ILogger logger, Exception exception);
    }
}
