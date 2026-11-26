using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;

namespace TextExtraction.Tests.Fixtures;

/// <summary>Builds Word, Excel and PowerPoint packages in memory from raw part XML.</summary>
internal static class OfficeBuilder
{
    public const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private const string PresentationNamespaces =
        "xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" " +
        "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
        $"xmlns:r=\"{R}\" " +
        "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"";

    private const string WordNamespaces =
        $"xmlns:w=\"{W}\" xmlns:r=\"{R}\" " +
        "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
        "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
        "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
        "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" " +
        "xmlns:v=\"urn:schemas-microsoft-com:vml\"";

    /// <summary>A paragraph holding one run of text.</summary>
    public static string P(string text) => $"<w:p><w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(text)}</w:t></w:r></w:p>";

    public static byte[] Docx(
        string bodyXml,
        string? footnotesXml = null,
        string? endnotesXml = null,
        IReadOnlyList<string>? headersXml = null,
        IReadOnlyList<string>? footersXml = null,
        Action<WordprocessingDocument>? configure = null)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            Feed(main, $"<w:document {WordNamespaces}><w:body>{bodyXml}<w:sectPr/></w:body></w:document>");
            if (footnotesXml is not null)
            {
                Feed(main.AddNewPart<FootnotesPart>(), $"<w:footnotes {WordNamespaces}>{footnotesXml}</w:footnotes>");
            }

            if (endnotesXml is not null)
            {
                Feed(main.AddNewPart<EndnotesPart>(), $"<w:endnotes {WordNamespaces}>{endnotesXml}</w:endnotes>");
            }

            foreach (var header in headersXml ?? [])
            {
                Feed(main.AddNewPart<HeaderPart>(), $"<w:hdr {WordNamespaces}>{header}</w:hdr>");
            }

            foreach (var footer in footersXml ?? [])
            {
                Feed(main.AddNewPart<FooterPart>(), $"<w:ftr {WordNamespaces}>{footer}</w:ftr>");
            }

