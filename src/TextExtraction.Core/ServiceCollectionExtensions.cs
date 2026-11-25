using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TextExtraction.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the extraction pipeline, bound to the <c>Extraction</c> section of <paramref name="configuration"/>.
    /// Invalid settings fail at startup (or on first use outside a host) with a message naming the setting.
    /// </summary>
    public static IServiceCollection AddTextExtraction(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Lets extractors bind their own settings with BindConfiguration when no host has registered configuration.
        services.TryAddSingleton(configuration);

        services.AddOptions<TextExtractionOptions>()
            .Bind(configuration.GetSection(TextExtractionOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<TextExtractionOptions>, TextExtractionOptionsValidator>());

        services.TryAddSingleton<ExtractionMetrics>();
        services.TryAddSingleton<ITextNormalizer, TextNormalizer>();
        services.TryAddSingleton<IExtractorRegistry, ExtractorRegistry>();
        services.TryAddSingleton<ITextExtractionService, TextExtractionService>();
        return services;
    }

    /// <summary>Registers one extractor. This line is all a new format needs besides its class.</summary>
    public static IServiceCollection AddTextExtractor<T>(this IServiceCollection services)
        where T : class, ITextExtractor
    {
        services.AddSingleton<ITextExtractor, T>();
        return services;
    }
}
