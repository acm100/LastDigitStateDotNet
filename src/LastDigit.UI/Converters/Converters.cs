using System.Globalization;
using LastDigit.Core;

namespace LastDigit.UI.Converters;

/// <summary>Cell deviation (−1…+1) → background: blends the cell colour towards warm (above 10%) or cool (below).</summary>
public sealed class DeviationToColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var deviation = value is double d ? Math.Clamp(d, -1.0, 1.0) : 0.0;
        var tint = deviation >= 0 ? Palette.Warm : Palette.Cool;
        var amount = (float)Math.Abs(deviation) * Palette.MaxTintAlpha;
        return Blend(Palette.CellBackground, tint, amount);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Color Blend(Color from, Color to, float amount) => new(
        from.Red + (to.Red - from.Red) * amount,
        from.Green + (to.Green - from.Green) * amount,
        from.Blue + (to.Blue - from.Blue) * amount);
}

/// <summary>IsSelected → accent outline brush, or a transparent one when not selected.</summary>
public sealed class SelectionToStrokeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new SolidColorBrush(value is true ? Palette.Accent : Colors.Transparent);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Feed Status → bulb brush.</summary>
public sealed class FeedStatusToColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => new SolidColorBrush(value switch
    {
        FeedStatus.Live => Palette.Live,
        FeedStatus.Down => Palette.Down,
        _ => Palette.Waiting,
    });

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
