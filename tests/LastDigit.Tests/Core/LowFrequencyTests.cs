using LastDigit.Core;

namespace LastDigit.Tests.Core;

/// <summary>
/// The Low Frequency Strategy (docs/specs/strategy.md): Differs on the Least Frequent Digit when its Digit Frequency is
/// at or below the Frequency Threshold, at most once per 8-hour UTC Trading Block, from the block's random moment on.
/// </summary>
public class LowFrequencyTests
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly DateTimeOffset Midnight = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Ticks with these Last Digits, <paramref name="seconds"/> apart from midnight UTC.</summary>
    private static List<Tick> Ticks(IEnumerable<int> digits, int seconds = 1) =>
        [.. digits.Select((d, i) => Tick.Create(R100, Midnight.AddSeconds(i * seconds), 1000m + d / 100m))];

    /// <summary>1000 digits with <paramref name="threes"/> threes and the rest spread over the other digits, more of each.</summary>
    private static List<int> ThreesAmong1000(int threes)
    {
        var others = new[] { 0, 1, 2, 4, 5, 6, 7, 8, 9 };
        var digits = Enumerable.Repeat(3, threes).ToList();
        for (var i = 0; digits.Count < 1000; i++)
            digits.Add(others[i % others.Length]);
        return digits;
    }

    // ---- the rule -------------------------------------------------------------------------------

    [Fact]
    public void A_digit_at_the_threshold_triggers_and_one_tick_more_does_not()
    {
        var at = Ticks(ThreesAmong1000(75));      // 7.5% of 1000
        var above = Ticks(ThreesAmong1000(76));   // 7.6%

        Assert.Equal(3, StrategyRules.LowFrequencyDigit(at, 0, 999, 1000, 7.5m));
        Assert.Null(StrategyRules.LowFrequencyDigit(above, 0, 999, 1000, 7.5m));
        Assert.Equal(3, StrategyRules.LowFrequencyDigit(above, 0, 999, 1000, 7.6m));
    }

    [Fact]
    public void Only_the_newest_Timeline_Length_ticks_count_the_newest_one_included()
    {
        // 950 ticks rich in 3s, then 50 without a 3 but the last one.
        var digits = Enumerable.Repeat(3, 950).Concat(Enumerable.Range(0, 49).Select(i => i % 9 < 3 ? i % 9 : i % 9 + 1)).Append(3).ToList();
        var ticks = Ticks(digits);

        // Over the newest 50, 3 is seen once (2%); over 1000 it is the most frequent digit.
        Assert.Equal(3, StrategyRules.LowFrequencyDigit(ticks, 0, 999, 50, 2m));
        Assert.Null(StrategyRules.LowFrequencyDigit(ticks, 0, 999, 50, 1.9m));
        Assert.NotEqual(3, StrategyRules.LowFrequencyDigit(ticks, 0, 999, 1000, 99m));
    }

    [Fact]
    public void On_a_tie_the_smaller_digit_is_bought()
    {
        int[] digits = [.. Enumerable.Range(0, 100).Select(i => i % 8 + 2)];   // 0 and 1 never seen
        Assert.Equal(0, StrategyRules.LowFrequencyDigit(Ticks(digits), 0, 99, 100, 5.5m));
    }

    [Fact]
    public void The_default_thresholds_are_the_users_and_an_unlisted_length_takes_the_nearest()
    {
        Assert.Equal([5.2m, 5.5m, 6.5m, 6.8m, 7.0m, 7.5m], FrequencyThresholds.Defaults.OrderBy(d => d.Key).Select(d => d.Value));
        Assert.Equal(7.0m, FrequencyThresholds.Default(700));
        Assert.Equal(5.2m, FrequencyThresholds.Default(10));
    }

    // ---- Trading Blocks -------------------------------------------------------------------------

    [Theory]
    [InlineData("2026-12-24T11:00:00+00:00", "2026-12-24T08:00:00+00:00")]
    [InlineData("2026-12-24T16:00:00+00:00", "2026-12-24T16:00:00+00:00")]
    [InlineData("2026-12-24T07:59:59+00:00", "2026-12-24T00:00:00+00:00")]
    [InlineData("2026-12-25T01:00:00+02:00", "2026-12-24T16:00:00+00:00")]   // 23:00 UTC the day before
    public void Blocks_are_the_8_hour_periods_of_the_UTC_day(string time, string start) =>
        Assert.Equal(DateTimeOffset.Parse(start), TradingBlocks.BlockStart(DateTimeOffset.Parse(time)));

    [Fact]
    public void The_first_blocks_moment_falls_in_what_is_left_of_it_and_later_ones_anywhere_in_theirs()
    {
        var started = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        var blocks = new TradingBlocks(new FixedRandom(0.5), started);

        Assert.Equal(started.AddHours(2), blocks.MomentOf(started));                    // halfway through 12:00–16:00
        Assert.Equal(started.AddHours(8), blocks.MomentOf(started.AddHours(4)));        // halfway through 16:00–24:00
    }

    [Fact]
    public void A_moment_is_a_whole_second_inside_its_block()
    {
        var blocks = new TradingBlocks(new FixedRandom(0.99999999), Midnight);

        var moment = blocks.MomentOf(Midnight);

        Assert.Equal(Midnight.AddHours(8).AddSeconds(-1), moment);
    }

    [Fact]
    public void The_same_seed_draws_the_same_moments()
    {
        static List<DateTimeOffset> Moments(int seed)
        {
            var blocks = new TradingBlocks(new Random(seed), Midnight);
            return [.. Enumerable.Range(0, 9).Select(b => blocks.MomentOf(Midnight.AddHours(8 * b)))];
        }

        Assert.Equal(Moments(1), Moments(1));
        Assert.NotEqual(Moments(1), Moments(2));
    }

    [Fact]
    public void Nothing_before_the_moment_and_nothing_more_once_the_block_is_used()
    {
        var blocks = new TradingBlocks(new FixedRandom(0.25), Midnight);   // moments at 02:00, 10:00, 18:00

        Assert.False(blocks.MayBuy(Midnight.AddHours(1)));
        Assert.True(blocks.MayBuy(Midnight.AddHours(2)));

        blocks.Use(Midnight.AddHours(3));
        Assert.True(blocks.IsUsed(Midnight.AddHours(7)));
        Assert.False(blocks.MayBuy(Midnight.AddHours(7)));
        Assert.False(blocks.MayBuy(Midnight.AddHours(9)));   // next block, before its moment
        Assert.True(blocks.MayBuy(Midnight.AddHours(10)));
    }

    // ---- replayed -------------------------------------------------------------------------------

    [Fact]
    public void A_backtest_buys_once_per_block_at_its_moment_never_waiting_more()
    {
        // A day of Ticks every 30 s in which 3 never shows: it is always rare enough.
        var others = new[] { 0, 1, 2, 4, 5, 6, 7, 8, 9 };
        var ticks = Ticks(Enumerable.Range(0, 2 * 60 * 24).Select(i => others[i % others.Length]), seconds: 30);
        var pick = StrategyPicks.LowFrequency(ticks, 1000, 7.5m, new TradingBlocks(new FixedRandom(0.5), Midnight));
        var payouts = new Dictionary<DigitContract, decimal> { [new DigitContract(ContractType.Differs, 3, 1)] = 1.09m };

        var result = Backtester.Run(ticks, 0, pick, new BacktestSettings(1, TimeSpan.Zero, 1m, false, null), payouts);

        Assert.Equal([Midnight.AddHours(4), Midnight.AddHours(12), Midnight.AddHours(20)], result.Contracts.Select(c => c.BoughtAt));
        Assert.All(result.Contracts, c => Assert.Equal(new DigitContract(ContractType.Differs, 3, 1), c.Contract));
    }

    [Fact]
    public void A_block_without_a_rare_enough_digit_passes_without_a_Contract()
    {
        // Every digit equally often: 10% each, never at or below 7.5%.
        var ticks = Ticks(Enumerable.Range(0, 2 * 60 * 24).Select(i => i % 10), seconds: 30);
        var pick = StrategyPicks.LowFrequency(ticks, 1000, 7.5m, new TradingBlocks(new FixedRandom(0), Midnight));

        // From the 1000th Tick on, as the Backtest window does: a fuller window would see digits still unseen.
        var result = Backtester.Run(ticks, 999, pick, new BacktestSettings(1, TimeSpan.Zero, 1m, false, null), new Dictionary<DigitContract, decimal>());

        Assert.Empty(result.Contracts);
    }
}
