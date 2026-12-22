namespace LastDigit.Core;

/// <summary>The Jump Volatility at one tick.</summary>
/// <param name="Jump">This tick's Digit Jump: its last digit minus the previous tick's (−9…+9).</param>
/// <param name="Up">Average of the newest Average Period jumps that are ≥ 0, rounded to the nearest integer (0…9).</param>
/// <param name="Down">Average of the newest Average Period jumps that are ≤ 0, rounded to the nearest integer (−9…0).</param>
public readonly record struct JumpVolatilityPoint(int Jump, int Up, int Down);

/// <summary>
/// Jump Volatility: how far the Last Digit moves from tick to tick, upwards and downwards. Each tick's Digit Jump is its
/// last digit minus the previous tick's (2→5 is +3, 5→3 is −2). The upward value averages the newest
/// <c>period</c> jumps that are ≥ 0, the downward value the newest <c>period</c> jumps that are ≤ 0; a zero jump
/// (a repeated digit) counts as 0 in both. Averages are rounded to the nearest integer, halves away from zero.
/// </summary>
public static class JumpVolatility
{
    /// <summary>Average Period every window starts with.</summary>
    public const int DefaultPeriod = 5;

    /// <summary>
    /// One entry per tick, in the same order. The first tick has no jump (null). Until <paramref name="period"/> jumps
    /// of a direction have been seen, that direction averages the ones seen so far (0 if none yet).
    /// </summary>
    public static JumpVolatilityPoint?[] Compute(IReadOnlyList<Tick> ticks, int period)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ArgumentOutOfRangeException.ThrowIfLessThan(period, 1);

        var points = new JumpVolatilityPoint?[ticks.Count];
        var up = new Rolling(period);
        var down = new Rolling(period);
        for (var i = 1; i < ticks.Count; i++)
        {
            var jump = ticks[i].LastDigit - ticks[i - 1].LastDigit;
            if (jump >= 0)
                up.Add(jump);
            if (jump <= 0)
                down.Add(jump);
            points[i] = new JumpVolatilityPoint(jump, up.RoundedAverage, down.RoundedAverage);
        }
        return points;
    }

    /// <summary>
    /// The Jump Landings: the digits a Digit Jump of exactly the newest upward or downward average (at
    /// <paramref name="period"/>) would reach from the newest tick's last digit, ascending. At most two; a landing past
    /// 0 or 9 does not exist. None before the first jump.
    /// </summary>
    public static int[] JumpLandings(IReadOnlyList<Tick> ticks, int period)
    {
        var points = Compute(ticks, period);
        if (points.Length == 0 || points[^1] is not { } newest)
            return [];
        var last = ticks[^1].LastDigit;
        return [.. new[] { last + newest.Down, last + newest.Up }.Where(d => d is >= 0 and <= 9).Distinct()];
    }

    /// <summary>Rounds to the nearest integer; halves go away from zero (2.5 → 3, −2.5 → −3).</summary>
    public static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>The newest <c>size</c> values and their sum.</summary>
    private sealed class Rolling(int size)
    {
        private readonly Queue<int> _values = new(size + 1);
        private int _sum;

        public int RoundedAverage => _values.Count == 0 ? 0 : Round((double)_sum / _values.Count);

        public void Add(int value)
        {
            _values.Enqueue(value);
            _sum += value;
            if (_values.Count > size)
                _sum -= _values.Dequeue();
        }
    }
}
