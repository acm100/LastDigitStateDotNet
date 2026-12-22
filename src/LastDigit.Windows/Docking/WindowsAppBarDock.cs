using System.Runtime.InteropServices;
using LastDigit.UI.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using XamlVisibility = Microsoft.UI.Xaml.Visibility;
using XamlThickness = Microsoft.UI.Xaml.Thickness;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using static LastDigit.Windows.Docking.AppBarNative;
using MauiWindow = Microsoft.Maui.Controls.Window;
using WinUiWindow = Microsoft.UI.Xaml.Window;

namespace LastDigit.Windows.Docking;

/// <summary>
/// Docks the bar as a Windows AppBar at the top of the primary monitor: Windows reserves the strip, so
/// maximised windows start below it. Borderless, no title bar, always on top (except while a full-screen
/// app runs), hidden from the taskbar and Alt-Tab. The strip is released when the window closes; if the
/// process is killed, Windows keeps it reserved until Explorer restarts (a limitation of the AppBar API).
/// Detached, it is an ordinary window with a title bar (movable, resizable, still on top) and reserves nothing.
/// </summary>
public sealed partial class WindowsAppBarDock : IScreenDock
{
    private const nuint SubclassId = 0x4C44; // "LD"

    private readonly ILogger<WindowsAppBarDock> _logger;
    private readonly SubclassProc _subclassProc; // kept in a field so the GC never collects the native callback
    private readonly uint _callbackMessage;

    private nint _hwnd;
    private AppWindow? _appWindow;
    private OverlappedPresenter? _presenter;
    private bool _registered;    // the strip is reserved: docked
    private bool _subclassed;
    private bool _detached;      // detached by the user: frame and title bar allowed

    public WindowsAppBarDock(ILogger<WindowsAppBarDock> logger)
    {
        _logger = logger;
        _subclassProc = WindowProc;
        _callbackMessage = RegisterWindowMessage("LastDigit.AppBar");
    }

    public void Attach(MauiWindow window)
    {
        window.HandlerChanged += (_, _) =>
        {
            if (window.Handler?.PlatformView is WinUiWindow native && _hwnd == 0)
                Dock(native);
        };
        window.Destroying += (_, _) => Undock();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Undock();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Undock();
    }

    private void Dock(WinUiWindow native)
    {
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
        _appWindow = native.AppWindow;

        // MAUI extends its content into the title-bar area and draws its own 32-unit title row
        // ("AppTitleBarContainer") inside the window. A docked bar has no title bar, so remove both.
        native.ExtendsContentIntoTitleBar = false;
        native.Activated += (_, _) =>
        {
            native.ExtendsContentIntoTitleBar = false;
            if (!_titleRowHidden && native.Content is FrameworkElement root)
            {
                if (!HideMauiTitleRow(root))
                    root.LayoutUpdated += HideWhenReady;

                void HideWhenReady(object? sender, object e)
                {
                    if (HideMauiTitleRow(root))
                        root.LayoutUpdated -= HideWhenReady;
                }
            }
        };

        _presenter = OverlappedPresenter.Create();
        _presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        _presenter.IsResizable = false;
        _presenter.IsMaximizable = false;
        _presenter.IsMinimizable = false;
        _presenter.IsAlwaysOnTop = true;
        _appWindow.SetPresenter(_presenter);
        _appWindow.IsShownInSwitchers = false;

        // The subclass handles the AppBar callbacks and keeps the window frame off (WM_NCCALCSIZE/WM_STYLECHANGING).
        SetWindowSubclass(_hwnd, _subclassProc, SubclassId, 0);
        _subclassed = true;
        ReserveStrip();
    }

    public bool IsDocked => !_detached;

    public void SetDocked(bool docked)
    {
        if (_appWindow is null || _presenter is null || docked == IsDocked)
            return;
        if (docked)
        {
            _detached = false;
            _presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
            _presenter.IsResizable = false;
            _appWindow.IsShownInSwitchers = false;
            ReserveStrip();
            return;
        }

        // Give the strip back first, so maximised windows can use it, then become a normal window a little lower.
        ReleaseStrip();
        _detached = true;
        _presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: true);
        _presenter.IsResizable = true;
        _appWindow.IsShownInSwitchers = true;   // findable with Alt-Tab while it floats
        RestoreFrame(_hwnd);

