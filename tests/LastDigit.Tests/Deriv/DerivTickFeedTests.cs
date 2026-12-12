using System.Collections.Concurrent;
using LastDigit.Core;
using LastDigit.Deriv;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Deriv;

public sealed class DerivTickFeedTests : IAsyncLifetime
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly Symbol R10 = new("R_10", "Volatility 10 Index", new PipSize(3));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeTransportFactory _transports = new();
    private readonly DerivTickFeed _feed;

    private readonly ConcurrentQueue<HistoryLoaded> _histories = new();
    private readonly ConcurrentQueue<TickReceived> _ticks = new();
    private readonly ConcurrentQueue<ConnectionState> _states = new();

    public DerivTickFeedTests()
    {
        _feed = new DerivTickFeed(new DerivOptions(), _transports, _time, NullLogger<DerivTickFeed>.Instance);
        _feed.HistoryLoaded += (_, h) => _histories.Enqueue(h);
        _feed.TickReceived += (_, t) => _ticks.Enqueue(t);
        _feed.ConnectionStateChanged += (_, s) => _states.Enqueue(s);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _feed.DisposeAsync();

    private async Task<FakeTransport> StartStreamingR100(string subscriptionId = "sub-1")
    {
        await _feed.StartAsync(R100, CancellationToken.None);
        await Eventually.True(() => _transports.Created.Count == 1 && _transports.Latest.HasSent("\"ticks_history\":\"R_100\""), "history is requested");
        var server = _transports.Latest;
        server.ServerSends(DerivJson.History("R_100", subscriptionId, "2.0", (100, "486.24"), (102, "486.20"), (104, "486.36")));
        await Eventually.True(() => _feed.State == ConnectionState.Streaming, "the feed streams");
        return server;
    }

    [Fact]
    public async Task Start_requests_1000_ticks_of_history_with_a_live_subscription()
    {
        await _feed.StartAsync(R100, CancellationToken.None);

        await Eventually.True(() => _transports.Created.Count == 1 && !_transports.Latest.Sent.IsEmpty, "a request is sent");
        Assert.Contains("\"count\":1000", _transports.Latest.Sent.Single());
        Assert.Contains("\"subscribe\":1", _transports.Latest.Sent.Single());
        Assert.Equal(ConnectionState.LoadingHistory, _feed.State);
    }

    [Fact]
    public async Task History_is_published_with_last_digits_from_the_pip_size()
    {
        await StartStreamingR100();

        var history = Assert.Single(_histories);
        Assert.Equal("R_100", history.Symbol.Code);
        Assert.Equal([4, 0, 6], history.Ticks.Select(t => t.LastDigit));   // 486.24, 486.20, 486.36
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(102), history.Ticks[1].QuoteTime);
        Assert.Equal([ConnectionState.Connecting, ConnectionState.LoadingHistory, ConnectionState.Streaming], _states);
    }

    [Fact]
    public async Task Live_ticks_of_the_current_stream_are_published_with_receive_time()
    {
        var server = await StartStreamingR100();

        server.ServerSends(DerivJson.Tick("R_100", "sub-1", 106, "478.80"));

        await Eventually.True(() => _ticks.Count == 1, "the tick is published");
        var received = _ticks.Single();
        Assert.Equal(0, received.Tick.LastDigit);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(106), received.Tick.QuoteTime);
        Assert.Equal(_time.GetUtcNow(), received.ReceivedAt);
    }

    [Fact]
    public async Task Ticks_of_another_subscription_are_dropped()
    {
        var server = await StartStreamingR100();

        server.ServerSends(DerivJson.Tick("R_100", "old-sub", 106, "478.81"));
        server.ServerSends(DerivJson.Tick("R_100", "sub-1", 108, "478.82"));

        await Eventually.True(() => _ticks.Count == 1, "the current tick is published");
        await Eventually.Settle();
        Assert.Equal(108, _ticks.Single().Tick.QuoteTime.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task Switching_symbol_forgets_the_old_stream_and_requests_the_new_history()
    {
        var server = await StartStreamingR100();

        await _feed.SwitchSymbolAsync(R10, CancellationToken.None);

        Assert.Contains("forget_all", server.Sent.Last());
        Assert.False(server.HasSent("\"ticks_history\":\"R_10\""));   // waits for Deriv to confirm the forget
        Assert.Equal(ConnectionState.LoadingHistory, _feed.State);

        // A late tick of the old symbol arrives, then the forget_all reply.
        server.ServerSends(DerivJson.Tick("R_100", "sub-1", 110, "478.83"));
        server.ServerSends(DerivJson.ForgetAll);
        await Eventually.True(() => server.HasSent("\"ticks_history\":\"R_10\""), "the new history is requested after the reply");

        // The new history (Deriv says 3 decimals) and its first tick.
        server.ServerSends(DerivJson.History("R_10", "sub-2", "3.0", (200, "6012.5")));
        server.ServerSends(DerivJson.Tick("R_10", "sub-2", 202, "6012.512", pipSize: 3));

        await Eventually.True(() => _histories.Count == 2 && _ticks.Count == 1, "the new symbol streams");
        var history = _histories.Last();
        Assert.Equal("R_10", history.Symbol.Code);
        Assert.Equal(3, history.Symbol.PipSize.Decimals);
        Assert.Equal(0, history.Ticks.Single().LastDigit);   // 6012.500
        Assert.Equal("R_10", _ticks.Single().Tick.SymbolCode);
    }

    [Fact]
    public async Task Switching_twice_quickly_requests_only_the_last_symbol()
    {
        var server = await StartStreamingR100();
        var r50 = new Symbol("R_50", "Volatility 50 Index", new PipSize(4));

        await _feed.SwitchSymbolAsync(R10, CancellationToken.None);
        await _feed.SwitchSymbolAsync(r50, CancellationToken.None);
        server.ServerSends(DerivJson.ForgetAll);

        await Eventually.True(() => server.HasSent("\"ticks_history\":\"R_50\""), "the last symbol is requested");
        Assert.False(server.HasSent("\"ticks_history\":\"R_10\""));
        Assert.Single(server.Sent, m => m.Contains("forget_all", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Server_close_reconnects_after_one_second_and_reloads_history()
    {
        var first = await StartStreamingR100();

        first.ServerCloses();
        await Eventually.True(() => _feed.State == ConnectionState.Disconnected, "the feed reports the drop");
        Assert.True(first.IsDisposed);

        _time.Advance(TimeSpan.FromMilliseconds(900));
        await Eventually.Settle();
        Assert.Single(_transports.Created);

        _time.Advance(TimeSpan.FromMilliseconds(100));
        await Eventually.True(() => _transports.Created.Count == 2 && _transports.Latest.HasSent("\"ticks_history\":\"R_100\""),
            "it reconnects and asks for the full history again");
    }

    [Fact]
    public async Task Reconnect_delays_grow_while_connecting_keeps_failing()
    {
        _transports.Next(() => new FakeTransport { FailOnConnect = true });
        _transports.Next(() => new FakeTransport { FailOnConnect = true });
        await _feed.StartAsync(R100, CancellationToken.None);
        await Eventually.True(() => _transports.Created.Count == 1 && _feed.State == ConnectionState.Disconnected, "the first attempt fails");

        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => _transports.Created.Count == 2 && _feed.State == ConnectionState.Disconnected, "the second attempt fails after 1 s");

        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.Settle();
        Assert.Equal(2, _transports.Created.Count);   // now it waits 2 s

        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => _transports.Created.Count == 3 && _transports.Latest.IsConnected, "the third attempt connects after 2 s");
    }

    [Fact]
    public async Task A_ping_is_sent_every_30_seconds()
    {
        var server = await StartStreamingR100();

        _time.Advance(TimeSpan.FromSeconds(30));

        await Eventually.True(() => server.HasSent("\"ping\":1"), "a ping is sent");
    }

    [Fact]
    public async Task Silence_for_too_long_is_treated_as_a_dead_connection()
    {
        await StartStreamingR100();

        _time.Advance(TimeSpan.FromSeconds(66));

        await Eventually.True(() => _states.Contains(ConnectionState.Disconnected), "the silent connection is dropped");
    }

    [Fact]
    public async Task A_history_error_drops_the_connection_and_retries()
    {
        await _feed.StartAsync(R100, CancellationToken.None);
        await Eventually.True(() => _transports.Created.Count == 1 && !_transports.Latest.Sent.IsEmpty, "history is requested");

        _transports.Latest.ServerSends(DerivJson.TicksHistoryError("InvalidSymbol"));

        await Eventually.True(() => _feed.State == ConnectionState.Disconnected, "the feed reports the failure");
    }

    [Fact]
    public async Task Symbol_list_holds_only_volatility_indices_in_a_readable_order()
    {
        _transports.Next(() =>
        {
            var server = new FakeTransport();
            server.ServerSends(DerivJson.ActiveSymbols);
            return server;
        });

        var symbols = await _feed.GetSymbolsAsync(CancellationToken.None);

        Assert.Equal(["R_10", "R_50", "R_100", "1HZ10V", "1HZ100V"], symbols.Select(s => s.Code));
        Assert.Equal(4, symbols.Single(s => s.Code == "R_50").PipSize.Decimals);
        Assert.True(_transports.Latest.IsDisposed);
    }
}
