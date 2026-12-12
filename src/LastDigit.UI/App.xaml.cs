using LastDigit.UI.Services;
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
        _services.GetRequiredService<IScreenDock>().Attach(window);
        return window;
    }
}
