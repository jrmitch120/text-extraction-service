using System.Xml;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// OpenDocument presentations (.odp, .otp), one segment per slide, labelled with the slide title:
/// shape and table text, then the speaker notes. Shares the <c>Extraction:Pptx</c> settings.
/// </summary>
public sealed class OdpTextExtractor(IOptions<PptxExtractorOptions> options)
    : OpenDocumentTextExtractor("opendocument-presentation", "application/vnd.oasis.opendocument.presentation", ".odp", ".otp")
{
    private readonly bool _includeSpeakerNotes = options.Value.IncludeSpeakerNotes;
    private readonly bool _includeHiddenSlides = options.Value.IncludeHiddenSlides;

    private protected override List<TextSegment> ReadSegments(OpenDocumentPackage package, ExtractionOptions options, CharBudget budget, CancellationToken ct)
    {
        var segments = new List<TextSegment>();
        var hiddenStyles = new HashSet<string>(StringComparer.Ordinal);
        string? currentStyle = null;
        var number = 0;

        using var reader = package.OpenContent();
        while (!budget.Exhausted && reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            switch (reader.NamespaceURI, reader.LocalName)
            {
                // A slide is hidden through its style, which is declared before the slides.
                case (Style, "style"):
                    currentStyle = reader.GetAttribute("family", Style) == "drawing-page" ? reader.GetAttribute("name", Style) : null;
                    break;
                case (Style, "drawing-page-properties") when currentStyle is not null && reader.GetAttribute("visibility", Presentation) == "hidden":
                    hiddenStyles.Add(currentStyle);
                    break;
                case (Draw, "page"):
                    if (++number > options.MaxPages)
                    {
                        throw new LimitExceededException(LimitKind.Pages, $"The presentation has more than {options.MaxPages} slides.");
                    }

                    ct.ThrowIfCancellationRequested();
                    if (!_includeHiddenSlides && reader.GetAttribute("style-name", Draw) is { } style && hiddenStyles.Contains(style))
                    {
                        SkipToEnd(reader);
                        break;
                    }

                    var (text, title) = ReadSlide(reader, budget, ct);
                    segments.Add(new TextSegment(SegmentKind.Slide, number, title, text));
                    break;
            }
        }

        return segments;
    }

    private (string Text, string? Title) ReadSlide(XmlReader reader, CharBudget budget, CancellationToken ct)
    {
        var slide = new FlowWriter();
        var notes = new FlowWriter();
        string? title = null;
        if (reader.IsEmptyElement)
        {
            return (string.Empty, null);
        }

        var depth = reader.Depth;
        var notesDepth = int.MaxValue;
        while (!budget.Exhausted && reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == notesDepth)
            {
                notesDepth = int.MaxValue;
                continue;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            var inNotes = notesDepth != int.MaxValue;
            switch (reader.NamespaceURI, reader.LocalName)
            {
                case (Presentation, "notes"):
                    if (_includeSpeakerNotes && !reader.IsEmptyElement)
                    {
                        notesDepth = reader.Depth;
                    }
                    else
                    {
                        SkipToEnd(reader);
                    }

                    break;

                // Groups are entered; their shapes are read one by one.
                case (Draw, "g"):
                    break;

                case (Draw, "frame"):
                    // A notes page repeats the slide image, number and date; only its notes placeholder is the notes.
                    var placeholder = reader.GetAttribute("class", Presentation);
                    if (inNotes ? placeholder != "notes" : placeholder is "page-number" or "date-time")
                    {
                        SkipToEnd(reader);
                        break;
                    }

                    var start = slide.Length;
                    ReadFlow(reader, inNotes ? notes : slide, notes: null, budget, ct);
                    if (!inNotes && placeholder == "title")
                    {
                        title ??= OneLine(slide.ToString()[start..]);
                    }

                    break;

                default:
                    // Any other shape may carry text of its own.
                    if (inNotes)
                    {
                        SkipToEnd(reader);
                    }
                    else
                    {
                        ReadFlow(reader, slide, notes: null, budget, ct);
                    }

                    break;
            }
        }

        var text = slide.ToString().TrimEnd('\n');
        var notesText = notes.ToString().TrimEnd('\n');
        if (!string.IsNullOrWhiteSpace(notesText))
        {
            text = text.Length == 0 ? notesText : text + "\n" + notesText;
        }

        return (text, title);
    }
}
