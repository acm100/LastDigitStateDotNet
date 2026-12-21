namespace LastDigit.Core;

/// <summary>The Digit Frequencies of all ten digits at the end of one minute of the Frequency History.</summary>
/// <param name="Minute">Start of the minute (UTC); the frequencies are those at its last tick.</param>
/// <param name="Percentages">Ten entries indexed by digit, 0–100, over the newest Timeline Length ticks up to that tick.</param>
public sealed record FrequencyPoint(DateTimeOffset Minute, IReadOnlyList<double> Percentages);

/// <summary>
/// The Day History of one <see cref="Symbol"/> and, computed from it, one <see cref="FrequencyPoint"/> per minute
/// of the last <see cref="Span"/>: for each minute, the Digit Frequencies over the <see cref="Length"/> ticks ending at
/// that minute's last tick. Not thread-safe: use from one thread (the UI thread).
/// </summary>
/// <remarks>
/// Besides the ticks inside the span, up to <see cref="Lead"/> older ticks are kept, so even the first minute's
/// frequencies are counted over a full Timeline Length.
/// </remarks>
public sealed class FrequencyHistory
{
    /// <summary>The Frequency History covers the last day.</summary>
    public static readonly TimeSpan DefaultSpan = TimeSpan.FromDays(1);

    private readonly List<Tick> _ticks = [];
    private readonly List<FrequencyPoint> _points = [];
    private readonly int[] _counts = new int[10];   // last digits of the newest Length ticks

    public FrequencyHistory(Symbol symbol, int length, TimeSpan? span = null, int lead = TickWindow.DefaultCapacity)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(lead);
        Symbol = symbol;
        Length = length;
        Span = span ?? DefaultSpan;
        Lead = lead;
    }

    public Symbol Symbol { get; }

    /// <summary>The Timeline Length the frequencies are counted over.</summary>
    public int Length { get; private set; }

    /// <summary>How far back from the newest tick the points reach.</summary>
    public TimeSpan Span { get; }

    /// <summary>How many ticks older than the span are kept to count the first minutes over a full length.</summary>
    public int Lead { get; }

    /// <summary>Held ticks, oldest first, including the lead before the span.</summary>
    public IReadOnlyList<Tick> Ticks => _ticks;

    /// <summary>One point per minute that has ticks, oldest first.</summary>
    public IReadOnlyList<FrequencyPoint> Points => _points;

    /// <summary>Raised after every change of <see cref="Points"/>.</summary>
    public event EventHandler? Changed;

    /// <summary>Replaces all ticks (the downloaded Day History). Other symbols' ticks and duplicate quote times are dropped.</summary>
    public void Reset(IEnumerable<Tick> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        _ticks.Clear();
        _ticks.AddRange(ticks
            .Where(t => t.SymbolCode == Symbol.Code)
            .DistinctBy(t => t.QuoteTime)
            .OrderBy(t => t.QuoteTime));
        TrimTicks();
        Recompute();
    }

    /// <summary>Adds ticks not held yet (e.g. the history the feed reloads after a reconnect); recomputes if any were new.</summary>
    /// <returns>How many ticks were added.</returns>
    public int Merge(IEnumerable<Tick> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        var added = 0;
        foreach (var tick in ticks.OrderBy(t => t.QuoteTime))
        {
            if (tick.SymbolCode != Symbol.Code)
                continue;
            var index = FindInsertIndex(tick.QuoteTime, out var exists);
            if (exists)
                continue;
            _ticks.Insert(index, tick);
            added++;
        }

        if (added > 0)
        {
            TrimTicks();
            Recompute();
        }
        return added;
    }

    /// <summary>Offers one live tick: appended in the common case, inserted (with a full recompute) if late.</summary>
    /// <returns>False if it was a duplicate or of another symbol.</returns>
    public bool Add(Tick tick)
    {
        ArgumentNullException.ThrowIfNull(tick);
        if (tick.SymbolCode != Symbol.Code)
            return false;

        if (_ticks.Count > 0 && tick.QuoteTime <= _ticks[^1].QuoteTime)
            return Merge([tick]) > 0;

        _ticks.Add(tick);
        _counts[tick.LastDigit]++;
        if (_ticks.Count > Length)
            _counts[_ticks[^(Length + 1)].LastDigit]--;

        var minute = MinuteOf(tick.QuoteTime);
        var point = new FrequencyPoint(minute, Percentages(Math.Min(_ticks.Count, Length)));
        if (_points.Count > 0 && _points[^1].Minute == minute)
            _points[^1] = point;
        else
            _points.Add(point);

        var cutoff = Cutoff();
        var stale = 0;
        while (stale < _points.Count && _points[stale].Minute < cutoff)
            stale++;
        _points.RemoveRange(0, stale);
        TrimTicks();

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Counts the frequencies over another Timeline Length and recomputes every point.</summary>
    public void SetLength(int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        if (length == Length)
            return;
        Length = length;
        Recompute();
    }

    /// <summary>Start of the minute <paramref name="time"/> falls in, in UTC.</summary>
    public static DateTimeOffset MinuteOf(DateTimeOffset time)
    {
        var utc = time.UtcTicks;
        return new DateTimeOffset(utc - utc % TimeSpan.TicksPerMinute, TimeSpan.Zero);
    }

    // ---- helpers ----------------------------------------------------------------------------

    /// <summary>Oldest minute that gets a point: the one <see cref="Span"/> before the newest tick.</summary>
    private DateTimeOffset Cutoff() =>
        _ticks.Count == 0 ? DateTimeOffset.MinValue : MinuteOf(_ticks[^1].QuoteTime - Span);

    /// <summary>Drops ticks older than the span, except the <see cref="Lead"/> just before it.</summary>
    private void TrimTicks()
    {
        if (_ticks.Count == 0)
            return;
        var firstInSpan = FindInsertIndex(Cutoff(), out _);
        var drop = firstInSpan - Math.Max(Lead, Length);   // Add needs the tick leaving the newest Length
        if (drop > 0)
            _ticks.RemoveRange(0, drop);
    }

    /// <summary>One rolling pass over all ticks: a point at the last tick of every minute inside the span.</summary>
    private void Recompute()
    {
        _points.Clear();
        Array.Clear(_counts);
        var cutoff = Cutoff();
        for (var i = 0; i < _ticks.Count; i++)
        {
            _counts[_ticks[i].LastDigit]++;
            if (i >= Length)
                _counts[_ticks[i - Length].LastDigit]--;

            var minute = MinuteOf(_ticks[i].QuoteTime);
            var lastOfMinute = i == _ticks.Count - 1 || MinuteOf(_ticks[i + 1].QuoteTime) != minute;
            if (lastOfMinute && minute >= cutoff)
                _points.Add(new FrequencyPoint(minute, Percentages(Math.Min(i + 1, Length))));
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private double[] Percentages(int total)
    {
        var percentages = new double[10];
        for (var d = 0; d < 10; d++)
            percentages[d] = _counts[d] * 100.0 / total;
        return percentages;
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
