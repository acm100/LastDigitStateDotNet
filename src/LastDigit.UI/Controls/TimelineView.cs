using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>
/// The Timeline strip, always as wide as the bar. Each of the Timeline Length's slots gets an equal share of the width, but
/// never less than 2 physical pixels: when the bar is too narrow for that, the line overflows and scrolls
/// horizontally (mouse wheel, scrollbar). At the newest end the view follows new ticks; scrolled back,
/// it keeps showing the same ticks while they move left.
/// </summary>
public sealed partial class TimelineView : ContentView
{
    /// <summary>Narrowest tick slot, in physical pixels (agreed: 2).</summary>
    public const double PhysicalPixelsPerTick = 2.0;

    public static readonly BindableProperty TimelineProperty = BindableProperty.Create(
        nameof(Timeline), typeof(TimelineViewModel), typeof(TimelineView),
        propertyChanged: (b, o, n) => ((TimelineView)b).OnTimelineChanged(o as TimelineViewModel, n as TimelineViewModel));

    /// <summary>Draw one row per digit 0–9 (Digit Timelines) instead of the Selected Digit's single line.</summary>
    public static readonly BindableProperty AllDigitsProperty = BindableProperty.Create(
        nameof(AllDigits), typeof(bool), typeof(TimelineView), false,
        propertyChanged: (b, _, n) => ((TimelineView)b).OnAllDigitsChanged((bool)n));

    private readonly TimelineDrawable _drawable = new();
    private readonly GraphicsView _canvas;
    private readonly Grid _host;
    private readonly ScrollView _scroll;
    private bool _pinnedToNewest = true;

    public TimelineView()
    {
        _canvas = new GraphicsView { Drawable = _drawable };
        _host = new Grid { Children = { _canvas } };
        _scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Default, // only when it overflows
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = _host,
        };
        _scroll.Scrolled += (_, e) => _pinnedToNewest = e.ScrollX >= MaxScrollX - 1;
        _scroll.HandlerChanged += (_, _) => OnScrollHandlerChanged(_scroll);
        SizeChanged += (_, _) => Relayout();
        Content = _scroll;
    }

    /// <summary>Platform hook: lets the ordinary (vertical) mouse wheel scroll the line sideways.</summary>
    partial void OnScrollHandlerChanged(ScrollView scroll);

    public bool AllDigits
    {
        get => (bool)GetValue(AllDigitsProperty);
        set => SetValue(AllDigitsProperty, value);
    }

    public TimelineViewModel? Timeline
    {
        get => (TimelineViewModel?)GetValue(TimelineProperty);
        set => SetValue(TimelineProperty, value);
    }

    private static double Density
    {
        get
        {
            var density = DeviceDisplay.Current.MainDisplayInfo.Density;
            return density > 0 ? density : 1.0;
        }
    }

    private int Capacity => Timeline?.Length ?? 1000;

    /// <summary>Fill the bar's width, but not below the minimum slot.</summary>
    private double SlotWidth => Math.Max(PhysicalPixelsPerTick / Density, Width / Capacity);

    private double LineWidth => Capacity * SlotWidth;

    private double MaxScrollX => Math.Max(0, _host.Width - _scroll.Width);

    private void OnAllDigitsChanged(bool allDigits)
    {
        _drawable.AllDigits = allDigits;
        _canvas.Invalidate();
    }

    private void OnTimelineChanged(TimelineViewModel? old, TimelineViewModel? current)
    {
        if (old is not null)
            old.Changed -= OnTicksChanged;
        _drawable.Timeline = current;
        if (current is not null)
            current.Changed += OnTicksChanged;
        Relayout();
    }

    private void OnTicksChanged(object? sender, TimelineChangeKind kind)
    {
        if (kind == TimelineChangeKind.Redraw)
        {
            Relayout();   // the Timeline Length, and with it the slot width, may have changed
            return;
        }

        // Scrolled back: shift with the ticks so the same ones stay under the view.
        if (kind == TimelineChangeKind.Appended && !_pinnedToNewest && _scroll.ScrollX > 0)
            _ = _scroll.ScrollToAsync(Math.Max(0, _scroll.ScrollX - SlotWidth), 0, animated: false);

        _canvas.Invalidate();
    }

    private void Relayout()
    {
        if (Width <= 0 || Height <= 0)
            return;

        _drawable.SlotWidth = (float)SlotWidth;
        _drawable.Density = (float)Density;
        _canvas.WidthRequest = LineWidth;
        _canvas.HeightRequest = Height;
        _host.WidthRequest = LineWidth;
        _host.HeightRequest = Height;
        _canvas.Invalidate();

        if (_pinnedToNewest)
            Dispatcher.Dispatch(() => _ = _scroll.ScrollToAsync(MaxScrollX, 0, animated: false));
    }
}
