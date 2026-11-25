using Microsoft.Extensions.Options;
using TextExtraction.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace TextExtraction.Extractors;

/// <summary>PDF text, one segment per page, read with PdfPig. Scans are flagged, never OCR'd.</summary>
public sealed class PdfTextExtractor(IOptions<PdfExtractorOptions> options) : ITextExtractor
{
    private const int SignatureWindow = 1024;
    private static readonly byte[] Signature = "%PDF-"u8.ToArray();
    private readonly int _minCharsPerPage = options.Value.MinCharsPerPage;

    public string FormatId => "pdf";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".pdf"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(ContentProbe.ReadHead(content, SignatureWindow).AsSpan().IndexOf(Signature) >= 0);

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            return Task.FromResult(Extract(content, options, ct));
        }
        catch (PdfDocumentEncryptedException ex)
        {
            throw new PasswordProtectedException(innerException: ex);
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            throw new CorruptFileException(innerException: ex);
        }
    }

    private RawExtraction Extract(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        // PdfPig tries the empty user password by default; a file that needs a real one throws.
        using var document = PdfDocument.Open(content, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });

        var pageCount = document.NumberOfPages;
        if (pageCount > options.MaxPages)
        {
            throw new LimitExceededException(LimitKind.Pages, $"The PDF has {pageCount} pages; the limit is {options.MaxPages}.");
        }

        var segments = new List<TextSegment>(pageCount);
        var warnings = new List<string>();
        long totalChars = 0;
        long nonWhitespace = 0;

        for (var number = 1; number <= pageCount; number++)
        {
            ct.ThrowIfCancellationRequested();
            var page = document.GetPage(number);
            string text;
            try
            {
                text = ContentOrderTextExtractor.GetText(page);
            }
            catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
            {
                text = page.Text;
                warnings.Add($"Page {number}: reading-order extraction failed, so the text is in content-stream order.");
            }

            text ??= string.Empty;
            segments.Add(new TextSegment(SegmentKind.Page, number, null, text));
            totalChars += text.Length;
            foreach (var c in text)
            {
                if (!char.IsWhiteSpace(c))
                {
                    nonWhitespace++;
                }
            }

            if (totalChars > options.MaxExtractedChars && number < pageCount)
            {
                warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
                break;
            }
        }

        var likelyNeedsOcr = segments.Count > 0 && (double)nonWhitespace / segments.Count < _minCharsPerPage;
        return new RawExtraction(segments, ReadMetadata(document, pageCount), warnings, likelyNeedsOcr);
    }

    private static DocumentMetadata ReadMetadata(PdfDocument document, int pageCount)
    {
        try
        {
            var info = document.Information;
            return new DocumentMetadata(
                ExtractorSupport.NullIfBlank(info.Title),
                ExtractorSupport.NullIfBlank(info.Author),
                info.GetCreatedDateTimeOffset()?.ToUniversalTime(),
                info.GetModifiedDateTimeOffset()?.ToUniversalTime(),
                pageCount);
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            return new DocumentMetadata(null, null, null, null, pageCount);
        }
    }
}
