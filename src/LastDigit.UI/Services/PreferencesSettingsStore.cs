using LastDigit.Presentation;

namespace LastDigit.UI.Services;

/// <summary><see cref="ISettingsStore"/> over MAUI Preferences (per-user app storage on each platform).</summary>
public sealed class PreferencesSettingsStore : ISettingsStore
{
    private readonly IPreferences _preferences;

    public PreferencesSettingsStore(IPreferences preferences) => _preferences = preferences;

    public string? GetString(string key)
    {
        var value = _preferences.Get<string?>(key, null);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public void SetString(string key, string value) => _preferences.Set(key, value);
}
