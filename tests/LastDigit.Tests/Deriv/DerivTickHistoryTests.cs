using LastDigit.Core;
using LastDigit.Deriv;
using Microsoft.Extensions.Logging.Abstractions;

namespace LastDigit.Tests.Deriv;

public sealed class DerivTickHistoryTests
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(3));   // a wrong guess: Deriv says 2

    private readonly FakeTransportFactory _transports = new();
    private readonly DerivTickHistory _history;

    public DerivTickHistoryTests()
    {
        var options = new DerivOptions { HistoryPageSize = 3, HistoryChunk = TimeSpan.FromSeconds(10) };
        _history = new DerivTickHistory(options, _transports, TimeProvider.System, NullLogger<DerivTickHistory>.Instance);
    }

    [Fact]
    public async Task The_range_is_requested_in_chunks_at_once_and_a_full_chunk_is_paged_back()
    {
        var reported = new List<int>();
        var download = _history.GetTicksAsync(R100, DateTimeOffset.FromUnixTimeSeconds(100), DateTimeOffset.FromUnixTimeSeconds(119),
            new SyncProgress(reported), CancellationToken.None);

        await Eventually.True(() => _transports.Created.Count == 1 && _transports.Latest.Sent.Count == 2, "both chunks are requested");
        var server = _transports.Latest;
        Assert.True(server.HasSent("\"start\":100,\"end\":109,\"count\":3"));
        Assert.True(server.HasSent("\"start\":110,\"end\":119,\"count\":3"));

        // Chunk 1 comes back full (3 = page size): its older part is asked for again.
        server.ServerSends(DerivJson.HistoryRange("R_100", 1, "2.0", (104, "1.01"), (106, "1.02"), (108, "1.03")));
        await Eventually.True(() => server.HasSent("\"start\":100,\"end\":103"), "the older part of chunk 1 is requested");
        server.ServerSends(DerivJson.HistoryRange("R_100", 2, "2.0", (110, "1.04"), (118, "1.05")));
        server.ServerSends(DerivJson.HistoryRange("R_100", 3, "2.0", (100, "1.00"), (102, "1.06")));

        var ticks = await download.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([100L, 102, 104, 106, 108, 110, 118], ticks.Select(t => t.QuoteTime.ToUnixTimeSeconds()));
        Assert.Equal([0, 6, 1, 2, 3, 4, 5], ticks.Select(t => t.LastDigit));   // Deriv's 2 decimals, not the guessed 3
        Assert.Equal(7, reported[^1]);
        Assert.True(server.IsDisposed);
    }

    [Fact]
    public async Task An_error_answer_fails_the_download()
    {
        var download = _history.GetTicksAsync(R100, DateTimeOffset.FromUnixTimeSeconds(100), DateTimeOffset.FromUnixTimeSeconds(105),
            null, CancellationToken.None);
        await Eventually.True(() => _transports.Created.Count == 1 && _transports.Latest.Sent.Count == 1, "the chunk is requested");

        _transports.Latest.ServerSends("""
            {"echo_req":{"ticks_history":"R_100","req_id":1},"error":{"code":"RateLimit","message":"Too many requests."},"msg_type":"ticks_history","req_id":1}
            """);

        var error = await Assert.ThrowsAsync<DerivApiException>(() => download.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("RateLimit", error.Message + error.Code);
    }

    private sealed class SyncProgress(List<int> values) : IProgress<int>
    {
        public void Report(int value)
        {
            lock (values) values.Add(value);
        }
    }
}
