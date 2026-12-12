using LastDigit.Presentation;
using LastDigit.UI.Converters;
using LastDigit.UI.Views;

namespace LastDigit.UI.Services;

/// <summary>
/// The bar's extra windows: the log and Digit Timelines. Normal windows (title bar, movable, resizable),
/// at most one of each; showing an open one brings it forward. Size and place are not remembered.
/// </summary>
public sealed class AppWindows : IAppWindows
{
    private const double DigitTimelinesRowHeight = 40;
    private const double DigitTimelinesChrome = 90;   // length box, padding and title bar

    private readonly IServiceProvider _services;
    private Window? _log;
    private Window? _digitTimelines;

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

    /// <summary>Closes every extra window; used when the bar itself closes.</summary>
    public void CloseAll()
    {
        foreach (var window in new[] { _log, _digitTimelines })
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
