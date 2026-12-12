using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>
/// The Timeline strip: 2 physical pixels per tick slot. When that is wider than the bar it scrolls
/// horizontally (mouse wheel, scrollbar); when narrower it is right-aligned so the newest tick is always
/// at the same edge. At the newest end the view follows new ticks; scrolled back, it keeps showing the
/// same ticks while they move left.
/// </summary>
public sealed partial class TimelineView : ContentView
{
    /// <summary>Physical pixels per tick (agreed: 2).</summary>
    public const double PhysicalPixelsPerTick = 2.0;

    public static readonly BindableProperty TimelineProperty = BindableProperty.Create(
        nameof(Timeline), typeof(TimelineViewModel), typeof(TimelineView),
        propertyChanged: (b, o, n) => ((TimelineView)b).OnTimelineChanged(o as TimelineViewModel, n as TimelineViewModel));

    private readonly TimelineDrawable _drawable = new();
    private readonly GraphicsView _canvas;
    private readonly Grid _host;
    private readonly ScrollView _scroll;
    private bool _pinnedToNewest = true;

    public TimelineView()
    {
        _canvas = new GraphicsView { Drawable = _drawable, HorizontalOptions = LayoutOptions.End };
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

    private double SlotWidth => PhysicalPixelsPerTick / Density;

    private double LineWidth => (Timeline?.Capacity ?? 1000) * SlotWidth;

    private double MaxScrollX => Math.Max(0, _host.Width - _scroll.Width);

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
        _canvas.WidthRequest = LineWidth;
        _canvas.HeightRequest = Height;
        _host.WidthRequest = Math.Max(Width, LineWidth); // narrower line: right-aligned inside the host
        _host.HeightRequest = Height;
        _canvas.Invalidate();

        if (_pinnedToNewest)
            Dispatcher.Dispatch(() => _ = _scroll.ScrollToAsync(MaxScrollX, 0, animated: false));
    }
}
