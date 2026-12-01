using ExcelDataReader;
using ExcelDataReader.Exceptions;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// Legacy Excel workbooks (.xls, the binary format of Excel 97-2003 and earlier), one segment per
/// worksheet, read with ExcelDataReader. Cached values only; macros are never read. Shares the
/// <c>Extraction:Xlsx</c> settings with <see cref="XlsxTextExtractor"/>. Document properties are not read.
/// </summary>
public sealed class XlsTextExtractor(IOptions<XlsxExtractorOptions> options) : ITextExtractor
{
    private readonly bool _includeHiddenSheets = options.Value.IncludeHiddenSheets;

    public string FormatId => "excel-legacy";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".xls"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(CompoundFile.HoldsExcelWorkbook(content));

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContentProbe.EnsureCodePages();
        try
        {
            var warnings = new List<string>();
            content.Position = 0;
            using var reader = ExcelReaderFactory.CreateBinaryReader(content, new ExcelReaderConfiguration { LeaveOpen = true });
            if (reader.ResultsCount == 0)
            {
                // ExcelDataReader shrugs off a workbook stream it cannot follow and reports no sheets; a real workbook always has one.
                throw new CorruptFileException();
            }

            var segments = WorkbookText.Read(reader, _includeHiddenSheets, options, warnings, ct);
            return Task.FromResult(new RawExtraction(segments, DocumentMetadata.None, warnings));
        }
        catch (InvalidPasswordException)
        {
            // An encrypted .xls keeps its container readable; only the workbook stream is enciphered.
            throw new PasswordProtectedException();
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            throw new CorruptFileException(innerException: ex);
        }
    }
}
