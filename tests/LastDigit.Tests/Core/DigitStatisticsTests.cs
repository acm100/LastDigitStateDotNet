using LastDigit.Core;

namespace LastDigit.Tests.Core;

public class DigitStatisticsTests
{
    [Fact]
    public void Empty_window_has_no_percentages()
    {
        var stats = DigitStatistics.FromCounts(new int[10]);

        Assert.Equal(0, stats.Total);
        Assert.All(stats.Digits, d => Assert.Null(d.Percentage));
    }

    [Fact]
    public void Percentages_are_over_the_ticks_actually_held()
    {
        // 40 ticks, not 1000.
        var stats = DigitStatistics.FromCounts([10, 0, 0, 0, 0, 0, 0, 0, 0, 30]);

        Assert.Equal(40, stats.Total);
        Assert.Equal(25.0, stats[0].Percentage);
        Assert.Equal(0.0, stats[1].Percentage);
        Assert.Equal(75.0, stats[9].Percentage);
    }

    [Fact]
    public void Percentages_sum_to_one_hundred()
    {
        var stats = DigitStatistics.FromCounts([98, 104, 91, 100, 103, 97, 110, 99, 95, 103]);

        Assert.Equal(100.0, stats.Digits.Sum(d => d.Percentage!.Value), precision: 9);
        Assert.Equal(Enumerable.Range(0, 10), stats.Digits.Select(d => d.Digit));
    }

    [Fact]
    public void Exactly_ten_counts_are_required()
    {
        Assert.Throws<ArgumentException>(() => DigitStatistics.FromCounts([1, 2, 3]));
    }
}
