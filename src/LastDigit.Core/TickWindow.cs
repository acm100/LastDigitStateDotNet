namespace LastDigit.Core;

/// <summary>Outcome of offering one tick to a <see cref="TickWindow"/>.</summary>
public enum TickAddResult
{
    /// <summary>Newest tick so far; added at the end.</summary>
    Appended,
    /// <summary>Arrived late; inserted in quote-time order.</summary>
    Inserted,
    /// <summary>A tick with the same quote time is already held.</summary>
    Duplicate,
    /// <summary>The window is full and the tick is older than everything in it.</summary>
    TooOld,
    /// <summary>The tick belongs to another symbol (e.g. arrived late after a symbol switch).</summary>
    WrongSymbol,
}

/// <summary>Describes a change to a <see cref="TickWindow"/>, so observers can update incrementally.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Index">For Appended/Inserted: position of the new tick after the change; otherwise -1.</param>
/// <param name="EvictedOldest">True if the oldest tick was dropped to stay within capacity.</param>
public sealed record TickWindowChange(TickWindowChangeKind Kind, int Index, bool EvictedOldest);

public enum TickWindowChangeKind { Reset, Appended, Inserted }

/// <summary>
/// The most recent ticks of one <see cref="Symbol"/> (1000 by default), ordered by quote time,
/// with a running count per last digit. Not thread-safe: use from one thread (the UI thread).
/// </summary>
public sealed class TickWindow
{
    public const int DefaultCapacity = 1000;

    private readonly List<Tick> _ticks;
    private readonly int[] _digitCounts = new int[10];

    public TickWindow(Symbol symbol, int capacity = DefaultCapacity)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Symbol = symbol;
        Capacity = capacity;
        _ticks = new List<Tick>(capacity + 1);
    }

    public Symbol Symbol { get; }

    public int Capacity { get; }

    public int Count => _ticks.Count;

    /// <summary>Held ticks, oldest first.</summary>
    public IReadOnlyList<Tick> Ticks => _ticks;

    /// <summary>Raised after every change.</summary>
    public event EventHandler<TickWindowChange>? Changed;

    /// <summary>How many held ticks have <paramref name="digit"/> as their last digit.</summary>
    public int CountOf(int digit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(digit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(digit, 9);
        return _digitCounts[digit];
    }

    public DigitStatistics GetStatistics() => DigitStatistics.FromCounts(_digitCounts);

    /// <summary>Digit Frequencies over the newest <paramref name="newest"/> held ticks (or all, if fewer are held).</summary>
    public DigitStatistics GetStatistics(int newest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(newest);
        if (newest >= _ticks.Count)
            return GetStatistics();
        var counts = new int[10];
        for (var i = _ticks.Count - newest; i < _ticks.Count; i++)
            counts[_ticks[i].LastDigit]++;
        return DigitStatistics.FromCounts(counts);
    }

    /// <summary>
    /// Replaces the contents (history load, reconnect). Other symbols' ticks and duplicate quote times are dropped;
    /// the rest is sorted and only the newest <see cref="Capacity"/> are kept.
    /// </summary>
    public void Reset(IEnumerable<Tick> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);

        var ordered = ticks
            .Where(t => t.SymbolCode == Symbol.Code)
            .DistinctBy(t => t.QuoteTime)
            .OrderBy(t => t.QuoteTime)
            .ToList();
        var skip = Math.Max(0, ordered.Count - Capacity);

        _ticks.Clear();
        Array.Clear(_digitCounts);
        for (var i = skip; i < ordered.Count; i++)
        {
            _ticks.Add(ordered[i]);
            _digitCounts[ordered[i].LastDigit]++;
        }

        Changed?.Invoke(this, new TickWindowChange(TickWindowChangeKind.Reset, -1, false));
    }

    /// <summary>Removes all ticks.</summary>
    public void Clear() => Reset([]);

    /// <summary>Offers one tick; it is kept unless it is a duplicate, too old, or of another symbol.</summary>
    public TickAddResult Add(Tick tick)
    {
        ArgumentNullException.ThrowIfNull(tick);
        if (tick.SymbolCode != Symbol.Code)
            return TickAddResult.WrongSymbol;

        // Common case: strictly newer than everything held.
        if (_ticks.Count == 0 || tick.QuoteTime > _ticks[^1].QuoteTime)
        {
            _ticks.Add(tick);
            _digitCounts[tick.LastDigit]++;
            var evicted = EvictOverflow();
            Changed?.Invoke(this, new TickWindowChange(TickWindowChangeKind.Appended, _ticks.Count - 1, evicted));
            return TickAddResult.Appended;
        }

        var index = FindInsertIndex(tick.QuoteTime, out var exists);
        if (exists)
            return TickAddResult.Duplicate;
        if (index == 0 && _ticks.Count >= Capacity)
            return TickAddResult.TooOld;

        _ticks.Insert(index, tick);
        _digitCounts[tick.LastDigit]++;
        var evictedOldest = EvictOverflow();
        if (evictedOldest) index--;
        Changed?.Invoke(this, new TickWindowChange(TickWindowChangeKind.Inserted, index, evictedOldest));
        return TickAddResult.Inserted;
    }

    private bool EvictOverflow()
    {
        if (_ticks.Count <= Capacity)
            return false;
        _digitCounts[_ticks[0].LastDigit]--;
        _ticks.RemoveAt(0);
        return true;
    }

    /// <summary>Binary search for the first position whose quote time is ≥ <paramref name="quoteTime"/>.</summary>
    private int FindInsertIndex(DateTimeOffset quoteTime, out bool exists)
    {
        int lo = 0, hi = _ticks.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (_ticks[mid].QuoteTime < quoteTime) lo = mid + 1;
            else hi = mid;
        }
        exists = lo < _ticks.Count && _ticks[lo].QuoteTime == quoteTime;
        return lo;
    }
}
