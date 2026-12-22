using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Presentation;

public sealed class JumpVolatilityViewModelTests : IDisposable
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeTickFeed _feed = new() { Symbols = () => [R100] };
    private readonly BarViewModel _bar;
    private readonly JumpVolatilityViewModel _vm;

    public JumpVolatilityViewModelTests()
    {
        _bar = new BarViewModel(_feed, new ImmediateDispatcher(), new MemorySettings(), _time,
            NullLogger<BarViewModel>.Instance, new FakeAppWindows());
        _vm = new JumpVolatilityViewModel(_bar);
        _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        _bar.Dispose();
    }

    private static Tick TickOf(int second, int digit) =>
        Tick.Create(R100, DateTimeOffset.FromUnixTimeSeconds(1_000_000 + second), 100m + digit / 100m);

    private async Task LoadHistory(params int[] digits)
    {
        await _bar.StartAsync(CancellationToken.None);
        _feed.LoadHistory(R100, _time.GetUtcNow(), [.. digits.Select((d, i) => TickOf(i, d))]);
    }

    [Fact]
    public async Task Follows_the_bar_ticks_and_shows_the_newest_averages()
    {
        await LoadHistory(2, 5, 3);   // jumps +3, −2

        Assert.Equal("+3", _vm.LatestUp);
        Assert.Equal("−2", _vm.LatestDown);
        Assert.Equal(-2, _vm.At(_vm.Length - 1)!.Value.Point.Jump);
        Assert.Null(_vm.At(_vm.Length - 3));   // the oldest tick has no jump
    }

    [Fact]
    public async Task A_live_tick_and_a_new_period_recompute()
    {
        await LoadHistory(2, 5, 3);
        var changes = 0;
        _vm.Changed += (_, _) => changes++;

        _feed.SendTick(TickOf(3, 4), _time.GetUtcNow());   // +1: up-jumps +3, +1 → 2
        Assert.Equal("+2", _vm.LatestUp);

        _vm.SelectedPeriod = 1;                                // only the newest up-jump: +1
        Assert.Equal("+1", _vm.LatestUp);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Slots_follow_the_bar_timeline_length()
    {
        await LoadHistory(0, 1, 2, 3, 4, 5);

        _bar.SelectedTimelineLength = 50;

        Assert.Equal(50, _vm.Length);
        Assert.Equal(1, _vm.At(49)!.Value.Point.Jump);
        Assert.Equal(TickOf(5, 5).QuoteTime, _vm.At(49)!.Value.Tick.QuoteTime);
    }

    [Fact]
    public async Task After_dispose_it_stops_following()
    {
        await LoadHistory(2, 5);
        _vm.Dispose();

        _feed.SendTick(TickOf(2, 0), _time.GetUtcNow());

        Assert.Null(_vm.At(_vm.Length - 1));
    }
}
