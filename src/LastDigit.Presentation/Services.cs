namespace LastDigit.Presentation;

/// <summary>Runs work on the UI thread. Implemented by the UI layer; view models never touch a UI framework.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Remembers small user choices across restarts.</summary>
public interface ISettingsStore
{
    string? GetString(string key);

    void SetString(string key, string value);
}

/// <summary>Keys used with <see cref="ISettingsStore"/>.</summary>
public static class SettingKeys
{
    public const string SymbolCode = "observed_symbol";

    /// <summary>The user's Deriv App ID: identifies their app registration, not a secret. Never a token.</summary>
    public const string DerivAppId = "deriv_app_id";
}

/// <summary>Puts text on the system clipboard.</summary>
public interface IClipboardService
{
    Task SetTextAsync(string text);
}

/// <summary>Shows a folder in the system's file manager.</summary>
public interface IFolderOpener
{
    void Open(string path);
}

/// <summary>The bar's extra windows. Each exists at most once; showing an open one brings it forward.</summary>
public interface IAppWindows
{
    void ShowLog();

    void ShowDigitTimelines();

    void ShowFrequencyHistory();

    void ShowJumpVolatility();

    /// <summary>The login window, shown when Trade Mode is switched on.</summary>
    void ShowLogin();
}
