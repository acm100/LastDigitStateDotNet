using LastDigit.Presentation;

namespace LastDigit.UI.Services;

/// <summary><see cref="IUiDispatcher"/> on MAUI's main thread.</summary>
public sealed class MauiUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => MainThread.BeginInvokeOnMainThread(action);
}
