using System.Text.Json.Serialization;
using TextExtraction.Core;

namespace TextExtraction.Api;

/// <summary>The text extracted from an uploaded file.</summary>
public sealed class ExtractResponse
{
    /// <summary>Whether the file yielded text (<c>succeeded</c>), no text (<c>empty</c>), or looks like a scan with no text layer (<c>needs_ocr</c>).</summary>
    public required ExtractionStatus Status { get; init; }

    /// <summary>Stable id of the extractor that read the file, named for the document family (for example <c>pdf</c>, <c>word</c>, <c>excel</c>), not a file extension. It is decided from the content, so it can differ from what the file name suggests. Safe to store as the file type.</summary>
    public required string Format { get; init; }

    /// <summary>The file name sent with the upload, if any.</summary>
    public required string? FileName { get; init; }

    /// <summary>Size of the uploaded file in bytes.</summary>
    public required long SizeBytes { get; init; }

    /// <summary>SHA-256 of the uploaded bytes, as 64 lowercase hexadecimal characters.</summary>
    public required string Sha256 { get; init; }

    /// <summary>The normalized text, ready to store in an NVARCHAR(MAX) column. Never longer than the configured maximum.</summary>
    public required string Text { get; init; }

    /// <summary>Length of <c>text</c> in UTF-16 code units, the unit SQL Server uses for NVARCHAR lengths.</summary>
    public required int CharCount { get; init; }

    /// <summary>True when the text was cut at the configured maximum length.</summary>
    public required bool Truncated { get; init; }

    /// <summary>Document properties read from the file.</summary>
    public required MetadataResponse Metadata { get; init; }

    /// <summary>The text per page, sheet or document body. Present only when <c>includeSegments=true</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SegmentResponse>? Segments { get; init; }

    /// <summary>Non-fatal observations, such as a mismatched file extension or truncation.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>Time spent handling the file, in milliseconds.</summary>
    public required long DurationMs { get; init; }
}

/// <summary>One ordered piece of the document.</summary>
public sealed class SegmentResponse
{
    /// <summary>What the segment represents: a whole document body, a page, a sheet or a slide.</summary>
    public required SegmentKind Kind { get; init; }

    /// <summary>1-based position: the page number, the sheet position, the slide number, or 1 for a single-body document.</summary>
    public required int Index { get; init; }

    /// <summary>The sheet name for a spreadsheet, the slide title for a presentation (null when the slide has none); null otherwise.</summary>
    public required string? Label { get; init; }

    /// <summary>The normalized text of this segment.</summary>
    public required string Text { get; init; }
}

/// <summary>Document properties. A value is null when the format or the file does not carry it.</summary>
public sealed class MetadataResponse
{
    /// <summary>The document title.</summary>
    public required string? Title { get; init; }

    /// <summary>The document author.</summary>
    public required string? Author { get; init; }

    /// <summary>When the document was created, in UTC.</summary>
    public required DateTime? CreatedUtc { get; init; }

    /// <summary>When the document was last modified, in UTC.</summary>
    public required DateTime? ModifiedUtc { get; init; }

    /// <summary>Number of pages, for paged formats.</summary>
    public required int? PageCount { get; init; }
}

/// <summary>A file format the service can read.</summary>
public sealed class FormatResponse
{
    /// <summary>Stable id of the document family, as returned in <c>format</c> by the extract endpoint (for example <c>word</c>). Not a file extension.</summary>
    public required string Format { get; init; }

    /// <summary>File extensions read by this format's extractor, lowercase with a leading dot.</summary>
    public required IReadOnlyList<string> Extensions { get; init; }
}

/// <summary>An RFC 9457 problem details object with a machine-readable <c>code</c>.</summary>
public sealed class ProblemResponse
{
    /// <summary>A URI reference identifying the problem type.</summary>
    public required string Type { get; init; }

    /// <summary>A short, human-readable summary of the problem type.</summary>
    public required string Title { get; init; }

    /// <summary>The HTTP status code.</summary>
    public required int Status { get; init; }

    /// <summary>A generic, human-readable explanation. Never contains exception details.</summary>
    public required string Detail { get; init; }

    /// <summary>Stable machine-readable error code.</summary>
    public required ErrorCode Code { get; init; }
}

/// <summary>Machine-readable error codes.</summary>
public enum ErrorCode
{
    /// <summary>No <c>file</c> part, more than one part, or an empty file.</summary>
    MissingFile,

    /// <summary>The upload is larger than the configured maximum.</summary>
    FileTooLarge,

    /// <summary>No extractor accepts the content.</summary>
    UnsupportedFileType,

    /// <summary>The file needs a password to open.</summary>
    PasswordProtected,

    /// <summary>The file cannot be parsed.</summary>
    CorruptFile,

    /// <summary>An uncompressed-size, page or archive-entry limit was exceeded.</summary>
    LimitExceeded,

    /// <summary>Extraction took longer than the configured timeout.</summary>
    ExtractionTimeout,

    /// <summary>The concurrency queue is full; retry later.</summary>
    Busy,

    /// <summary>An unexpected error.</summary>
    InternalError,
}

/// <summary>The result of a health probe.</summary>
public sealed class HealthResponse
{
    /// <summary>Whether the probe passed.</summary>
    public required HealthState Status { get; init; }
}

/// <summary>Health probe outcomes.</summary>
public enum HealthState
{
    /// <summary>The probe passed.</summary>
    Healthy,

    /// <summary>The probe failed.</summary>
    Unhealthy,
}
