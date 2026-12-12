using System.Runtime.InteropServices;

namespace LastDigit.Linux.Docking;

/// <summary>GTK 4 / GDK X11 / Xlib entry points used for docking. Only the X11 ones are called on X11 sessions.</summary>
internal static partial class LinuxNative
{
    private const string Gtk = "libgtk-4.so.1";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Gio = "libgio-2.0.so.0";
    private const string X11 = "libX11.so.6";

    [StructLayout(LayoutKind.Sequential)]
    public struct GdkRectangle
    {
        public int X, Y, Width, Height;
    }

    // ---- GDK / GTK ----

    [LibraryImport(Gtk)] public static partial nint gdk_display_get_default();
    [LibraryImport(Gtk)] public static partial nint gdk_display_get_monitors(nint display);
    [LibraryImport(Gtk)] public static partial void gdk_monitor_get_geometry(nint monitor, out GdkRectangle geometry);
    [LibraryImport(Gtk)] public static partial int gdk_monitor_get_scale_factor(nint monitor);
    [LibraryImport(Gtk)] public static partial nint gtk_native_get_surface(nint native);

    [LibraryImport(Gtk)] public static partial nuint gdk_x11_display_get_type();
    [LibraryImport(Gtk)] public static partial nint gdk_x11_display_get_xdisplay(nint display);
    [LibraryImport(Gtk)] public static partial nint gdk_x11_display_get_primary_monitor(nint display);
    [LibraryImport(Gtk)] public static partial nuint gdk_x11_surface_get_xid(nint surface);

    [LibraryImport(Gtk)] public static partial nint gtk_css_provider_new();
    [LibraryImport(Gtk, StringMarshalling = StringMarshalling.Utf8)] public static partial void gtk_css_provider_load_from_string(nint provider, string css);
    [LibraryImport(Gtk)] public static partial void gtk_style_context_add_provider_for_display(nint display, nint provider, uint priority);

    // ---- GObject / GIO ----

    [LibraryImport(GObject)]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool g_type_check_instance_is_a(nint instance, nuint type);

    [LibraryImport(GObject)] public static partial void g_object_unref(nint instance);
    [LibraryImport(Gio)] public static partial nint g_list_model_get_item(nint list, uint position);

    // ---- Xlib ----

    public const nint XA_ATOM = 4;
    public const nint XA_CARDINAL = 6;
    public const int PropModeReplace = 0;

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nuint XInternAtom(nint display, string name, [MarshalAs(UnmanagedType.I4)] bool onlyIfExists);

    /// <summary>For format 32, Xlib expects an array of C longs (64-bit on x86-64), hence <c>nint[]</c>.</summary>
    [LibraryImport(X11)]
    public static partial int XChangeProperty(nint display, nuint window, nuint property, nint type, int format, int mode, nint[] data, int elements);

    [LibraryImport(X11)] public static partial int XMoveResizeWindow(nint display, nuint window, int x, int y, uint width, uint height);
    [LibraryImport(X11)] public static partial int XFlush(nint display);

    public static bool IsX11(nint display) =>
        display != 0 && g_type_check_instance_is_a(display, gdk_x11_display_get_type());
}
