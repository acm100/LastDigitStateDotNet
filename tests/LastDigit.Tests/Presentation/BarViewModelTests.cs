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
    private readonly FakeAppWindows _windows = new();
    private BarViewModel? _vm;

    private BarViewModel Vm => _vm ??= new BarViewModel(_feed, new ImmediateDispatcher(), _settings, _time, NullLogger<BarViewModel>.Instance, _windows);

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
    public async Task Starting_observes_the_saved_symbol()
    {
        _settings.SetString(SettingKeys.SymbolCode, "R_50");

        await Vm.StartAsync(CancellationToken.None);

        Assert.Equal("R_50", _feed.Started?.Code);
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
    public async Task Selecting_a_digit_moves_the_highlight_and_redraws_the_timeline_but_is_not_saved()
    {
        await StartStreaming(5, 4, 5);
        var changes = new List<TimelineChangeKind>();
        Vm.Timeline.Changed += (_, k) => changes.Add(k);

        Vm.SelectDigitCommand.Execute(5);

        Assert.Equal(5, Vm.SelectedDigit);
        Assert.Equal(new[] { 5 }, Vm.Digits.Where(c => c.IsSelected).Select(c => c.Digit));
        Assert.Equal([TimelineChangeKind.Redraw], changes);
        Assert.Empty(_settings.Values);   // only a symbol switch is saved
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

        Assert.Equal(1, _windows.LogShown);
    }

    [Fact]
    public void The_digit_timelines_button_opens_that_window()
    {
        Vm.ShowDigitTimelinesCommand.Execute(null);

        Assert.Equal(1, _windows.DigitTimelinesShown);
    }

    [Fact]
    public async Task Each_slot_reports_its_tick_digit_for_the_digit_timelines()
    {
        await StartStreaming(4, 8, 1);
        Vm.SelectedTimelineLength = 50;

        Assert.Equal([4, 8, 1], new[] { 47, 48, 49 }.Select(s => Vm.Timeline.DigitAt(s)));
        Assert.Null(Vm.Timeline.DigitAt(46));   // older than the oldest held tick
        Assert.Null(Vm.Timeline.DigitAt(50));   // past the newest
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

    /// <summary>Each digit <paramref name="times"/>[d] times, interleaved, as history digits.</summary>
    private static int[] DigitsWith(params int[] times) =>
        [.. Enumerable.Range(0, times.Max()).SelectMany(round => Enumerable.Range(0, 10).Where(d => round < times[d]))];

    [Fact]
    public async Task Starting_selects_the_digit_with_the_lowest_frequency()
    {
        await StartStreaming(DigitsWith(3, 3, 3, 3, 3, 3, 2, 3, 3, 3));

        Assert.Equal(6, Vm.SelectedDigit);
        Assert.Equal(new[] { 6 }, Vm.Digits.Where(c => c.IsSelected).Select(c => c.Digit));
        Assert.Equal(6, Vm.Timeline.SelectedDigit);
    }

    [Fact]
    public async Task A_tie_for_lowest_selects_the_smaller_digit()
    {
        await StartStreaming(DigitsWith(3, 3, 3, 1, 3, 1, 3, 3, 3, 3));

        Assert.Equal(3, Vm.SelectedDigit);
    }

    [Fact]
    public async Task A_symbol_switch_selects_the_lowest_digit_of_the_new_symbol()
    {
        await StartStreaming(DigitsWith(2, 2, 1, 2, 2, 2, 2, 2, 2, 2));
        Assert.Equal(2, Vm.SelectedDigit);

        Vm.SelectedSymbol = Vm.Symbols.Single(s => s.Code == "R_10");
        _feed.LoadHistory(R10, _time.GetUtcNow(),
            [.. DigitsWith(2, 2, 2, 2, 2, 2, 2, 2, 1, 2).Select((d, i) => Tick.Create(R10, DateTimeOffset.FromUnixTimeSeconds(2_000_000 + i), 100m + d / 1000m))]);

        Assert.Equal(8, Vm.SelectedDigit);
    }

    [Fact]
    public async Task A_reconnect_keeps_the_digit_the_user_picked()
    {
        await StartStreaming(DigitsWith(2, 2, 1, 2, 2, 2, 2, 2, 2, 2));
        Vm.SelectDigitCommand.Execute(7);

        // Reconnect: the feed reloads the same symbol's history, in which another digit is lowest.
        _feed.LoadHistory(R100, _time.GetUtcNow(), [.. DigitsWith(2, 1, 2, 2, 2, 2, 2, 2, 2, 2).Select((d, i) => TickOf(R100, 100 + i, d))]);

        Assert.Equal(7, Vm.SelectedDigit);
    }

    [Fact]
    public async Task Every_start_uses_a_timeline_of_1000_ticks()
    {
        await Vm.StartAsync(CancellationToken.None);

        Assert.Equal([50, 100, 250, 500, 750, 1000], Vm.TimelineLengths);
        Assert.Equal(1000, Vm.SelectedTimelineLength);
        Assert.Equal(1000, Vm.Timeline.Length);
    }

    [Fact]
    public async Task A_shorter_timeline_recounts_the_frequencies_over_the_newest_ticks_and_keeps_the_digit()
    {
        // 100 ticks: the oldest 50 are all 1s, the newest 50 are five of each digit.
        var digits = Enumerable.Repeat(1, 50).Concat(DigitsWith(5, 5, 5, 5, 5, 5, 5, 5, 5, 5)).ToArray();
        await StartStreaming(digits);
        Vm.SelectDigitCommand.Execute(1);
        var changes = new List<TimelineChangeKind>();
        Vm.Timeline.Changed += (_, k) => changes.Add(k);

        Vm.SelectedTimelineLength = 50;

        Assert.Equal(50, Vm.Timeline.Length);
        Assert.All(Vm.Digits, c => Assert.Equal("10.0%", c.PercentageText));
        Assert.All(Vm.Digits, c => Assert.Equal(DigitRank.Middle, c.Rank));
        Assert.Equal(1, Vm.SelectedDigit);
        Assert.Equal([TimelineChangeKind.Redraw], changes);
        // Slot 49 is the newest tick; slot 0 is the 50th newest, not the oldest held.
        Assert.Equal(5, Enumerable.Range(0, 50).Count(Vm.Timeline.IsMark));

        Vm.SelectedTimelineLength = 1000;

        Assert.Equal("55.0%", Vm.Digits[1].PercentageText);   // over the 100 ticks actually held
    }

    [Fact]
    public async Task A_live_tick_is_counted_over_the_timeline_length()
    {
        await StartStreaming(DigitsWith(5, 5, 5, 5, 5, 5, 5, 5, 5, 5));
        Vm.SelectedTimelineLength = 50;

        _feed.SendTick(TickOf(R100, 1000, 9), _time.GetUtcNow());

        // The oldest of the 50 (a 0) dropped out of the count, a 9 came in.
        Assert.Equal("8.0%", Vm.Digits[0].PercentageText);
        Assert.Equal("12.0%", Vm.Digits[9].PercentageText);
    }
}
