using LastDigit.UI.Services;
using LastDigit.UI.Views;
using Microsoft.Extensions.Logging;

namespace LastDigit.UI;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();
        UserAppTheme = AppTheme.Dark;
        services.GetRequiredService<ILogger<App>>().LogInformation(
            "Last Digit {Version} started on {OS}", typeof(App).Assembly.GetName().Version, Environment.OSVersion);
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_services.GetRequiredService<BarPage>()) { Title = "Last Digit" };
        _services.GetRequiredService<IScreenDock>().Attach(window);
        // The bar is the app: when it closes, its extra windows go too, so the process can end.
        window.Destroying += (_, _) =>
        {
            _services.GetRequiredService<AppWindows>().CloseAll();
            _services.GetRequiredService<LastDigit.Presentation.TradeModeViewModel>().Stop();
        };
        return window;
    }
}
