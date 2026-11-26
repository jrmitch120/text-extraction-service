using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// What the OpenDocument formats (LibreOffice, OpenOffice) share: a ZIP package that names its
/// type in a "mimetype" entry and keeps its text in content.xml, which is read forward-only.
/// </summary>
public abstract partial class OpenDocumentTextExtractor : ITextExtractor
{
    private protected const string Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private protected const string Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private protected const string Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private protected const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private protected const string Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private protected const string Presentation = "urn:oasis:names:tc:opendocument:xmlns:presentation:1.0";
    private const string SvgCompatible = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    private const string DublinCore = "http://purl.org/dc/elements/1.1/";
    private const int MaxRepeatedSpaces = 1000;

    private readonly string _mediaType;

    private protected OpenDocumentTextExtractor(string formatId, string mediaType, params string[] fileExtensions)
    {
        FormatId = formatId;
        FileExtensions = fileExtensions;
        _mediaType = mediaType;
    }

    public string FormatId { get; }

    public IReadOnlyCollection<string> FileExtensions { get; }

    public DetectionMode Detection => DetectionMode.Signature;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct)
    {
        // A template declares the same type with "-template" appended.
        var mediaType = ContentProbe.ReadOpenDocumentMediaType(content);
        return ValueTask.FromResult(mediaType == _mediaType || mediaType == _mediaType + "-template");
    }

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

    /// <summary>Reads the segments from content.xml (and, through <paramref name="package"/>, any other part the format needs).</summary>
    private protected abstract List<TextSegment> ReadSegments(OpenDocumentPackage package, ExtractionOptions options, CharBudget budget, CancellationToken ct);

    private RawExtraction Extract(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        content.Position = 0;
        using var archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);

        // Markup is far larger than the text it carries, so the per-part cap is a multiple of the text cap.
        var package = new OpenDocumentPackage(archive, Math.Max(10L * options.MaxExtractedChars, 10_000_000L));
        if (IsEncrypted(package))
        {
            throw new PasswordProtectedException();
        }

        var warnings = new List<string>();
        var budget = new CharBudget(options.MaxExtractedChars);
        var segments = ReadSegments(package, options, budget, ct);
        if (budget.Exhausted)
        {
            warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
        }

        return new RawExtraction(segments, ReadMetadata(package, warnings), warnings);
    }

    /// <summary>An encrypted package is still a readable ZIP; its manifest lists how each part was enciphered.</summary>
    private static bool IsEncrypted(OpenDocumentPackage package)
    {
        using var reader = package.Open("META-INF/manifest.xml");
        while (reader?.Read() == true)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "encryption-data")
            {
                return true;
            }
        }

        return false;
    }

    private static DocumentMetadata ReadMetadata(OpenDocumentPackage package, List<string> warnings)
    {
        try
        {
            using var reader = package.Open("meta.xml");
            if (reader is null)
            {
                return DocumentMetadata.None;
            }

            string? title = null, firstAuthor = null, lastAuthor = null, created = null, modified = null;
            reader.Read();
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement)
                {
                    switch (reader.NamespaceURI, reader.LocalName)
                    {
                        case (DublinCore, "title"):
                            title = reader.ReadElementContentAsString();
                            continue;
                        case (Meta, "initial-creator"):
                            firstAuthor = reader.ReadElementContentAsString();
                            continue;
                        case (DublinCore, "creator"):
                            lastAuthor = reader.ReadElementContentAsString();
                            continue;
                        case (Meta, "creation-date"):
                            created = reader.ReadElementContentAsString();
                            continue;
                        case (DublinCore, "date"):
                            modified = reader.ReadElementContentAsString();
                            continue;
                    }
                }

                reader.Read();
            }

            return new DocumentMetadata(
                ExtractorSupport.NullIfBlank(title), ExtractorSupport.NullIfBlank(firstAuthor) ?? ExtractorSupport.NullIfBlank(lastAuthor),
                ParseDate(created), ParseDate(modified), null);
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            warnings.Add("The document properties could not be read.");
            return DocumentMetadata.None;
        }
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        // LibreOffice writes nine fractional digits, two more than .NET parses.
        var trimmed = FractionalSeconds().Replace(value ?? string.Empty, string.Empty).Trim();
        return DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? ExtractorSupport.ToUtc(parsed)
            : null;
    }

    [GeneratedRegex(@"\.\d+")]
    private static partial Regex FractionalSeconds();

    /// <summary>Moves from a start tag to its end tag, passing over everything inside.</summary>
    private protected static void SkipToEnd(XmlReader reader)
    {
        if (!reader.IsEmptyElement)
        {
            var depth = reader.Depth;
            while (reader.Read() && reader.Depth > depth)
            {
            }
        }
    }

    /// <summary>Moves forward to the next start tag with the given name. False when there is none.</summary>
    private protected static bool MoveTo(XmlReader reader, string namespaceUri, string localName)
    {
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == localName && reader.NamespaceURI == namespaceUri)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Writes the text of the element the reader is on, leaving the reader on its end tag (unless
    /// the budget ran out first). Paragraphs and headings become lines and table rows become lines
    /// of tab-separated cells. Footnotes and endnotes go to <paramref name="notes"/> rather than
    /// into the middle of the sentence that cites them. Tracked deletions, comments, images and
    /// embedded objects are passed over.
    /// </summary>
    private protected static void ReadFlow(XmlReader reader, FlowWriter writer, List<string>? notes, CharBudget budget, CancellationToken ct)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        var depth = reader.Depth;
        var paragraphs = 0;
        var afterSpace = true;
        var suspended = new Stack<(FlowWriter Writer, int Paragraphs)>();

        void Append(string text)
        {
            var before = writer.Length;
            writer.Text(text);
            budget.Spend(writer.Length - before);
        }

        while (!budget.Exhausted && reader.Read() && reader.Depth > depth)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace when paragraphs > 0:
                    // Runs of white space in the markup count as one space, and none at the start of a paragraph.
                    var collapsed = new StringBuilder();
                    foreach (var c in reader.Value)
                    {
                        if (c is ' ' or '\t' or '\r' or '\n')
                        {
                            if (!afterSpace)
                            {
                                collapsed.Append(' ');
                            }

                            afterSpace = true;
                        }
                        else
                        {
                            collapsed.Append(c);
                            afterSpace = false;
                        }
                    }

                    Append(collapsed.ToString());
                    break;

                case XmlNodeType.Element:
                    switch (reader.NamespaceURI, reader.LocalName)
                    {
                        case (Text, "p" or "h"):
                            if (reader.IsEmptyElement)
                            {
                                writer.EndParagraph();
                            }
                            else
                            {
                                paragraphs++;
                                afterSpace = true;
                            }

                            break;
                        case (Text, "s"):
                            var count = int.TryParse(reader.GetAttribute("c", Text), NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? c : 1;
                            Append(new string(' ', Math.Clamp(count, 1, MaxRepeatedSpaces)));
                            break;
                        case (Text, "tab"):
                            writer.Tab();
                            afterSpace = true;
                            break;
                        case (Text, "line-break"):
                            writer.EndParagraph();
                            afterSpace = true;
                            break;
                        case (Text, "note-body") when notes is not null && !reader.IsEmptyElement:
                            suspended.Push((writer, paragraphs));
                            writer = new FlowWriter();
                            paragraphs = 0;
                            break;
                        case (Draw, "text-box"):
                            writer.StartTextBox();
                            break;
                        case (Table, "table") when !reader.IsEmptyElement:
                            writer.StartTable();
                            break;
                        case (Table, "table-row"):
                            writer.StartRow();
                            if (reader.IsEmptyElement)
                            {
                                writer.EndRow();
                            }

                            break;
                        case (Table, "table-cell" or "covered-table-cell"):
                            writer.StartCell();
                            break;

                        // The note's number, deleted text, comments, picture data and descriptions, formulas and embedded documents.
                        case (Text, "note-citation" or "tracked-changes"):
                        case (Office, "annotation" or "binary-data"):
                        case (Draw, "image" or "object" or "object-ole" or "plugin" or "applet"):
                        case (SvgCompatible, "title" or "desc"):
                            SkipToEnd(reader);
                            break;
                    }

                    break;

                case XmlNodeType.EndElement:
                    switch (reader.NamespaceURI, reader.LocalName)
                    {
                        case (Text, "p" or "h") when paragraphs > 0:
                            paragraphs--;
                            writer.EndParagraph();
                            ct.ThrowIfCancellationRequested();
                            break;
                        case (Text, "note-body") when suspended.Count > 0:
                            var note = writer.ToString().Trim();
                            if (note.Length > 0)
                            {
                                notes!.Add(note);
                            }

                            (writer, paragraphs) = suspended.Pop();
                            afterSpace = false;
                            break;
                        case (Table, "table-row"):
                            writer.EndRow();
                            break;
                        case (Table, "table"):
                            writer.EndTable();
                            break;
                    }

                    break;
            }
        }
    }

    /// <summary>The single-line form of a title.</summary>
    private protected static string? OneLine(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 ? string.Join(' ', words) : null;
    }

    /// <summary>The parts of an open package, as forward-only XML readers.</summary>
    private protected sealed class OpenDocumentPackage(ZipArchive archive, long maxCharactersInPart)
    {
        public const string ContentPart = "content.xml";

        /// <summary>A reader over the named part, or null when the package does not have it.</summary>
        public XmlReader? Open(string name)
        {
            if (archive.GetEntry(name) is not { } entry)
            {
                return null;
            }

            return XmlReader.Create(entry.Open(), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                CloseInput = true,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                MaxCharactersInDocument = maxCharactersInPart,
            });
        }

        public XmlReader OpenContent() => Open(ContentPart) ?? throw new CorruptFileException("The document has no content part.");
    }
}
