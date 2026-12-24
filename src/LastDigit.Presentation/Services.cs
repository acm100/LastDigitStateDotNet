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

    // The Strategy window's settings (never anything about a Login).
    public const string StrategyType = "strategy_type";
    public const string StrategyBaseStake = "strategy_base_stake";
    public const string StrategyWinCompounding = "strategy_win_compounding";
    public const string StrategyDuration = "strategy_duration";
    public const string StrategyMinimumAbsence = "strategy_minimum_absence";
    public const string StrategyKind = "strategy_kind";
    public const string StrategyAveragePeriod = "strategy_average_period";
    public const string StrategyWaitingTime = "strategy_waiting_time";
    public const string StrategyWaitingUnit = "strategy_waiting_unit";
    public const string StrategyLossLimitEnabled = "strategy_loss_limit_enabled";
    public const string StrategyLossLimit = "strategy_loss_limit";
    public const string StrategyMinimumEdge = "strategy_minimum_edge";

    /// <summary>The Model Strategy's chosen model, by its kind ("frequency", "logistic", "gru").</summary>
    public const string StrategyModel = "strategy_model";

    /// <summary>The Low Frequency Strategy's own Timeline Length.</summary>
    public const string StrategyLowFrequencyTimelineLength = "strategy_low_frequency_timeline_length";

    /// <summary>The Low Frequency Strategy's Frequency Threshold, in percent, for one Timeline Length.</summary>
    public static string StrategyFrequencyThreshold(int timelineLength) =>
        $"strategy_frequency_threshold_{timelineLength.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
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

    void ShowStrategy();

    /// <summary>The Backtest: the Strategies replayed over the digit study's collected Ticks.</summary>
    void ShowBacktest();
}
