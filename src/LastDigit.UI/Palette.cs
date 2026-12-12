namespace LastDigit.UI;

/// <summary>The bar's colours. Dark theme; one accent shared by the selected cell and its Timeline marks.</summary>
public static class Palette
{
    public static readonly Color Background = Color.FromArgb("#1B1B21");
    public static readonly Color CellBackground = Color.FromArgb("#26262E");
    public static readonly Color Foreground = Color.FromArgb("#E6E6EA");
    public static readonly Color Muted = Color.FromArgb("#8A8A96");

    /// <summary>Selected Digit: cell outline and Timeline marks.</summary>
    public static readonly Color Accent = Color.FromArgb("#C084FC");

    /// <summary>Timeline baseline.</summary>
    public static readonly Color Baseline = Color.FromArgb("#4A4A56");

    /// <summary>Tint for digits above the fair 10% (warm) and below it (cool).</summary>
    public static readonly Color Warm = Color.FromArgb("#F08A4B");
    public static readonly Color Cool = Color.FromArgb("#4B9BF0");

    /// <summary>Strongest tint opacity, reached at ±2 percentage points; kept subtle.</summary>
    public const float MaxTintAlpha = 0.42f;

    /// <summary>Cell of the digit with the lowest (green) and highest (red) frequency; dark enough for white text.</summary>
    public static readonly Color LowestCell = Color.FromArgb("#2E7D46");
    public static readonly Color HighestCell = Color.FromArgb("#B3363B");

    public static readonly Color Live = Color.FromArgb("#3CCB5A");
    public static readonly Color Waiting = Color.FromArgb("#F2B43C");
    public static readonly Color Down = Color.FromArgb("#E5484D");

    /// <summary>Log window text.</summary>
    public static readonly string MonoFont = OperatingSystem.IsWindows() ? "Consolas" : "monospace";
}
