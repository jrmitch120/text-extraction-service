using System.Text;
using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// Word documents: body, footnotes, endnotes, then each distinct header and footer, as one segment.
/// Parts are read forward-only, so memory does not grow with the size of the document.
/// </summary>
public sealed class DocxTextExtractor : ITextExtractor
{
    private const string MainPart = "word/document.xml";
    private const string Transitional = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Strict = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    private const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    public string FormatId => "docx";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".docx"];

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

    private static RawExtraction Extract(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        // Markup is far larger than the text it carries, so the per-part cap is a multiple of the text cap.
        var maxCharactersInPart = Math.Max(10L * options.MaxExtractedChars, 10_000_000L);
        var settings = new OpenSettings { AutoSave = false, MaxCharactersInPart = maxCharactersInPart };

        content.Position = 0;
        using var document = WordprocessingDocument.Open(content, isEditable: false, settings);
        var main = document.MainDocumentPart ?? throw new CorruptFileException("The document has no main part.");

        var warnings = new List<string>();
        var budget = new CharBudget(options.MaxExtractedChars);
        var sections = new List<string>();

        void Read(OpenXmlPart? part, HashSet<string>? distinct = null)
        {
            if (part is null || budget.Exhausted)
            {
                return;
            }

            var text = ReadPart(part, maxCharactersInPart, budget, ct);
            if (!string.IsNullOrWhiteSpace(text) && (distinct is null || distinct.Add(text.Trim())))
            {
                sections.Add(text);
            }
        }

        Read(main);
        Read(main.FootnotesPart);
        Read(main.EndnotesPart);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var header in main.HeaderParts)
        {
            Read(header, seen);
        }

        foreach (var footer in main.FooterParts)
        {
            Read(footer, seen);
        }

        if (budget.Exhausted)
        {
            warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
        }

        var metadata = ExtractorSupport.ReadCoreProperties(document, warnings);
        var text = string.Join("\n", sections.Select(s => s.TrimEnd('\n')));
        return new RawExtraction([new TextSegment(SegmentKind.Document, 1, null, text)], metadata, warnings);
    }

    private static string ReadPart(OpenXmlPart part, long maxCharacters, CharBudget budget, CancellationToken ct)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            MaxCharactersInDocument = maxCharacters,
        };

        using var stream = part.GetStream(FileMode.Open, FileAccess.Read);
        using var reader = XmlReader.Create(stream, settings);
        var writer = new FlowWriter();

        reader.Read();
        while (!reader.EOF && !budget.Exhausted)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (IsWordprocessing(reader))
                {
                    switch (reader.LocalName)
                    {
                        case "t":
                            var before = writer.Length;
                            writer.Text(reader.ReadElementContentAsString());
                            budget.Spend(writer.Length - before);
                            continue;

                        // Formatting containers, tracked deletions and field instruction codes carry no visible text.
                        case "pPr" or "rPr" or "tblPr" or "tblGrid" or "trPr" or "tcPr" or "sectPr" or "sdtPr" or "sdtEndPr"
                            or "del" or "moveFrom" or "delText" or "instrText" or "delInstrText":
                            reader.Skip();
                            continue;

                        case "tab" or "ptab":
                            writer.Tab();
                            break;
                        case "br" or "cr":
                            writer.NewLine();
                            break;
                        case "noBreakHyphen":
                            writer.Text("-");
                            break;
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
                        case "txbxContent":
                            writer.StartTextBox();
                            break;
                    }
                }
                else if (reader.LocalName == "Fallback" && reader.NamespaceURI == MarkupCompatibility)
                {
                    // The fallback repeats the content of the preferred choice (text boxes, for one).
                    reader.Skip();
                    continue;
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && IsWordprocessing(reader))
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

            reader.Read();
        }

        return writer.ToString();
    }

    private static bool IsWordprocessing(XmlReader reader) => reader.NamespaceURI is Transitional or Strict;

    private sealed class CharBudget(int max)
    {
        private long _spent;

        public bool Exhausted => _spent > max;

        public void Spend(int chars) => _spent += chars;
    }

    /// <summary>
    /// Lays the document out as text: a newline after each paragraph and table row, a tab between
    /// the cells of a row. Paragraphs inside a cell are joined with a space so a row stays on one
    /// line, and a nested table's cells are flattened into the row that contains it.
    /// </summary>
    private sealed class FlowWriter
    {
        private readonly StringBuilder _sb = new();
        private int _tableDepth;
        private bool _rowHasCell;
        private bool _pendingSpace;

        public int Length => _sb.Length;

        public void Text(string text)
        {
            if (text.Length == 0)
            {
                return;
            }

            if (_pendingSpace && _sb.Length > 0 && _sb[^1] is not (' ' or '\t' or '\n'))
            {
                _sb.Append(' ');
            }

            _pendingSpace = false;
            _sb.Append(text);
        }

        public void Tab()
        {
            _pendingSpace = false;
            _sb.Append('\t');
        }

        public void NewLine()
        {
            _pendingSpace = false;
            _sb.Append('\n');
        }

        public void EndParagraph()
        {
            if (_tableDepth > 0)
            {
                _pendingSpace = true;
            }
            else
            {
                NewLine();
            }
        }

        public void StartTable() => _tableDepth++;

        public void EndTable() => _tableDepth = Math.Max(0, _tableDepth - 1);

        public void StartRow()
        {
            if (_tableDepth <= 1)
            {
                _rowHasCell = false;
            }
        }

        public void StartCell()
        {
            if (_tableDepth <= 1)
            {
                if (_rowHasCell)
                {
                    Tab();
                }

                _rowHasCell = true;
            }
            else if (_sb.Length > 0 && _sb[^1] is not ('\t' or '\n'))
            {
                // A nested table's cell joins the outer row.
                Tab();
            }

            _pendingSpace = false;
        }

        public void EndRow()
        {
            if (_tableDepth <= 1)
            {
                NewLine();
            }
        }

        public void StartTextBox()
        {
            if (_tableDepth > 0)
            {
                _pendingSpace = true;
            }
            else if (_sb.Length > 0 && _sb[^1] != '\n')
            {
                NewLine();
            }
        }

        public override string ToString() => _sb.ToString();
    }
}
