using LastDigit.Presentation;
using LastDigit.UI.Converters;
using LastDigit.UI.Views;

namespace LastDigit.UI.Services;

/// <summary>
/// The bar's extra windows: the log, Digit Timelines, Frequency History, Jump Volatility, the login window, the Strategy
/// and the Backtest. Normal windows (title bar, movable, resizable),
/// at most one of each; showing an open one brings it forward. Size and place are not remembered.
/// </summary>
public sealed class AppWindows : IAppWindows
{
    private const double DigitTimelinesRowHeight = 40;
    private const double DigitTimelinesChrome = 90;   // length box, padding and title bar

    private readonly IServiceProvider _services;
    private Window? _log;
    private Window? _digitTimelines;
    private Window? _frequencyHistory;
    private Window? _jumpVolatility;
    private Window? _login;
    private Window? _strategy;
    private Window? _backtest;

    public AppWindows(IServiceProvider services) => _services = services;

    public void ShowLog() => Show(() => _log, w => _log = w, () => new Window(_services.GetRequiredService<LogPage>())
    {
        Title = "Last Digit — Log",
        Width = 960,
        Height = 420,
    });

    public void ShowDigitTimelines() => Show(() => _digitTimelines, w => _digitTimelines = w, () =>
    {
        // As wide as the screen, just below the bar.
        var display = DeviceDisplay.Current.MainDisplayInfo;
        var density = display.Density > 0 ? display.Density : 1.0;
        var window = new Window(_services.GetRequiredService<DigitTimelinesPage>())
        {
            X = 0,
            Y = BarGeometry.HeightFor((int)display.Height) / density,
            Width = display.Width / density,
            Height = 10 * DigitTimelinesRowHeight + DigitTimelinesChrome,
        };
        window.SetBinding(Window.TitleProperty, new Binding(nameof(BarViewModel.SelectedSymbol),
            converter: new SymbolShortNameConverter(), stringFormat: "Digit Timelines · {0}",
            source: _services.GetRequiredService<BarViewModel>()));
        return window;
    });

    /// <summary>
    /// The Frequency History downloads the Day History when it opens and follows live ticks only while it is open:
    /// closing it disposes its view model, which stops both and lets the day of ticks go.
    /// </summary>
    public void ShowFrequencyHistory() => Show(() => _frequencyHistory, w => _frequencyHistory = w, () =>
    {
        var page = _services.GetRequiredService<FrequencyHistoryPage>();
        var window = new Window(page) { Width = 1100, Height = 560 };
        window.SetBinding(Window.TitleProperty, new Binding(nameof(BarViewModel.SelectedSymbol),
            converter: new SymbolShortNameConverter(), stringFormat: "Frequency History · {0}",
            source: _services.GetRequiredService<BarViewModel>()));
        window.Destroying += (_, _) => page.ViewModel.Dispose();
        page.ViewModel.Start();
        return window;
    });

    /// <summary>Jump Volatility follows the bar's ticks only while open: closing it disposes its view model.</summary>
    public void ShowJumpVolatility() => Show(() => _jumpVolatility, w => _jumpVolatility = w, () =>
    {
        var page = _services.GetRequiredService<JumpVolatilityPage>();
        var window = new Window(page) { Width = 1100, Height = 380 };
        window.SetBinding(Window.TitleProperty, new Binding(nameof(BarViewModel.SelectedSymbol),
            converter: new SymbolShortNameConverter(), stringFormat: "Jump Volatility · {0}",
            source: _services.GetRequiredService<BarViewModel>()));
        window.Destroying += (_, _) => page.ViewModel.Dispose();
        page.ViewModel.Start();
        return window;
    });

    /// <summary>
    /// The login window, for switching Trade Mode on. Closing it (or cancelling) leaves Trade Mode off and disposes its
    /// view model, which cancels a sign-in still waiting for the browser.
    /// </summary>
    public void ShowLogin() => Show(() => _login, w => _login = w, () =>
    {
        var page = _services.GetRequiredService<LoginPage>();
        var window = new Window(page) { Title = "Last Digit — Log in to Deriv", Width = 560, Height = 620 };
        page.ViewModel.CloseRequested += (_, _) => Application.Current?.CloseWindow(window);
        window.Destroying += (_, _) => page.ViewModel.Dispose();
        return window;
    });

    /// <summary>The Strategy; closing its window stops it (its view model is disposed), a bought Contract still settles.</summary>
    public void ShowStrategy() => Show(() => _strategy, w => _strategy = w, () =>
    {
        var page = _services.GetRequiredService<StrategyPage>();
        var window = new Window(page) { Width = 820, Height = 760 };
        window.SetBinding(Window.TitleProperty, new Binding(nameof(BarViewModel.SelectedSymbol),
            converter: new SymbolShortNameConverter(), stringFormat: "Strategy · {0}",
            source: _services.GetRequiredService<BarViewModel>()));
        window.Destroying += (_, _) => page.ViewModel.Dispose();
        return window;
    });

    /// <summary>The Backtest; closing its window cancels a run (its view model is disposed).</summary>
    public void ShowBacktest() => Show(() => _backtest, w => _backtest = w, () =>
    {
        var page = _services.GetRequiredService<BacktestPage>();
        var window = new Window(page) { Title = "Last Digit — Backtest", Width = 1180, Height = 860 };
        window.Destroying += (_, _) => page.ViewModel.Dispose();
        return window;
    });

    /// <summary>Closes every extra window; used when the bar itself closes.</summary>
    public void CloseAll()
    {
        foreach (var window in new[] { _log, _digitTimelines, _frequencyHistory, _jumpVolatility, _login, _strategy, _backtest })
        {
            if (window is not null)
                Application.Current?.CloseWindow(window);
        }
    }

    private static void Show(Func<Window?> get, Action<Window?> set, Func<Window> create)
    {
        var app = Application.Current;
        if (app is null)
            return;
        if (get() is { } open)
        {
            app.ActivateWindow(open);
            return;
        }

        var window = create();
        window.Destroying += (_, _) => set(null);
        set(window);
        app.OpenWindow(window);
    }
}
