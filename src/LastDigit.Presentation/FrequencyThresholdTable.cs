using System.Globalization;
using LastDigit.Core;

namespace LastDigit.Presentation;

/// <summary>
/// The Low Frequency Strategy's Frequency Threshold for each Timeline Length, as the user set them: the defaults of
/// <see cref="FrequencyThresholds"/> until changed, and remembered through the settings store.
/// </summary>
public sealed class FrequencyThresholdTable
{
    private readonly Dictionary<int, decimal> _percents = new(FrequencyThresholds.Defaults);

    /// <summary>The threshold, in percent, for <paramref name="timelineLength"/>.</summary>
    public decimal this[int timelineLength]
    {
        get => _percents.TryGetValue(timelineLength, out var percent) ? percent : FrequencyThresholds.Default(timelineLength);
        set => _percents[timelineLength] = value;
    }

    /// <summary>The threshold as the window shows it, e.g. "7.5".</summary>
    public string Text(int timelineLength) => this[timelineLength].ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Whether <paramref name="text"/> is a threshold: above 0% and below 100%, a dot or a comma as decimal separator.</summary>
    public static bool TryParse(string? text, out decimal percent) =>
        decimal.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out percent)
        && percent is > 0m and < 100m;

    public void Restore(ISettingsStore settings)
    {
        foreach (var length in FrequencyThresholds.Defaults.Keys)
        {
            if (TryParse(settings.GetString(SettingKeys.StrategyFrequencyThreshold(length)), out var percent))
                _percents[length] = percent;
        }
    }

    public void Save(ISettingsStore settings)
    {
        foreach (var (length, _) in _percents)
            settings.SetString(SettingKeys.StrategyFrequencyThreshold(length), Text(length));
    }
}
