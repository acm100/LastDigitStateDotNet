using LastDigit.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LastDigit.Models;

public static class ModelServiceCollectionExtensions
{
    /// <summary>Registers the study's models, from the models folder in local app data, as the app's <see cref="IDigitModelSource"/>.</summary>
    public static IServiceCollection AddDigitModels(this IServiceCollection services) =>
        services.AddSingleton<IDigitModelSource>(sp => new OnnxModelLoader(
            OnnxModelLoader.DefaultFolder(), sp.GetRequiredService<ILogger<OnnxModelLoader>>()));
}
