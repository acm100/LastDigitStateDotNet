using LastDigit.Presentation;
using LastDigit.UI.Services;
using LastDigit.UI.Views;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        return services;
    }
}
