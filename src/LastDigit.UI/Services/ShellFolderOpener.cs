using System.Diagnostics;
using LastDigit.Presentation;

namespace LastDigit.UI.Services;

/// <summary>
/// Opens a folder with the desktop's default handler: Explorer on Windows, xdg-open on Linux
/// (.NET's shell execute picks the right one).
/// </summary>
public sealed class ShellFolderOpener : IFolderOpener
{
    public void Open(string path)
    {
        Directory.CreateDirectory(path);
        using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
