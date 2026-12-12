using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using WinScrollViewer = Microsoft.UI.Xaml.Controls.ScrollViewer;

namespace LastDigit.UI.Controls;

/// <summary>
/// Windows: WinUI's ScrollViewer only uses the vertical wheel for vertical scrolling, so a horizontal-only
/// Timeline would ignore the wheel. Here each wheel notch scrolls sideways by the user's system setting
/// ("lines to scroll at a time"); wheel down moves towards the newest ticks.
/// </summary>
public sealed partial class TimelineView
{
    /// <summary>Width of one "line" of wheel scrolling, in device-independent units.</summary>
    private const double WheelLineWidth = 16;

    private const uint SpiGetWheelScrollLines = 0x0068;
    private const uint WheelPageScroll = uint.MaxValue;

    private WinScrollViewer? _hooked;

    partial void OnScrollHandlerChanged(ScrollView scroll)
    {
        if (_hooked is not null)
        {
            _hooked.RemoveHandler(UIElement.PointerWheelChangedEvent, (PointerEventHandler)OnWheel);
            _hooked = null;
        }

        if (scroll.Handler?.PlatformView is WinScrollViewer viewer)
        {
            viewer.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnWheel), handledEventsToo: true);
            // Not a keyboard stop: otherwise it takes focus on activation and WinUI draws a focus rectangle around it.
            viewer.IsTabStop = false;
            viewer.UseSystemFocusVisuals = false;
            _hooked = viewer;
        }
    }

    private static void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var viewer = (WinScrollViewer)sender;
        var wheel = e.GetCurrentPoint(viewer).Properties;
        if (wheel.IsHorizontalMouseWheel || viewer.ScrollableWidth <= 0)
            return;

        var notches = wheel.MouseWheelDelta / 120.0;
        var lines = WheelScrollLines();
        var step = lines == WheelPageScroll ? viewer.ViewportWidth : lines * WheelLineWidth;
        var target = Math.Clamp(viewer.HorizontalOffset - notches * step, 0, viewer.ScrollableWidth);
        viewer.ChangeView(target, null, null, disableAnimation: true);
        e.Handled = true;
    }

    private static uint WheelScrollLines() =>
        SystemParametersInfo(SpiGetWheelScrollLines, 0, out var lines, 0) ? lines : 3;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, out uint value, uint winIni);
}
