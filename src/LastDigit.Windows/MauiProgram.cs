using Microsoft.Extensions.Logging;

namespace LastDigit.Windows;

/// <summary>Composition root for the Windows head.</summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<LastDigit.UI.App>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
