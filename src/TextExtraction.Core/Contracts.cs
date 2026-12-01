namespace TextExtraction.Core;

/// <summary>Extracts raw text from one file format. Implementations are singletons and must be thread-safe.</summary>
public interface ITextExtractor
{
    /// <summary>Stable lowercase id returned to callers, named for the document family rather than an extension, e.g. "pdf", "word", "excel".</summary>
    string FormatId { get; }

    /// <summary>
    /// Extensions with leading dot, lowercase. A probe-order hint for Signature formats;
    /// the selector for Extension formats.
    /// </summary>
    IReadOnlyCollection<string> FileExtensions { get; }

    /// <summary>Signature: identified by content. Extension: selected by file name, then confirmed by content.</summary>
    DetectionMode Detection { get; }

    /// <summary>
    /// True if this extractor can read the content. Must be cheap, must not throw
    /// on foreign content, and must leave the stream position unchanged.
    /// </summary>
    ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct);

    /// <summary>Returns raw (un-normalized) segments in reading order.</summary>
    Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct);
}

/// <summary>What an extractor hands back to the pipeline.</summary>
public sealed record RawExtraction(
    IReadOnlyList<TextSegment> Segments,
    DocumentMetadata Metadata,
    IReadOnlyList<string> Warnings,
    bool LikelyNeedsOcr = false);

/// <summary>One ordered piece of a document. <paramref name="Index"/> is 1-based.</summary>
public sealed record TextSegment(SegmentKind Kind, int Index, string? Label, string Text);

/// <summary>How the registry decides that an extractor owns a file.</summary>
public enum DetectionMode { Signature, Extension }

/// <summary>The unit a segment represents. Extend as formats are added.</summary>
public enum SegmentKind { Document, Page, Sheet, Slide }

/// <summary>Document properties, each null when the format or file does not carry it.</summary>
public sealed record DocumentMetadata(
    string? Title, string? Author,
    DateTimeOffset? CreatedUtc, DateTimeOffset? ModifiedUtc,
    int? PageCount)
{
    /// <summary>Metadata with every value null.</summary>
    public static DocumentMetadata None { get; } = new(null, null, null, null, null);
}

/// <summary>The limits an extractor needs. Everything else is enforced by the pipeline.</summary>
/// <param name="MaxExtractedChars">Stop reading once the collected text is longer than this.</param>
/// <param name="MaxPages">Largest page count a paged format may have.</param>
public sealed record ExtractionOptions(int MaxExtractedChars, int MaxPages);

/// <summary>A registered format, as listed by <see cref="ITextExtractionService.SupportedFormats"/>.</summary>
public sealed record SupportedFormat(string FormatId, IReadOnlyList<string> FileExtensions);

/// <summary>The extraction pipeline: buffer, detect, extract, normalize, assemble, clean up.</summary>
public interface ITextExtractionService
{
    /// <summary>Extracts the text of <paramref name="content"/>. Throws a <see cref="TextExtractionException"/> on failure.</summary>
    Task<ExtractionResult> ExtractAsync(Stream content, string? fileName, CancellationToken ct);

    /// <summary>Every registered format, in registration order.</summary>
    IReadOnlyList<SupportedFormat> SupportedFormats { get; }
}

/// <summary>The outcome of a successful pipeline run.</summary>
public sealed record ExtractionResult(
    ExtractionStatus Status, string FormatId,
    string? FileName, long SizeBytes, byte[] Sha256,
    string Text, bool Truncated,
    IReadOnlyList<TextSegment> Segments,
    DocumentMetadata Metadata,
    IReadOnlyList<string> Warnings,
    TimeSpan Duration);

/// <summary>Whether the file yielded text, nothing, or looks like a scan.</summary>
public enum ExtractionStatus { Succeeded, Empty, NeedsOcr }

/// <summary>Holds every registered extractor and picks the one for a file.</summary>
public interface IExtractorRegistry
{
    /// <summary>Registered extractors, in registration order.</summary>
    IReadOnlyList<ITextExtractor> Extractors { get; }

    /// <summary>
    /// Resolves the extractor for the content: signature pass first, then extension pass.
    /// Throws <see cref="UnsupportedFileTypeException"/> or <see cref="PasswordProtectedException"/>.
    /// </summary>
    ValueTask<ITextExtractor> ResolveAsync(Stream content, string? fileName, CancellationToken ct);
}

/// <summary>Cleans a segment so every format stores and indexes the same way. Idempotent.</summary>
public interface ITextNormalizer
{
    /// <summary>Returns the normalized form of <paramref name="text"/>.</summary>
    string Normalize(string text);
}
