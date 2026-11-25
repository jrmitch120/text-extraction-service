using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace TextExtraction.Core;

internal sealed class TextExtractionService : ITextExtractionService, IDisposable
{
    private const string TempFilePrefix = "textextract-";

    private readonly IExtractorRegistry _registry;
    private readonly ITextNormalizer _normalizer;
    private readonly TextExtractionOptions _options;
    private readonly ExtractionMetrics _metrics;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _slots;
    private int _queued;

    public TextExtractionService(
        IExtractorRegistry registry,
        ITextNormalizer normalizer,
        IOptions<TextExtractionOptions> options,
        ExtractionMetrics metrics,
        ILogger<TextExtractionService>? logger = null)
    {
        _registry = registry;
        _normalizer = normalizer;
        _options = options.Value;
        _metrics = metrics;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _slots = new SemaphoreSlim(_options.MaxConcurrentExtractions, _options.MaxConcurrentExtractions);
        SupportedFormats = registry.Extractors
            .Select(e => new SupportedFormat(e.FormatId, e.FileExtensions.ToArray()))
            .ToArray();
    }

    public IReadOnlyList<SupportedFormat> SupportedFormats { get; }

    public async Task<ExtractionResult> ExtractAsync(Stream content, string? fileName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);

        var stopwatch = Stopwatch.StartNew();
        var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var formatId = "unknown";
        long sizeBytes = 0;
        byte[] sha256 = [];
        var tempDirectory = _options.ResolveTempDirectory();
        var tempPath = Path.Combine(tempDirectory, TempFilePrefix + Guid.NewGuid().ToString("N") + ".tmp");
        FileStream? writeStream = null;
        FileStream? readStream = null;

