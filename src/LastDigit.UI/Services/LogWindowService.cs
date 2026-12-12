using LastDigit.Presentation;
using LastDigit.UI.Views;

namespace LastDigit.UI.Services;

/// <summary>
/// Owns the log window: a normal window (title bar, movable, resizable), at most one at a time.
/// Showing it again brings the open one forward.
/// </summary>
public sealed class LogWindowService : ILogWindowService
{
    private const double InitialWidth = 960;
    private const double InitialHeight = 420;

    private readonly IServiceProvider _services;
    private Window? _window;

    public LogWindowService(IServiceProvider services) => _services = services;

    public void Show()
    {
        var app = Application.Current;
        if (app is null)
            return;

        if (_window is not null)
        {
            app.ActivateWindow(_window);
            return;
        }

        _window = new Window(_services.GetRequiredService<LogPage>())
        {
            Title = "Last Digit — Log",
            Width = InitialWidth,
            Height = InitialHeight,
        };
        _window.Destroying += (_, _) => _window = null;
        app.OpenWindow(_window);
    }

    /// <summary>Closes the log window, if open; used when the bar itself closes.</summary>
    public void Close()
    {
        if (_window is { } window)
            Application.Current?.CloseWindow(window);
    }
}