            configure?.Invoke(document);
        }

        return stream.ToArray();
    }

    /// <summary>A worksheet for <see cref="Xlsx"/>. Cells are strings, doubles, ints, bools, DateTimes, <see cref="Formula"/> or <see cref="Error"/>; null leaves a gap.</summary>
    public sealed record Sheet(string Name, IReadOnlyList<object?[]> Rows, bool Hidden = false);

    /// <summary>A formula cell with the value Excel cached for it.</summary>
    public sealed record Formula(string Text, object CachedValue);

    /// <summary>An error cell such as <c>#DIV/0!</c>.</summary>
    public sealed record Error(string Code);

    public static byte[] Xlsx(IReadOnlyList<Sheet> sheets, byte[]? vbaProject = null, Action<SpreadsheetDocument>? configure = null)
    {
        using var stream = new MemoryStream();
        var type = vbaProject is null ? SpreadsheetDocumentType.Workbook : SpreadsheetDocumentType.MacroEnabledWorkbook;
        using (var document = SpreadsheetDocument.Create(stream, type))
        {
            var workbook = document.AddWorkbookPart();
            var sharedStrings = new List<string>();
            var sheetList = new StringBuilder();
            for (var i = 0; i < sheets.Count; i++)
            {
                var id = $"rIdSheet{i + 1}";
                Feed(workbook.AddNewPart<WorksheetPart>(id), SheetXml(sheets[i], sharedStrings));
                var state = sheets[i].Hidden ? " state=\"hidden\"" : string.Empty;
                sheetList.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{SecurityElement.Escape(sheets[i].Name)}\" sheetId=\"{i + 1}\"{state} r:id=\"{id}\"/>");
            }

            Feed(workbook, $"<workbook xmlns=\"{S}\" xmlns:r=\"{R}\"><sheets>{sheetList}</sheets></workbook>");

            // Style 1 is a date (yyyy-mm-dd), style 2 a date with time.
            Feed(workbook.AddNewPart<WorkbookStylesPart>(),
                $"<styleSheet xmlns=\"{S}\"><fonts count=\"1\"><font/></fonts><fills count=\"1\"><fill/></fills>" +
                "<borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs>" +
                "<cellXfs count=\"3\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\" applyNumberFormat=\"1\"/><xf numFmtId=\"22\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>");
            Feed(workbook.AddNewPart<SharedStringTablePart>(),
                $"<sst xmlns=\"{S}\" count=\"{sharedStrings.Count}\" uniqueCount=\"{sharedStrings.Count}\">" +
                string.Concat(sharedStrings.Select(s => $"<si><t xml:space=\"preserve\">{SecurityElement.Escape(s)}</t></si>")) + "</sst>");

            if (vbaProject is not null)
            {
                using var vba = new MemoryStream(vbaProject);
                workbook.AddNewPart<VbaProjectPart>().FeedData(vba);
            }

            configure?.Invoke(document);
        }

        return stream.ToArray();
    }

    /// <summary>A slide for <see cref="Pptx"/>: the XML of its shapes, and of the shapes on its notes page.</summary>
    public sealed record Slide(string ShapesXml, string? NotesShapesXml = null, bool Hidden = false);

    /// <summary>A text shape with one paragraph per line, optionally a placeholder of the given type ("title", "body", "sldNum" ...).</summary>
    public static string Shape(string? placeholder, params string[] paragraphs) =>
        "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Shape\" descr=\"alttextsecret\"/><p:cNvSpPr/><p:nvPr>" +
        (placeholder is null ? string.Empty : $"<p:ph type=\"{placeholder}\"/>") +
        "</p:nvPr></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/>" +
        string.Concat(paragraphs.Select(AP)) + "</p:txBody></p:sp>";

    /// <summary>A DrawingML paragraph holding one run of text.</summary>
    public static string AP(string text) => $"<a:p><a:r><a:rPr lang=\"en-US\"/><a:t>{SecurityElement.Escape(text)}</a:t></a:r></a:p>";

    /// <summary>
    /// A presentation. The slide parts are added to the package in reverse, so their part names
    /// (slide1.xml ...) run against the presentation order, as happens once slides are rearranged.
    /// </summary>
    public static byte[] Pptx(IReadOnlyList<Slide> slides, Action<PresentationDocument>? configure = null)
    {
        const string group = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>";
        using var stream = new MemoryStream();
        using (var document = PresentationDocument.Create(stream, PresentationDocumentType.Presentation))
        {
            var presentation = document.AddPresentationPart();
            for (var i = slides.Count - 1; i >= 0; i--)
            {
                var slidePart = presentation.AddNewPart<SlidePart>($"rIdSlide{i + 1}");
                var show = slides[i].Hidden ? " show=\"0\"" : string.Empty;
                Feed(slidePart, $"<p:sld {PresentationNamespaces}{show}><p:cSld><p:spTree>{group}{slides[i].ShapesXml}</p:spTree></p:cSld></p:sld>");
                if (slides[i].NotesShapesXml is { } notes)
                {
                    Feed(slidePart.AddNewPart<NotesSlidePart>(), $"<p:notes {PresentationNamespaces}><p:cSld><p:spTree>{group}{notes}</p:spTree></p:cSld></p:notes>");
                }
            }

            var ids = string.Concat(slides.Select((_, i) => $"<p:sldId id=\"{256 + i}\" r:id=\"rIdSlide{i + 1}\"/>"));
            Feed(presentation, $"<p:presentation {PresentationNamespaces}><p:sldIdLst>{ids}</p:sldIdLst><p:sldSz cx=\"9144000\" cy=\"6858000\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
            configure?.Invoke(document);
        }

        return stream.ToArray();
    }

    /// <summary>A plain ZIP archive with the given entries.</summary>
    public static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var entry = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
                entry.Write(content);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Copies a ZIP package, passing each entry's bytes through <paramref name="rewrite"/>.</summary>
    public static byte[] Repack(byte[] package, Func<string, byte[], byte[]> rewrite)
    {
        using var source = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        return Zip([.. source.Entries.Select(e =>
        {
            using var content = new MemoryStream();
            using (var entry = e.Open())
            {
                entry.CopyTo(content);
            }

            return (e.FullName, rewrite(e.FullName, content.ToArray()));
        })]);
    }

    /// <summary>The package boilerplate that makes a ZIP look like a Word document or an Excel workbook.</summary>
    public static (string Name, byte[] Content)[] PackageScaffold(string mainPart, string contentType) =>
    [
        ("[Content_Types].xml", Encoding.UTF8.GetBytes(
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            $"<Override PartName=\"/{mainPart}\" ContentType=\"{contentType}\"/></Types>")),
        ("_rels/.rels", Encoding.UTF8.GetBytes(
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            $"<Relationship Id=\"rId1\" Type=\"{R}/officeDocument\" Target=\"{mainPart}\"/></Relationships>")),
    ];

    private static string SheetXml(Sheet sheet, List<string> sharedStrings)
    {
        var sb = new StringBuilder($"<worksheet xmlns=\"{S}\"><sheetData>");
        for (var r = 0; r < sheet.Rows.Count; r++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<row r=\"{r + 1}\">");
            for (var c = 0; c < sheet.Rows[r].Length; c++)
            {
                if (sheet.Rows[r][c] is { } value)
                {
                    sb.Append(CellXml($"{(char)('A' + c)}{r + 1}", value, sharedStrings));
                }
            }

            sb.Append("</row>");
        }

        return sb.Append("</sheetData></worksheet>").ToString();
    }

    private static string CellXml(string reference, object value, List<string> sharedStrings)
    {
        string Number(double d) => d.ToString("R", CultureInfo.InvariantCulture);
        switch (value)
        {
            case string s:
                sharedStrings.Add(s);
                return $"<c r=\"{reference}\" t=\"s\"><v>{sharedStrings.Count - 1}</v></c>";
            case bool b:
                return $"<c r=\"{reference}\" t=\"b\"><v>{(b ? 1 : 0)}</v></c>";
            case DateTime d:
                return $"<c r=\"{reference}\" s=\"{(d.TimeOfDay == TimeSpan.Zero ? 1 : 2)}\"><v>{Number(d.ToOADate())}</v></c>";
            case Error e:
                return $"<c r=\"{reference}\" t=\"e\"><v>{SecurityElement.Escape(e.Code)}</v></c>";
            case Formula { CachedValue: Error e } f:
                return $"<c r=\"{reference}\" t=\"e\"><f>{SecurityElement.Escape(f.Text)}</f><v>{SecurityElement.Escape(e.Code)}</v></c>";
            case Formula { CachedValue: string text } f:
                return $"<c r=\"{reference}\" t=\"str\"><f>{SecurityElement.Escape(f.Text)}</f><v>{SecurityElement.Escape(text)}</v></c>";
            case Formula f:
                return $"<c r=\"{reference}\"><f>{SecurityElement.Escape(f.Text)}</f><v>{Number(Convert.ToDouble(f.CachedValue, CultureInfo.InvariantCulture))}</v></c>";
            default:
                return $"<c r=\"{reference}\"><v>{Number(Convert.ToDouble(value, CultureInfo.InvariantCulture))}</v></c>";
        }
    }

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var data = new MemoryStream(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml));
        part.FeedData(data);
    }
}
