using LastDigit.Presentation;

namespace LastDigit.UI.Services;

/// <summary><see cref="IClipboardService"/> over MAUI Essentials' clipboard.</summary>
public sealed class ClipboardService : IClipboardService
{
    public Task SetTextAsync(string text) =>
        MainThread.InvokeOnMainThreadAsync(() => Clipboard.Default.SetTextAsync(text));
}
