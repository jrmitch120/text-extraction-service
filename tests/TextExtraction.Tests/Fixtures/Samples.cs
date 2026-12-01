using System.Text;
using static TextExtraction.Tests.Fixtures.OfficeBuilder;

namespace TextExtraction.Tests.Fixtures;

/// <summary>Every fixture file, generated in code (plus a few small committed binaries under Files/).</summary>
internal static class Samples
{
    public const string NonAscii = "Café déjà vu 日本語 😀";

    private const string DocxContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";

    // Declared first: static fields initialize in order, and the Windows-1252 fixtures need the code pages.
    private static readonly bool CodePagesRegistered = RegisterCodePages();

    private static bool RegisterCodePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return true;
    }

    private static Encoding Windows1252 => CodePagesRegistered ? Encoding.GetEncoding(1252) : throw new InvalidOperationException();

    private static byte[] File(string name) =>
        System.IO.File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Files", name));

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    // ---------- PDF ----------

    public static readonly byte[] PdfNormal = new PdfBuilder()
        .Page("Master Services Agreement", "This is the first page of the contract.")
        .Page("Second page heading", "Payment is due within thirty days.")
        .Page("Third page: signatures follow.")
        .Info("Master Services Agreement", "Jane Doe", "D:20260302141109Z", "D:20260304093000Z")
        .Build();

    public static readonly byte[] PdfNonAscii = new PdfBuilder().Page(NonAscii, "Plain second line").Build();

    public static readonly byte[] PdfTable = new PdfBuilder()
        .PageAt((72, 700, "Item"), (250, 700, "Quantity"), (400, 700, "Price"),
                (72, 680, "Widget"), (250, 680, "seven"), (400, 680, "19.99"),
                (72, 660, "Gadget"), (250, 660, "twelve"), (400, 660, "5.00"))
        .Build();

    /// <summary>A valid PDF with no pages at all.</summary>
    public static readonly byte[] PdfEmpty = new PdfBuilder().Build();

    public static readonly byte[] PdfImageOnly = new PdfBuilder().ImagePage().ImagePage().Build();

    public static readonly byte[] PdfLigatures = new PdfBuilder().Page("The ﬁnancial ﬂow was eﬃcient and oﬀicial.").Build();

    /// <summary>Needs the user password "secret" to open.</summary>
    public static readonly byte[] PdfPasswordProtected = new PdfBuilder().Page("Locked content").Encrypt("secret", "owner").Build();

    /// <summary>Encrypted, but opens with the empty user password.</summary>
    public static readonly byte[] PdfOwnerPasswordOnly = new PdfBuilder().Page("Readable despite encryption").Encrypt(string.Empty, "owner").Build();

    public static readonly byte[] PdfCorrupt = Encoding.ASCII.GetBytes("%PDF-1.7\nthis is not really a pdf at all\n\0\u0001\u0002 garbage garbage\n%%EOF");

    // ---------- Word ----------

    private const string TextBox =
        "<w:r><mc:AlternateContent><mc:Choice Requires=\"wps\"><w:drawing><wp:inline><a:graphic><a:graphicData><wps:wsp><wps:txbx>" +
        "<w:txbxContent><w:p><w:r><w:t>Text box content</w:t></w:r></w:p></w:txbxContent>" +
        "</wps:txbx></wps:wsp></a:graphicData></a:graphic></wp:inline></w:drawing></mc:Choice>" +
        "<mc:Fallback><w:pict><v:shape><v:textbox><w:txbxContent><w:p><w:r><w:t>Text box content</w:t></w:r></w:p></w:txbxContent></v:textbox></v:shape></w:pict></mc:Fallback>" +
        "</mc:AlternateContent></w:r>";

    public static readonly byte[] DocxNormal = Docx(
        bodyXml:
            "<w:p><w:pPr><w:tabs><w:tab w:val=\"left\" w:pos=\"720\"/></w:tabs></w:pPr><w:r><w:t>Quarterly report</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>First</w:t><w:tab/><w:t>tabbed</w:t><w:br/><w:t>after break</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t xml:space=\"preserve\">The price is </w:t></w:r>" +
                "<w:del w:id=\"1\" w:author=\"Editor\"><w:r><w:delText>100</w:delText></w:r></w:del>" +
                "<w:ins w:id=\"2\" w:author=\"Editor\"><w:r><w:t>250</w:t></w:r></w:ins>" +
                "<w:r><w:t xml:space=\"preserve\"> dollars.</w:t></w:r></w:p>" +
            "<w:p><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> HYPERLINK \"https://example.com/fieldcode\" </w:instrText></w:r>" +
                "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>field result</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p>" +
            "<w:p><w:hyperlink w:anchor=\"bookmark1\"><w:r><w:t>hyperlink text</w:t></w:r></w:hyperlink></w:p>" +
            "<w:sdt><w:sdtPr><w:alias w:val=\"controlalias\"/></w:sdtPr><w:sdtContent>" + P("content control text") + "</w:sdtContent></w:sdt>" +
            "<w:p><w:r><w:t>Body with a note</w:t></w:r><w:r><w:footnoteReference w:id=\"2\"/></w:r><w:r><w:endnoteReference w:id=\"2\"/></w:r></w:p>" +
            "<w:p><w:r><w:t>Before the box</w:t></w:r>" + TextBox + "</w:p>" +
            "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol/><w:gridCol/></w:tblGrid>" +
                "<w:tr><w:tc>" + P("Name") + "</w:tc><w:tc>" + P("Quantity") + "</w:tc></w:tr>" +
                "<w:tr><w:tc>" + P("Widget") + "</w:tc><w:tc>" + P("seven") +
                    "<w:tbl><w:tr><w:tc>" + P("inner A") + "</w:tc><w:tc>" + P("inner B") + "</w:tc></w:tr></w:tbl><w:p/></w:tc></w:tr>" +
            "</w:tbl>" +
            P("Last body paragraph"),
        footnotesXml:
            "<w:footnote w:type=\"separator\" w:id=\"0\"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>" +
            "<w:footnote w:id=\"2\">" + P("Footnote text here") + "</w:footnote>",
        endnotesXml: "<w:endnote w:id=\"2\">" + P("Endnote text here") + "</w:endnote>",
        headersXml: [P("Confidential header"), P("Confidential header"), P("First page header")],
        footersXml: [P("Page footer")],
        configure: d =>
        {
            d.PackageProperties.Title = "Quarterly report";
            d.PackageProperties.Creator = "Jane Doe";
            d.PackageProperties.Created = new DateTime(2026, 3, 2, 14, 11, 9, DateTimeKind.Utc);
            d.PackageProperties.Modified = new DateTime(2026, 3, 4, 9, 30, 0, DateTimeKind.Utc);
        });

    public static readonly byte[] DocxNonAscii = Docx(P(NonAscii));

    public static readonly byte[] DocxEmpty = Docx("<w:p/>");

    public static byte[] DocxPasswordProtected => File("encrypted.docx");

    /// <summary>The end of the archive (its directory) is missing.</summary>
    public static readonly byte[] DocxTruncated = DocxNormal[..^120];

    /// <summary>A sound package whose main part is not well-formed XML.</summary>
    public static readonly byte[] DocxCorrupt = Zip(
        [.. PackageScaffold("word/document.xml", DocxContentType), ("word/document.xml", Utf8($"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:t>broken"))]);

    // ---------- Excel ----------

    private static readonly Sheet[] Workbook =
    [
        new("Sales",
        [
            ["Region", "Date", "Units", "Revenue", "Shipped"],
            ["North", new DateTime(2026, 3, 2), 1234567, 1234.5, true],
            ["South", new DateTime(2026, 3, 4, 14, 30, 0), 12, 0.125, false],
            [null, null, null, null, null],
            ["Total", null, new Formula("SUM(C2:C3)", 1234579), new Formula("C2/0", new Error("#DIV/0!")), new Formula("UPPER(\"done\")", "DONE")],
            ["Broken", new Error("#N/A")],
        ]),
        new("Notes", [["Second sheet note"], [NonAscii]]),
        new("Hidden data", [["hidden sheet value"]], Hidden: true),
    ];

    public static readonly byte[] XlsxNormal = Xlsx(Workbook, configure: d =>
    {
        d.PackageProperties.Title = "Sales workbook";
        d.PackageProperties.Creator = "John Roe";
        d.PackageProperties.Created = new DateTime(2026, 1, 15, 8, 0, 0, DateTimeKind.Utc);
    });

    /// <summary>The same workbook, macro-enabled, carrying a real VBA project.</summary>
    public static readonly byte[] XlsmWithMacro = Xlsx(Workbook, vbaProject: File("vbaProject.bin"));

    public static readonly byte[] XlsxEmpty = Xlsx([new("Sheet1", [])]);

    public static byte[] XlsxPasswordProtected => File("encrypted.xlsx");

    public static readonly byte[] XlsxTruncated = XlsxNormal[..^120];

    /// <summary>A sound package whose first worksheet is cut off mid-row.</summary>
    public static readonly byte[] XlsxCorrupt = Repack(XlsxNormal, (name, content) => name.EndsWith("sheet1.xml") ? content[..(content.Length / 2)] : content);

    // ---------- Legacy Excel (committed files, built by Files/../make_xls_fixtures.py) ----------

    /// <summary>The same workbook as <see cref="XlsxNormal"/>, in the binary format of Excel 97-2003.</summary>
    public static byte[] XlsNormal => File("sales.xls");

    public static byte[] XlsEmpty => File("empty.xls");

    /// <summary>Encrypted with a real password ("fixture-password").</summary>
    public static byte[] XlsPasswordProtected => File("encrypted.xls");

    /// <summary>Encrypted with the fixed password Excel applies when only the workbook structure is protected. Opens without a prompt in Excel.</summary>
    public static byte[] XlsDefaultPassword => File("default-password.xls");

    /// <summary>Cut off inside the workbook stream; the container's directory, which sits at the end, is gone.</summary>
    public static readonly byte[] XlsTruncated = XlsNormal[..1536];

    /// <summary>A sound container whose workbook stream is overwritten with noise after its first record.</summary>
    public static readonly byte[] XlsCorrupt = CreateXlsCorrupt();

    private static byte[] CreateXlsCorrupt()
    {
        var bytes = XlsNormal;
        var noise = new byte[2048];
        new Random(20261126).NextBytes(noise);
        noise.CopyTo(bytes, 512 + 20);
        return bytes;
    }

    // ---------- ZIP ----------

    public static readonly byte[] PlainZip = Zip(("readme.txt", Utf8("just a zip archive")));

    /// <summary>Looks like a Word document, but its main part expands from a few kilobytes to 32 MB.</summary>
    public static readonly byte[] ZipBomb = Zip(
        [.. PackageScaffold("word/document.xml", DocxContentType), ("word/document.xml", new byte[32 * 1024 * 1024])]);

    /// <summary>A workbook in Excel's binary format, written by Excel. From the ExcelDataReader test data (MIT).</summary>
    public static byte[] XlsbValues => File("values.xlsb");

    /// <summary>Written by Excel, with Cyrillic, Romanian and Arabic text. From the ExcelDataReader test data (MIT).</summary>
    public static byte[] XlsbUnicode => File("unicode.xlsb");

    /// <summary>The normal workbook saved as a template, which differs in its content type.</summary>
    public static readonly byte[] XltxTemplate = Xlsx(Workbook, documentType: DocumentFormat.OpenXml.SpreadsheetDocumentType.Template);

    /// <summary>A Word template and a macro-enabled document: the same parts under other content types.</summary>
    public static readonly byte[] DotxTemplate = Docx(P("Template body text"), type: DocumentFormat.OpenXml.WordprocessingDocumentType.Template);

    public static readonly byte[] DocmDocument = Docx(P("Macro document body text"), type: DocumentFormat.OpenXml.WordprocessingDocumentType.MacroEnabledDocument);

    // ---------- PowerPoint ----------

    private static readonly string SlideTable =
        "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"5\" name=\"Table\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr><p:xfrm/>" +
        "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblPr/><a:tblGrid><a:gridCol w=\"100\"/><a:gridCol w=\"100\"/></a:tblGrid>" +
        "<a:tr h=\"10\"><a:tc><a:txBody><a:bodyPr/>" + AP("Region") + "</a:txBody><a:tcPr/></a:tc><a:tc><a:txBody><a:bodyPr/>" + AP("Revenue") + "</a:txBody><a:tcPr/></a:tc></a:tr>" +
        "<a:tr h=\"10\"><a:tc><a:txBody><a:bodyPr/>" + AP("North") + AP("and East") + "</a:txBody><a:tcPr/></a:tc><a:tc><a:txBody><a:bodyPr/>" + AP("1200") + "</a:txBody><a:tcPr/></a:tc></a:tr>" +
        "</a:tbl></a:graphicData></a:graphic></p:graphicFrame>";

    private static readonly Slide[] Deck =
    [
        new(
            // The title is split across runs and a line break; the number and date placeholders are noise.
            "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Title\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"ctrTitle\"/></p:nvPr></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/>" +
                "<a:p><a:r><a:t>Quarterly</a:t></a:r><a:br/><a:r><a:t>review</a:t></a:r></a:p></p:txBody></p:sp>" +
            Shape("subTitle", "Prepared by Finance") +
            Shape("sldNum", "41") +
            Shape("dt", "datesecret") +
            Shape("ftr", "Footer text"),
            NotesShapesXml: Shape("sldImg") + Shape("body", "Greet the audience", "Mention the audit") + Shape("sldNum", "42") + Shape(null, "notespagesecret")),
        new(
            Shape("title", "Results") +
            Shape("body", "Revenue grew", "Costs fell") +
            SlideTable +
            "<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\"7\" name=\"Group\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>" + Shape(null, "Grouped text") + "</p:grpSp>" +
            "<mc:AlternateContent><mc:Choice Requires=\"a14\" xmlns:a14=\"http://schemas.microsoft.com/office/drawing/2010/main\">" + Shape(null, "Preferred text") + "</mc:Choice>" +
                "<mc:Fallback>" + Shape(null, "fallbacksecret") + "</mc:Fallback></mc:AlternateContent>" +
            Shape(null, "Free text box")),
        new(Shape(null, "hidden slide text", NonAscii), NotesShapesXml: Shape("body", "hidden slide note"), Hidden: true),
    ];

    public static readonly byte[] PptxNormal = Pptx(Deck, d =>
    {
        d.PackageProperties.Title = "Quarterly review deck";
        d.PackageProperties.Creator = "Jane Doe";
        d.PackageProperties.Modified = new DateTime(2026, 4, 1, 10, 0, 0, DateTimeKind.Utc);
    });

    public static readonly byte[] PotxTemplate = Pptx([new(Shape("title", "Template slide"))], type: DocumentFormat.OpenXml.PresentationDocumentType.Template);

    public static readonly byte[] PptxNonAscii = Pptx([new(Shape("title", NonAscii))]);

    /// <summary>One slide holding a picture-less, text-less shape.</summary>
    public static readonly byte[] PptxEmpty = Pptx([new(Shape("title"))]);

    public static byte[] PptxPasswordProtected => File("encrypted.pptx");

    public static readonly byte[] PptxTruncated = PptxNormal[..^120];

    /// <summary>A sound package in which one slide is cut off mid-element.</summary>
    public static readonly byte[] PptxCorrupt = Repack(PptxNormal, (name, content) => name.EndsWith("slide2.xml") ? content[..(content.Length / 2)] : content);

    // ---------- OpenDocument ----------

    private const string OdtBody =
        "<text:sequence-decls><text:sequence-decl text:display-outline-level=\"0\" text:name=\"Illustration\"/></text:sequence-decls>" +
        "<text:tracked-changes><text:changed-region text:id=\"ct1\"><text:deletion><office:change-info><dc:creator>Editor</dc:creator>" +
            "<dc:date>2026-03-01T10:00:00</dc:date></office:change-info><text:p>deletedsecret</text:p></text:deletion></text:changed-region></text:tracked-changes>" +
        "<text:h text:outline-level=\"1\">Quarterly report</text:h>" +
        "<text:p>  Revenue <text:span text:style-name=\"T1\">grew</text:span> <text:span>strongly</text:span>\n      across   regions.</text:p>" +
        "<text:p>Price:<text:s/>250<text:line-break/>second line</text:p>" +
        "<text:p>Body with a note<text:note text:id=\"ftn1\" text:note-class=\"footnote\"><text:note-citation>7</text:note-citation>" +
            "<text:note-body><text:p>Footnote text here</text:p></text:note-body></text:note> that continues.</text:p>" +
        "<text:p>Reviewed<office:annotation office:name=\"c1\"><dc:creator>Reviewer</dc:creator><text:p>commentsecret</text:p></office:annotation> text" +
            "<text:change text:change-id=\"ct1\"/>.</text:p>" +
        "<text:list><text:list-item><text:p>First item</text:p></text:list-item><text:list-item><text:p>Second item</text:p></text:list-item></text:list>" +
        "<text:p>Before the box<draw:frame draw:name=\"Frame1\"><draw:text-box><text:p>Inside the box</text:p></draw:text-box></draw:frame></text:p>" +
        "<text:p><draw:frame draw:name=\"Image1\"><draw:image><office:binary-data>aW1hZ2VzZWNyZXQ=</office:binary-data></draw:image>" +
            "<svg:title>titlesecret</svg:title><svg:desc>descsecret</svg:desc></draw:frame>After the image</text:p>" +
        "<table:table table:name=\"Table1\"><table:table-column table:number-columns-repeated=\"2\"/>" +
            "<table:table-row><table:table-cell><text:p>Name</text:p></table:table-cell><table:table-cell><text:p>Quantity</text:p></table:table-cell></table:table-row>" +
            "<table:table-row><table:table-cell><text:p>Widget</text:p><text:p>large</text:p></table:table-cell><table:table-cell><text:p>seven</text:p></table:table-cell></table:table-row>" +
        "</table:table>" +
        "<text:p/>" +
        "<text:p>Last body paragraph</text:p>";

    public static readonly byte[] OdtNormal = Odf("text", OdtBody,
        masterStylesXml:
            "<style:master-page style:name=\"Standard\"><style:header><text:p>Confidential header</text:p></style:header>" +
            "<style:header-left><text:p>Confidential header</text:p></style:header-left>" +
            "<style:footer><text:p>Page <text:page-number text:select-page=\"current\">1</text:page-number></text:p></style:footer></style:master-page>",
        metaXml:
            "<dc:title>Quarterly report</dc:title><meta:initial-creator>Jane Doe</meta:initial-creator><dc:creator>Last Editor</dc:creator>" +
            "<meta:creation-date>2026-03-02T14:11:09.123456789</meta:creation-date><dc:date>2026-03-04T09:30:00Z</dc:date>");

    public static readonly byte[] OdtNonAscii = Odf("text", TP(NonAscii));

    public static readonly byte[] OdtEmpty = Odf("text", "<text:p/>");

    /// <summary>A text template, which declares its own media type.</summary>
    public static readonly byte[] OttTemplate = Odf("text", TP("Template body text"), template: true);

    /// <summary>Breaks the packaging rule: the "mimetype" entry is compressed and comes last.</summary>
    public static readonly byte[] OdtUnordered = Odf("text", TP("Unordered package text"), conforming: false);

    /// <summary>Shaped like a password-protected document: the manifest describes the encryption and the content is unreadable.</summary>
    public static readonly byte[] OdtPasswordProtected = Repack(
        Odf("text", TP("plaintextsecret"), manifestXml:
            "<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\">" +
            "<manifest:file-entry manifest:full-path=\"/\" manifest:media-type=\"application/vnd.oasis.opendocument.text\"/>" +
            "<manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\" manifest:size=\"900\">" +
            "<manifest:encryption-data manifest:checksum-type=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0#sha256-1k\" manifest:checksum=\"AAAA\">" +
            "<manifest:algorithm manifest:algorithm-name=\"http://www.w3.org/2001/04/xmlenc#aes256-cbc\" manifest:initialisation-vector=\"AAAA\"/>" +
            "<manifest:key-derivation manifest:key-derivation-name=\"PBKDF2\" manifest:key-size=\"32\" manifest:iteration-count=\"100000\" manifest:salt=\"AAAA\"/>" +
            "</manifest:encryption-data></manifest:file-entry></manifest:manifest>"),
        (name, content) => name == "content.xml" ? [.. Enumerable.Range(0, 900).Select(i => (byte)((i * 37) + 11))] : content,
        storeFirst: true);

    public static readonly byte[] OdtTruncated = OdtNormal[..^120];

    /// <summary>A sound package whose content is cut off mid-element.</summary>
    public static readonly byte[] OdtCorrupt = Repack(OdtNormal, (name, content) => name == "content.xml" ? content[..(content.Length / 2)] : content, storeFirst: true);

    private static string OdsCell(string type, string attributes, string? displayed) =>
        $"<table:table-cell office:value-type=\"{type}\" {attributes}>{(displayed is null ? string.Empty : TP(displayed))}</table:table-cell>";

    private static string OdsText(string text) => OdsCell("string", string.Empty, text);

    private static string OdsNumber(string value, string displayed) => OdsCell("float", $"office:value=\"{value}\"", displayed);

    private const string OdsStyles =
        "<style:style style:name=\"co1\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"2cm\"/></style:style>" +
        "<style:style style:name=\"ta1\" style:family=\"table\"><style:table-properties table:display=\"true\"/></style:style>" +
        "<style:style style:name=\"ta2\" style:family=\"table\"><style:table-properties table:display=\"false\"/></style:style>";

    /// <summary>The same workbook as <see cref="XlsxNormal"/>. The displayed values are in German formats; the stored ones must be used.</summary>
    public static readonly byte[] OdsNormal = Odf("spreadsheet",
        "<table:table table:name=\"Sales\" table:style-name=\"ta1\"><table:table-column table:style-name=\"co1\" table:number-columns-repeated=\"1024\"/>" +
            "<table:table-row>" + OdsText("Region") + OdsText("Date") + OdsText("Units") + OdsText("Revenue") + OdsText("Shipped") + "</table:table-row>" +
            "<table:table-row>" + OdsText("North") + OdsCell("date", "office:date-value=\"2026-03-02\"", "02.03.26") + OdsNumber("1234567", "1.234.567") +
                OdsNumber("1234.5", "1.234,50") + OdsCell("boolean", "office:boolean-value=\"true\"", "WAHR") + "</table:table-row>" +
            "<table:table-row>" + OdsText("South") + OdsCell("date", "office:date-value=\"2026-03-04T14:30:00\"", "04.03.26 14:30") + OdsNumber("12", "12") +
                OdsNumber("0.125", "0,125") + OdsCell("boolean", "office:boolean-value=\"false\"", "FALSCH") + "</table:table-row>" +
            "<table:table-row><table:table-cell table:number-columns-repeated=\"1024\"/></table:table-row>" +
            "<table:table-row>" + OdsText("Total") + "<table:table-cell/>" +
                OdsCell("float", "table:formula=\"of:=SUM([.C2:.C3])\" office:value=\"1234579\"", "1.234.579") +
                OdsCell("string", "table:formula=\"of:=[.C2]/0\" office:string-value=\"\" calcext:value-type=\"error\"", "#DIV/0!") +
                OdsCell("string", "table:formula=\"of:=UPPER(&quot;done&quot;)\" office:string-value=\"DONE\"", "DONE") + "</table:table-row>" +
            "<table:table-row>" + OdsText("Broken") + OdsCell("string", "table:formula=\"of:=NA()\" calcext:value-type=\"error\"", "#N/A") +
                "<table:table-cell table:number-columns-repeated=\"1022\"/></table:table-row>" +
            "<table:table-row table:number-rows-repeated=\"1048570\"><table:table-cell table:number-columns-repeated=\"1024\"/></table:table-row>" +
        "</table:table>" +
        "<table:table table:name=\"Notes\" table:style-name=\"ta1\">" +
            "<table:table-row><table:table-cell office:value-type=\"string\"><office:annotation><dc:creator>Reviewer</dc:creator><text:p>commentsecret</text:p></office:annotation>" +
                "<text:p>Second sheet note</text:p></table:table-cell></table:table-row>" +
            "<table:table-row>" + OdsText(NonAscii) + "</table:table-row></table:table>" +
        "<table:table table:name=\"Hidden data\" table:style-name=\"ta2\"><table:table-row>" + OdsText("hidden sheet value") + "</table:table-row></table:table>",
        automaticStylesXml: OdsStyles,
        metaXml: "<dc:title>Sales workbook</dc:title><meta:initial-creator>John Roe</meta:initial-creator><meta:creation-date>2026-01-15T08:00:00Z</meta:creation-date>");

    /// <summary>Repeated cells and rows, a merged cell, a time, a percentage and a cell of two paragraphs.</summary>
    public static readonly byte[] OdsRepeats = Odf("spreadsheet",
        "<table:table table:name=\"Grid\">" +
            "<table:table-header-rows><table:table-row>" + OdsText("Header") + "</table:table-row></table:table-header-rows>" +
            "<table:table-row table:number-rows-repeated=\"3\"><table:table-cell table:number-columns-repeated=\"2\" office:value-type=\"string\"><text:p>x</text:p></table:table-cell></table:table-row>" +
            "<table:table-row><table:table-cell table:number-columns-spanned=\"2\" office:value-type=\"string\"><text:p>merged</text:p></table:table-cell><table:covered-table-cell/>" + OdsText("after") + "</table:table-row>" +
            "<table:table-row>" + OdsCell("time", "office:time-value=\"PT14H30M00S\"", "14:30") + OdsCell("percentage", "office:value=\"0.5\"", "50 %") +
                OdsCell("currency", "office:currency=\"EUR\" office:value=\"19.99\"", "19,99 EUR") + "</table:table-row>" +
            "<table:table-row><table:table-cell office:value-type=\"string\"><text:p>line one</text:p><text:p>line two</text:p></table:table-cell>" + OdsText(NonAscii) + "</table:table-row>" +
        "</table:table>");

    public static readonly byte[] OdsEmpty = Odf("spreadsheet",
        "<table:table table:name=\"Sheet1\"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>");

    private static string OdpFrame(string? placeholder, string contentXml) =>
        $"<draw:frame{(placeholder is null ? string.Empty : $" presentation:class=\"{placeholder}\"")} svg:width=\"10cm\" svg:height=\"2cm\"><draw:text-box>{contentXml}</draw:text-box></draw:frame>";

    private const string OdpStyles =
        "<style:style style:name=\"dp1\" style:family=\"drawing-page\"><style:drawing-page-properties presentation:display-footer=\"true\"/></style:style>" +
        "<style:style style:name=\"dp2\" style:family=\"drawing-page\"><style:drawing-page-properties presentation:visibility=\"hidden\"/></style:style>";

    /// <summary>The same deck as <see cref="PptxNormal"/>, apart from the shapes only one of the formats has.</summary>
    public static readonly byte[] OdpNormal = Odf("presentation",
        "<draw:page draw:name=\"page1\" draw:style-name=\"dp1\">" +
            OdpFrame("title", "<text:p>Quarterly<text:line-break/>review</text:p>") +
            OdpFrame("subtitle", TP("Prepared by Finance")) +
            OdpFrame("page-number", "<text:p><text:page-number>41</text:page-number></text:p>") +
            OdpFrame("date-time", TP("datesecret")) +
            OdpFrame("footer", TP("Footer text")) +
            "<presentation:notes draw:style-name=\"dp1\"><draw:page-thumbnail draw:page-number=\"1\" presentation:class=\"page\"/>" +
                OdpFrame("notes", TP("Greet the audience") + TP("Mention the audit")) + OdpFrame("page-number", TP("42")) + OdpFrame(null, TP("notespagesecret")) +
            "</presentation:notes>" +
        "</draw:page>" +
        "<draw:page draw:name=\"page2\" draw:style-name=\"dp1\">" +
            OdpFrame("title", TP("Results")) +
            OdpFrame("outline", "<text:list><text:list-item><text:p>Revenue grew</text:p></text:list-item><text:list-item><text:p>Costs fell</text:p></text:list-item></text:list>") +
            "<draw:frame svg:width=\"10cm\" svg:height=\"2cm\"><table:table><table:table-column/><table:table-column/>" +
                "<table:table-row><table:table-cell><text:p>Region</text:p></table:table-cell><table:table-cell><text:p>Revenue</text:p></table:table-cell></table:table-row>" +
                "<table:table-row><table:table-cell><text:p>North</text:p><text:p>and East</text:p></table:table-cell><table:table-cell><text:p>1200</text:p></table:table-cell></table:table-row>" +
            "</table:table></draw:frame>" +
            "<draw:g>" + OdpFrame(null, TP("Grouped text")) + "</draw:g>" +
            "<draw:custom-shape draw:name=\"Arrow\"><text:p>Shape text</text:p><draw:enhanced-geometry draw:type=\"right-arrow\"/></draw:custom-shape>" +
            "<draw:frame svg:width=\"1cm\" svg:height=\"1cm\"><draw:image><office:binary-data>aW1hZ2VzZWNyZXQ=</office:binary-data></draw:image><svg:title>titlesecret</svg:title></draw:frame>" +
        "</draw:page>" +
        "<draw:page draw:name=\"page3\" draw:style-name=\"dp2\">" + OdpFrame(null, TP("hidden slide text") + TP(NonAscii)) +
            "<presentation:notes>" + OdpFrame("notes", TP("hidden slide note")) + "</presentation:notes></draw:page>",
        automaticStylesXml: OdpStyles,
        metaXml: "<dc:title>Quarterly review deck</dc:title><dc:creator>Jane Doe</dc:creator><dc:date>2026-04-01T10:00:00Z</dc:date>");

    public static readonly byte[] OdpNonAscii = Odf("presentation", "<draw:page draw:name=\"page1\">" + OdpFrame("title", TP(NonAscii)) + "</draw:page>");

    public static readonly byte[] OdpEmpty = Odf("presentation", "<draw:page draw:name=\"page1\">" + OdpFrame("title", "<text:p/>") + "</draw:page>");

    // ---------- SVG and other text ----------

    public static readonly byte[] SvgDrawing = Utf8("""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
        <svg xmlns="http://www.w3.org/2000/svg" width="200" height="100">
          <title>Sales chart</title>
          <style>.label { fill: stylesecret; }</style>
          <script type="text/javascript"><![CDATA[ var scriptsecret = 1; ]]></script>
          <desc>Revenue by region</desc>
          <g><text x="10" y="20">North <tspan>1200</tspan></text><text x="10" y="40">South 800</text></g>
        </svg>
        """.Trim());

    public const string JsonContent = "{\n\"name\": \"Ada Lovelace\",\n\"tags\": [\"math\", \"engines\"]\n}";

    public static readonly byte[] Json = Utf8(JsonContent);

    // ---------- Email ----------

    private static byte[] Eml(params string[] lines) => Utf8(string.Join("\r\n", lines) + "\r\n");

    private static string Base64(string text) => Convert.ToBase64String(Utf8(text));

    /// <summary>Plain and HTML forms of the body, two attachments, and a forwarded message.</summary>
    public static readonly byte[] EmlNormal = Eml(
        "Return-Path: <jane@example.com>",
        "Received: from mail.example.com (mail.example.com [192.0.2.1]) by mx.example.org; Mon, 2 Mar 2026 15:11:10 +0100",
        "From: Jane Doe <jane@example.com>",
        "To: John Roe <john@example.org>, \"Team, Finance\" <finance@example.org>",
        "Cc: audit@example.org",
        "Subject: Quarterly numbers",
        "Date: Mon, 2 Mar 2026 15:11:09 +0100",
        "Message-ID: <headersecret@example.com>",
        "MIME-Version: 1.0",
        "Content-Type: multipart/mixed; boundary=\"outer\"",
        "",
        "preamblesecret",
        "--outer",
        "Content-Type: multipart/alternative; boundary=\"alt\"",
        "",
        "--alt",
        "Content-Type: text/plain; charset=utf-8",
        "Content-Transfer-Encoding: quoted-printable",
        "",
        "Hello John,",
        "",
        "Revenue grew by 12 =E2=82=AC this quarter, which is more than we =",
        "expected.",
        "",
        "--alt",
        "Content-Type: text/html; charset=utf-8",
        "",
        "<html><body><p>htmlformsecret</p></body></html>",
        "--alt--",
        "--outer",
        "Content-Type: application/pdf; name=\"report.pdf\"",
        "Content-Disposition: attachment; filename=\"report.pdf\"",
        "Content-Transfer-Encoding: base64",
        "",
        Base64("attachmentsecret attachmentsecret"),
        "--outer",
        "Content-Type: image/png",
        "Content-ID: <logo@example.com>",
        "Content-Disposition: inline",
        "Content-Transfer-Encoding: base64",
        "",
        Base64("inlineimagesecret"),
        "--outer",
        "Content-Type: application/octet-stream",
        "Content-Disposition: attachment; filename*=UTF-8''%C3%9Cbersicht%202026.xlsx",
        "Content-Transfer-Encoding: base64",
        "",
        Base64("attachmentsecret"),
        "--outer",
        "Content-Type: message/rfc822",
        "Content-Disposition: attachment; filename=\"forwarded.eml\"",
        "",
        "From: Auditor <auditor@example.net>",
        "To: jane@example.com",
        "Subject: Audit findings",
        "Date: Fri, 27 Feb 2026 09:00:00 +0000",
        "Content-Type: text/plain; charset=us-ascii",
        "",
        "No findings this year.",
        "--outer--",
        "epiloguesecret");

    /// <summary>An encoded subject and sender name, and a base64 body.</summary>
    public static readonly byte[] EmlNonAscii = Eml(
        $"From: =?UTF-8?B?{Base64("Zoë Café")}?= <zoe@example.com>",
        "To: john@example.org",
        $"Subject: =?UTF-8?B?{Base64(NonAscii)}?=",
        "Date: Tue, 3 Mar 2026 08:00:00 +0000",
        "MIME-Version: 1.0",
        "Content-Type: text/plain; charset=utf-8",
        "Content-Transfer-Encoding: base64",
        "",
        Base64(NonAscii + "\r\n"));

    /// <summary>Only an HTML body, in Windows-1252.</summary>
    public static readonly byte[] EmlHtmlOnly = Windows1252.GetBytes(string.Join("\r\n",
        "Subject: Newsletter",
        "From: news@example.com",
        "MIME-Version: 1.0",
        "Content-Type: multipart/related; boundary=\"rel\"",
        "",
        "--rel",
        "Content-Type: text/html; charset=windows-1252",
        "Content-Transfer-Encoding: 8bit",
        "",
        "<html><head><title>titlesecret</title><style>p { color: stylesecret; }</style></head><body>",
        "<h1>Spring café menu</h1><p>Fish &amp; chips<br>Crème brûlée</p><script>scriptsecret()</script>",
        "<table><tr><td>Tea</td><td>3</td></tr></table></body></html>",
        "--rel",
        "Content-Type: image/gif; name=\"header.gif\"",
        "Content-ID: <header>",
        "Content-Disposition: inline; filename=\"header.gif\"",
        "Content-Transfer-Encoding: base64",
        "",
        "R0lGODlhAQABAAAAACw=",
        "--rel--",
        ""));

    /// <summary>No MIME headers at all: the oldest form of a message.</summary>
    public static readonly byte[] EmlBare = Eml("Subject: Lunch", "From: bob@example.com", "", "Noon at the usual place?");

    /// <summary>S/MIME: the whole body is one encrypted blob.</summary>
    public static readonly byte[] EmlEncrypted = Eml(
        "From: jane@example.com",
        "To: john@example.org",
        "Subject: Confidential",
        "MIME-Version: 1.0",
        "Content-Type: application/pkcs7-mime; smime-type=enveloped-data; name=\"smime.p7m\"",
        "Content-Disposition: attachment; filename=\"smime.p7m\"",
        "Content-Transfer-Encoding: base64",
        "",
        Base64("encryptedsecret encryptedsecret"));

    /// <summary>Text, but not a message.</summary>
    public static readonly byte[] EmlNotAMessage = Utf8("Dear John,\n\nNote: this is only a letter saved under the wrong name.\n");

    // ---------- CSV ----------

    public const string CsvRows =
        "Name\tCity\tNote\n" +
        "Ada Lovelace\tLondon\tWrote \"notes\", at length\n" +
        "Grace Hopper\tArlington\n" +
        "Linus\tHelsinki\tkernel; git";

    public static readonly byte[] CsvNormal = Utf8(
        "Name,City,Note\r\n" +
        "Ada Lovelace,London,\"Wrote \"\"notes\"\", at length\"\r\n" +
        "\r\n" +
        "Grace Hopper,Arlington,\r\n" +
        "Linus,Helsinki,kernel; git\r\n");

    public static readonly byte[] CsvNonAscii = Utf8($"word,translation\n{NonAscii},{NonAscii}\n");

    public static readonly byte[] CsvSemicolons = Utf8("Name;Amount\nAda;1,5\nGrace;2,25\n");

    public static readonly byte[] Tsv = Utf8("Name\tAmount\nAda\t1,5\nGrace\t2;25\n");

    /// <summary>No byte order mark and not valid UTF-8.</summary>
    public static readonly byte[] CsvWindows1252 = Windows1252.GetBytes("Name,Drink\nZoë,café crème\n");

    public static readonly byte[] CsvUtf16Bom = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes($"word,note\n{NonAscii},second\n")];

    public static readonly byte[] CsvBlank = Utf8("\n  \n,,\n");

    // ---------- HTML ----------

    private const string HtmlPage = """
        <!DOCTYPE html>
        <html>
        <head>
          <meta charset="windows-1252">
          <title>Café Menu</title>
          <meta name="Author" content="Jane Doe">
          <style>.headsecret { color: red; }</style>
          <script>var a = "scriptsecret";</script>
        </head>
        <body>
          <h1>Welcome to the caf&eacute;</h1>
          <p>Fish &amp; chips cost &pound;5 &lt;today&gt;.
             Crème brûlée too.</p>
          <div hidden>hiddensecret</div>
          <noscript>noscriptsecret</noscript>
          <template><p>templatesecret</p></template>
          <svg><text>svgsecret</text></svg>
          <!-- commentsecret -->
          <p>Visit <a href="https://example.com/urlsecret" title="titlesecret">our site</a> for <b>bold</b><i>italic</i> text.</p>
          <img src="https://example.com/imgsecret.png" alt="A red bicycle">
          <table>
            <tr><th>Item</th><th>Price</th></tr>
            <tr><td>Tea</td><td>2.50</td></tr>
          </table>
          <ul><li>One</li><li>Two</li></ul>
          <pre>keep   these
          lines</pre>
          <script>document.write("bodyscriptsecret")</script>
          <style>body { margin: 0; } .bodystylesecret {}</style>
        </body>
        </html>
        """;

    /// <summary>Encoded as Windows-1252, as its meta charset declares.</summary>
    public static readonly byte[] HtmlNormal = Windows1252.GetBytes(HtmlPage);

    public static readonly byte[] HtmlNonAscii = Utf8($"<html><head><title>T</title></head><body><p>{NonAscii}</p></body></html>");

    public static readonly byte[] HtmlMalformed = Utf8(
        "<html><body><p>Unclosed <b>bold <div>block</p></i><table><tr><td>cell<td>other</table><<<>>> &bogus; tail text </span></zzz");

    public static readonly byte[] HtmlEmpty = Utf8("<!DOCTYPE html><html><head><title></title></head><body>  </body></html>");

    // ---------- XML ----------

    public static readonly byte[] XmlNormal = Utf8("""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE catalog [<!ELEMENT catalog ANY>]>
        <!-- commentsecret -->
        <?render pisecret?>
        <catalog xmlns:x="urn:namespacesecret" id="attributevalue">
          <book lang="english">
            <title>Dune</title>
            <note><![CDATA[Raw <b>cdata</b> & text]]></note>
            <nested><deep>Deep value</deep></nested>
          </book>
        </catalog>
        """.Trim());

    /// <summary>UTF-16 with a byte order mark.</summary>
    public static readonly byte[] XmlNonAscii =
        [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes($"<?xml version=\"1.0\" encoding=\"UTF-16\"?><doc><line>{NonAscii}</line></doc>")];

    public static readonly byte[] XmlMalformed = Utf8("<root><open>text</root>");

    /// <summary>References an external entity that points at <paramref name="targetPath"/>.</summary>
    public static byte[] XmlExternalEntity(string targetPath) => Utf8(
        $"<?xml version=\"1.0\"?><!DOCTYPE data [<!ENTITY xxe SYSTEM \"{new Uri(targetPath).AbsoluteUri}\">]><data>before &xxe; after</data>");

    // ---------- Plain text ----------

    public const string TextContent = "Plain text with accents: café, naïve, déjà vu.\nSecond line.";

    public static readonly byte[] TextUtf8 = Utf8(TextContent + " " + NonAscii);

    public static readonly byte[] TextUtf8Bom = [.. Encoding.UTF8.GetPreamble(), .. Utf8(TextContent)];

    public static readonly byte[] TextUtf16Bom = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(TextContent + " " + NonAscii)];

    public static readonly byte[] TextWindows1252 = Windows1252.GetBytes(TextContent);

    public const string MarkdownContent = "# Release notes\n\n* **Bold** item with `code`\n* [A link](https://example.com)\n\n> Quote\n\n| a | b |\n|---|---|";

    public static readonly byte[] Markdown = Utf8(MarkdownContent);

    // ---------- Foreign content ----------

    /// <summary>Deterministic binary noise, beginning with a null byte.</summary>
    public static readonly byte[] RandomBytes = CreateRandomBytes();

    private static byte[] CreateRandomBytes()
    {
        var bytes = new byte[4096];
        new Random(20261125).NextBytes(bytes);
        bytes[0] = 0x00;
        bytes[1] = 0x9F;
        return bytes;
    }

    /// <summary>Valid fixtures per format id: the normal file first, then the non-ASCII one.</summary>
    public static IReadOnlyDictionary<string, byte[][]> ByFormat { get; } = new Dictionary<string, byte[][]>
    {
        ["pdf"] = [PdfNormal, PdfNonAscii, PdfTable, PdfEmpty, PdfImageOnly, PdfLigatures, PdfOwnerPasswordOnly],
        ["word"] = [DocxNormal, DocxNonAscii, DocxEmpty, DotxTemplate, DocmDocument],
        ["excel"] = [XlsxNormal, XlsmWithMacro, XlsxEmpty, XlsbValues, XlsbUnicode, XltxTemplate],
        ["excel-legacy"] = [XlsNormal, XlsDefaultPassword, XlsEmpty],
        ["powerpoint"] = [PptxNormal, PptxNonAscii, PptxEmpty, PotxTemplate],
        ["opendocument-text"] = [OdtNormal, OdtNonAscii, OdtEmpty, OttTemplate, OdtUnordered],
        ["opendocument-spreadsheet"] = [OdsNormal, OdsRepeats, OdsEmpty],
        ["opendocument-presentation"] = [OdpNormal, OdpNonAscii, OdpEmpty],
        ["csv"] = [CsvNormal, CsvNonAscii, CsvSemicolons, Tsv, CsvWindows1252, CsvUtf16Bom],
        ["email"] = [EmlNormal, EmlNonAscii, EmlHtmlOnly, EmlBare, EmlEncrypted],
        ["html"] = [HtmlNormal, HtmlNonAscii, HtmlMalformed, HtmlEmpty],
        ["xml"] = [XmlNormal, XmlNonAscii],
        ["text"] = [TextUtf8, TextUtf16Bom, TextUtf8Bom, TextWindows1252, Markdown],
    };
}