        try
        {
            // 1. Buffer: copy to a seekable temp file, enforcing the size limit and hashing on the way.
            Directory.CreateDirectory(tempDirectory);
            writeStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.Read | FileShare.Delete, bufferSize: 0, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            (sizeBytes, sha256) = await BufferAsync(content, writeStream, ct).ConfigureAwait(false);

            // Extractors get their own read-only handle; the write handle stays open so delete-on-close holds.
            readStream = new FileStream(tempPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, FileOptions.None);

            // ZIP bomb check, before any extractor opens the archive.
            if (ZipArchiveGuard.LooksLikeZip(readStream))
            {
                ZipArchiveGuard.EnsureWithinLimits(readStream,
                    _options.MaxUncompressedBytes, _options.MaxArchiveEntries, _options.MaxCompressionRatio);
            }

            // 2. Detect.
            var extractor = await _registry.ResolveAsync(readStream, fileName, ct).ConfigureAwait(false);
            formatId = extractor.FormatId;
            var warnings = new List<string>();
            var extension = ExtractorRegistry.GetExtension(fileName);
            if (extension is not null && !ExtractorRegistry.Claims(extractor, extension))
            {
                warnings.Add($"The content was identified as '{extractor.FormatId}', which does not match the file extension '{Printable(extension)}'.");
            }

            // 3. Extract, under the timeout and the concurrency limit.
            readStream.Position = 0;
            var raw = await RunExtractorAsync(extractor, readStream, ct).ConfigureAwait(false);
            warnings.AddRange(raw.Warnings);
            if (raw.Segments.Count(s => s.Kind == SegmentKind.Page) > _options.MaxPages)
            {
                throw new LimitExceededException(LimitKind.Pages, $"The document has more than {_options.MaxPages} pages.");
            }

            // 4. Normalize.
            var segments = raw.Segments
                .Select(s => s with
                {
                    Label = s.Label is null ? null : _normalizer.Normalize(s.Label),
                    Text = _normalizer.Normalize(s.Text),
                })
                .ToArray();

            // 5. Assemble.
            var text = Assemble(segments);
            var truncated = false;
            if (text.Length > _options.MaxExtractedChars)
            {
                text = Truncate(text, _options.MaxExtractedChars);
                truncated = true;
                warnings.Add($"The text was truncated to the limit of {_options.MaxExtractedChars} characters.");
            }

            var status = raw.LikelyNeedsOcr ? ExtractionStatus.NeedsOcr
                : text.Length == 0 ? ExtractionStatus.Empty
                : ExtractionStatus.Succeeded;

            var result = new ExtractionResult(status, formatId, fileName, sizeBytes, sha256, text, truncated,
                segments, raw.Metadata, warnings, stopwatch.Elapsed);
            Complete(formatId, SnakeCase(status.ToString()), result.Duration, sizeBytes, sha256, text.Length, segments.Length,
                fileName, correlationId, error: null);
            return result;
        }
        catch (TextExtractionException ex)
        {
            Complete(formatId, ex.Code, stopwatch.Elapsed, sizeBytes, sha256, 0, 0, fileName, correlationId, ex);
            throw;
        }
        catch (OperationCanceledException)
        {
            Complete(formatId, "cancelled", stopwatch.Elapsed, sizeBytes, sha256, 0, 0, fileName, correlationId, error: null);
            throw;
        }
        catch (Exception ex)
        {
            Complete(formatId, "internal_error", stopwatch.Elapsed, sizeBytes, sha256, 0, 0, fileName, correlationId, ex);
            throw;
        }
        finally
        {
            // 7. Clean up, on success and on failure. Delete-on-close is the backstop.
            if (readStream is not null)
            {
                await readStream.DisposeAsync().ConfigureAwait(false);
            }

            if (writeStream is not null)
            {
                await writeStream.DisposeAsync().ConfigureAwait(false);
            }

            TryDelete(tempPath);
        }
    }

    public void Dispose() => _slots.Dispose();

    private async Task<(long SizeBytes, byte[] Sha256)> BufferAsync(Stream content, FileStream destination, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = await content.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > _options.MaxFileSizeBytes)
                {
                    throw new LimitExceededException(LimitKind.FileSize,
                        $"The file is larger than the limit of {_options.MaxFileSizeBytes} bytes.");
                }

                hash.AppendData(buffer, 0, read);
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            await destination.FlushAsync(ct).ConfigureAwait(false);
            return (total, hash.GetHashAndReset());
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<RawExtraction> RunExtractorAsync(ITextExtractor extractor, Stream content, CancellationToken ct)
    {
        await AcquireSlotAsync(ct).ConfigureAwait(false);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        var token = timeout.Token;
        var extractionOptions = new ExtractionOptions(_options.MaxExtractedChars, _options.MaxPages);

        _metrics.ExtractionStarted();
        Task<RawExtraction> work;
        try
        {
            work = Task.Run(() => extractor.ExtractAsync(content, extractionOptions, token), CancellationToken.None);
        }
        catch
        {
            _metrics.ExtractionFinished();
            _slots.Release();
            throw;
        }

        // The slot is held until the worker really ends. A parser stuck inside a synchronous call
        // cannot be interrupted, so after a timeout its thread is abandoned but still counts
        // against the concurrency limit until it returns.
        _ = work.ContinueWith(t =>
        {
            _ = t.Exception;
            _metrics.ExtractionFinished();
            _slots.Release();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        try
        {
            return await work.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested)
        {
            throw new ExtractionTimeoutException(innerException: ex);
        }
    }

    private async Task AcquireSlotAsync(CancellationToken ct)
    {
        if (_slots.Wait(0, CancellationToken.None))
        {
            return;
        }

        if (Interlocked.Increment(ref _queued) > _options.MaxQueuedExtractions)
        {
            Interlocked.Decrement(ref _queued);
            throw new ServiceBusyException();
        }

        try
        {
            await _slots.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _queued);
        }
    }

    /// <summary>
    /// Joins the non-empty segments with a blank line. A sheet is preceded by a line holding its name.
    /// Empty segments add nothing, so the assembled text stays in normalized form.
    /// </summary>
    internal static string Assemble(IReadOnlyList<TextSegment> segments)
    {
        var sb = new StringBuilder();
        foreach (var segment in segments)
        {
            if (segment.Text.Length == 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append("\n\n");
            }

            if (segment.Kind == SegmentKind.Sheet && !string.IsNullOrEmpty(segment.Label))
            {
                sb.Append(segment.Label).Append('\n');
            }

            sb.Append(segment.Text);
        }

        return sb.ToString();
    }

    /// <summary>Cuts at the last whitespace at or before the limit, never inside a surrogate pair.</summary>
    internal static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        var cut = maxChars;
        if (!char.IsWhiteSpace(text[cut]))
        {
            var lastWhitespace = text.AsSpan(0, maxChars).LastIndexOfAny(' ', '\t', '\n');
            if (lastWhitespace > 0)
            {
                cut = lastWhitespace;
            }
            else if (char.IsHighSurrogate(text[cut - 1]))
            {
                cut--;
            }
        }

        return text[..cut].TrimEnd(' ', '\t', '\n');
    }

    private void Complete(string format, string outcome, TimeSpan duration, long sizeBytes, byte[] sha256,
        int charCount, int segmentCount, string? fileName, string correlationId, Exception? error)
    {
        _metrics.Record(format, outcome, sizeBytes, duration);

        // One line per extraction. Never the text or the file contents; the file name is untrusted.
        _logger.Log(
            error is null or TextExtractionException ? LogLevel.Information : LogLevel.Error,
            error,
            "Extraction finished: format={Format} outcome={Outcome} sizeBytes={SizeBytes} charCount={CharCount} segmentCount={SegmentCount} durationMs={DurationMs} sha256={Sha256} correlationId={CorrelationId} fileName={FileName}",
            format, outcome, sizeBytes, charCount, segmentCount, (long)duration.TotalMilliseconds,
            Convert.ToHexStringLower(sha256), correlationId, Printable(fileName));
    }

    private static string SnakeCase(string value) => JsonNamingPolicy.SnakeCaseLower.ConvertName(value);

    /// <summary>Makes an untrusted string safe for a log line or a warning: no control characters, bounded length.</summary>
    private static string Printable(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var span = value.AsSpan(0, Math.Min(value.Length, 256));
        return string.Create(span.Length, span.ToString(), static (destination, source) =>
        {
            for (var i = 0; i < destination.Length; i++)
            {
                destination[i] = char.IsControl(source[i]) ? '_' : source[i];
            }
        });
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete a temporary file.");
        }
    }
}
