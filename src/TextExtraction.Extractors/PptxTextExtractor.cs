using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// PowerPoint presentations, slide shows and templates (.pptx, .pptm, .ppsx, .ppsm, .potx, .potm), one segment per slide in
/// presentation order, labelled with the slide title. Shape and table text, then the speaker notes.
/// Parts are read forward-only; macros are never read.
/// </summary>
public sealed class PptxTextExtractor(IOptions<PptxExtractorOptions> options) : ITextExtractor
{
    private const string MainPart = "ppt/presentation.xml";
    private const string Presentation = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string PresentationStrict = "http://purl.oclc.org/ooxml/presentationml/main";
    private const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string DrawingStrict = "http://purl.oclc.org/ooxml/drawingml/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string RelationshipsStrict = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    private const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private readonly bool _includeSpeakerNotes = options.Value.IncludeSpeakerNotes;
    private readonly bool _includeHiddenSlides = options.Value.IncludeHiddenSlides;

    public string FormatId => "powerpoint";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".pptx", ".pptm", ".ppsx", ".ppsm", ".potx", ".potm"];

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(ContentProbe.IsZipWithEntry(content, MainPart));

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            return Task.FromResult(Extract(content, options, ct));
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            throw new CorruptFileException(innerException: ex);
        }
    }

    private RawExtraction Extract(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        // Markup is far larger than the text it carries, so the per-part cap is a multiple of the text cap.
        var maxCharactersInPart = Math.Max(10L * options.MaxExtractedChars, 10_000_000L);
        var settings = new OpenSettings { AutoSave = false, MaxCharactersInPart = maxCharactersInPart };

        content.Position = 0;
        using var document = PresentationDocument.Open(content, isEditable: false, settings);
        var presentation = document.PresentationPart ?? throw new CorruptFileException("The presentation has no main part.");

        var slideIds = ReadSlideIds(presentation, maxCharactersInPart);
        if (slideIds.Count > options.MaxPages)
        {
            throw new LimitExceededException(LimitKind.Pages, $"The presentation has {slideIds.Count} slides; the limit is {options.MaxPages}.");
        }

        var warnings = new List<string>();
        var budget = new CharBudget(options.MaxExtractedChars);
        var segments = new List<TextSegment>();
        for (var number = 1; number <= slideIds.Count && !budget.Exhausted; number++)
        {
            ct.ThrowIfCancellationRequested();
            var slidePart = presentation.GetPartById(slideIds[number - 1]) as SlidePart
                ?? throw new CorruptFileException($"Slide {number} is missing from the presentation.");

            var slide = ReadSlide(slidePart, notes: false, maxCharactersInPart, budget, ct);
            if (slide.Hidden && !_includeHiddenSlides)
            {
                continue;
            }

            var text = slide.Text.TrimEnd('\n');
            if (_includeSpeakerNotes && slidePart.NotesSlidePart is { } notesPart && !budget.Exhausted)
            {
                var notes = ReadSlide(notesPart, notes: true, maxCharactersInPart, budget, ct).Text.TrimEnd('\n');
                if (!string.IsNullOrWhiteSpace(notes))
                {
                    text = text.Length == 0 ? notes : text + "\n" + notes;
                }
            }

            segments.Add(new TextSegment(SegmentKind.Slide, number, slide.Title, text));
        }

        if (budget.Exhausted)
        {
            warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
        }

        return new RawExtraction(segments, ExtractorSupport.ReadCoreProperties(document, warnings), warnings);
    }

    /// <summary>The relationship ids of the slides, in presentation order (the order of the slide parts in the package means nothing).</summary>
    private static List<string> ReadSlideIds(PresentationPart presentation, long maxCharacters)
    {
        var ids = new List<string>();
        using var stream = presentation.GetStream(FileMode.Open, FileAccess.Read);
        using var reader = XmlReader.Create(stream, ReaderSettings(maxCharacters));
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "sldId" && IsPresentation(reader))
            {
                var id = reader.GetAttribute("id", Relationships) ?? reader.GetAttribute("id", RelationshipsStrict);
                ids.Add(id ?? throw new CorruptFileException("A slide entry has no relationship id."));
            }
        }

        return ids;
    }

    /// <summary>Reads a slide part, or with <paramref name="notes"/> the notes part that belongs to one.</summary>
    private static (string Text, string? Title, bool Hidden) ReadSlide(OpenXmlPart part, bool notes, long maxCharacters, CharBudget budget, CancellationToken ct)
    {
        using var stream = part.GetStream(FileMode.Open, FileAccess.Read);
        using var reader = XmlReader.Create(stream, ReaderSettings(maxCharacters));
        var writer = new FlowWriter();
        string? title = null;
        var hidden = false;

        // Per shape: whether its text is left out, whether it is the title, and where its text starts.
        var skipShapeText = false;
        var isTitle = false;
        var shapeStart = 0;

        reader.Read();
        while (!reader.EOF && !budget.Exhausted)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (IsDrawing(reader))
                {
                    switch (reader.LocalName)
                    {
                        case "t":
                            var before = writer.Length;
                            writer.Text(reader.ReadElementContentAsString());
                            budget.Spend(writer.Length - before);
                            continue;
                        case "br":
                        case "p" when reader.IsEmptyElement:
                            writer.EndParagraph();
                            break;
                        case "tbl" when !reader.IsEmptyElement:
                            writer.StartTable();
                            break;
                        case "tr":
                            writer.StartRow();
                            break;
                        case "tc":
                            writer.StartCell();
                            break;
                    }
                }
                else if (IsPresentation(reader))
                {
                    switch (reader.LocalName)
                    {
                        case "sld":
                            hidden = reader.GetAttribute("show") is "0" or "false";
                            break;
                        case "sp":
                            // A notes page repeats the slide image, number and date; only its body placeholder is the notes.
                            skipShapeText = notes;
                            isTitle = false;
                            shapeStart = writer.Length;
                            break;
                        case "ph":
                            var type = reader.GetAttribute("type");
                            skipShapeText = notes ? type != "body" : type is "sldNum" or "dt";
                            isTitle = !notes && type is "title" or "ctrTitle";
                            break;
                        case "txBody" when skipShapeText:
                        case "graphicFrame" when notes:
                            reader.Skip();
                            continue;
                    }
                }
                else if (reader.LocalName == "Fallback" && reader.NamespaceURI == MarkupCompatibility)
                {
                    // The fallback repeats the content of the preferred choice.
                    reader.Skip();
                    continue;
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (IsDrawing(reader))
                {
                    switch (reader.LocalName)
                    {
                        case "p":
                            writer.EndParagraph();
                            ct.ThrowIfCancellationRequested();
                            break;
                        case "tr":
                            writer.EndRow();
                            break;
                        case "tbl":
                            writer.EndTable();
                            break;
                    }
                }
                else if (reader.LocalName == "sp" && IsPresentation(reader))
                {
                    if (isTitle && title is null)
                    {
                        var words = writer.ToString()[shapeStart..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        title = words.Length > 0 ? string.Join(' ', words) : null;
                    }

                    skipShapeText = false;
                    isTitle = false;
                }
            }

            reader.Read();
        }

        return (writer.ToString(), title, hidden);
    }

    private static XmlReaderSettings ReaderSettings(long maxCharacters) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        MaxCharactersInDocument = maxCharacters,
    };

    private static bool IsPresentation(XmlReader reader) => reader.NamespaceURI is Presentation or PresentationStrict;

    private static bool IsDrawing(XmlReader reader) => reader.NamespaceURI is Drawing or DrawingStrict;
}
