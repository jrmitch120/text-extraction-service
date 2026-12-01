using DocumentFormat.OpenXml.Packaging;
using ExcelDataReader;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// Excel workbooks and templates (.xlsx, macro-enabled .xlsm, binary .xlsb, .xltx, .xltm), one segment per worksheet, read forward-only
/// with ExcelDataReader. Cached values only; macros are never read.
/// </summary>
public sealed class XlsxTextExtractor(IOptions<XlsxExtractorOptions> options) : ITextExtractor
{
    private const string MainPart = "xl/workbook.xml";
    private const string BinaryMainPart = "xl/workbook.bin";
    private readonly bool _includeHiddenSheets = options.Value.IncludeHiddenSheets;

    public string FormatId => "excel";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".xlsx", ".xlsm", ".xlsb", ".xltx", ".xltm"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(ContentProbe.IsZipWithEntry(content, MainPart, BinaryMainPart));

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContentProbe.EnsureCodePages();
        try
        {
            return Task.FromResult(Extract(content, options, ct));
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            throw new CorruptFileException(innerException: ex);
        }
    }

    private RawExtraction Extract(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        var warnings = new List<string>();
        List<TextSegment> segments;

        content.Position = 0;
        using (var reader = ExcelReaderFactory.CreateOpenXmlReader(content, new ExcelReaderConfiguration { LeaveOpen = true }))
        {
            segments = WorkbookText.Read(reader, _includeHiddenSheets, options, warnings, ct);
        }

        return new RawExtraction(segments, ReadMetadata(content, warnings), warnings);
    }

    /// <summary>Core properties come from the Open XML SDK. The cell text stands even if they cannot be read.</summary>
    private static DocumentMetadata ReadMetadata(Stream content, List<string> warnings)
    {
        try
        {
            content.Position = 0;
            using var package = SpreadsheetDocument.Open(content, isEditable: false);
            return ExtractorSupport.ReadCoreProperties(package, warnings);
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            warnings.Add("The document properties could not be read.");
            return DocumentMetadata.None;
        }
    }
}
