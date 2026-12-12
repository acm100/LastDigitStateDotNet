using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LastDigit.Core;

namespace LastDigit.Presentation;

/// <summary>One of the ten digit cells: its Digit Frequency and whether it is the Selected Digit.</summary>
public sealed partial class DigitCellViewModel : ObservableObject
{
    /// <summary>The fair share of each digit, in percent.</summary>
    public const double Expected = 10.0;

    /// <summary>Deviation from <see cref="Expected"/> (in percentage points) at which the tint is strongest.</summary>
    public const double FullTintAt = 2.0;

    public DigitCellViewModel(int digit)
    {
        Digit = digit;
    }

    public int Digit { get; }

    /// <summary>Share of the Tick Window, 0–100; null before any tick is held.</summary>
    [ObservableProperty]
    public partial double? Percentage { get; private set; }

    /// <summary>"10.3%", or "—" before any tick is held.</summary>
    [ObservableProperty]
    public partial string PercentageText { get; private set; } = "—";

    /// <summary>Ticks with this last digit.</summary>
    [ObservableProperty]
    public partial int Count { get; private set; }

    /// <summary>
    /// How far above (+) or below (−) the fair 10% this digit is, scaled to −1…+1 and capped at ±2 percentage points.
    /// 0 when there is no data. Drives the cell tint.
    /// </summary>
    [ObservableProperty]
    public partial double Deviation { get; private set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Whether this digit currently has the lowest or the highest Digit Frequency (ties share it).</summary>
    [ObservableProperty]
    public partial DigitRank Rank { get; internal set; }

    internal void Update(DigitFrequency frequency)
    {
        Percentage = frequency.Percentage;
        Count = frequency.Count;
        PercentageText = frequency.Percentage is { } p ? p.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—";
        Deviation = DeviationOf(frequency.Percentage);
    }

    public static double DeviationOf(double? percentage) =>
        percentage is { } p ? Math.Clamp((p - Expected) / FullTintAt, -1.0, 1.0) : 0.0;
}

/// <summary>Where a digit's frequency stands among the ten.</summary>
public enum DigitRank
{
    /// <summary>Neither extreme, or no data, or all ten equal.</summary>
    Middle,
    Lowest,
    Highest,
}
