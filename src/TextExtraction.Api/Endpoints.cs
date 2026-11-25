using System.ComponentModel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using TextExtraction.Core;

namespace TextExtraction.Api;

internal static class Endpoints
{
    public const string ExtractOperationId = "extractText";
    private const string FilePartName = "file";

    public static void MapTextExtractionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/extract", ExtractAsync)
            .WithName(ExtractOperationId)
            .WithSummary("Extract the text of a file")
            .WithDescription("Accepts one file as multipart/form-data and returns its full text, normalized and ready to store in a SQL Server full-text indexed column. Nothing is kept on the server.")
            .WithTags("Extraction")
            .Produces<ExtractResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapGet("/v1/formats", (ITextExtractionService service) =>
                service.SupportedFormats.Select(f => new FormatResponse { Format = f.FormatId, Extensions = f.FileExtensions }))
            .WithName("listFormats")
            .WithSummary("List the supported file formats")
            .WithDescription("Read from the extractor registry at runtime, so it always reflects what this instance can extract.")
            .WithTags("Extraction")
            .Produces<IEnumerable<FormatResponse>>()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        app.MapGet("/health/live", () => new HealthResponse { Status = HealthState.Healthy })
            .WithName("getLiveness")
            .WithSummary("Liveness probe: the process is up")
            .WithTags("Health")
            .Produces<HealthResponse>()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        app.MapGet("/health/ready", (IExtractorRegistry registry, IOptions<TextExtractionOptions> options) =>
                IsReady(registry, options.Value)
                    ? Results.Ok(new HealthResponse { Status = HealthState.Healthy })
                    : Results.Json(new HealthResponse { Status = HealthState.Unhealthy }, statusCode: StatusCodes.Status503ServiceUnavailable))
            .WithName("getReadiness")
            .WithSummary("Readiness probe: the service can accept work")
            .WithDescription("Passes when the temp directory is writable and at least one extractor is registered.")
            .WithTags("Health")
            .Produces<HealthResponse>()
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static RouteHandlerBuilder ProducesProblem(this RouteHandlerBuilder builder, int statusCode) =>
        builder.Produces<ProblemResponse>(statusCode, Problems.ContentType);

    private static async Task<IResult> ExtractAsync(
        HttpContext context,
        ITextExtractionService service,
        [FromQuery, Description("When true, the response also carries the text of each page, sheet or document body in `segments`.")]
        bool includeSegments = false)
    {
        var request = context.Request;
        var ct = context.RequestAborted;
        try
        {
            if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
                || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
                || HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 } boundary)
            {
                return Problems.Create(ErrorCode.MissingFile);
            }

            // The upload is read as a stream, straight into the pipeline's temp file: no form buffering.
            var reader = new MultipartReader(boundary, request.Body);
            var section = await ReadSectionAsync(reader, ct);
            if (section is null
                || !ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                || !disposition.DispositionType.Equals("form-data")
                || HeaderUtilities.RemoveQuotes(disposition.Name).Value != FilePartName)
            {
                return Problems.Create(ErrorCode.MissingFile);
            }

            var upload = new PrefixedStream(ReadOnlyMemory<byte>.Empty, section.Body);
            var firstBytes = new byte[4096];
            var read = await upload.ReadAsync(firstBytes, ct);
            if (read == 0)
            {
                return Problems.Create(ErrorCode.MissingFile);
            }

            var result = await service.ExtractAsync(
                new PrefixedStream(firstBytes.AsMemory(0, read), section.Body), GetFileName(disposition), ct);

            if (await ReadSectionAsync(reader, ct) is not null)
            {
                return Problems.Create(ErrorCode.MissingFile);
            }

            return Results.Ok(ToResponse(result, includeSegments));
        }
        catch (TextExtractionException ex)
        {
            return Problems.For(ex);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Problems.Create(ErrorCode.FileTooLarge);
        }
        catch (Exception ex) when (ex is InvalidDataException or BadHttpRequestException)
        {
            // Malformed multipart body.
            return Problems.Create(ErrorCode.MissingFile);
        }
    }

    private static async Task<MultipartSection?> ReadSectionAsync(MultipartReader reader, CancellationToken ct)
    {
        try
        {
            return await reader.ReadNextSectionAsync(ct);
        }
        catch (IOException ex) when (ex is not BadHttpRequestException && !ct.IsCancellationRequested)
        {
            throw new BadHttpRequestException("The multipart body is malformed.", StatusCodes.Status400BadRequest, ex);
        }
    }

    private static string? GetFileName(ContentDispositionHeaderValue disposition)
    {
        var raw = disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName;
        var name = HeaderUtilities.RemoveQuotes(raw).Value;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        // Keep only the last path segment, whichever separator the client used.
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        return name.Length == 0 ? null : name;
    }

    private static ExtractResponse ToResponse(ExtractionResult result, bool includeSegments) => new()
    {
        Status = result.Status,
        Format = result.FormatId,
        FileName = result.FileName,
        SizeBytes = result.SizeBytes,
        Sha256 = Convert.ToHexStringLower(result.Sha256),
        Text = result.Text,
        CharCount = result.Text.Length,
        Truncated = result.Truncated,
        Metadata = new MetadataResponse
        {
            Title = result.Metadata.Title,
            Author = result.Metadata.Author,
            CreatedUtc = result.Metadata.CreatedUtc?.UtcDateTime,
            ModifiedUtc = result.Metadata.ModifiedUtc?.UtcDateTime,
            PageCount = result.Metadata.PageCount,
        },
        Segments = includeSegments
            ? result.Segments.Select(s => new SegmentResponse { Kind = s.Kind, Index = s.Index, Label = s.Label, Text = s.Text }).ToArray()
            : null,
        Warnings = result.Warnings,
        DurationMs = (long)result.Duration.TotalMilliseconds,
    };

    private static bool IsReady(IExtractorRegistry registry, TextExtractionOptions options)
    {
        if (registry.Extractors.Count == 0)
        {
            return false;
        }

        try
        {
            var directory = options.ResolveTempDirectory();
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, "textextract-ready-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}
