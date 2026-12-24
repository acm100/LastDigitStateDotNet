namespace LastDigit.Core;

/// <summary>
/// The Low Frequency Strategy's Frequency Thresholds (docs/specs/strategy.md): the Digit Frequency, in percent, at or
/// below which the Least Frequent Digit triggers it, per Timeline Length.
/// </summary>
public static class FrequencyThresholds
{
    /// <summary>The user's defaults, per Timeline Length.</summary>
    public static IReadOnlyDictionary<int, decimal> Defaults { get; } = new Dictionary<int, decimal>
    {
        [50] = 5.2m,
        [100] = 5.5m,
        [250] = 6.5m,
        [500] = 6.8m,
        [750] = 7.0m,
        [1000] = 7.5m,
    };

    /// <summary>The default for <paramref name="timelineLength"/>: that of the nearest Timeline Length listed.</summary>
    public static decimal Default(int timelineLength) =>
        Defaults.MinBy(d => (Math.Abs(d.Key - timelineLength), d.Key)).Value;
}

/// <summary>
/// The Low Frequency Strategy's Trading Blocks (docs/specs/strategy.md): the three 8-hour periods of a UTC day, 00–08,
/// 08–16 and 16–24. At most one Contract is bought per block, from a random moment in it on. Each block's moment is
/// drawn uniformly, in whole seconds, over the block, or over what is left of it in the block the run started in.
/// One instance per Strategy Run; not thread-safe.
/// </summary>
public sealed class TradingBlocks
{
    public static readonly TimeSpan Length = TimeSpan.FromHours(8);

    private readonly Random _random;
    private readonly DateTimeOffset _startedAt;
    private DateTimeOffset? _drawnBlock;    // the block whose moment is drawn
    private DateTimeOffset _moment;
    private DateTimeOffset? _usedBlock;     // the block a Contract was bought in

    /// <param name="random">Draws the moments; seeded, the same seed gives the same moments.</param>
    /// <param name="startedAt">When the Strategy Run started: no moment falls before it.</param>
    public TradingBlocks(Random random, DateTimeOffset startedAt)
    {
        ArgumentNullException.ThrowIfNull(random);
        _random = random;
        _startedAt = startedAt;
    }

    /// <summary>The start of the Trading Block that <paramref name="time"/> falls in.</summary>
    public static DateTimeOffset BlockStart(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        var day = new DateTimeOffset(utc.Date, TimeSpan.Zero);
        return day + Length * Math.Floor((utc - day) / Length);
    }

    /// <summary>The random moment of the block <paramref name="time"/> falls in; drawn the first time it is asked for.</summary>
    public DateTimeOffset MomentOf(DateTimeOffset time)
    {
        var block = BlockStart(time);
        if (_drawnBlock != block)
        {
            var from = _startedAt > block ? _startedAt : block;
            var seconds = Math.Max(0, Math.Floor((block + Length - from).TotalSeconds));
            _moment = from + TimeSpan.FromSeconds(Math.Floor(_random.NextDouble() * seconds));
            _drawnBlock = block;
        }
        return _moment;
    }

    /// <summary>Whether a Contract was already bought (or tried) in the block <paramref name="time"/> falls in.</summary>
    public bool IsUsed(DateTimeOffset time) => _usedBlock == BlockStart(time);

    /// <summary>Whether a Contract may be bought at <paramref name="time"/>: its block isn't used and its moment has come.</summary>
    public bool MayBuy(DateTimeOffset time) => !IsUsed(time) && time >= MomentOf(time);

    /// <summary>Marks the block <paramref name="time"/> falls in as used: a rejected buy uses it too.</summary>
    public void Use(DateTimeOffset time) => _usedBlock = BlockStart(time);
}
