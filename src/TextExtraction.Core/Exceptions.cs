namespace TextExtraction.Core;

/// <summary>Base of every expected extraction failure. <see cref="Code"/> is stable and safe to return to callers.</summary>
public abstract class TextExtractionException(string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
}

public sealed class UnsupportedFileTypeException(string message = "No extractor accepts this content.", Exception? innerException = null)
    : TextExtractionException("unsupported_file_type", message, innerException);

public sealed class PasswordProtectedException(string message = "The file needs a password to open.", Exception? innerException = null)
    : TextExtractionException("password_protected", message, innerException);

public sealed class CorruptFileException(string message = "The file cannot be parsed.", Exception? innerException = null)
    : TextExtractionException("corrupt_file", message, innerException);

/// <summary>Which limit a <see cref="LimitExceededException"/> refers to.</summary>
public enum LimitKind { FileSize, UncompressedSize, ArchiveEntries, CompressionRatio, Pages }

public sealed class LimitExceededException(LimitKind limit, string message, Exception? innerException = null)
    : TextExtractionException("limit_exceeded", message, innerException)
{
    public LimitKind Limit { get; } = limit;
}

public sealed class ExtractionTimeoutException(string message = "Extraction exceeded the timeout.", Exception? innerException = null)
    : TextExtractionException("extraction_timeout", message, innerException);

/// <summary>Raised when every extraction slot is taken and the wait queue is full.</summary>
public sealed class ServiceBusyException(string message = "The extraction queue is full.", Exception? innerException = null)
    : TextExtractionException("busy", message, innerException);
