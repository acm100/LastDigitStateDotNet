// PROTOTYPE — throwaway. Question: is docking the bar only possible with MAUI?
// Answer it shows: no. Docking is the Windows AppBar API (shell32 SHAppBarMessage); any UI toolkit that
// gives you a window handle can use it. This is plain WinForms, no MAUI: a top bar, 1/20 of the screen
// high, that reserves its strip (maximised windows stop below it). Right-click → Exit releases the strip.
//
// Run:  dotnet run prototypes/appbar-without-maui/appbar.cs
#:property TargetFramework=net11.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:property PublishTrimmed=false

using System.Runtime.InteropServices;

Application.EnableVisualStyles();
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
Application.Run(new AppBarForm());

sealed class AppBarForm : Form
{
    const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABE_TOP = 1;
    readonly uint _callback = RegisterWindowMessage("PrototypeAppBar");
    readonly Label _state = new() { Dock = DockStyle.Fill, ForeColor = Color.FromArgb(230, 230, 234), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12) };
    bool _registered;

    public AppBarForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(27, 27, 33);
        StartPosition = FormStartPosition.Manual;
        Controls.Add(_state);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Exit", null, (_, _) => Close());
        ContextMenuStrip = _state.ContextMenuStrip = menu;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var data = NewData();
        data.uCallbackMessage = _callback;
        SHAppBarMessage(ABM_NEW, ref data);
        _registered = true;
        DockBar();
    }

    void DockBar()
    {
        var screen = Screen.PrimaryScreen!.Bounds;               // physical pixels (PerMonitorV2)
        var height = Math.Max(24, (int)Math.Round(screen.Height / 20.0));
        var data = NewData();
        data.uEdge = ABE_TOP;
        data.rc = new RECT { left = screen.Left, top = screen.Top, right = screen.Right, bottom = screen.Top + height };
        SHAppBarMessage(ABM_QUERYPOS, ref data);                 // the shell may move us (e.g. another top bar)
        data.rc.bottom = data.rc.top + height;
        SHAppBarMessage(ABM_SETPOS, ref data);                   // reserve the strip
        Bounds = Rectangle.FromLTRB(data.rc.left, data.rc.top, data.rc.right, data.rc.bottom);
        _state.Text = $"WinForms AppBar (no MAUI) · {Width}×{Height} px at {Left},{Top} · work area top = {Screen.PrimaryScreen.WorkingArea.Top} · right-click → Exit";
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == _callback && m.WParam == 1) // ABN_POSCHANGED
            DockBar();
        base.WndProc(ref m);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_registered)
        {
            var data = NewData();
            SHAppBarMessage(ABM_REMOVE, ref data);               // give the strip back
            _registered = false;
        }
        base.OnFormClosed(e);
    }

    APPBARDATA NewData() => new() { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = Handle };

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA { public uint cbSize; public nint hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public nint lParam; }

    [DllImport("shell32.dll")] static extern nuint SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
}
