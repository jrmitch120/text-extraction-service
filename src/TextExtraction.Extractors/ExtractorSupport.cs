using TextExtraction.Core;

namespace TextExtraction.Extractors;

internal static class ExtractorSupport
{
    public static string LimitWarning(int maxChars) =>
        $"Reading stopped early: the document holds more than {maxChars} characters of text.";

    /// <summary>True for a library failure that must be reported as a corrupt file.</summary>
    public static bool IsParseFailure(Exception ex) => ex is not (OperationCanceledException or TextExtractionException);

    public static DateTimeOffset? ToUtc(DateTime? value) => value is not { } v
        ? null
        : new DateTimeOffset(v.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : v.ToUniversalTime());

    public static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Reads the OPC core properties. A package with damaged properties still yields its text.</summary>
    public static DocumentMetadata ReadCoreProperties(DocumentFormat.OpenXml.Packaging.OpenXmlPackage package, List<string> warnings)
    {
        try
        {
            var p = package.PackageProperties;
            return new DocumentMetadata(NullIfBlank(p.Title), NullIfBlank(p.Creator), ToUtc(p.Created), ToUtc(p.Modified), null);
        }
        catch (Exception ex) when (IsParseFailure(ex))
        {
            warnings.Add("The document properties could not be read.");
            return DocumentMetadata.None;
        }
    }
}
