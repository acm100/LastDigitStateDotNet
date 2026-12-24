namespace LastDigit.Core;

/// <summary>What a Strategy wants to buy on a Tick: the contract type and the predicted digit (the run sets the Duration).</summary>
public sealed record StrategyPick(ContractType Type, int Digit);

/// <summary>
/// The trigger rules of the Double, Digit Drought, Over/Under and Low Frequency Strategies (docs/specs/strategy.md), shared by the
/// live Strategy and the backtest. Each judges the Tick Window as it stands at the Tick at <c>newest</c>: the Ticks from
/// <c>first</c> to <c>newest</c> of <c>ticks</c>, oldest first. The live Strategy passes the bar's whole Tick Window; the
/// backtest passes its replayed Ticks with the window's 1000 Ticks ending at <c>newest</c>.
/// </summary>
public static class StrategyRules
{
    /// <summary>The oldest Tick of a 1000-Tick Window whose newest Tick is at <paramref name="newest"/>.</summary>
    public static int WindowStart(int newest) => Math.Max(0, newest - TickWindow.DefaultCapacity + 1);

    /// <summary>
    /// The Double Strategy's digit for the Tick at <paramref name="newest"/>, or null: its Last Digit must be the Least
    /// Frequent Digit over the Timeline Length Ticks before it, with a Double among them and absent from the last
    /// <paramref name="minimumAbsence"/> of them. The new Tick doesn't count against the digit it ends in.
    /// </summary>
    public static int? DoubleDigit(IReadOnlyList<Tick> ticks, int first, int newest, int timelineLength, int minimumAbsence)
    {
        var span = Math.Min(timelineLength, newest - first);
        if (span < minimumAbsence)
            return null;
        var digit = LeastFrequentDigit(ticks, newest - span, newest);
        return ticks[newest].LastDigit == digit
               && HasDouble(ticks, newest - span, newest, digit)
               && IsAbsent(ticks, newest - minimumAbsence, newest, digit)
            ? digit
            : null;
    }

    /// <summary>
    /// The Digit Drought Strategy's digit after the Tick at <paramref name="newest"/>: the Least Frequent Digit over the
    /// newest Timeline Length Ticks, or null when it is a Jump Landing at <paramref name="averagePeriod"/> (the jumps
    /// taken over the whole Tick Window) or the window holds fewer than 2 Ticks.
    /// </summary>
    public static int? DigitDroughtDigit(IReadOnlyList<Tick> ticks, int first, int newest, int timelineLength, int averagePeriod)
    {
        var held = newest - first + 1;
        if (held < 2)
            return null;
        var span = Math.Min(timelineLength, held);
        var digit = LeastFrequentDigit(ticks, newest - span + 1, newest + 1);
        return JumpVolatility.JumpLandings(ticks, first, newest, averagePeriod).Contains(digit) ? null : digit;
    }

    /// <summary>
    /// The Over/Under Strategy's Contract for the Tick at <paramref name="newest"/>, or null: Over 2 when 0, 1 and 2 are
    /// each less frequent than every other digit over the newest Timeline Length Ticks, Under 7 when 7, 8 and 9 are. A
    /// tie buys nothing.
    /// </summary>
    public static StrategyPick? OverUnder(IReadOnlyList<Tick> ticks, int first, int newest, int timelineLength)
    {
        var held = newest - first + 1;
        if (held < 1)
            return null;
        var span = Math.Min(timelineLength, held);
        var counts = DigitCounts(ticks, newest - span + 1, newest + 1);
        if (AreLeastFrequent(counts, 0, 2))
            return new StrategyPick(ContractType.Over, 2);
        if (AreLeastFrequent(counts, 7, 9))
            return new StrategyPick(ContractType.Under, 7);
        return null;
    }

    /// <summary>
    /// The Low Frequency Strategy's digit for the Tick at <paramref name="newest"/>, or null: the Least Frequent Digit
    /// over the newest Timeline Length Ticks (this one included), if its Digit Frequency is at or below
    /// <paramref name="thresholdPercent"/>. Its Trading Blocks are checked apart (<see cref="TradingBlocks"/>).
    /// </summary>
    public static int? LowFrequencyDigit(IReadOnlyList<Tick> ticks, int first, int newest, int timelineLength, decimal thresholdPercent)
    {
        var held = newest - first + 1;
        if (held < 1)
            return null;
        var span = Math.Min(timelineLength, held);
        var counts = DigitCounts(ticks, newest - span + 1, newest + 1);
        var least = 0;
        for (var d = 1; d < 10; d++)
        {
            if (counts[d] < counts[least])
                least = d;
        }
        // count / span ≤ threshold / 100, in whole numbers: 75 of 1000 is 7.5% and triggers at 7.5%.
        return counts[least] * 100m <= thresholdPercent * span ? least : null;
    }

    /// <summary>How many Ticks in [<paramref name="from"/>, <paramref name="to"/>) end in each digit 0–9.</summary>
    public static int[] DigitCounts(IReadOnlyList<Tick> ticks, int from, int to)
    {
        var counts = new int[10];
        for (var i = from; i < to; i++)
            counts[ticks[i].LastDigit]++;
        return counts;
    }

    /// <summary>The digit with the fewest Ticks in [<paramref name="from"/>, <paramref name="to"/>); the smallest on a tie.</summary>
    public static int LeastFrequentDigit(IReadOnlyList<Tick> ticks, int from, int to)
    {
        var counts = DigitCounts(ticks, from, to);
        var least = 0;
        for (var d = 1; d < 10; d++)
        {
            if (counts[d] < counts[least])
                least = d;
        }
        return least;
    }

    /// <summary>Whether every digit from <paramref name="first"/> to <paramref name="last"/> is less frequent than every other digit.</summary>
    private static bool AreLeastFrequent(int[] counts, int first, int last)
    {
        var mostInside = 0;
        var leastOutside = int.MaxValue;
        for (var d = 0; d < 10; d++)
        {
            if (d >= first && d <= last)
                mostInside = Math.Max(mostInside, counts[d]);
            else
                leastOutside = Math.Min(leastOutside, counts[d]);
        }
        return mostInside < leastOutside;
    }

    /// <summary>Whether two consecutive Ticks in [<paramref name="from"/>, <paramref name="to"/>) both end in <paramref name="digit"/>.</summary>
    private static bool HasDouble(IReadOnlyList<Tick> ticks, int from, int to, int digit)
    {
        for (var i = from + 1; i < to; i++)
        {
            if (ticks[i].LastDigit == digit && ticks[i - 1].LastDigit == digit)
                return true;
        }
        return false;
    }

    /// <summary>Whether no Tick in [<paramref name="from"/>, <paramref name="to"/>) ends in <paramref name="digit"/>.</summary>
    private static bool IsAbsent(IReadOnlyList<Tick> ticks, int from, int to, int digit)
    {
        for (var i = from; i < to; i++)
        {
            if (ticks[i].LastDigit == digit)
                return false;
        }
        return true;
    }
}
