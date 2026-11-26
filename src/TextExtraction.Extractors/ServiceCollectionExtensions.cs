using Microsoft.Extensions.DependencyInjection;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers the built-in extractors and binds their settings. Use together with <c>AddTextExtraction</c>.</summary>
    public static IServiceCollection AddDefaultExtractors(this IServiceCollection services)
    {
        ContentProbe.EnsureCodePages();

        services.AddOptions<PdfExtractorOptions>()
            .BindConfiguration(PdfExtractorOptions.SectionName)
            .Validate(o => o.MinCharsPerPage >= 0, $"{PdfExtractorOptions.SectionName}:{nameof(PdfExtractorOptions.MinCharsPerPage)} must be 0 or greater.")
            .ValidateOnStart();
        services.AddOptions<XlsxExtractorOptions>().BindConfiguration(XlsxExtractorOptions.SectionName);
        services.AddOptions<PptxExtractorOptions>().BindConfiguration(PptxExtractorOptions.SectionName);
        services.AddOptions<XmlExtractorOptions>().BindConfiguration(XmlExtractorOptions.SectionName);

        return services
            .AddTextExtractor<PdfTextExtractor>()
            .AddTextExtractor<DocxTextExtractor>()
            .AddTextExtractor<XlsxTextExtractor>()
            .AddTextExtractor<XlsTextExtractor>()
            .AddTextExtractor<PptxTextExtractor>()
            .AddTextExtractor<OdtTextExtractor>()
            .AddTextExtractor<OdsTextExtractor>()
            .AddTextExtractor<OdpTextExtractor>()
            .AddTextExtractor<HtmlTextExtractor>()
            .AddTextExtractor<XmlTextExtractor>()
            .AddTextExtractor<CsvTextExtractor>()
            .AddTextExtractor<EmlTextExtractor>()
            .AddTextExtractor<PlainTextExtractor>();
    }
}
