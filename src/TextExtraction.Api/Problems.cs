using System.Text.Json;
using TextExtraction.Core;

namespace TextExtraction.Api;

/// <summary>Builds the error responses. Callers get the code and a generic message; details stay in the logs.</summary>
internal static class Problems
{
    public const string ContentType = "application/problem+json";
    public const int RetryAfterSeconds = 5;

    public static IResult For(TextExtractionException exception) => exception switch
    {
        LimitExceededException { Limit: LimitKind.FileSize } => Create(ErrorCode.FileTooLarge),
        LimitExceededException => Create(ErrorCode.LimitExceeded),
        UnsupportedFileTypeException => Create(ErrorCode.UnsupportedFileType),
        PasswordProtectedException => Create(ErrorCode.PasswordProtected),
        CorruptFileException => Create(ErrorCode.CorruptFile),
        ExtractionTimeoutException => Create(ErrorCode.ExtractionTimeout),
        ServiceBusyException => Create(ErrorCode.Busy),
        _ => Create(ErrorCode.InternalError),
    };

    public static IResult Create(ErrorCode code)
    {
        var (status, title, detail) = code switch
        {
            ErrorCode.MissingFile => (StatusCodes.Status400BadRequest, "Missing file",
                "The request must be multipart/form-data with exactly one non-empty part named 'file'."),
            ErrorCode.FileTooLarge => (StatusCodes.Status413PayloadTooLarge, "File too large",
                "The upload exceeds the maximum file size."),
            ErrorCode.UnsupportedFileType => (StatusCodes.Status415UnsupportedMediaType, "Unsupported file type",
                "No extractor accepts this content."),
            ErrorCode.PasswordProtected => (StatusCodes.Status422UnprocessableEntity, "Password protected",
                "The file needs a password to open."),
            ErrorCode.CorruptFile => (StatusCodes.Status422UnprocessableEntity, "Corrupt file",
                "The file cannot be parsed."),
            ErrorCode.LimitExceeded => (StatusCodes.Status422UnprocessableEntity, "Limit exceeded",
                "The file exceeds an uncompressed-size, page or archive-entry limit."),
            ErrorCode.ExtractionTimeout => (StatusCodes.Status422UnprocessableEntity, "Extraction timeout",
                "Extraction exceeded the timeout."),
            ErrorCode.Busy => (StatusCodes.Status503ServiceUnavailable, "Busy",
                "The service is at capacity. Retry later."),
            _ => (StatusCodes.Status500InternalServerError, "Internal error",
                "An unexpected error occurred."),
        };

        var problem = new ProblemResponse
        {
            Type = $"urn:text-extraction:error:{JsonNamingPolicy.SnakeCaseLower.ConvertName(code.ToString())}",
            Title = title,
            Status = status,
            Detail = detail,
            Code = code,
        };
        var result = Results.Json(problem, statusCode: status, contentType: ContentType);
        return code == ErrorCode.Busy ? new RetryAfterResult(result) : result;
    }

    private sealed class RetryAfterResult(IResult inner) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(httpContext);
        }
    }
}