        var monitor = PrimaryMonitorBounds();
        var screenWidth = monitor.Right - monitor.Left;
        var height = BarGeometry.HeightFor(monitor.Bottom - monitor.Top);
        var width = screenWidth * 4 / 5;
        _appWindow.Move(new PointInt32(monitor.Left + (screenWidth - width) / 2, monitor.Top + height * 3));
        _appWindow.ResizeClient(new SizeInt32(width, height));
        Log.Detached(_logger);
    }

    /// <summary>Strips the frame, registers the AppBar and moves the window into its strip.</summary>
    private void ReserveStrip()
    {
        RemoveFrame(_hwnd);
        var data = NewData();
        SHAppBarMessage(ABM_NEW, ref data);
        _registered = true;
        Position();
        Log.Docked(_logger);
    }

    private void ReleaseStrip()
    {
        if (!_registered)
            return;
        _registered = false;
        var data = NewData();
        SHAppBarMessage(ABM_REMOVE, ref data);
        Log.Undocked(_logger);
    }

    /// <summary>Reserves the top strip of the primary monitor and moves the window into it.</summary>
    private void Position()
    {
        if (!_registered || _appWindow is null)
            return;

        var monitor = PrimaryMonitorBounds();
        var height = BarGeometry.HeightFor(monitor.Bottom - monitor.Top);

        var data = NewData();
        data.uEdge = ABE_TOP;
        data.rc = new RECT { Left = monitor.Left, Top = monitor.Top, Right = monitor.Right, Bottom = monitor.Top + height };
        SHAppBarMessage(ABM_QUERYPOS, ref data);    // the shell may push us down below another top AppBar
        data.rc.Bottom = data.rc.Top + height;
        SHAppBarMessage(ABM_SETPOS, ref data);

        RemoveFrame(_hwnd); // WinUI may have restored its frame styles (e.g. after a presenter change)
        _appWindow.MoveAndResize(new RectInt32(data.rc.Left, data.rc.Top, data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top));
        Log.Positioned(_logger, data.rc.Left, data.rc.Top, data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top);
    }

    private void Undock()
    {
        ReleaseStrip();
        if (!_subclassed)
            return;
        _subclassed = false;
        RemoveWindowSubclass(_hwnd, _subclassProc, SubclassId);
    }

    private nint WindowProc(nint hWnd, uint msg, nint wParam, nint lParam, nuint idSubclass, nuint refData)
    {
        if (msg == _callbackMessage && _registered)
        {
            switch ((int)wParam)
            {
                case ABN_POSCHANGED:
                    Position();
                    break;
                case ABN_FULLSCREENAPP when _presenter is not null:
                    _presenter.IsAlwaysOnTop = lParam == 0; // step aside while a full-screen app is open
                    break;
            }
            return 0;
        }

        switch (msg)
        {
            case WM_NCCALCSIZE when wParam != 0 && !_detached:
                return 0; // the whole window is client area: no frame is drawn, whatever the styles say
            case WM_STYLECHANGING when !_detached:
                unsafe
                {
                    StripFrameStyles((int)wParam, ref *(STYLESTRUCT*)lParam);
                }
                break;
            case WM_ACTIVATE when _registered:
                Notify(ABM_ACTIVATE);
                break;
            case WM_WINDOWPOSCHANGED when _registered:
                Notify(ABM_WINDOWPOSCHANGED);
                break;
            case WM_DISPLAYCHANGE or WM_DPICHANGED when _registered:
                var result = DefSubclassProc(hWnd, msg, wParam, lParam);
                Position();
                return result;
            case WM_DESTROY:
                Undock();
                break;
        }
        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    // Element names in MAUI's WinUI window template (MAUI 11). If MAUI renames them, the bar still docks,
    // but a 32-unit empty band reappears at its top.
    private const string MauiTitleRowName = "AppTitleBarContainer";
    private const string MauiContentGridName = "ContentGrid";

    /// <summary>
    /// Removes the space MAUI reserves for its own title row: collapses the row, and zeroes the top margin
    /// MAUI puts on the page content to leave room for it. Both stay that way if MAUI re-applies them.
    /// Returns false while the template is not built yet.
    /// </summary>
    private bool _titleRowHidden;

    private bool HideMauiTitleRow(FrameworkElement root)
    {
        if (FindByName(root, MauiTitleRowName) is not FrameworkElement titleRow ||
            FindByName(root, MauiContentGridName) is not FrameworkElement contentGrid)
            return false;

        if (_titleRowHidden)
            return true;
        _titleRowHidden = true;   // the callbacks below keep it that way; register them once
        Collapse(titleRow);
        titleRow.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (element, _) => Collapse((FrameworkElement)element));
        ClearTopMargin(contentGrid);
        contentGrid.RegisterPropertyChangedCallback(FrameworkElement.MarginProperty, (element, _) => ClearTopMargin((FrameworkElement)element));
        Log.TitleBarRemoved(_logger);
        return true;

        static void Collapse(FrameworkElement element)
        {
            if (element.Visibility != XamlVisibility.Collapsed)
                element.Visibility = XamlVisibility.Collapsed;
        }

        static void ClearTopMargin(FrameworkElement element)
        {
            if (element.Margin.Top != 0)
                element.Margin = new XamlThickness(element.Margin.Left, 0, element.Margin.Right, element.Margin.Bottom);
        }
    }

    private static DependencyObject? FindByName(DependencyObject node, string name)
    {
        if (node is FrameworkElement { Name: var n } && n == name)
            return node;
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            if (FindByName(VisualTreeHelper.GetChild(node, i), name) is { } found)
                return found;
        }
        return null;
    }

    private void Notify(uint message)
    {
        var data = NewData();
        SHAppBarMessage(message, ref data);
    }

    private APPBARDATA NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
        hWnd = _hwnd,
        uCallbackMessage = _callbackMessage,
    };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Docked as a top AppBar")]
        public static partial void Docked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "AppBar strip: {X},{Y} {Width}x{Height} px")]
        public static partial void Positioned(ILogger logger, int x, int y, int width, int height);

        [LoggerMessage(Level = LogLevel.Information, Message = "AppBar strip released")]
        public static partial void Undocked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Bar detached into a movable window")]
        public static partial void Detached(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "MAUI title row hidden")]
        public static partial void TitleBarRemoved(ILogger logger);
    }
}
