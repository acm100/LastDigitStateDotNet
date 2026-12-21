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

/// <summary>IsSelected → line colour of a Frequency History legend swatch: accent for the Selected Digit, grey otherwise.</summary>
public sealed class SelectionToSwatchConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Palette.Accent : Palette.Muted;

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

/// <summary>Symbol → its name without the trailing " Index", to fit the narrow symbol box.</summary>
public sealed class SymbolShortNameConverter : IValueConverter
{
    private const string Suffix = " Index";

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is LastDigit.Core.Symbol symbol && symbol.DisplayName.EndsWith(Suffix, StringComparison.Ordinal)
            ? symbol.DisplayName[..^Suffix.Length]
            : (value as LastDigit.Core.Symbol)?.DisplayName;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Log level → text colour in the log window.</summary>
public sealed class LogLevelToColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Microsoft.Extensions.Logging.LogLevel.Error or Microsoft.Extensions.Logging.LogLevel.Critical => Palette.Down,
        Microsoft.Extensions.Logging.LogLevel.Warning => Palette.Waiting,
        Microsoft.Extensions.Logging.LogLevel.Information => Palette.Foreground,
        _ => Palette.Muted,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// [Rank, Deviation] → cell background: green for the lowest frequency, red for the highest,
/// otherwise the warm/cool deviation tint.
/// </summary>
public sealed class DigitCellBackgroundConverter : IMultiValueConverter
{
    private static readonly DeviationToColorConverter Tint = new();

    public object? Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        (values.Length > 0 ? values[0] : null) switch
        {
            LastDigit.Presentation.DigitRank.Lowest => Palette.LowestCell,
            LastDigit.Presentation.DigitRank.Highest => Palette.HighestCell,
            _ => Tint.Convert(values.Length > 1 ? values[1] : null, targetType, parameter, culture),
        };

    public object?[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
