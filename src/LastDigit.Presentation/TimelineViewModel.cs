using LastDigit.Core;

namespace LastDigit.Presentation;

public enum TimelineChangeKind
{
    /// <summary>Everything may have changed (history loaded, symbol switched, digit selected): redraw all.</summary>
    Redraw,
    /// <summary>One newest tick was appended; older ticks moved one slot left.</summary>
    Appended,
    /// <summary>A late tick was inserted somewhere in the middle.</summary>
    Inserted,
}

/// <summary>
/// What the Timeline draws: the Tick Window's ticks, oldest to newest, in <see cref="Capacity"/> fixed slots
/// (right-aligned while fewer are held), marking those whose last digit is the <see cref="SelectedDigit"/>.
/// </summary>
public sealed class TimelineViewModel
{
    private TickWindow? _window;

    /// <summary>Number of slots on the line, filled or not.</summary>
    public int Capacity => _window?.Capacity ?? TickWindow.DefaultCapacity;

    /// <summary>Held ticks, oldest first. Read on the UI thread only.</summary>
    public IReadOnlyList<Tick> Ticks => _window?.Ticks ?? [];

    public int SelectedDigit { get; private set; }

    /// <summary>Raised on the UI thread whenever the drawing is out of date.</summary>
    public event EventHandler<TimelineChangeKind>? Changed;

    /// <summary>Whether the tick in slot <paramref name="slot"/> (0 = oldest slot) is a mark.</summary>
    public bool IsMark(int slot)
    {
        var ticks = Ticks;
        var index = slot - (Capacity - ticks.Count);
        return index >= 0 && index < ticks.Count && ticks[index].LastDigit == SelectedDigit;
    }

    internal void Show(TickWindow? window)
    {
        if (_window is not null)
            _window.Changed -= OnWindowChanged;
        _window = window;
        if (_window is not null)
            _window.Changed += OnWindowChanged;
        Changed?.Invoke(this, TimelineChangeKind.Redraw);
    }

    internal void Select(int digit)
    {
        SelectedDigit = digit;
        Changed?.Invoke(this, TimelineChangeKind.Redraw);
    }

    private void OnWindowChanged(object? sender, TickWindowChange change) =>
        Changed?.Invoke(this, change.Kind switch
        {
            TickWindowChangeKind.Appended => TimelineChangeKind.Appended,
            TickWindowChangeKind.Inserted => TimelineChangeKind.Inserted,
            _ => TimelineChangeKind.Redraw,
        });
}
