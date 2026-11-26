using System.Text;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>Plain text, Markdown and other text-based files (logs, JSON, YAML, configuration), returned as decoded, so every file can go through one pipeline.</summary>
public sealed class PlainTextExtractor : ITextExtractor
{
    private const int CharsPerRead = 32 * 1024;

    public string FormatId => "text";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".txt", ".md", ".markdown", ".rst", ".log", ".json", ".jsonl", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf"];

    public DetectionMode Detection => DetectionMode.Extension;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(ContentProbe.LooksLikeText(content));

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContentProbe.EnsureCodePages();
        var warnings = new List<string>();
        string text;
        bool limitReached;

        if (ContentProbe.DetectBom(ContentProbe.ReadHead(content, 4)) is { } bomEncoding)
        {
            (text, limitReached) = Decode(content, bomEncoding, options, ct);
        }
        else
        {
            try
            {
                (text, limitReached) = Decode(content, new UTF8Encoding(false, throwOnInvalidBytes: true), options, ct);
            }
            catch (DecoderFallbackException)
            {
                (text, limitReached) = Decode(content, Encoding.GetEncoding(1252), options, ct);
                warnings.Add("The file is not valid UTF-8 and has no byte order mark, so it was decoded as Windows-1252.");
            }
        }

        if (limitReached)
        {
            warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
        }

        return Task.FromResult(new RawExtraction(
            [new TextSegment(SegmentKind.Document, 1, null, text)], DocumentMetadata.None, warnings));
    }

    private static (string Text, bool LimitReached) Decode(Stream content, Encoding encoding, ExtractionOptions options, CancellationToken ct)
    {
        content.Position = 0;

        // StreamReader skips the byte order mark that matches the encoding.
        using var reader = new StreamReader(content, encoding, detectEncodingFromByteOrderMarks: false, bufferSize: CharsPerRead, leaveOpen: true);
        var sb = new StringBuilder();
        var buffer = new char[CharsPerRead];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            sb.Append(buffer, 0, read);
            if (sb.Length > options.MaxExtractedChars)
            {
                return (sb.ToString(), reader.Peek() >= 0);
            }
        }

        return (sb.ToString(), false);
    }
}
