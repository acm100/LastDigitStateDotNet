using LastDigit.Deriv;
using LastDigit.Models;
using LastDigit.Linux.Docking;
using LastDigit.UI;
using LastDigit.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LastDigit.Linux;

/// <summary>Composition root for the Linux head.</summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<App>();
        builder.AddLinuxGtk4Essentials();

        builder.Services
            .AddDerivTickFeed()
            .AddDigitModels()
            .AddLastDigitUi()
            .AddSingleton<IScreenDock, LinuxScreenDock>();

        return builder.Build();
    }
}
