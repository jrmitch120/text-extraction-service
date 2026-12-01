using System.Diagnostics.Metrics;
using System.IO.Compression;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TextExtraction.Core;
using TextExtraction.Tests.Fixtures;

namespace TextExtraction.Tests;

public sealed class RegistryTests
{
    /// <summary>A configurable stand-in extractor.</summary>
    private sealed class Fake(string id, DetectionMode mode, bool accepts, params string[] extensions) : ITextExtractor
    {
        public int Probes { get; private set; }

        public string FormatId => id;

        public IReadOnlyCollection<string> FileExtensions => extensions;

        public DetectionMode Detection => mode;

        public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct)
        {
            Probes++;
            return ValueTask.FromResult(accepts);
        }

        public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct) => throw new NotSupportedException();
    }

    private static ValueTask<ITextExtractor> Resolve(ExtractorRegistry registry, string? fileName, byte[]? content = null) =>
        registry.ResolveAsync(new MemoryStream(content ?? "some content"u8.ToArray()), fileName, CancellationToken.None);

    [Fact]
    public async Task Signature_extractors_hinted_by_the_extension_are_probed_first()
    {
        var first = new Fake("one", DetectionMode.Signature, accepts: true, ".one");
        var second = new Fake("two", DetectionMode.Signature, accepts: true, ".two");
        var registry = new ExtractorRegistry([first, second]);

        Assert.Same(second, await Resolve(registry, "file.TWO"));
        Assert.Equal(0, first.Probes);
        Assert.Same(first, await Resolve(registry, "file.other"));
        Assert.Same(first, await Resolve(registry, null));
    }

    [Fact]
    public async Task Content_wins_over_the_extension()
    {
        var signature = new Fake("sig", DetectionMode.Signature, accepts: true, ".sig");
        var byExtension = new Fake("ext", DetectionMode.Extension, accepts: true, ".txt");
        var registry = new ExtractorRegistry([byExtension, signature]);

        Assert.Same(signature, await Resolve(registry, "report.txt"));
        Assert.Equal(0, byExtension.Probes);
    }

    [Fact]
    public async Task Extension_pass_selects_by_file_name_and_confirms_by_content()
    {
        var signature = new Fake("sig", DetectionMode.Signature, accepts: false, ".sig");
        var plausible = new Fake("yes", DetectionMode.Extension, accepts: true, ".yes");
        var implausible = new Fake("no", DetectionMode.Extension, accepts: false, ".no");
        var registry = new ExtractorRegistry([signature, plausible, implausible]);

        Assert.Same(plausible, await Resolve(registry, "A.YES"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(async () => await Resolve(registry, "a.no"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(async () => await Resolve(registry, "a.unknown"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(async () => await Resolve(registry, "noextension"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(async () => await Resolve(registry, "trailingdot."));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(async () => await Resolve(registry, null));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(async () => await Resolve(registry, "  "));
    }

    [Theory]
    [InlineData("locked.docx", true)]
    [InlineData("locked.XLSX", true)]
    [InlineData("locked.xlsm", true)]
    [InlineData("locked.pptx", true)]
    [InlineData("locked.docm", true)]
    [InlineData("locked.dotx", true)]
    [InlineData("locked.xlsb", true)]
    [InlineData("locked.xltx", true)]
    [InlineData("locked.potx", true)]
    [InlineData("locked.PPSX", true)]
    [InlineData("legacy.ppt", false)]
    [InlineData("legacy.doc", false)]
    [InlineData("legacy.xls", false)]
    [InlineData("mystery.txt", false)]
    [InlineData(null, false)]
    public async Task Compound_files_are_password_protected_only_under_a_modern_office_extension(string? fileName, bool passwordProtected)
    {
        using var pipeline = new InProcessPipeline();
        var registry = pipeline.Get<IExtractorRegistry>();
        var stream = new MemoryStream(Samples.DocxPasswordProtected);

        if (passwordProtected)
        {
            await Assert.ThrowsAsync<PasswordProtectedException>(async () => await registry.ResolveAsync(stream, fileName, CancellationToken.None));
        }
        else
        {
            await Assert.ThrowsAsync<UnsupportedFileTypeException>(async () => await registry.ResolveAsync(stream, fileName, CancellationToken.None));
        }
    }

    [Theory]
    [InlineData("sales.xls")]
    [InlineData("sales.XLS")]
    [InlineData("misnamed.xlsx")]
    [InlineData("misnamed.doc")]
    [InlineData(null)]
    public async Task A_legacy_workbook_is_recognized_by_content_whatever_its_name(string? fileName)
    {
        using var pipeline = new InProcessPipeline();
        var registry = pipeline.Get<IExtractorRegistry>();
        var extractor = await registry.ResolveAsync(new MemoryStream(Samples.XlsNormal), fileName, CancellationToken.None);
        Assert.Equal("excel-legacy", extractor.FormatId);
    }

    [Fact]
    public void Duplicate_format_ids_are_rejected()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new ExtractorRegistry(
            [new Fake("same", DetectionMode.Signature, true, ".a"), new Fake("same", DetectionMode.Extension, true, ".b")]));
        Assert.Contains("'same'", ex.Message);
    }

    [Fact]
    public void Two_extension_mode_extractors_cannot_claim_one_extension()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new ExtractorRegistry(
            [new Fake("a", DetectionMode.Extension, true, ".log", ".txt"), new Fake("b", DetectionMode.Extension, true, ".TXT")]));
        Assert.Contains("'.txt'", ex.Message);

        // A signature-mode extractor may share an extension: there it is only a probe-order hint.
        _ = new ExtractorRegistry([new Fake("a", DetectionMode.Extension, true, ".txt"), new Fake("b", DetectionMode.Signature, true, ".txt")]);
    }

    [Fact]
    public void Default_registration_lists_the_built_in_formats_in_order()
    {
        using var pipeline = new InProcessPipeline();
        Assert.Equal(["pdf", "word", "excel", "excel-legacy", "powerpoint", "opendocument-text", "opendocument-spreadsheet", "opendocument-presentation", "html", "xml", "csv", "email", "text"], pipeline.Service.SupportedFormats.Select(f => f.FormatId));
        Assert.Equal([".docx", ".docm", ".dotx", ".dotm"], pipeline.Service.SupportedFormats[1].FileExtensions);
        Assert.Equal([".xlsx", ".xlsm", ".xlsb", ".xltx", ".xltm"], pipeline.Service.SupportedFormats[2].FileExtensions);
        Assert.Equal([".xls"], pipeline.Service.SupportedFormats[3].FileExtensions);
        Assert.Equal([".pptx", ".pptm", ".ppsx", ".ppsm", ".potx", ".potm"], pipeline.Service.SupportedFormats[4].FileExtensions);
        Assert.Equal([".odt", ".ott"], pipeline.Service.SupportedFormats[5].FileExtensions);
        Assert.Equal([".ods", ".ots"], pipeline.Service.SupportedFormats[6].FileExtensions);
        Assert.Equal([".odp", ".otp"], pipeline.Service.SupportedFormats[7].FileExtensions);
        Assert.Equal([".xml", ".svg"], pipeline.Service.SupportedFormats[9].FileExtensions);
        Assert.Equal([".csv", ".tsv"], pipeline.Service.SupportedFormats[10].FileExtensions);
        Assert.Equal([".eml"], pipeline.Service.SupportedFormats[11].FileExtensions);
        Assert.Contains(".json", pipeline.Service.SupportedFormats[12].FileExtensions);
    }
}

public sealed class ZipArchiveGuardTests
{
    private static readonly byte[] Archive = OfficeBuilder.Zip(
        ("a.txt", new byte[10_000]), ("b.txt", new byte[10_000]), ("c.bin", Samples.RandomBytes));

    private static LimitExceededException? Check(byte[] content, long maxBytes = long.MaxValue, int maxEntries = int.MaxValue, int maxRatio = int.MaxValue)
    {
        var stream = new MemoryStream(content) { Position = 3 };
        try
        {
            ZipArchiveGuard.EnsureWithinLimits(stream, maxBytes, maxEntries, maxRatio);
            return null;
        }
        catch (LimitExceededException ex)
        {
            return ex;
        }
        finally
        {
            Assert.Equal(3, stream.Position);
        }
    }

    [Fact]
    public void Accepts_an_archive_within_every_limit()
    {
        Assert.Null(Check(Archive, maxBytes: 24_096, maxEntries: 3, maxRatio: 10_000));
        Assert.Null(Check(Samples.DocxNormal, 1_073_741_824, 10_000, 200));
        Assert.Null(Check(Samples.XlsxNormal, 1_073_741_824, 10_000, 200));
    }

    [Fact]
    public void Rejects_too_many_entries() => Assert.Equal(LimitKind.ArchiveEntries, Check(Archive, maxEntries: 2)?.Limit);

    [Fact]
    public void Rejects_too_large_a_total_uncompressed_size() => Assert.Equal(LimitKind.UncompressedSize, Check(Archive, maxBytes: 24_095)?.Limit);

    [Fact]
    public void Rejects_an_entry_with_too_high_a_compression_ratio() => Assert.Equal(LimitKind.CompressionRatio, Check(Archive, maxRatio: 200)?.Limit);

    [Fact]
    public void Leaves_unreadable_archives_to_the_extractor()
    {
        Assert.Null(Check(Samples.DocxTruncated, 1, 1, 1));
        Assert.Null(Check(Samples.RandomBytes, 1, 1, 1));
    }

    [Fact]
    public void Recognizes_the_zip_signature()
    {
        Assert.True(ZipArchiveGuard.LooksLikeZip(new MemoryStream(Samples.DocxNormal)));
        Assert.True(ZipArchiveGuard.LooksLikeZip(new MemoryStream(Samples.DocxTruncated)));
        Assert.False(ZipArchiveGuard.LooksLikeZip(new MemoryStream(Samples.PdfNormal)));
        Assert.False(ZipArchiveGuard.LooksLikeZip(new MemoryStream([0x50, 0x4B])));
    }

    [Fact]
    public async Task Pipeline_rejects_a_zip_bomb_without_expanding_it()
    {
        using var pipeline = new InProcessPipeline();
        Assert.True(Samples.ZipBomb.Length < 100_000, "The fixture itself must be small.");

        // The guard reads only the archive directory: the 32 MB entry is never inflated, in memory or on disk.
        var ex = await Assert.ThrowsAsync<LimitExceededException>(() => pipeline.ExtractAsync(Samples.ZipBomb, "bomb.docx"));

        Assert.Equal(LimitKind.CompressionRatio, ex.Limit);
        Assert.Empty(pipeline.Temp.Files);
    }

    [Theory]
    [InlineData("Extraction:MaxArchiveEntries", "2", LimitKind.ArchiveEntries)]
    [InlineData("Extraction:MaxUncompressedBytes", "100", LimitKind.UncompressedSize)]
    public async Task Pipeline_applies_the_configured_archive_limits(string setting, string value, LimitKind expected)
    {
        using var pipeline = new InProcessPipeline(new() { [setting] = value });
        var ex = await Assert.ThrowsAsync<LimitExceededException>(() => pipeline.ExtractAsync(Samples.XlsxNormal, "sales.xlsx"));
        Assert.Equal(expected, ex.Limit);
    }
}

public sealed class PipelineTests
{
    /// <summary>A stream that counts how much of it was read.</summary>
    private sealed class CountingStream(long length) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - BytesRead);
            Array.Fill(buffer, (byte)'x', offset, n);
            BytesRead += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task Works_in_process_from_a_non_seekable_stream()
    {
        using var pipeline = new InProcessPipeline();
        var result = await pipeline.Service.ExtractAsync(new CountingStream(5000), "x.txt", CancellationToken.None);

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal(5000, result.SizeBytes);
        Assert.Equal(5000, result.Text.Length);
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Empty(pipeline.Temp.Files);
    }

    [Fact]
    public async Task Oversized_upload_is_rejected_while_streaming()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:MaxFileSizeBytes"] = "100000" });
        var upload = new CountingStream(1_000_000_000);

        var ex = await Assert.ThrowsAsync<LimitExceededException>(() => pipeline.Service.ExtractAsync(upload, "big.txt", CancellationToken.None));

        Assert.Equal(LimitKind.FileSize, ex.Limit);
        Assert.InRange(upload.BytesRead, 100_001, 500_000);
        Assert.Empty(pipeline.Temp.Files);
    }

    [Fact]
    public async Task Upload_of_exactly_the_limit_is_accepted()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:MaxFileSizeBytes"] = "1000" });
        Assert.Equal(1000, (await pipeline.Service.ExtractAsync(new CountingStream(1000), "ok.txt", CancellationToken.None)).SizeBytes);
    }

    [Theory]
    [InlineData("alpha beta gamma", 10, "alpha beta")]   // the limit falls on whitespace
    [InlineData("alpha beta gamma", 12, "alpha beta")]   // the limit falls inside a word
    [InlineData("alpha beta gamma", 16, "alpha beta gamma")]
    [InlineData("alpha\n\nbeta", 7, "alpha")]
    [InlineData("abcdefghij", 4, "abcd")]                // no whitespace to cut at
    public void Truncation_cuts_at_the_last_whitespace_within_the_limit(string text, int limit, string expected)
    {
        Assert.Equal(expected, TextExtractionService.Truncate(text, limit));
    }

    [Fact]
    public void Truncation_never_splits_a_surrogate_pair()
    {
        var text = "ab" + char.ConvertFromUtf32(0x1F600) + "cd";
        Assert.Equal("ab", TextExtractionService.Truncate(text, 3));
        Assert.Equal("ab" + char.ConvertFromUtf32(0x1F600), TextExtractionService.Truncate(text, 4));
    }

    [Fact]
    public async Task Text_over_the_limit_is_truncated_with_a_warning()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:MaxExtractedChars"] = "30" });
        var result = await pipeline.ExtractAsync(Samples.Markdown, "notes.md");

        Assert.True(result.Truncated);
        Assert.Equal("# Release notes\n\n* **Bold**", result.Text);
        Assert.Contains(result.Warnings, w => w.Contains("truncated"));

        using var roomy = new InProcessPipeline();
        Assert.False((await roomy.ExtractAsync(Samples.Markdown, "notes.md")).Truncated);
    }

    [Fact]
    public void Assembly_skips_empty_segments_and_prefixes_sheets_with_their_name()
    {
        Assert.Equal("one\n\nthree", TextExtractionService.Assemble(
        [
            new(SegmentKind.Page, 1, null, "one"), new(SegmentKind.Page, 2, null, string.Empty), new(SegmentKind.Page, 3, null, "three"),
        ]));
        Assert.Equal("First\na\tb\n\nThird\nc", TextExtractionService.Assemble(
        [
            new(SegmentKind.Sheet, 1, "First", "a\tb"), new(SegmentKind.Sheet, 2, "Blank", string.Empty), new(SegmentKind.Sheet, 3, "Third", "c"),
        ]));
    }

    [Fact]
    public async Task Wrong_extension_adds_a_warning_and_content_decides()
    {
        using var pipeline = new InProcessPipeline();

        var pdf = await pipeline.ExtractAsync(Samples.PdfNormal, "report.txt");
        Assert.Equal("pdf", pdf.FormatId);
        Assert.Contains(pdf.Warnings, w => w.Contains("'pdf'") && w.Contains(".txt"));

        var docx = await pipeline.ExtractAsync(Samples.DocxNormal, "report.pdf");
        Assert.Equal("word", docx.FormatId);
        Assert.Single(docx.Warnings);

        Assert.Empty((await pipeline.ExtractAsync(Samples.PdfNormal, "REPORT.PDF")).Warnings);
        Assert.Empty((await pipeline.ExtractAsync(Samples.PdfNormal, null)).Warnings);
    }

    [Fact]
    public async Task Unsupported_content_is_rejected()
    {
        using var pipeline = new InProcessPipeline();
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => pipeline.ExtractAsync(Samples.RandomBytes, "binary.txt"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => pipeline.ExtractAsync(Samples.TextUtf8, "README"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => pipeline.ExtractAsync(Samples.TextUtf8, null));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => pipeline.ExtractAsync(Samples.PlainZip, "archive.docx"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => pipeline.ExtractAsync(Samples.PlainZip, "archive.zip"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => pipeline.ExtractAsync(Samples.RandomBytes, "binary.xml"));
        Assert.Empty(pipeline.Temp.Files);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Extraction_past_the_timeout_fails_even_when_the_parser_ignores_cancellation(bool honorCancellation)
    {
        var control = new SlowExtractorControl { HonorCancellation = honorCancellation };
        using var pipeline = new InProcessPipeline(
            new() { ["Extraction:TimeoutSeconds"] = "1" },
            s => s.AddSingleton(control).AddTextExtractor<SlowTextExtractor>());

        var started = DateTime.UtcNow;
        await Assert.ThrowsAsync<ExtractionTimeoutException>(() => pipeline.ExtractAsync(SlowTextExtractor.SampleFile, "x.slow"));

        Assert.InRange((DateTime.UtcNow - started).TotalSeconds, 0.9, 10);
        Assert.Empty(pipeline.Temp.Files);
        control.Release.Set();
    }

    [Fact]
    public async Task Caller_cancellation_passes_through_and_cleans_up()
    {
        var control = new SlowExtractorControl();
        using var pipeline = new InProcessPipeline(configure: s => s.AddSingleton(control).AddTextExtractor<SlowTextExtractor>());
        using var cts = new CancellationTokenSource();

        var extraction = pipeline.ExtractAsync(SlowTextExtractor.SampleFile, "x.slow", cts.Token);
        await control.Started;
        Assert.Single(pipeline.Temp.Files);
        cts.Cancel();

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => extraction);
        Assert.Equal(cts.Token, ex.CancellationToken);
        Assert.Empty(pipeline.Temp.Files);
    }

    [Fact]
    public async Task Concurrency_limit_queues_then_rejects_as_busy()
    {
        var control = new SlowExtractorControl();
        using var pipeline = new InProcessPipeline(
            new() { ["Extraction:MaxConcurrentExtractions"] = "1", ["Extraction:MaxQueuedExtractions"] = "1" },
            s => s.AddSingleton(control).AddTextExtractor<SlowTextExtractor>());

        var running = pipeline.ExtractAsync(SlowTextExtractor.SampleFile, "one.slow");
        await control.Started;
        var queued = pipeline.ExtractAsync(Samples.TextUtf8, "two.txt");
        await Task.Delay(200);
        Assert.False(queued.IsCompleted);

        await Assert.ThrowsAsync<ServiceBusyException>(() => pipeline.ExtractAsync(Samples.TextUtf8, "three.txt"));

        control.Release.Set();
        Assert.Equal("slow text", (await running).Text);
        Assert.Equal(ExtractionStatus.Succeeded, (await queued).Status);
        Assert.Equal(ExtractionStatus.Succeeded, (await pipeline.ExtractAsync(Samples.TextUtf8, "four.txt")).Status);
        Assert.Empty(pipeline.Temp.Files);
    }

    [Fact]
    public async Task Logs_one_line_per_extraction_and_never_the_text()
    {
        var log = new CapturingLoggerProvider();
        using var pipeline = new InProcessPipeline(configure: s => s.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(log)));

        var result = await pipeline.ExtractAsync(Samples.TextUtf8, "notes\r\nforged line.txt");
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => pipeline.ExtractAsync(Samples.RandomBytes, "binary.bin"));

        Assert.Equal(2, log.Lines.Count);
        Assert.Contains("format=text", log.Lines[0]);
        Assert.Contains("outcome=succeeded", log.Lines[0]);
        Assert.Contains($"sizeBytes={Samples.TextUtf8.Length}", log.Lines[0]);
        Assert.Contains($"charCount={result.Text.Length}", log.Lines[0]);
        Assert.Contains("segmentCount=1", log.Lines[0]);
        Assert.Contains("durationMs=", log.Lines[0]);
        Assert.Contains("sha256=" + Convert.ToHexStringLower(result.Sha256), log.Lines[0]);
        Assert.Contains("correlationId=", log.Lines[0]);
        Assert.Contains("fileName=notes__forged line.txt", log.Lines[0]);
        Assert.Contains("outcome=unsupported_file_type", log.Lines[1]);
        Assert.All(log.Lines, line => Assert.DoesNotContain("accents", line));
    }

    [Fact]
    public async Task Publishes_metrics_under_the_TextExtraction_meter()
    {
        using var pipeline = new InProcessPipeline();
        _ = pipeline.Service;
        var seen = new List<(string Instrument, double Value, string Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "TextExtraction")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
            where T : struct
        {
            var text = string.Join(",", tags.ToArray().Select(t => $"{t.Key}={t.Value}"));
            lock (seen)
            {
                seen.Add((instrument.Name, Convert.ToDouble(value), text));
            }
        }

        listener.SetMeasurementEventCallback<long>(Record);
        listener.SetMeasurementEventCallback<double>(Record);
        listener.SetMeasurementEventCallback<int>(Record);
        listener.Start();

        await pipeline.ExtractAsync(Samples.Markdown, "metrics-probe.md");
        listener.RecordObservableInstruments();

        // Other tests share the meter name, so look for this test's own measurement.
        Assert.Contains(seen, m => m is { Instrument: "textextraction.extractions", Value: 1, Tags: "format=text,outcome=succeeded" });
        Assert.Contains(seen, m => m is { Instrument: "textextraction.duration", Tags: "format=text" });
        Assert.Contains(seen, m => m.Instrument == "textextraction.file_size" && m.Value == Samples.Markdown.Length);
        Assert.Contains(seen, m => m.Instrument == "textextraction.in_progress");
    }

    [Theory]
    [InlineData("Extraction:MaxFileSizeBytes", "0")]
    [InlineData("Extraction:TimeoutSeconds", "0")]
    [InlineData("Extraction:MaxConcurrentExtractions", "0")]
    [InlineData("Extraction:MaxQueuedExtractions", "-1")]
    [InlineData("Extraction:MaxExtractedChars", "0")]
    [InlineData("Extraction:MaxPages", "0")]
    [InlineData("Extraction:MaxUncompressedBytes", "0")]
    [InlineData("Extraction:MaxArchiveEntries", "0")]
    [InlineData("Extraction:MaxCompressionRatio", "0")]
    [InlineData("Extraction:Pdf:MinCharsPerPage", "-1")]
    public void Invalid_configuration_stops_startup_with_a_message_naming_the_setting(string setting, string value)
    {
        using var api = new ApiHost(new() { [setting] = value });
        var ex = Assert.ThrowsAny<Exception>(() => api.CreateClient());
        var validation = Assert.IsType<OptionsValidationException>(ex.GetBaseException());
        Assert.Contains(setting, validation.Message);
    }

    [Fact]
    public void Defaults_match_the_specification()
    {
        var options = new TextExtractionOptions();
        Assert.Equal(104_857_600, options.MaxFileSizeBytes);
        Assert.Equal(120, options.TimeoutSeconds);
        Assert.Equal(Environment.ProcessorCount, options.MaxConcurrentExtractions);
        Assert.Equal(100, options.MaxQueuedExtractions);
        Assert.Equal(20_000_000, options.MaxExtractedChars);
        Assert.Equal(5000, options.MaxPages);
        Assert.Equal(1_073_741_824, options.MaxUncompressedBytes);
        Assert.Equal(10_000, options.MaxArchiveEntries);
        Assert.Equal(200, options.MaxCompressionRatio);
        Assert.Equal(Path.GetTempPath(), options.ResolveTempDirectory());
    }
}
