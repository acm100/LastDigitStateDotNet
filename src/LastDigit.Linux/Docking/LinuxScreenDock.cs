using LastDigit.UI.Services;
using Microsoft.Extensions.Logging;
using static LastDigit.Linux.Docking.LinuxNative;
using MauiWindow = Microsoft.Maui.Controls.Window;

namespace LastDigit.Linux.Docking;

/// <summary>
/// Linux docking (docs/adr/0001, Q14/Q22). Every session: a border-less window as wide as the primary
/// monitor and 1/20 of its height. On X11 additionally: placed at the top edge, typed as a dock
/// (kept above, on all desktops) and reserving its strip via _NET_WM_STRUT(_PARTIAL). Wayland gives
/// applications no way to place or reserve, so there it is a plain window positioned by the compositor.
/// </summary>
public sealed partial class LinuxScreenDock : IScreenDock
{
    private readonly ILogger<LinuxScreenDock> _logger;
    private bool _configured;

    public LinuxScreenDock(ILogger<LinuxScreenDock> logger) => _logger = logger;

    public void Attach(MauiWindow window)
    {
        window.HandlerChanged += (_, _) =>
        {
            if (!_configured && window.Handler?.PlatformView is Gtk.Window gtkWindow)
            {
                _configured = true;
                Configure(window, gtkWindow);
            }
        };
    }

    private void Configure(MauiWindow window, Gtk.Window gtkWindow)
    {
        var display = gdk_display_get_default();
        var x11 = IsX11(display);
        var monitor = PrimaryMonitor(display, x11);
        var heightPx = BarGeometry.HeightFor(monitor.Height * monitor.Scale);
        var logicalHeight = Math.Max(1, heightPx / monitor.Scale);

        gtkWindow.SetDecorated(false);
        gtkWindow.Resizable = false;
        window.Width = monitor.Width;       // MAUI-on-GTK units are GTK logical pixels
        window.Height = logicalHeight;
        LinuxScrollbarStyle.Apply(display);

        if (!x11)
        {
            Log.WaylandFallback(_logger, monitor.Width, logicalHeight);
            return;
        }

        var native = gtkWindow.Handle.DangerousGetHandle();
        if (gtkWindow.GetRealized())
            DockX11(display, native, monitor, heightPx);
        else
            gtkWindow.OnRealize += (_, _) => DockX11(display, native, monitor, heightPx);
        gtkWindow.OnMap += (_, _) => MoveX11(display, native, monitor, heightPx); // WMs may place it on map
    }

    /// <summary>Before the window is mapped: dock type, above + sticky state, and the reserved strip.</summary>
    private void DockX11(nint display, nint native, Monitor monitor, int heightPx)
    {
        var xdisplay = gdk_x11_display_get_xdisplay(display);
        var xid = gdk_x11_surface_get_xid(gtk_native_get_surface(native));
        if (xid == 0)
            return;

        SetAtoms(xdisplay, xid, "_NET_WM_WINDOW_TYPE", "_NET_WM_WINDOW_TYPE_DOCK");
        SetAtoms(xdisplay, xid, "_NET_WM_STATE", "_NET_WM_STATE_ABOVE", "_NET_WM_STATE_STICKY");

        // Strut: distance from the root window's top edge, and the x-range it covers (in device pixels).
        var x = monitor.X * monitor.Scale;
        var width = monitor.Width * monitor.Scale;
        var top = monitor.Y * monitor.Scale + heightPx;
        nint[] partial = [0, 0, top, 0, 0, 0, 0, 0, x, x + width - 1, 0, 0];
        XChangeProperty(xdisplay, xid, XInternAtom(xdisplay, "_NET_WM_STRUT_PARTIAL", false), XA_CARDINAL, 32, PropModeReplace, partial, partial.Length);
        nint[] strut = [0, 0, top, 0];
        XChangeProperty(xdisplay, xid, XInternAtom(xdisplay, "_NET_WM_STRUT", false), XA_CARDINAL, 32, PropModeReplace, strut, strut.Length);

        MoveX11(display, native, monitor, heightPx);
        Log.X11Docked(_logger, x, monitor.Y * monitor.Scale, width, heightPx);
    }

    private static void MoveX11(nint display, nint native, Monitor monitor, int heightPx)
    {
        var xdisplay = gdk_x11_display_get_xdisplay(display);
        var xid = gdk_x11_surface_get_xid(gtk_native_get_surface(native));
        if (xid == 0)
            return;
        XMoveResizeWindow(xdisplay, xid, monitor.X * monitor.Scale, monitor.Y * monitor.Scale, (uint)(monitor.Width * monitor.Scale), (uint)heightPx);
        XFlush(xdisplay);
    }

    private static void SetAtoms(nint xdisplay, nuint xid, string property, params string[] values)
    {
        var atoms = values.Select(v => (nint)XInternAtom(xdisplay, v, false)).ToArray();
        XChangeProperty(xdisplay, xid, XInternAtom(xdisplay, property, false), XA_ATOM, 32, PropModeReplace, atoms, atoms.Length);
    }

    /// <summary>Geometry in GTK logical pixels plus the scale factor to device pixels.</summary>
    private readonly record struct Monitor(int X, int Y, int Width, int Height, int Scale);

    /// <summary>X11 knows a primary monitor; GTK 4 on Wayland does not, so the first monitor is used there.</summary>
    private static Monitor PrimaryMonitor(nint display, bool x11)
    {
        var monitor = x11 ? gdk_x11_display_get_primary_monitor(display) : 0;
        var owned = false;
        if (monitor == 0)
        {
            monitor = g_list_model_get_item(gdk_display_get_monitors(display), 0);
            owned = monitor != 0;
        }
        if (monitor == 0)
            return new Monitor(0, 0, 1920, 1080, 1);

        gdk_monitor_get_geometry(monitor, out var g);
        var scale = Math.Max(1, gdk_monitor_get_scale_factor(monitor));
        if (owned)
            g_object_unref(monitor);
        return new Monitor(g.X, g.Y, g.Width, g.Height, scale);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Docked on X11: {X},{Y} {Width}x{Height} px, strip reserved")]
        public static partial void X11Docked(ILogger logger, int x, int y, int width, int height);

        [LoggerMessage(Level = LogLevel.Information, Message = "Wayland session: plain border-less window {Width}x{Height} (cannot position or reserve)")]
        public static partial void WaylandFallback(ILogger logger, int width, int height);
    }
}
