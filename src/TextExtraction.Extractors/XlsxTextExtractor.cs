using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using ExcelDataReader;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// Excel workbooks (.xlsx and macro-enabled .xlsm), one segment per worksheet, read forward-only
/// with ExcelDataReader. Cached values only; macros are never read.
/// </summary>
public sealed class XlsxTextExtractor(IOptions<XlsxExtractorOptions> options) : ITextExtractor
{
    private const string MainPart = "xl/workbook.xml";
    private const int RowsPerCancellationCheck = 256;
    private readonly bool _includeHiddenSheets = options.Value.IncludeHiddenSheets;

    public string FormatId => "xlsx";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".xlsx", ".xlsm"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(ContentProbe.IsZipWithEntry(content, MainPart));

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
        var segments = new List<TextSegment>();
        var warnings = new List<string>();
        long totalChars = 0;
        var limitReached = false;

        content.Position = 0;
        using (var reader = ExcelReaderFactory.CreateOpenXmlReader(content, new ExcelReaderConfiguration { LeaveOpen = true }))
        {
            var index = 0;
            do
            {
                ct.ThrowIfCancellationRequested();
                index++;
                var hidden = reader.VisibleState is { } state && !state.Equals("visible", StringComparison.OrdinalIgnoreCase);
                if (hidden && !_includeHiddenSheets)
                {
                    continue;
                }

                var sb = new StringBuilder();
                var rows = 0;
                while (!limitReached && reader.Read())
                {
                    if (++rows % RowsPerCancellationCheck == 0)
                    {
                        ct.ThrowIfCancellationRequested();
                    }

                    var lengthBefore = sb.Length;
                    var any = false;
                    for (var column = 0; column < reader.FieldCount; column++)
                    {
                        var text = Format(reader.GetValue(column));
                        if (text is null)
                        {
                            continue;
                        }

                        if (any)
                        {
                            sb.Append('\t');
                        }
                        else if (sb.Length > 0)
                        {
                            sb.Append('\n');
                        }

                        sb.Append(text);
                        any = true;
                    }

                    totalChars += sb.Length - lengthBefore;
                    limitReached = totalChars > options.MaxExtractedChars;
                }

                segments.Add(new TextSegment(SegmentKind.Sheet, index, reader.Name, sb.ToString()));
            }
            while (!limitReached && reader.NextResult());
        }

        if (limitReached)
        {
            warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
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

    /// <summary>Culture-invariant text for a cached cell value, or null for an empty or error cell.</summary>
    private static string? Format(object? value) => value switch
    {
        null or DBNull => null,
        string s => string.IsNullOrWhiteSpace(s) ? null : s,
        bool b => b ? "TRUE" : "FALSE",
        DateTime d => FormatDate(d),
        TimeSpan t => t.ToString("c", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static string FormatDate(DateTime value)
    {
        // Excel stores dates as fractional days, so a time can come back a hair off the second.
        var rounded = new DateTime((value.Ticks + (TimeSpan.TicksPerSecond / 2)) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);
        return rounded.ToString(rounded.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
