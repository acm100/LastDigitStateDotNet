using LastDigit.Deriv;
using LastDigit.Models;
using LastDigit.UI;
using LastDigit.UI.Services;
using LastDigit.Windows.Docking;
using Microsoft.Extensions.Logging;

namespace LastDigit.Windows;

/// <summary>Composition root for the Windows head.</summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        BackgroundPower.KeepFullSpeed();   // keep the feed and the Strategy at full pace behind other windows

        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services
            .AddDerivTickFeed()
            .AddDigitModels()
            .AddLastDigitUi()
            .AddSingleton<IScreenDock, WindowsAppBarDock>();

#if DEBUG
        builder.Logging.AddDebug();
        builder.Logging.SetMinimumLevel(LogLevel.Debug);
#endif

        return builder.Build();
    }
}
