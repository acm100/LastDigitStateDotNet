namespace LastDigit.Presentation.Logging;

/// <summary>
/// The most recent log entries of this run, kept in memory for the log window. Thread-safe:
/// loggers write from any thread; <see cref="Added"/> is raised on the writing thread.
/// </summary>
public sealed class LogBook
{
    public const int DefaultCapacity = 500;

    private readonly Queue<LogEntry> _entries;
    private readonly Lock _gate = new();

    public LogBook(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _entries = new Queue<LogEntry>(capacity);
    }

    public int Capacity { get; }

    public event EventHandler<LogEntry>? Added;

    public void Add(LogEntry entry)
    {
        lock (_gate)
        {
            if (_entries.Count == Capacity)
                _entries.Dequeue();
            _entries.Enqueue(entry);
        }
        Added?.Invoke(this, entry);
    }

    /// <summary>The held entries, oldest first.</summary>
    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (_gate)
            return [.. _entries];
    }
}
