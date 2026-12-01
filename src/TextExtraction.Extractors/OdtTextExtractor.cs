using System.Xml;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// OpenDocument text (.odt, .ott) as one segment: the body, then footnotes and endnotes, then each
/// distinct page header and footer.
/// </summary>
public sealed class OdtTextExtractor() : OpenDocumentTextExtractor("opendocument-text", "application/vnd.oasis.opendocument.text", ".odt", ".ott")
{
    private protected override List<TextSegment> ReadSegments(OpenDocumentPackage package, ExtractionOptions options, CharBudget budget, CancellationToken ct)
    {
        var sections = new List<string>();
        var notes = new List<string>();
        using (var reader = package.OpenContent())
        {
            if (MoveTo(reader, Office, "text"))
            {
                var body = new FlowWriter();
                ReadFlow(reader, body, notes, budget, ct);
                sections.Add(body.ToString());
            }
        }

        sections.AddRange(notes);

        // Page headers and footers live with the page styles.
        using (var reader = package.Open("styles.xml"))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (reader is not null && MoveTo(reader, Office, "master-styles") && !reader.IsEmptyElement)
            {
                var depth = reader.Depth;
                while (!budget.Exhausted && reader.Read() && reader.Depth > depth)
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == Style
                        && (reader.LocalName.StartsWith("header", StringComparison.Ordinal) || reader.LocalName.StartsWith("footer", StringComparison.Ordinal)))
                    {
                        var writer = new FlowWriter();
                        ReadFlow(reader, writer, notes: null, budget, ct);
                        var text = writer.ToString().Trim();
                        if (text.Length > 0 && seen.Add(text))
                        {
                            sections.Add(text);
                        }
                    }
                }
            }
        }

        var joined = string.Join("\n", sections.Select(s => s.TrimEnd('\n')).Where(s => !string.IsNullOrWhiteSpace(s)));
        return [new TextSegment(SegmentKind.Document, 1, null, joined)];
    }
}
