namespace LastDigit.Core;

/// <summary>The Digit Frequency of one digit within a Tick Window.</summary>
/// <param name="Digit">0–9.</param>
/// <param name="Count">Ticks with this last digit.</param>
/// <param name="Percentage">Share of all held ticks, 0–100; null when the window is empty.</param>
public sealed record DigitFrequency(int Digit, int Count, double? Percentage);

/// <summary>Digit Frequencies of all ten digits, computed over the ticks actually held (may be fewer than 1000).</summary>
public sealed class DigitStatistics
{
    private DigitStatistics(int total, IReadOnlyList<DigitFrequency> digits)
    {
        Total = total;
        Digits = digits;
    }

    /// <summary>Number of ticks the percentages are based on.</summary>
    public int Total { get; }

    /// <summary>Exactly ten entries, indexed by digit.</summary>
    public IReadOnlyList<DigitFrequency> Digits { get; }

    public DigitFrequency this[int digit] => Digits[digit];

    public static DigitStatistics FromCounts(IReadOnlyList<int> counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        if (counts.Count != 10)
            throw new ArgumentException("Exactly ten digit counts are required.", nameof(counts));

        var total = counts.Sum();
        var digits = new DigitFrequency[10];
        for (var d = 0; d < 10; d++)
            digits[d] = new DigitFrequency(d, counts[d], total == 0 ? null : counts[d] * 100.0 / total);
        return new DigitStatistics(total, digits);
    }
}
