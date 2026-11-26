using System.Text;
using ExcelDataReader;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// Delimited text (.csv, .tsv) as one segment: a line per record, a tab between fields, the same
/// shape as a worksheet. ExcelDataReader works out the separator and the encoding.
/// </summary>
public sealed class CsvTextExtractor : ITextExtractor
{
    public string FormatId => "csv";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".csv", ".tsv"];

    public DetectionMode Detection => DetectionMode.Extension;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(ContentProbe.LooksLikeText(content));

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContentProbe.EnsureCodePages();
        try
        {
            var warnings = new List<string>();
            var configuration = new ExcelReaderConfiguration
            {
                LeaveOpen = true,
                AutodetectSeparators = [',', ';', '\t', '|'],

                // Used when the file has no byte order mark and is not valid UTF-8.
                FallbackEncoding = Encoding.GetEncoding(1252),
            };

            content.Position = 0;
            using var reader = ExcelReaderFactory.CreateCsvReader(content, configuration);
            var rows = WorkbookText.Read(reader, includeHiddenSheets: true, options, warnings, ct);
            var text = rows.Count > 0 ? rows[0].Text : string.Empty;
            return Task.FromResult(new RawExtraction([new TextSegment(SegmentKind.Document, 1, null, text)], DocumentMetadata.None, warnings));
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            throw new CorruptFileException(innerException: ex);
        }
    }
}
