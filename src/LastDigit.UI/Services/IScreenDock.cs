namespace LastDigit.UI.Services;

/// <summary>
/// Docks the bar window to the top edge of the primary screen: full width, 1/20 of the screen height,
/// borderless, kept on top, and (where the platform allows) reserving that strip so other windows stay below it.
/// Each head implements this with native code; MAUI itself has no notion of docking.
/// </summary>
public interface IScreenDock
{
    /// <summary>Call once, before the window is shown. Undocking happens when the window is destroyed.</summary>
    void Attach(Window window);
}

/// <summary>Bar height rule shared by all docks: 1/20 of the screen height, in physical pixels.</summary>
public static class BarGeometry
{
    public const int ScreenHeightFraction = 20;

    public static int HeightFor(int screenHeightPixels) =>
        Math.Max(24, (int)Math.Round(screenHeightPixels / (double)ScreenHeightFraction));
}
