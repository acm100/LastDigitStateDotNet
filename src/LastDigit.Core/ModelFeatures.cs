namespace LastDigit.Core;

/// <summary>
/// The features a model sees (docs/specs/model-strategy.md, "Features"; ADR 0005). Written once here and once in the
/// digit study (research/src/digitstudy/features.py), and proven the same by the committed, hand-checked
/// research/feature-test-vectors.json. Every value is a whole number, so both languages agree exactly. Each is
/// computed from the Tick Window as it stands at the newest Tick: that Tick and up to 999 before it, never a later one.
/// Digit Frequencies are given as counts (with the Ticks held), so every value is a whole number. Change any feature and
/// bump <see cref="Version"/> (here, in features.py and in the test vector file).
/// </summary>
public static class ModelFeatures
{
    public const int Version = 1;

    /// <summary>A digit not yet held, in last_digits_100.</summary>
    public const int NoDigit = -1;

    private static readonly int[] FrequencyLengths = [50, 100, 250, 1000];
    private static readonly int[] AveragePeriods = [5, 20];
    private const int DoublesLength = 100;
    private const int PriceChanges = 10;
    private const int LastDigits = 100;

    /// <summary>The features' groups in order, each with its number of values.</summary>
    public static IReadOnlyList<(string Name, int Size)> Layout { get; } =
    [
        ("held", 1),                                              // Ticks in the Tick Window
        .. FrequencyLengths.Select(n => ($"digit_counts_{n}", 10)), // per digit, over the newest n Ticks
        ("doubles_100", 10),                                      // Doubles per digit, both Ticks among the newest 100
        ("ticks_since", 10),                                      // Ticks since each digit last ended one; all held if never
        ("jump_volatility", 4),                                   // upward and downward average at Average Period 5, then 20
        ("price_changes_10", 10),                                 // quote changes in pips, newest first; 0 before the first Tick
        ("last_digits_100", 100),                                 // the newest 100 Last Digits, oldest first, NoDigit padded
    ];

    public static int Size { get; } = Layout.Sum(g => g.Size);

    /// <summary>The feature vector for the Tick at <paramref name="newest"/>, in <see cref="Layout"/> order.</summary>
    public static int[] Compute(IReadOnlyList<Tick> ticks, int newest, PipSize pipSize)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ArgumentOutOfRangeException.ThrowIfNegative(newest);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(newest, ticks.Count);

        var first = Math.Max(0, newest - TickWindow.DefaultCapacity + 1);
        var held = newest - first + 1;
        var values = new List<int>(Size) { held };

        foreach (var length in FrequencyLengths)
        {
            var counts = new int[10];
            for (var k = newest - Math.Min(length, held) + 1; k <= newest; k++)
                counts[ticks[k].LastDigit]++;
            values.AddRange(counts);
        }

        var doubles = new int[10];
        for (var k = newest - Math.Min(DoublesLength, held) + 2; k <= newest; k++)
        {
            if (ticks[k].LastDigit == ticks[k - 1].LastDigit)
                doubles[ticks[k].LastDigit]++;
        }
        values.AddRange(doubles);

        var since = Enumerable.Repeat(held, 10).ToArray();
        for (var k = newest; k >= first; k--)
        {
            if (since[ticks[k].LastDigit] == held)
                since[ticks[k].LastDigit] = newest - k;
        }
        values.AddRange(since);

        var window = ticks.Skip(first).Take(held).ToList();
        foreach (var period in AveragePeriods)
        {
            var point = JumpVolatility.Compute(window, period)[^1];
            values.Add(point?.Up ?? 0);
            values.Add(point?.Down ?? 0);
        }

        for (var k = newest; k > newest - PriceChanges; k--)
            values.Add(k - 1 >= first ? pipSize.ToPips(ticks[k].Quote - ticks[k - 1].Quote) : 0);

        var shown = Math.Min(LastDigits, held);
        values.AddRange(Enumerable.Repeat(NoDigit, LastDigits - shown));
        for (var k = newest - shown + 1; k <= newest; k++)
            values.Add(ticks[k].LastDigit);
        return [.. values];
    }
}
