using LastDigit.Presentation;
using LastDigit.Presentation.Logging;
using LastDigit.UI.Services;
using LastDigit.UI.Views;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace LastDigit.UI;

public static class UiServiceCollectionExtensions
{
    /// <summary>Registers the bar's views, view models and their UI services. Each head adds the tick feed.</summary>
    public static IServiceCollection AddLastDigitUi(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(Preferences.Default);
        services.AddSingleton<IUiDispatcher, MauiUiDispatcher>();
        services.AddSingleton<ISettingsStore, PreferencesSettingsStore>();
        services.AddSingleton<BarViewModel>();
        services.AddSingleton<BarPage>();

        // Logging: every logger also feeds the log window's book and the rolling file.
        services.AddSingleton<LogBook>();
        services.AddSingleton(_ => new RollingLogFile(RollingLogFile.DefaultDirectory()));
        services.AddSingleton<ILoggerProvider, AppLoggerProvider>();

        // Extra windows: log, Digit Timelines, Frequency History and Jump Volatility.
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<IFolderOpener, ShellFolderOpener>();
        services.AddSingleton<AppWindows>();
        services.AddSingleton<IAppWindows>(sp => sp.GetRequiredService<AppWindows>());
        services.AddSingleton<LogViewModel>();
        services.AddTransient<LogPage>();
        services.AddTransient<DigitTimelinesPage>();
        services.AddTransient<FrequencyHistoryViewModel>();   // one per open window; disposed when it closes
        services.AddTransient<FrequencyHistoryPage>();
        services.AddTransient<JumpVolatilityViewModel>();     // one per open window; disposed when it closes
        services.AddTransient<JumpVolatilityPage>();

        // Trade Mode: off at start; the Login lives in memory only (docs/adr/0004).
        services.AddSingleton(sp => new AppIdSetting(
            sp.GetRequiredService<ISettingsStore>(), Environment.GetEnvironmentVariable(AppIdSetting.EnvironmentVariable)));
        services.AddSingleton<TradeModeViewModel>();
        services.AddSingleton<PayoutTableExporter>();
        services.AddTransient<LoginViewModel>();               // one per open login window; disposed when it closes
        services.AddTransient<LoginPage>();

        // The Strategy: one view model per open window; every Contract also goes to the daily CSV beside the logs.
        services.AddSingleton<IContractRecorder>(sp => new CsvContractRecorder(
            CsvContractRecorder.DefaultFolder(), sp.GetRequiredService<ILogger<CsvContractRecorder>>()));
        // The Model Strategy prices its Contracts from the digit study's payout table; each head adds the models.
        services.AddSingleton<IPayoutTableSource>(_ => new CsvPayoutTableSource(PayoutTableExporter.DefaultFolder()));
        services.AddTransient<StrategyViewModel>();
        services.AddTransient<StrategyPage>();

        // The Backtest replays the Strategies over the Ticks the digit study collected, in its research folder.
        services.AddSingleton<ICollectedTicks>(_ => new CsvCollectedTicks(PayoutTableExporter.DefaultFolder()));
        services.AddTransient<BacktestViewModel>();             // one per open window; disposed when it closes
        services.AddTransient<BacktestPage>();
        return services;
    }
}
