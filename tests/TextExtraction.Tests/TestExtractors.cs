using System.Text;
using TextExtraction.Core;

namespace TextExtraction.Tests;

/// <summary>
/// A throwaway extractor for a made-up format: files that start with "NOTE1\n". It lives only in
/// the test project, which is the proof that a new format needs one class and one registration line.
/// </summary>
internal sealed class NoteTextExtractor : ITextExtractor
{
    private static readonly byte[] Signature = "NOTE1\n"u8.ToArray();

    public string FormatId => "note";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".note"];

    public DetectionMode Detection => DetectionMode.Signature;

    public static byte[] Sample(string text) => [.. Signature, .. Encoding.UTF8.GetBytes(text)];

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct)
    {
        var position = content.Position;
        content.Position = 0;
        var head = new byte[Signature.Length];
        var read = content.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        content.Position = position;
        return ValueTask.FromResult(read == head.Length && head.AsSpan().SequenceEqual(Signature));
    }

    public async Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        content.Position = Signature.Length;
        using var reader = new StreamReader(content, Encoding.UTF8, leaveOpen: true);
        var text = await reader.ReadToEndAsync(ct);
        return new RawExtraction([new TextSegment(SegmentKind.Document, 1, null, text)], DocumentMetadata.None, []);
    }
}

/// <summary>Lets a test hold an extraction open, and decide whether it reacts to cancellation.</summary>
internal sealed class SlowExtractorControl
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When false the extractor blocks its thread and ignores the token, like a stuck parser.</summary>
    public bool HonorCancellation { get; init; } = true;

    public ManualResetEventSlim Release { get; } = new(false);

    public Task Started => _started.Task;

    public int Finished;

    public void SignalStarted() => _started.TrySetResult();
}

/// <summary>Files starting with "SLOW!" never finish extracting until the test lets them.</summary>
internal sealed class SlowTextExtractor(SlowExtractorControl control) : ITextExtractor
{
    public static readonly byte[] SampleFile = "SLOW! take your time"u8.ToArray();

    public string FormatId => "slow";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".slow"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct)
    {
        var position = content.Position;
        content.Position = 0;
        var head = new byte[5];
        var read = content.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        content.Position = position;
        return ValueTask.FromResult(read == 5 && head.AsSpan().SequenceEqual("SLOW!"u8));
    }

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        control.SignalStarted();
        try
        {
            if (control.HonorCancellation)
            {
                control.Release.Wait(ct);
            }
            else
            {
                control.Release.Wait(CancellationToken.None);
            }
        }
        finally
        {
            Interlocked.Increment(ref control.Finished);
        }

        return Task.FromResult(new RawExtraction([new TextSegment(SegmentKind.Document, 1, null, "slow text")], DocumentMetadata.None, []));
    }
}

/// <summary>Claims the same format id as the PDF extractor, to prove duplicates fail at startup.</summary>
internal sealed class DuplicatePdfExtractor : ITextExtractor
{
    public string FormatId => "pdf";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".pdf2"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) => ValueTask.FromResult(false);

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct) => throw new NotSupportedException();
}

/// <summary>An extension-mode extractor that also claims ".txt".</summary>
internal sealed class DuplicateTxtExtractor : ITextExtractor
{
    public string FormatId => "othertext";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".log", ".txt"];

    public DetectionMode Detection => DetectionMode.Extension;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) => ValueTask.FromResult(true);

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct) => throw new NotSupportedException();
}

/// <summary>Files starting with "BOOM!" make the extractor fail in a way the pipeline does not expect.</summary>
internal sealed class ThrowingTextExtractor : ITextExtractor
{
    public const string SensitiveDetail = "sensitive-internal-detail";

    public static readonly byte[] SampleFile = "BOOM! goes the parser"u8.ToArray();

    public string FormatId => "boom";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".boom"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct)
    {
        var position = content.Position;
        content.Position = 0;
        var head = new byte[5];
        var read = content.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        content.Position = position;
        return ValueTask.FromResult(read == 5 && head.AsSpan().SequenceEqual("BOOM!"u8));
    }

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct) =>
        throw new InvalidOperationException(SensitiveDetail);
}
