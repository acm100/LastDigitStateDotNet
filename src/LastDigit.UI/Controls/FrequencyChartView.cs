using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>The Frequency History chart: redraws when the model changes and tracks the pointer for the hover readout.</summary>
public sealed class FrequencyChartView : GraphicsView
{
    public static readonly BindableProperty ModelProperty = BindableProperty.Create(
        nameof(Model), typeof(FrequencyHistoryViewModel), typeof(FrequencyChartView),
        propertyChanged: (b, o, n) => ((FrequencyChartView)b).OnModelChanged(o as FrequencyHistoryViewModel, n as FrequencyHistoryViewModel));

    private readonly FrequencyChartDrawable _drawable = new();

    public FrequencyChartView()
    {
        Drawable = _drawable;
        StartHoverInteraction += (_, e) => SetHover(e.Touches.FirstOrDefault());
        MoveHoverInteraction += (_, e) => SetHover(e.Touches.FirstOrDefault());
        EndHoverInteraction += (_, _) => SetHover(null);
    }

    public FrequencyHistoryViewModel? Model
    {
        get => (FrequencyHistoryViewModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    private void OnModelChanged(FrequencyHistoryViewModel? old, FrequencyHistoryViewModel? current)
    {
        if (old is not null)
            old.Changed -= OnChanged;
        _drawable.Model = current;
        if (current is not null)
            current.Changed += OnChanged;
        Invalidate();
    }

    private void OnChanged(object? sender, EventArgs e) => Invalidate();

    private void SetHover(PointF? point)
    {
        _drawable.Hover = point;
        Invalidate();
    }
}
