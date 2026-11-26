using System.Text;
using System.Xml;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>XML (and SVG) text and CDATA nodes, one per line. DTDs are skipped and nothing external is resolved.</summary>
public sealed class XmlTextExtractor(IOptions<XmlExtractorOptions> options) : ITextExtractor
{
    private const int ProbeBytes = 4096;
    private const string Svg = "http://www.w3.org/2000/svg";
    private const int NodesPerCancellationCheck = 512;
    private readonly bool _includeAttributeValues = options.Value.IncludeAttributeValues;

    public string FormatId => "xml";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".xml", ".svg"];

    public DetectionMode Detection => DetectionMode.Extension;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct)
    {
        ReadOnlySpan<byte> head = ContentProbe.ReadHead(content, ProbeBytes);
        if (ContentProbe.DetectBom(head) is { } bom)
        {
            head = head[bom.Preamble.Length..];
        }

        // Null bytes are skipped so UTF-16 and UTF-32 content is judged by its first real character.
        foreach (var b in head)
        {
            if (b is 0x00 or 0x20 or 0x09 or 0x0A or 0x0D)
            {
                continue;
            }

            return ValueTask.FromResult(b == (byte)'<');
        }

        return ValueTask.FromResult(false);
    }

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContentProbe.EnsureCodePages();
        try
        {
            return Task.FromResult(Extract(content, options, ct));
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            // Includes a reference to an entity declared in the (skipped) DTD: it is undefined here.
            throw new CorruptFileException(innerException: ex);
        }
    }

    private RawExtraction Extract(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            CloseInput = false,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };

        var sb = new StringBuilder();
        var warnings = new List<string>();
        var nodes = 0;
        content.Position = 0;
        using var reader = XmlReader.Create(content, settings);
        while (reader.Read())
        {
            if (++nodes % NodesPerCancellationCheck == 0)
            {
                ct.ThrowIfCancellationRequested();
            }

            switch (reader.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.CDATA:
                    AppendLine(sb, reader.Value);
                    break;
                case XmlNodeType.Element when reader.NamespaceURI == Svg && reader.LocalName is "script" or "style":
                    // Code and style rules in a drawing are not its text.
                    if (!reader.IsEmptyElement)
                    {
                        var depth = reader.Depth;
                        while (reader.Read() && reader.Depth > depth)
                        {
                        }
                    }

                    break;
                case XmlNodeType.Element when _includeAttributeValues && reader.MoveToFirstAttribute():
                    do
                    {
                        // Namespace declarations are markup, not content.
                        if (reader.Prefix != "xmlns" && reader.Name != "xmlns")
                        {
                            AppendLine(sb, reader.Value);
                        }
                    }
                    while (reader.MoveToNextAttribute());
                    reader.MoveToElement();
                    break;
            }

            if (sb.Length > options.MaxExtractedChars)
            {
                warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
                break;
            }
        }

        return new RawExtraction([new TextSegment(SegmentKind.Document, 1, null, sb.ToString())], DocumentMetadata.None, warnings);
    }

    private static void AppendLine(StringBuilder sb, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            sb.Append(value).Append('\n');
        }
    }
}
