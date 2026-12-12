namespace LastDigit.Linux;

/// <summary>Composition root for the Linux head.</summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<LastDigit.UI.App>();
        builder.AddLinuxGtk4Essentials();
        return builder.Build();
    }
}
