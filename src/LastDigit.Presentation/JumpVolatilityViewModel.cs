using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LastDigit.Core;

namespace LastDigit.Presentation;

/// <summary>
/// The Jump Volatility window: the upward and downward average Digit Jumps over the same ticks and Timeline Length as
/// the bar's Timeline, recomputed on every change of those ticks. The jumps are computed over the whole Tick Window, so
/// even the oldest shown tick averages a full Average Period. One instance per open window; <see cref="Start"/> it when
/// the window opens and <see cref="Dispose"/> it when it closes.
/// </summary>
public sealed partial class JumpVolatilityViewModel : ObservableObject, IDisposable
{
    private JumpVolatilityPoint?[] _points = [];
    private bool _started;
    private bool _disposed;

    public JumpVolatilityViewModel(BarViewModel bar)
    {
        Bar = bar;
        Recompute();
    }

    /// <summary>The bar this window follows; its Timeline Length box is shown here too.</summary>
    public BarViewModel Bar { get; }

    /// <summary>Average Periods the user can choose from.</summary>
    public IReadOnlyList<int> Periods { get; } = [3, JumpVolatility.DefaultPeriod, 10, 20];

    /// <summary>How many newest jumps of each direction are averaged.</summary>
    [ObservableProperty]
    public partial int SelectedPeriod { get; set; } = JumpVolatility.DefaultPeriod;

    /// <summary>Newest upward average, e.g. "+2"; empty until there is a jump.</summary>
    [ObservableProperty]
    public partial string LatestUp { get; private set; } = "";

    /// <summary>Newest downward average, e.g. "−1"; empty until there is a jump.</summary>
    [ObservableProperty]
    public partial string LatestDown { get; private set; } = "";

    /// <summary>Number of slots on the chart: the Timeline Length.</summary>
    public int Length => Bar.Timeline.Length;

    /// <summary>Raised on the UI thread whenever the chart is out of date.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The tick and its Jump Volatility in slot <paramref name="slot"/> (0 = oldest, <see cref="Length"/> − 1 = newest),
    /// aligned like the Timeline's slots; null for an empty slot or the oldest held tick, which has no jump.
    /// </summary>
    public (Tick Tick, JumpVolatilityPoint Point)? At(int slot)
    {
        var ticks = Bar.Timeline.Ticks;
        var index = ticks.Count - Length + slot;
        if (slot < 0 || slot >= Length || index < 0 || index >= ticks.Count || index >= _points.Length
            || _points[index] is not { } point)
            return null;
        return (ticks[index], point);
    }

    /// <summary>Starts following the bar's ticks. Call once, on the UI thread.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;
        _started = true;
        Bar.Timeline.Changed += OnTimelineChanged;
        Recompute();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Bar.Timeline.Changed -= OnTimelineChanged;
        _points = [];
    }

    partial void OnSelectedPeriodChanged(int value)
    {
        if (value >= 1)
            Recompute();
    }

    /// <summary>New tick, history, symbol or length: the Timeline changed, so do the jumps.</summary>
    private void OnTimelineChanged(object? sender, TimelineChangeKind kind) => Recompute();

    private void Recompute()
    {
        _points = JumpVolatility.Compute(Bar.Timeline.Ticks, Math.Max(1, SelectedPeriod));
        if (_points is [.., { } newest])
        {
            LatestUp = $"+{newest.Up}";
            LatestDown = newest.Down == 0 ? "0" : $"−{-newest.Down}";
        }
        else
        {
            LatestUp = LatestDown = "";
        }
        OnPropertyChanged(nameof(Length));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
