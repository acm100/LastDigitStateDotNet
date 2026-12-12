using LastDigit.Core;

namespace LastDigit.Presentation;

public enum TimelineChangeKind
{
    /// <summary>Everything may have changed (history loaded, symbol switched, digit or length selected): redraw all.</summary>
    Redraw,
    /// <summary>One newest tick was appended; older ticks moved one slot left.</summary>
    Appended,
    /// <summary>A late tick was inserted somewhere in the middle.</summary>
    Inserted,
}

/// <summary>
/// What the Timeline draws: the newest <see cref="Length"/> ticks of the Tick Window, oldest to newest, in
/// <see cref="Length"/> fixed slots (right-aligned while fewer are held), marking those whose last digit is the
/// <see cref="SelectedDigit"/>.
/// </summary>
public sealed class TimelineViewModel
{
    private TickWindow? _window;

    /// <summary>The Timeline Length: number of slots on the line, filled or not.</summary>
    public int Length { get; private set; } = TickWindow.DefaultCapacity;

    /// <summary>Held ticks, oldest first (all of them, not only the shown ones). Read on the UI thread only.</summary>
    public IReadOnlyList<Tick> Ticks => _window?.Ticks ?? [];

    public int SelectedDigit { get; private set; }

    /// <summary>Raised on the UI thread whenever the drawing is out of date.</summary>
    public event EventHandler<TimelineChangeKind>? Changed;

    /// <summary>Whether the tick in slot <paramref name="slot"/> (0 = oldest slot) is a mark of the Selected Digit.</summary>
    public bool IsMark(int slot) => DigitAt(slot) == SelectedDigit;

    /// <summary>Last digit of the tick in slot <paramref name="slot"/>, or null for an empty slot.</summary>
    public int? DigitAt(int slot)
    {
        var ticks = Ticks;
        // Slot Length-1 is the newest held tick; slots before the oldest held one stay empty.
        var index = ticks.Count - Length + slot;
        return slot >= 0 && slot < Length && index >= 0 && index < ticks.Count ? ticks[index].LastDigit : null;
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

    internal void SetLength(int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        Length = length;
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
