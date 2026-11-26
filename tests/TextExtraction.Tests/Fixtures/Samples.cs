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

    public static readonly byte[] PptxNonAscii = Pptx([new(Shape("title", NonAscii))]);

    /// <summary>One slide holding a picture-less, text-less shape.</summary>
    public static readonly byte[] PptxEmpty = Pptx([new(Shape("title"))]);

    public static byte[] PptxPasswordProtected => File("encrypted.pptx");

    public static readonly byte[] PptxTruncated = PptxNormal[..^120];

    /// <summary>A sound package in which one slide is cut off mid-element.</summary>
    public static readonly byte[] PptxCorrupt = Repack(PptxNormal, (name, content) => name.EndsWith("slide2.xml") ? content[..(content.Length / 2)] : content);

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
        ["docx"] = [DocxNormal, DocxNonAscii, DocxEmpty],
        ["xlsx"] = [XlsxNormal, XlsmWithMacro, XlsxEmpty],
        ["xls"] = [XlsNormal, XlsDefaultPassword, XlsEmpty],
        ["pptx"] = [PptxNormal, PptxNonAscii, PptxEmpty],
        ["csv"] = [CsvNormal, CsvNonAscii, CsvSemicolons, Tsv, CsvWindows1252, CsvUtf16Bom],
        ["html"] = [HtmlNormal, HtmlNonAscii, HtmlMalformed, HtmlEmpty],
        ["xml"] = [XmlNormal, XmlNonAscii],
        ["text"] = [TextUtf8, TextUtf16Bom, TextUtf8Bom, TextWindows1252, Markdown],
    };
}
