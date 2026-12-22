using LastDigit.Core;
using LastDigit.Deriv.Trading;
using LastDigit.Deriv.Transport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace LastDigit.Deriv;

public static class DerivServiceCollectionExtensions
{
    /// <summary>
    /// Registers Deriv as the app's <see cref="ITickFeed"/>, <see cref="ITickHistorySource"/> and <see cref="ITradingGateway"/>.
    /// </summary>
    public static IServiceCollection AddDerivTickFeed(this IServiceCollection services, Action<DerivOptions>? configure = null)
    {
        var options = new DerivOptions();
        configure?.Invoke(options);

        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IDerivTransportFactory, WebSocketTransportFactory>();
        services.AddSingleton<ITickFeed, DerivTickFeed>();
        services.AddSingleton<ITickHistorySource, DerivTickHistory>();
        services.TryAddSingleton<IExternalBrowser, SystemBrowser>();
        services.AddSingleton<ITradingGateway>(sp => new DerivTradingGateway(
            sp.GetRequiredService<DerivOptions>(),
            new HttpClient(),
            sp.GetRequiredService<IExternalBrowser>(),
            sp.GetRequiredService<IDerivTransportFactory>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILoggerFactory>()));
        return services;
    }
}
