using LastDigit.Presentation;

namespace LastDigit.UI.Controls;

/// <summary>The Jump Volatility chart: redraws when the model changes and tracks the pointer for the hover readout.</summary>
public sealed class JumpVolatilityView : GraphicsView
{
    public static readonly BindableProperty ModelProperty = BindableProperty.Create(
        nameof(Model), typeof(JumpVolatilityViewModel), typeof(JumpVolatilityView),
        propertyChanged: (b, o, n) => ((JumpVolatilityView)b).OnModelChanged(o as JumpVolatilityViewModel, n as JumpVolatilityViewModel));

    private readonly JumpVolatilityDrawable _drawable = new();

    public JumpVolatilityView()
    {
        Drawable = _drawable;
        StartHoverInteraction += (_, e) => SetHover(e.Touches.FirstOrDefault());
        MoveHoverInteraction += (_, e) => SetHover(e.Touches.FirstOrDefault());
        EndHoverInteraction += (_, _) => SetHover(null);
    }

    public JumpVolatilityViewModel? Model
    {
        get => (JumpVolatilityViewModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    private void OnModelChanged(JumpVolatilityViewModel? old, JumpVolatilityViewModel? current)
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
