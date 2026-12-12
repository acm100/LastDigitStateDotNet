using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Presentation;

public sealed class BarViewModelTests : IDisposable
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly Symbol R10 = new("R_10", "Volatility 10 Index", new PipSize(3));
    private static readonly Symbol R50 = new("R_50", "Volatility 50 Index", new PipSize(4));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeTickFeed _feed = new() { Symbols = () => [R10, R50, R100] };
    private readonly MemorySettings _settings = new();
    private readonly FakeLogWindow _logWindow = new();
    private BarViewModel? _vm;

    private BarViewModel Vm => _vm ??= new BarViewModel(_feed, new ImmediateDispatcher(), _settings, _time, NullLogger<BarViewModel>.Instance, _logWindow);

    public void Dispose() => _vm?.Dispose();

    /// <summary>A tick <paramref name="second"/> s after T0 with last digit <paramref name="digit"/> (2 decimals).</summary>
    private static Tick TickOf(Symbol symbol, int second, int digit) =>
        Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(1_000_000 + second), 100m + digit / 100m);

    private async Task StartStreaming(params int[] digits)
    {
        await Vm.StartAsync(CancellationToken.None);
        _feed.SetState(ConnectionState.LoadingHistory);
        _feed.LoadHistory(R100, _time.GetUtcNow(), [.. digits.Select((d, i) => TickOf(R100, i, d))]);
        _feed.SetState(ConnectionState.Streaming);
    }

    [Fact]
    public void Before_any_data_cells_show_a_dash_and_digit_0_is_selected()
    {
        Assert.All(Vm.Digits, c => Assert.Equal("—", c.PercentageText));
        Assert.Equal(0, Vm.SelectedDigit);
        Assert.True(Vm.Digits[0].IsSelected);
        Assert.Equal(R100, Vm.SelectedSymbol);
        Assert.Empty(Vm.Timeline.Ticks);
    }

    [Fact]
    public async Task Starting_observes_the_saved_symbol_and_restores_the_saved_digit()
    {
        _settings.SetString(SettingKeys.SymbolCode, "R_50");
        _settings.SetString(SettingKeys.SelectedDigit, "7");

        await Vm.StartAsync(CancellationToken.None);

        Assert.Equal("R_50", _feed.Started?.Code);
        Assert.Equal(7, Vm.SelectedDigit);
        Assert.True(Vm.Digits[7].IsSelected);
        Assert.Same(Vm.Symbols.Single(s => s.Code == "R_50"), Vm.SelectedSymbol);
        Assert.Empty(_feed.SwitchedTo);   // loading the list must not count as a user switch
    }

    [Fact]
    public async Task Symbol_list_replaces_the_placeholder()
    {
        await Vm.StartAsync(CancellationToken.None);

        Assert.Equal(["R_10", "R_50", "R_100"], Vm.Symbols.Select(s => s.Code));
    }

    [Fact]
    public async Task Failed_symbol_list_is_retried_when_history_arrives()
    {
        _feed.Symbols = () => throw new IOException("offline");
        await Vm.StartAsync(CancellationToken.None);
        Assert.Equal([R100], Vm.Symbols);

        _feed.Symbols = () => [R10, R100];
        _feed.LoadHistory(R100, _time.GetUtcNow(), TickOf(R100, 0, 1));

        Assert.Equal(["R_10", "R_100"], Vm.Symbols.Select(s => s.Code));
    }

    [Fact]
    public async Task History_fills_the_cells_over_the_ticks_actually_held()
    {
        await StartStreaming(3, 3, 3, 7);   // 4 ticks: 75% threes, 25% sevens

        Assert.Equal("75.0%", Vm.Digits[3].PercentageText);
        Assert.Equal("25.0%", Vm.Digits[7].PercentageText);
        Assert.Equal("0.0%", Vm.Digits[0].PercentageText);
        Assert.Equal(4, Vm.Timeline.Ticks.Count);
    }

    [Fact]
    public async Task A_live_tick_updates_the_cells_and_the_timeline()
    {
        await StartStreaming(1, 1);
        var changes = new List<TimelineChangeKind>();
        Vm.Timeline.Changed += (_, k) => changes.Add(k);

        _feed.SendTick(TickOf(R100, 10, 2), _time.GetUtcNow());

        Assert.Equal(3, Vm.Digits.Sum(c => c.Count));
        Assert.Equal(1, Vm.Digits[2].Count);
        Assert.Equal([TimelineChangeKind.Appended], changes);
    }

    [Fact]
    public async Task A_duplicate_tick_changes_nothing()
    {
        await StartStreaming(1, 1);

        _feed.SendTick(TickOf(R100, 1, 9), _time.GetUtcNow());   // same quote time as the second history tick

        Assert.Equal(0, Vm.Digits[9].Count);
        Assert.Equal(2, Vm.Timeline.Ticks.Count);
    }

    [Fact]
    public async Task Selecting_a_digit_moves_the_highlight_redraws_the_timeline_and_is_remembered()
    {
        await StartStreaming(5, 4, 5);
        var changes = new List<TimelineChangeKind>();
        Vm.Timeline.Changed += (_, k) => changes.Add(k);

        Vm.SelectDigitCommand.Execute(5);

        Assert.Equal(5, Vm.SelectedDigit);
        Assert.Equal(new[] { 5 }, Vm.Digits.Where(c => c.IsSelected).Select(c => c.Digit));
        Assert.Equal([TimelineChangeKind.Redraw], changes);
        Assert.Equal("5", _settings.GetString(SettingKeys.SelectedDigit));
        // 1000 slots, 3 ticks right-aligned in the last three: marks where the digit is 5.
        Assert.Equal([true, false, true], new[] { 997, 998, 999 }.Select(Vm.Timeline.IsMark));
        Assert.False(Vm.Timeline.IsMark(0));
    }

    [Fact]
    public async Task Choosing_another_symbol_clears_the_data_switches_the_feed_and_is_remembered()
    {
        await StartStreaming(1, 2, 3);

        Vm.SelectedSymbol = Vm.Symbols.Single(s => s.Code == "R_10");

        Assert.Equal(["R_10"], _feed.SwitchedTo.Select(s => s.Code));
        Assert.Equal("R_10", _settings.GetString(SettingKeys.SymbolCode));
        Assert.All(Vm.Digits, c => Assert.Equal("—", c.PercentageText));
        Assert.Empty(Vm.Timeline.Ticks);
        Assert.NotEqual(FeedStatus.Live, Vm.Status);
    }

    [Fact]
    public async Task Late_data_of_the_previous_symbol_is_ignored_after_a_switch()
    {
        await StartStreaming(1);
        Vm.SelectedSymbol = Vm.Symbols.Single(s => s.Code == "R_10");

        _feed.LoadHistory(R100, _time.GetUtcNow(), TickOf(R100, 5, 5));
        _feed.SendTick(TickOf(R100, 6, 6), _time.GetUtcNow());

        Assert.Empty(Vm.Timeline.Ticks);
        Assert.All(Vm.Digits, c => Assert.Equal("—", c.PercentageText));
    }

    [Fact]
    public async Task Status_is_live_while_ticks_arrive_and_waiting_once_they_stop()
    {
        await StartStreaming(1);
        Assert.Equal(FeedStatus.Live, Vm.Status);

        _time.Advance(TimeSpan.FromSeconds(4));
        _feed.SendTick(TickOf(R100, 10, 2), _time.GetUtcNow());
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(FeedStatus.Live, Vm.Status);

        _time.Advance(TimeSpan.FromSeconds(2));   // 7 s since the last tick; the 1 s timer re-evaluates
        Assert.Equal(FeedStatus.Waiting, Vm.Status);
        Assert.Equal("No tick for 7 s", Vm.StatusDescription);
    }

    [Fact]
    public async Task Status_follows_the_connection()
    {
        await Vm.StartAsync(CancellationToken.None);

        _feed.SetState(ConnectionState.Connecting);
        Assert.Equal((FeedStatus.Waiting, "Connecting to Deriv"), (Vm.Status, Vm.StatusDescription));

        _feed.SetState(ConnectionState.Disconnected);
        Assert.Equal(FeedStatus.Down, Vm.Status);
    }

    [Theory]
    [InlineData(10.0, 0.0)]
    [InlineData(11.0, 0.5)]
    [InlineData(12.0, 1.0)]
    [InlineData(15.0, 1.0)]    // capped at +2 points
    [InlineData(9.0, -0.5)]
    [InlineData(7.0, -1.0)]    // capped at −2 points
    public void Tint_deviation_is_scaled_to_two_points_and_capped(double percentage, double expected)
    {
        Assert.Equal(expected, DigitCellViewModel.DeviationOf(percentage), precision: 9);
    }

    [Fact]
    public void No_data_means_no_tint()
    {
        Assert.Equal(0.0, DigitCellViewModel.DeviationOf(null));
    }

    [Fact]
    public void Clicking_the_bulb_opens_the_log_window()
    {
        Vm.ShowLogCommand.Execute(null);

        Assert.Equal(1, _logWindow.Shown);
    }

    [Fact]
    public async Task Lowest_and_highest_digits_are_ranked_and_ties_share_the_rank()
    {
        // Every digit once, then 3 twice more and 7 twice more: 3 and 7 highest; the others tie for lowest.
        await StartStreaming(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 3, 7, 3, 7, 5);

        Assert.Equal(DigitRank.Highest, Vm.Digits[3].Rank);
        Assert.Equal(DigitRank.Highest, Vm.Digits[7].Rank);
        Assert.Equal(DigitRank.Middle, Vm.Digits[5].Rank);
        Assert.All(new[] { 0, 1, 2, 4, 6, 8, 9 }, d => Assert.Equal(DigitRank.Lowest, Vm.Digits[d].Rank));
    }

    [Fact]
    public async Task Ranks_follow_live_ticks()
    {
        await StartStreaming(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 4);
        Assert.Equal(DigitRank.Highest, Vm.Digits[4].Rank);

        _feed.SendTick(TickOf(R100, 100, 6), _time.GetUtcNow());

        Assert.Equal(DigitRank.Highest, Vm.Digits[6].Rank);
        Assert.Equal(DigitRank.Highest, Vm.Digits[4].Rank);
        Assert.Equal(DigitRank.Lowest, Vm.Digits[0].Rank);
    }

    [Fact]
    public async Task Nothing_is_ranked_without_data_or_when_all_digits_are_equal()
    {
        Assert.All(Vm.Digits, c => Assert.Equal(DigitRank.Middle, c.Rank));

        await StartStreaming(0, 1, 2, 3, 4, 5, 6, 7, 8, 9);

        Assert.All(Vm.Digits, c => Assert.Equal(DigitRank.Middle, c.Rank));
    }
}
