using LastDigit.UI.Views;

namespace LastDigit.UI;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();
        UserAppTheme = AppTheme.Dark;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_services.GetRequiredService<BarPage>()) { Title = "Last Digit" };

        // Full width of the primary screen, 1/20 of its height. Step 6 replaces this with real docking
        // (borderless, reserved strip); until then the window keeps its title bar, hence the extra height.
        var display = DeviceDisplay.Current.MainDisplayInfo;
        var density = display.Density > 0 ? display.Density : 1.0;
        if (display.Width > 0 && display.Height > 0)
        {
            window.X = 0;
            window.Y = 0;
            window.Width = display.Width / density;
            window.Height = display.Height / 20.0 / density + TitleBarAllowance;
        }

        return window;
    }

    /// <summary>Temporary room for the title bar until docking (step 6) removes it.</summary>
    private const double TitleBarAllowance = 40;
}
