using LastDigit.Core;

namespace LastDigit.Tests.Core;

/// <summary>
/// The Strategies' trigger rules read a window of a longer list (the backtest) exactly as they read the same Ticks on
/// their own (the live bar). The rules themselves are pinned by the Strategy window's tests.
/// </summary>
public class StrategyRulesTests
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private static List<Tick> RandomTicks(int count, int seed, int digits = 10)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, count).Select(i => Tick.Create(R100, T0.AddSeconds(2 * i), 1000m + random.Next(digits) / 100m))];
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_window_of_a_longer_list_is_judged_as_the_same_Ticks_alone(int seed)
    {
        // Few distinct digits make Doubles, absences and ties common.
        var ticks = RandomTicks(700, seed, digits: seed == 3 ? 4 : 10);
        foreach (var (first, newest) in new[] { (0, 0), (0, 1), (10, 60), (100, 400), (650, 699), (200, 699) })
        {
            var alone = ticks.Skip(first).Take(newest - first + 1).ToList();
            var last = alone.Count - 1;
            foreach (var length in new[] { 50, 100, 1000 })
            {
                foreach (var absence in new[] { 5, 10 })
                    Assert.Equal(StrategyRules.DoubleDigit(alone, 0, last, length, absence), StrategyRules.DoubleDigit(ticks, first, newest, length, absence));
                foreach (var period in new[] { 3, 5, 20 })
                    Assert.Equal(StrategyRules.DigitDroughtDigit(alone, 0, last, length, period), StrategyRules.DigitDroughtDigit(ticks, first, newest, length, period));
                Assert.Equal(StrategyRules.OverUnder(alone, 0, last, length), StrategyRules.OverUnder(ticks, first, newest, length));
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_newest_Jump_Volatility_point_is_the_last_one_Compute_gives(int seed)
    {
        var ticks = RandomTicks(300, seed, digits: seed == 2 ? 3 : 10);
        foreach (var period in new[] { 1, 3, 5, 20 })
        {
            for (var first = 0; first < 40; first += 7)
            {
                for (var newest = first; newest < ticks.Count; newest += 13)
                {
                    var alone = ticks.Skip(first).Take(newest - first + 1).ToList();
                    Assert.Equal(JumpVolatility.Compute(alone, period)[^1], JumpVolatility.Newest(ticks, first, newest, period));
                    Assert.Equal(JumpVolatility.JumpLandings(alone, period), JumpVolatility.JumpLandings(ticks, first, newest, period));
                }
            }
        }
    }

    [Fact]
    public void The_Tick_Window_holds_the_newest_Tick_and_up_to_999_before_it()
    {
        Assert.Equal(0, StrategyRules.WindowStart(0));
        Assert.Equal(0, StrategyRules.WindowStart(999));
        Assert.Equal(1, StrategyRules.WindowStart(1000));
    }
}
