using LastDigit.Core;
using LastDigit.Deriv.Transport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LastDigit.Deriv;

public static class DerivServiceCollectionExtensions
{
    /// <summary>Registers Deriv as the app's <see cref="ITickFeed"/> and <see cref="ITickHistorySource"/>.</summary>
    public static IServiceCollection AddDerivTickFeed(this IServiceCollection services, Action<DerivOptions>? configure = null)
    {
        var options = new DerivOptions();
        configure?.Invoke(options);

        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IDerivTransportFactory, WebSocketTransportFactory>();
        services.AddSingleton<ITickFeed, DerivTickFeed>();
        services.AddSingleton<ITickHistorySource, DerivTickHistory>();
        return services;
    }
}
