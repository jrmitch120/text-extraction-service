using TextExtraction.Core;
using TextExtraction.Tests.Fixtures;

namespace TextExtraction.Tests;

/// <summary>What each format extracts, checked through the in-process pipeline (no HTTP).</summary>
public sealed class FormatTests : IDisposable
{
    private readonly InProcessPipeline _pipeline = new();

    public void Dispose() => _pipeline.Dispose();

    private static void AssertInOrder(string text, params string[] parts)
    {
        var from = 0;
        foreach (var part in parts)
        {
            var at = text.IndexOf(part, from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"Expected to find \"{part}\" after position {from} in:\n{text}");
            from = at + part.Length;
        }
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    // ---------- PDF ----------

    [Fact]
    public async Task Pdf_returns_one_segment_per_page_in_order_with_metadata()
    {
        var result = await _pipeline.ExtractAsync(Samples.PdfNormal, "contract.pdf");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("pdf", result.FormatId);
        Assert.Equal(3, result.Segments.Count);
        Assert.All(result.Segments, s => Assert.Equal(SegmentKind.Page, s.Kind));
        Assert.Equal([1, 2, 3], result.Segments.Select(s => s.Index));
        Assert.Equal("Master Services Agreement\nThis is the first page of the contract.", result.Segments[0].Text);
        Assert.Equal("Second page heading\nPayment is due within thirty days.", result.Segments[1].Text);
        Assert.Equal("Third page: signatures follow.", result.Segments[2].Text);
        Assert.Equal(string.Join("\n\n", result.Segments.Select(s => s.Text)), result.Text);
        Assert.Equal(new DocumentMetadata(
            "Master Services Agreement", "Jane Doe",
            new DateTimeOffset(2026, 3, 2, 14, 11, 9, TimeSpan.Zero), new DateTimeOffset(2026, 3, 4, 9, 30, 0, TimeSpan.Zero), 3), result.Metadata);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Pdf_keeps_non_ascii_text()
    {
        var result = await _pipeline.ExtractAsync(Samples.PdfNonAscii, "unicode.pdf");
        Assert.Contains(Samples.NonAscii, result.Text);
    }

    [Fact]
    public async Task Pdf_table_cells_are_all_extracted()
    {
        var result = await _pipeline.ExtractAsync(Samples.PdfTable, "table.pdf");
        Assert.All(new[] { "Item", "Quantity", "Price", "Widget", "seven", "19.99", "Gadget", "twelve", "5.00" },
            cell => Assert.Contains(cell, result.Text));
    }

    [Fact]
    public async Task Pdf_ligatures_are_expanded_by_the_normalizer()
    {
        var result = await _pipeline.ExtractAsync(Samples.PdfLigatures, "ligatures.pdf");
        Assert.Equal("The financial flow was efficient and official.", result.Text);
    }

    [Fact]
    public async Task Pdf_without_a_text_layer_needs_ocr()
    {
        var result = await _pipeline.ExtractAsync(Samples.PdfImageOnly, "scan.pdf");
        Assert.Equal(ExtractionStatus.NeedsOcr, result.Status);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(2, result.Segments.Count);
        Assert.Equal(2, result.Metadata.PageCount);
    }

    [Fact]
    public async Task Pdf_without_pages_is_empty()
    {
        var result = await _pipeline.ExtractAsync(Samples.PdfEmpty, "empty.pdf");
        Assert.Equal(ExtractionStatus.Empty, result.Status);
        Assert.Empty(result.Segments);
        Assert.Equal(0, result.Metadata.PageCount);
    }

    [Fact]
    public async Task Pdf_that_opens_with_the_empty_password_is_read()
    {
        var result = await _pipeline.ExtractAsync(Samples.PdfOwnerPasswordOnly, "owner.pdf");
        Assert.Equal("Readable despite encryption", result.Text);
    }

    [Fact]
    public async Task Pdf_failures_are_mapped()
    {
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.PdfPasswordProtected, "locked.pdf"));
        var corrupt = await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.PdfCorrupt, "broken.pdf"));
        Assert.NotNull(corrupt.InnerException);
    }

    [Fact]
    public async Task Pdf_over_the_page_limit_is_rejected()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:MaxPages"] = "2" });
        var ex = await Assert.ThrowsAsync<LimitExceededException>(() => pipeline.ExtractAsync(Samples.PdfNormal, "contract.pdf"));
        Assert.Equal(LimitKind.Pages, ex.Limit);
    }

    [Fact]
    public async Task Pdf_ocr_threshold_is_configurable()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:Pdf:MinCharsPerPage"] = "500" });
        Assert.Equal(ExtractionStatus.NeedsOcr, (await pipeline.ExtractAsync(Samples.PdfNormal, "contract.pdf")).Status);
    }

    // ---------- Word ----------

    [Fact]
    public async Task Docx_returns_body_notes_headers_and_footers_in_order()
    {
        var result = await _pipeline.ExtractAsync(Samples.DocxNormal, "report.docx");
        var text = result.Text;

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("word", result.FormatId);
        var segment = Assert.Single(result.Segments);
        Assert.Equal((SegmentKind.Document, 1, null), (segment.Kind, segment.Index, segment.Label));
        Assert.Equal(text, segment.Text);

        AssertInOrder(text,
            "Quarterly report\n", "First\ttabbed\nafter break\n", "field result\n", "hyperlink text\n", "content control text\n",
            "Body with a note\n", "Last body paragraph\n", "Footnote text here\n", "Endnote text here\n",
            "Confidential header\n", "First page header\n", "Page footer");
        Assert.Equal(1, Count(text, "Confidential header"));
        Assert.Equal(new DocumentMetadata("Quarterly report", "Jane Doe",
            new DateTimeOffset(2026, 3, 2, 14, 11, 9, TimeSpan.Zero), new DateTimeOffset(2026, 3, 4, 9, 30, 0, TimeSpan.Zero), null), result.Metadata);
    }

    [Fact]
    public async Task Docx_includes_insertions_and_excludes_deletions_and_field_codes()
    {
        var text = (await _pipeline.ExtractAsync(Samples.DocxNormal, "report.docx")).Text;
        Assert.Contains("The price is 250 dollars.", text);
        Assert.DoesNotContain("100", text);
        Assert.DoesNotContain("HYPERLINK", text);
        Assert.DoesNotContain("fieldcode", text);
        Assert.DoesNotContain("controlalias", text);
    }

    [Fact]
    public async Task Docx_text_box_content_appears_once()
    {
        var text = (await _pipeline.ExtractAsync(Samples.DocxNormal, "report.docx")).Text;
        AssertInOrder(text, "Before the box", "Text box content");
        Assert.Equal(1, Count(text, "Text box content"));
    }

    [Fact]
    public async Task Docx_tables_use_tabs_between_cells_and_newlines_between_rows()
    {
        var text = (await _pipeline.ExtractAsync(Samples.DocxNormal, "report.docx")).Text;
        Assert.Contains("\nName\tQuantity\nWidget\tseven\tinner A\tinner B\n", text);
    }

    [Fact]
    public async Task Docx_keeps_non_ascii_text_and_reports_empty_documents()
    {
        Assert.Equal(Samples.NonAscii, (await _pipeline.ExtractAsync(Samples.DocxNonAscii, "unicode.docx")).Text);

        var empty = await _pipeline.ExtractAsync(Samples.DocxEmpty, "empty.docx");
        Assert.Equal(ExtractionStatus.Empty, empty.Status);
        Assert.Equal(string.Empty, empty.Text);
    }

    [Fact]
    public async Task Docx_failures_are_mapped()
    {
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.DocxPasswordProtected, "locked.docx"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.DocxCorrupt, "broken.docx"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.DocxTruncated, "truncated.docx"));
    }

    // ---------- Excel ----------

    private const string SalesSheet =
        "Region\tDate\tUnits\tRevenue\tShipped\n" +
        "North\t2026-03-02\t1234567\t1234.5\tTRUE\n" +
        "South\t2026-03-04 14:30:00\t12\t0.125\tFALSE\n" +
        "Total\t1234579\tDONE\n" +
        "Broken";

    [Fact]
    public async Task Xlsx_returns_one_segment_per_sheet_with_cached_values_and_iso_dates()
    {
        var result = await _pipeline.ExtractAsync(Samples.XlsxNormal, "sales.xlsx");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("excel", result.FormatId);
        Assert.Equal(3, result.Segments.Count);
        Assert.All(result.Segments, s => Assert.Equal(SegmentKind.Sheet, s.Kind));
        Assert.Equal([1, 2, 3], result.Segments.Select(s => s.Index));
        Assert.Equal(["Sales", "Notes", "Hidden data"], result.Segments.Select(s => s.Label));
        Assert.Equal(SalesSheet, result.Segments[0].Text);
        Assert.Equal("Second sheet note\n" + Samples.NonAscii, result.Segments[1].Text);
        Assert.Equal("hidden sheet value", result.Segments[2].Text);

        // Sheet names lead each sheet's rows in the assembled text.
        Assert.Equal(
            "Sales\n" + SalesSheet + "\n\nNotes\nSecond sheet note\n" + Samples.NonAscii + "\n\nHidden data\nhidden sheet value",
            result.Text);

        Assert.DoesNotContain("SUM", result.Text);
        Assert.DoesNotContain("UPPER", result.Text);
        Assert.DoesNotContain("#DIV", result.Text);
        Assert.DoesNotContain("#N/A", result.Text);
        Assert.Equal(new DocumentMetadata("Sales workbook", "John Roe", new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero), null, null), result.Metadata);
    }

    [Fact]
    public async Task Xlsm_with_a_macro_extracts_the_same_as_its_xlsx_equivalent()
    {
        var xlsx = await _pipeline.ExtractAsync(Samples.XlsxNormal, "sales.xlsx");
        var xlsm = await _pipeline.ExtractAsync(Samples.XlsmWithMacro, "sales.xlsm");

        Assert.Equal("excel", xlsm.FormatId);
        Assert.Equal(xlsx.Text, xlsm.Text);
        Assert.Equal(xlsx.Segments, xlsm.Segments);
        Assert.Empty(xlsm.Warnings);
    }

    [Fact]
    public async Task Xlsx_hidden_sheets_can_be_left_out()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:Xlsx:IncludeHiddenSheets"] = "false" });
        var result = await pipeline.ExtractAsync(Samples.XlsxNormal, "sales.xlsx");
        Assert.Equal(["Sales", "Notes"], result.Segments.Select(s => s.Label));
        Assert.DoesNotContain("hidden sheet value", result.Text);
    }

    [Fact]
    public async Task Xlsx_empty_workbook_is_empty()
    {
        var result = await _pipeline.ExtractAsync(Samples.XlsxEmpty, "empty.xlsx");
        Assert.Equal(ExtractionStatus.Empty, result.Status);
        Assert.Equal(string.Empty, result.Text);
        Assert.Single(result.Segments);
    }

    [Fact]
    public async Task Xlsx_failures_are_mapped()
    {
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.XlsxPasswordProtected, "locked.xlsx"));
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.XlsxPasswordProtected, "locked.xlsm"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.XlsxCorrupt, "broken.xlsx"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.XlsxTruncated, "truncated.xlsx"));
    }

    // ---------- Legacy Excel ----------

    [Fact]
    public async Task Xls_extracts_the_same_text_as_its_xlsx_equivalent()
    {
        var xlsx = await _pipeline.ExtractAsync(Samples.XlsxNormal, "sales.xlsx");
        var xls = await _pipeline.ExtractAsync(Samples.XlsNormal, "sales.xls");

        Assert.Equal(ExtractionStatus.Succeeded, xls.Status);
        Assert.Equal("excel-legacy", xls.FormatId);
        Assert.Equal(SalesSheet, xls.Segments[0].Text);
        Assert.Equal(xlsx.Segments, xls.Segments);
        Assert.Equal(xlsx.Text, xls.Text);
        Assert.Empty(xls.Warnings);

        // Document properties are not read from the legacy format.
        Assert.Equal(DocumentMetadata.None, xls.Metadata);
    }

    [Fact]
    public async Task Xls_hidden_sheets_follow_the_xlsx_setting()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:Xlsx:IncludeHiddenSheets"] = "false" });
        var result = await pipeline.ExtractAsync(Samples.XlsNormal, "sales.xls");
        Assert.Equal(["Sales", "Notes"], result.Segments.Select(s => s.Label));
        Assert.DoesNotContain("hidden sheet value", result.Text);
    }

    [Fact]
    public async Task Xls_empty_workbook_is_empty()
    {
        var result = await _pipeline.ExtractAsync(Samples.XlsEmpty, "empty.xls");
        Assert.Equal(ExtractionStatus.Empty, result.Status);
        Assert.Equal(string.Empty, result.Text);
        Assert.Single(result.Segments);
    }

    [Fact]
    public async Task Xls_protected_only_by_the_default_password_is_read()
    {
        var result = await _pipeline.ExtractAsync(Samples.XlsDefaultPassword, "protected.xls");
        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("structure protected cell\n" + Samples.NonAscii, result.Segments.Single().Text);
    }

    [Fact]
    public async Task Xls_failures_are_mapped()
    {
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.XlsPasswordProtected, "locked.xls"));
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.XlsPasswordProtected, "locked.xlsx"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.XlsCorrupt, "broken.xls"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.XlsTruncated, "truncated.xls"));

        // Another kind of compound file under the .xls name is not a workbook.
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => _pipeline.ExtractAsync(Samples.DocxPasswordProtected, "letter.xls"));
    }

    // ---------- PowerPoint ----------

    private const string Slide1 = "Quarterly\nreview\nPrepared by Finance\nFooter text\nGreet the audience\nMention the audit";

    private const string Slide2 =
        "Results\nRevenue grew\nCosts fell\n" +
        "Region\tRevenue\n" +
        "North and East\t1200\n" +
        "Grouped text\nPreferred text\nFree text box";

    [Fact]
    public async Task Pptx_returns_one_segment_per_slide_in_presentation_order_with_notes()
    {
        var result = await _pipeline.ExtractAsync(Samples.PptxNormal, "deck.pptx");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("powerpoint", result.FormatId);
        Assert.All(result.Segments, s => Assert.Equal(SegmentKind.Slide, s.Kind));
        Assert.Equal([1, 2, 3], result.Segments.Select(s => s.Index));
        Assert.Equal(["Quarterly review", "Results", null], result.Segments.Select(s => s.Label));
        Assert.Equal(Slide1, result.Segments[0].Text);
        Assert.Equal(Slide2, result.Segments[1].Text);
        Assert.Equal("hidden slide text\n" + Samples.NonAscii + "\nhidden slide note", result.Segments[2].Text);
        Assert.Equal(Slide1 + "\n\n" + Slide2 + "\n\n" + result.Segments[2].Text, result.Text);
        Assert.Empty(result.Warnings);

        // Slide number and date placeholders, the rest of the notes page, alt text and fallback content are left out.
        Assert.DoesNotContain("41", result.Text);
        Assert.DoesNotContain("42", result.Text);
        Assert.DoesNotContain("secret", result.Text);
        Assert.Equal(
            new DocumentMetadata("Quarterly review deck", "Jane Doe", null, new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero), null),
            result.Metadata);
    }

    [Theory]
    [InlineData("show.ppsx")]
    [InlineData("macros.pptm")]
    [InlineData("misnamed.docx")]
    [InlineData("noextension")]
    public async Task Pptx_is_recognized_by_content(string fileName)
    {
        var result = await _pipeline.ExtractAsync(Samples.PptxNormal, fileName);
        Assert.Equal("powerpoint", result.FormatId);
    }

    [Fact]
    public async Task Pptx_notes_and_hidden_slides_can_be_left_out()
    {
        using var pipeline = new InProcessPipeline(new()
        {
            ["Extraction:Pptx:IncludeSpeakerNotes"] = "false",
            ["Extraction:Pptx:IncludeHiddenSlides"] = "false",
        });
        var result = await pipeline.ExtractAsync(Samples.PptxNormal, "deck.pptx");

        // A skipped slide keeps its number.
        Assert.Equal([1, 2], result.Segments.Select(s => s.Index));
        Assert.Equal("Quarterly\nreview\nPrepared by Finance\nFooter text", result.Segments[0].Text);
        Assert.DoesNotContain("Greet the audience", result.Text);
        Assert.DoesNotContain("hidden slide", result.Text);
    }

    [Fact]
    public async Task Pptx_without_text_is_empty()
    {
        var result = await _pipeline.ExtractAsync(Samples.PptxEmpty, "empty.pptx");
        Assert.Equal(ExtractionStatus.Empty, result.Status);
        Assert.Equal(string.Empty, result.Text);
        Assert.Single(result.Segments);
        Assert.Null(result.Segments[0].Label);
    }

    [Fact]
    public async Task Pptx_slide_count_is_held_to_the_page_limit()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:MaxPages"] = "2" });
        var ex = await Assert.ThrowsAsync<LimitExceededException>(() => pipeline.ExtractAsync(Samples.PptxNormal, "deck.pptx"));
        Assert.Equal(LimitKind.Pages, ex.Limit);
    }

    [Fact]
    public async Task Pptx_failures_are_mapped()
    {
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.PptxPasswordProtected, "locked.pptx"));
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.PptxPasswordProtected, "locked.ppsx"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.PptxCorrupt, "broken.pptx"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.PptxTruncated, "truncated.pptx"));
    }

    // ---------- Office variants ----------

    [Theory]
    [InlineData("word", "letter.dotx")]
    [InlineData("word", "letter.docm")]
    [InlineData("word", "letter.dotm")]
    [InlineData("excel", "sales.xltx")]
    [InlineData("excel", "sales.xltm")]
    [InlineData("powerpoint", "deck.potx")]
    [InlineData("powerpoint", "deck.potm")]
    public async Task Office_templates_and_macro_variants_are_listed_extensions(string format, string fileName)
    {
        var result = await _pipeline.ExtractAsync(Samples.ByFormat[format][0], fileName);
        Assert.Equal(format, result.FormatId);
        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Office_files_saved_as_templates_or_with_macros_are_read()
    {
        var dotx = await _pipeline.ExtractAsync(Samples.DotxTemplate, "letter.dotx");
        Assert.Equal(("word", "Template body text"), (dotx.FormatId, dotx.Text));

        var docm = await _pipeline.ExtractAsync(Samples.DocmDocument, "letter.docm");
        Assert.Equal(("word", "Macro document body text"), (docm.FormatId, docm.Text));

        var xlsx = await _pipeline.ExtractAsync(Samples.XlsxNormal, "sales.xlsx");
        var xltx = await _pipeline.ExtractAsync(Samples.XltxTemplate, "sales.xltx");
        Assert.Equal("excel", xltx.FormatId);
        Assert.Equal(xlsx.Segments, xltx.Segments);

        var potx = await _pipeline.ExtractAsync(Samples.PotxTemplate, "deck.potx");
        Assert.Equal(("powerpoint", "Template slide"), (potx.FormatId, potx.Text));

        Assert.All(new[] { dotx, docm, xltx, potx }, r => Assert.Empty(r.Warnings));
    }

    [Fact]
    public async Task Xlsb_binary_workbooks_are_read_by_the_excel_extractor()
    {
        var result = await _pipeline.ExtractAsync(Samples.XlsbValues, "values.xlsb");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("excel", result.FormatId);
        Assert.Equal(["Sheet1", "Sheet2", "Sheet3"], result.Segments.Select(s => s.Label));
        Assert.StartsWith(
            "1\t1.02\t2009-05-11\t1\tnext value is null\t2009-05-07 11:01:02\n" +
            "2\t2.04\t2009-05-18\t1\t2009-05-08 11:01:02\n",
            result.Segments[0].Text);
        Assert.Equal(30, result.Segments[0].Text.Split('\n').Length);
        Assert.Equal(string.Empty, result.Segments[1].Text);
        Assert.Empty(result.Warnings);

        var unicode = await _pipeline.ExtractAsync(Samples.XlsbUnicode, "unicode.xlsb");
        Assert.Contains("\u00E9\u0417\t\u00E0\u00E7\t\u0163\u015F\thj\t\u0415\u0416\u0417\taaaa", unicode.Text);
        Assert.Contains("\u0629\u0629\u0644\u0643", unicode.Text);
        Assert.NotNull(unicode.Metadata.ModifiedUtc);
    }

    // ---------- OpenDocument ----------

    [Fact]
    public async Task Odt_returns_body_then_notes_then_headers_and_footers()
    {
        var result = await _pipeline.ExtractAsync(Samples.OdtNormal, "report.odt");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("opendocument-text", result.FormatId);
        var segment = Assert.Single(result.Segments);
        Assert.Equal(SegmentKind.Document, segment.Kind);
        Assert.Equal(
            "Quarterly report\n" +
            "Revenue grew strongly across regions.\n" +
            "Price: 250\n" +
            "second line\n" +
            "Body with a note that continues.\n" +
            "Reviewed text.\n" +
            "First item\n" +
            "Second item\n" +
            "Before the box\n" +
            "Inside the box\n\n" +
            "After the image\n" +
            "Name\tQuantity\n" +
            "Widget large\tseven\n\n" +
            "Last body paragraph\n" +
            "Footnote text here\n" +
            "Confidential header\n" +
            "Page 1",
            result.Text);
        Assert.Empty(result.Warnings);

        // Tracked deletions, comments, picture data and descriptions are left out.
        Assert.DoesNotContain("secret", result.Text);
        Assert.Equal(
            new DocumentMetadata("Quarterly report", "Jane Doe", new DateTimeOffset(2026, 3, 2, 14, 11, 9, TimeSpan.Zero), new DateTimeOffset(2026, 3, 4, 9, 30, 0, TimeSpan.Zero), null),
            result.Metadata);
    }

    [Fact]
    public async Task Odt_templates_and_loosely_packaged_files_are_recognized()
    {
        var template = await _pipeline.ExtractAsync(Samples.OttTemplate, "letter.ott");
        Assert.Equal(("opendocument-text", "Template body text"), (template.FormatId, template.Text));
        Assert.Empty(template.Warnings);

        var unordered = await _pipeline.ExtractAsync(Samples.OdtUnordered, "noextension");
        Assert.Equal(("opendocument-text", "Unordered package text"), (unordered.FormatId, unordered.Text));

        var empty = await _pipeline.ExtractAsync(Samples.OdtEmpty, "empty.odt");
        Assert.Equal(ExtractionStatus.Empty, empty.Status);
    }

    [Fact]
    public async Task Ods_matches_its_xlsx_equivalent_using_stored_values_not_displayed_ones()
    {
        var xlsx = await _pipeline.ExtractAsync(Samples.XlsxNormal, "sales.xlsx");
        var ods = await _pipeline.ExtractAsync(Samples.OdsNormal, "sales.ods");

        Assert.Equal(ExtractionStatus.Succeeded, ods.Status);
        Assert.Equal("opendocument-spreadsheet", ods.FormatId);
        Assert.Equal(SalesSheet, ods.Segments[0].Text);
        Assert.Equal(xlsx.Segments, ods.Segments);
        Assert.Equal(xlsx.Text, ods.Text);
        Assert.Equal(xlsx.Metadata, ods.Metadata);
        Assert.Empty(ods.Warnings);
        Assert.DoesNotContain("secret", ods.Text);
    }

    [Fact]
    public async Task Ods_repeated_cells_and_rows_are_expanded_and_typed_values_formatted()
    {
        var result = await _pipeline.ExtractAsync(Samples.OdsRepeats, "grid.ods");
        Assert.Equal(
            "Header\n" +
            "x\tx\nx\tx\nx\tx\n" +
            "merged\tafter\n" +
            "14:30:00\t0.5\t19.99\n" +
            "line one\nline two\t" + Samples.NonAscii,
            result.Segments.Single().Text);
    }

    [Fact]
    public async Task Ods_hidden_sheets_follow_the_xlsx_setting_and_an_empty_workbook_is_empty()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:Xlsx:IncludeHiddenSheets"] = "false" });
        var result = await pipeline.ExtractAsync(Samples.OdsNormal, "sales.ods");
        Assert.Equal(["Sales", "Notes"], result.Segments.Select(s => s.Label));
        Assert.DoesNotContain("hidden sheet value", result.Text);

        var empty = await _pipeline.ExtractAsync(Samples.OdsEmpty, "empty.ods");
        Assert.Equal(ExtractionStatus.Empty, empty.Status);
        Assert.Single(empty.Segments);
    }

    [Fact]
    public async Task Odp_returns_one_segment_per_slide_with_notes()
    {
        var result = await _pipeline.ExtractAsync(Samples.OdpNormal, "deck.odp");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("opendocument-presentation", result.FormatId);
        Assert.All(result.Segments, s => Assert.Equal(SegmentKind.Slide, s.Kind));
        Assert.Equal([1, 2, 3], result.Segments.Select(s => s.Index));
        Assert.Equal(["Quarterly review", "Results", null], result.Segments.Select(s => s.Label));
        Assert.Equal(Slide1, result.Segments[0].Text);
        Assert.Equal(
            "Results\nRevenue grew\nCosts fell\n" +
            "Region\tRevenue\n" +
            "North and East\t1200\n" +
            "Grouped text\nShape text",
            result.Segments[1].Text);
        Assert.Equal("hidden slide text\n" + Samples.NonAscii + "\nhidden slide note", result.Segments[2].Text);
        Assert.Empty(result.Warnings);
        Assert.DoesNotContain("41", result.Text);
        Assert.DoesNotContain("42", result.Text);
        Assert.DoesNotContain("secret", result.Text);
        Assert.Equal(
            new DocumentMetadata("Quarterly review deck", "Jane Doe", null, new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero), null),
            result.Metadata);
    }

    [Fact]
    public async Task Odp_follows_the_pptx_settings_and_the_page_limit()
    {
        using var pipeline = new InProcessPipeline(new()
        {
            ["Extraction:Pptx:IncludeSpeakerNotes"] = "false",
            ["Extraction:Pptx:IncludeHiddenSlides"] = "false",
        });
        var result = await pipeline.ExtractAsync(Samples.OdpNormal, "deck.odp");
        Assert.Equal([1, 2], result.Segments.Select(s => s.Index));
        Assert.Equal("Quarterly\nreview\nPrepared by Finance\nFooter text", result.Segments[0].Text);
        Assert.DoesNotContain("hidden slide", result.Text);

        using var limited = new InProcessPipeline(new() { ["Extraction:MaxPages"] = "2" });
        var ex = await Assert.ThrowsAsync<LimitExceededException>(() => limited.ExtractAsync(Samples.OdpNormal, "deck.odp"));
        Assert.Equal(LimitKind.Pages, ex.Limit);

        var empty = await _pipeline.ExtractAsync(Samples.OdpEmpty, "empty.odp");
        Assert.Equal(ExtractionStatus.Empty, empty.Status);
    }

    [Fact]
    public async Task OpenDocument_failures_are_mapped()
    {
        await Assert.ThrowsAsync<PasswordProtectedException>(() => _pipeline.ExtractAsync(Samples.OdtPasswordProtected, "locked.odt"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.OdtCorrupt, "broken.odt"));
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.OdtTruncated, "truncated.odt"));

        // The declared type decides, not the extension: a spreadsheet named .odt is still a spreadsheet.
        var misnamed = await _pipeline.ExtractAsync(Samples.OdsNormal, "sales.odt");
        Assert.Equal("opendocument-spreadsheet", misnamed.FormatId);
        Assert.Single(misnamed.Warnings);
    }

    // ---------- SVG and other text files ----------

    [Fact]
    public async Task Svg_returns_its_text_without_scripts_or_styles()
    {
        var result = await _pipeline.ExtractAsync(Samples.SvgDrawing, "chart.svg");
        Assert.Equal("xml", result.FormatId);
        Assert.Equal("Sales chart\nRevenue by region\nNorth\n1200\nSouth 800", result.Text);
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData("data.json")]
    [InlineData("events.jsonl")]
    [InlineData("config.yaml")]
    [InlineData("config.yml")]
    [InlineData("settings.toml")]
    [InlineData("settings.ini")]
    [InlineData("app.cfg")]
    [InlineData("app.conf")]
    [InlineData("server.LOG")]
    [InlineData("readme.rst")]
    public async Task Other_text_files_are_returned_as_they_are(string fileName)
    {
        var result = await _pipeline.ExtractAsync(Samples.Json, fileName);
        Assert.Equal("text", result.FormatId);
        Assert.Equal(Samples.JsonContent, result.Text);
        Assert.Empty(result.Warnings);
    }

    // ---------- Email ----------

    [Fact]
    public async Task Eml_returns_headers_plain_body_attachment_names_and_forwarded_messages()
    {
        var result = await _pipeline.ExtractAsync(Samples.EmlNormal, "message.eml");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("email", result.FormatId);
        var segment = Assert.Single(result.Segments);
        Assert.Equal(SegmentKind.Document, segment.Kind);
        Assert.Equal(
            "Subject: Quarterly numbers\n" +
            "From: \"Jane Doe\" <jane@example.com>\n" +
            "To: \"John Roe\" <john@example.org>, \"Team, Finance\" <finance@example.org>\n" +
            "Cc: audit@example.org\n\n" +
            "Hello John,\n\n" +
            "Revenue grew by 12 \u20AC this quarter, which is more than we expected.\n\n" +
            "Subject: Audit findings\n" +
            "From: \"Auditor\" <auditor@example.net>\n" +
            "To: jane@example.com\n\n" +
            "No findings this year.\n\n" +
            "Attachments: report.pdf, \u00DCbersicht 2026.xlsx",
            result.Text);
        Assert.Empty(result.Warnings);

        // Other headers, the HTML alternative, attachment content, and the text around the MIME parts are left out.
        Assert.DoesNotContain("secret", result.Text);
        Assert.Equal(
            new DocumentMetadata("Quarterly numbers", "Jane Doe", new DateTimeOffset(2026, 3, 2, 14, 11, 9, TimeSpan.Zero), null, null),
            result.Metadata);
    }

    [Fact]
    public async Task Eml_encoded_headers_and_bodies_are_decoded()
    {
        var result = await _pipeline.ExtractAsync(Samples.EmlNonAscii, "unicode.eml");
        Assert.Equal(
            $"Subject: {Samples.NonAscii}\nFrom: \"Zo\u00EB Caf\u00E9\" <zoe@example.com>\nTo: john@example.org\n\n{Samples.NonAscii}",
            result.Text);
        Assert.Equal(Samples.NonAscii, result.Metadata.Title);
        Assert.Equal("Zo\u00EB Caf\u00E9", result.Metadata.Author);
    }

    [Fact]
    public async Task Eml_with_only_an_html_body_returns_its_visible_text()
    {
        var result = await _pipeline.ExtractAsync(Samples.EmlHtmlOnly, "newsletter.eml");
        Assert.Equal(
            "Subject: Newsletter\nFrom: news@example.com\n\n" +
            "Spring caf\u00E9 menu\nFish & chips\nCr\u00E8me br\u00FBl\u00E9e\nTea\t3",
            result.Text);
        Assert.DoesNotContain("secret", result.Text);
        Assert.Equal("news@example.com", result.Metadata.Author);
        Assert.Null(result.Metadata.CreatedUtc);
    }

    [Fact]
    public async Task Eml_without_mime_headers_is_read_and_an_encrypted_body_is_reported()
    {
        var bare = await _pipeline.ExtractAsync(Samples.EmlBare, "lunch.eml");
        Assert.Equal("Subject: Lunch\nFrom: bob@example.com\n\nNoon at the usual place?", bare.Text);

        var encrypted = await _pipeline.ExtractAsync(Samples.EmlEncrypted, "confidential.eml");
        Assert.Equal("Subject: Confidential\nFrom: jane@example.com\nTo: john@example.org", encrypted.Text);
        Assert.Equal(["The message body is encrypted and was not read."], encrypted.Warnings);
    }

    [Fact]
    public async Task Eml_needs_its_extension_and_a_header_block()
    {
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => _pipeline.ExtractAsync(Samples.EmlNotAMessage, "letter.eml"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => _pipeline.ExtractAsync(Samples.RandomBytes, "binary.eml"));
        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => _pipeline.ExtractAsync(Samples.EmlNormal, "message"));

        // Under a text extension a message is just text, headers and all.
        var asText = await _pipeline.ExtractAsync(Samples.EmlBare, "lunch.txt");
        Assert.Equal("text", asText.FormatId);
    }

    // ---------- CSV ----------

    [Fact]
    public async Task Csv_returns_tab_separated_fields_one_record_per_line()
    {
        var result = await _pipeline.ExtractAsync(Samples.CsvNormal, "people.csv");

        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        Assert.Equal("csv", result.FormatId);
        var segment = Assert.Single(result.Segments);
        Assert.Equal(SegmentKind.Document, segment.Kind);
        Assert.Null(segment.Label);
        Assert.Equal(Samples.CsvRows, result.Text);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Csv_separator_is_detected()
    {
        var semicolons = await _pipeline.ExtractAsync(Samples.CsvSemicolons, "amounts.csv");
        Assert.Equal("Name\tAmount\nAda\t1,5\nGrace\t2,25", semicolons.Text);

        var tabs = await _pipeline.ExtractAsync(Samples.Tsv, "amounts.tsv");
        Assert.Equal("csv", tabs.FormatId);
        Assert.Equal("Name\tAmount\nAda\t1,5\nGrace\t2;25", tabs.Text);
    }

    [Fact]
    public async Task Csv_encoding_is_detected()
    {
        var utf8 = await _pipeline.ExtractAsync(Samples.CsvNonAscii, "words.csv");
        Assert.Equal($"word\ttranslation\n{Samples.NonAscii}\t{Samples.NonAscii}", utf8.Text);

        var utf16 = await _pipeline.ExtractAsync(Samples.CsvUtf16Bom, "words.csv");
        Assert.Equal($"word\tnote\n{Samples.NonAscii}\tsecond", utf16.Text);

        var windows1252 = await _pipeline.ExtractAsync(Samples.CsvWindows1252, "drinks.csv");
        Assert.Equal("Name\tDrink\nZo\u00EB\tcaf\u00E9 cr\u00E8me", windows1252.Text);
    }

    [Fact]
    public async Task Csv_without_values_is_empty_and_binary_content_is_unsupported()
    {
        var blank = await _pipeline.ExtractAsync(Samples.CsvBlank, "blank.csv");
        Assert.Equal(ExtractionStatus.Empty, blank.Status);
        Assert.Single(blank.Segments);

        await Assert.ThrowsAsync<UnsupportedFileTypeException>(() => _pipeline.ExtractAsync(Samples.RandomBytes, "binary.csv"));
    }

    // ---------- HTML ----------

    [Fact]
    public async Task Html_returns_visible_text_with_entities_and_alt_text()
    {
        var result = await _pipeline.ExtractAsync(Samples.HtmlNormal, "menu.html");
        var text = result.Text;

        Assert.Equal("html", result.FormatId);
        Assert.Single(result.Segments);
        AssertInOrder(text,
            "Welcome to the caf\u00E9\n",
            "Fish & chips cost \u00A35 <today>. Cr\u00E8me br\u00FBl\u00E9e too.\n",
            "Visit our site for bolditalic text.\n",
            "A red bicycle",
            "Item\tPrice\nTea\t2.50\n",
            "One\nTwo\n",
            "keep these\n lines");
        Assert.Equal(new DocumentMetadata("Caf\u00E9 Menu", "Jane Doe", null, null, null), result.Metadata);
    }

    [Fact]
    public async Task Html_drops_scripts_styles_hidden_content_markup_and_urls()
    {
        var text = (await _pipeline.ExtractAsync(Samples.HtmlNormal, "menu.htm")).Text;
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("http", text);
        Assert.DoesNotContain("margin", text);
        Assert.DoesNotContain("document.write", text);
        Assert.DoesNotContain("<p", text);
        Assert.DoesNotContain("</", text);
        Assert.DoesNotContain("href", text);
    }

    [Fact]
    public async Task Html_malformed_markup_is_not_an_error()
    {
        var result = await _pipeline.ExtractAsync(Samples.HtmlMalformed, "broken.html");
        Assert.Equal(ExtractionStatus.Succeeded, result.Status);
        AssertInOrder(result.Text, "Unclosed", "bold", "block", "cell\tother", "tail text");
    }

    [Fact]
    public async Task Html_keeps_non_ascii_text_and_reports_empty_pages()
    {
        Assert.Equal(Samples.NonAscii, (await _pipeline.ExtractAsync(Samples.HtmlNonAscii, "unicode.xhtml")).Text);
        Assert.Equal(ExtractionStatus.Empty, (await _pipeline.ExtractAsync(Samples.HtmlEmpty, "empty.html")).Status);
    }

    // ---------- XML ----------

    [Fact]
    public async Task Xml_returns_text_and_cdata_only_one_line_per_node()
    {
        var result = await _pipeline.ExtractAsync(Samples.XmlNormal, "catalog.xml");
        Assert.Equal("xml", result.FormatId);
        Assert.Equal("Dune\nRaw <b>cdata</b> & text\nDeep value", result.Text);
        Assert.Equal(DocumentMetadata.None, result.Metadata);
    }

    [Fact]
    public async Task Xml_attribute_values_appear_only_when_enabled()
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:Xml:IncludeAttributeValues"] = "true" });
        var result = await pipeline.ExtractAsync(Samples.XmlNormal, "catalog.xml");
        Assert.Equal("attributevalue\nenglish\nDune\nRaw <b>cdata</b> & text\nDeep value", result.Text);
    }

    [Fact]
    public async Task Xml_utf16_is_decoded_from_its_byte_order_mark()
    {
        Assert.Equal(Samples.NonAscii, (await _pipeline.ExtractAsync(Samples.XmlNonAscii, "unicode.xml")).Text);
    }

    [Fact]
    public async Task Xml_that_is_not_well_formed_is_corrupt()
    {
        await Assert.ThrowsAsync<CorruptFileException>(() => _pipeline.ExtractAsync(Samples.XmlMalformed, "broken.xml"));
    }

    [Fact]
    public async Task Xml_external_entity_is_rejected_and_its_target_is_never_read()
    {
        // The DTD is skipped, so the entity is simply undeclared: the failure is about the entity
        // name, and the file it points at is neither opened nor echoed.
        var target = Path.GetFullPath(Path.Combine(_pipeline.Temp.Path, "..", Path.GetFileName(_pipeline.Temp.Path) + "-secret.txt"));
        await File.WriteAllTextAsync(target, "ENTITY-TARGET-CONTENT");
        try
        {
            var before = File.GetLastAccessTimeUtc(target);
            var ex = await Assert.ThrowsAsync<CorruptFileException>(
                () => _pipeline.ExtractAsync(Samples.XmlExternalEntity(target), "xxe.xml"));
            var xml = Assert.IsType<System.Xml.XmlException>(ex.InnerException);
            Assert.Contains("xxe", xml.Message);
            Assert.DoesNotContain("ENTITY-TARGET-CONTENT", ex.ToString());
            Assert.Equal(before, File.GetLastAccessTimeUtc(target));
        }
        finally
        {
            File.Delete(target);
        }
    }

    // ---------- Plain text ----------

    [Fact]
    public async Task Text_decodes_each_encoding()
    {
        var utf8 = await _pipeline.ExtractAsync(Samples.TextUtf8, "notes.txt");
        Assert.Equal("text", utf8.FormatId);
        Assert.Equal(Samples.TextContent + " " + Samples.NonAscii, utf8.Text);
        Assert.Empty(utf8.Warnings);

        var bom = await _pipeline.ExtractAsync(Samples.TextUtf8Bom, "notes.txt");
        Assert.Equal(Samples.TextContent, bom.Text);
        Assert.Empty(bom.Warnings);

        var utf16 = await _pipeline.ExtractAsync(Samples.TextUtf16Bom, "notes.txt");
        Assert.Equal(Samples.TextContent + " " + Samples.NonAscii, utf16.Text);

        var windows1252 = await _pipeline.ExtractAsync(Samples.TextWindows1252, "legacy.txt");
        Assert.Equal(Samples.TextContent, windows1252.Text);
        Assert.Contains(windows1252.Warnings, w => w.Contains("Windows-1252"));
    }

    [Theory]
    [InlineData("notes.md")]
    [InlineData("NOTES.MARKDOWN")]
    public async Task Markdown_is_returned_with_its_syntax_intact(string fileName)
    {
        var result = await _pipeline.ExtractAsync(Samples.Markdown, fileName);
        Assert.Equal("text", result.FormatId);
        Assert.Equal(Samples.MarkdownContent, result.Text);
    }

    // ---------- Every format ----------

    public static TheoryData<string, string> NormalFixtures => new()
    {
        { "pdf", "a.pdf" }, { "word", "a.docx" }, { "excel", "a.xlsx" }, { "excel-legacy", "a.xls" }, { "powerpoint", "a.pptx" }, { "opendocument-text", "a.odt" }, { "opendocument-spreadsheet", "a.ods" }, { "opendocument-presentation", "a.odp" }, { "email", "a.eml" }, { "csv", "a.csv" }, { "html", "a.html" }, { "xml", "a.xml" }, { "text", "a.txt" },
    };

    [Theory]
    [MemberData(nameof(NormalFixtures))]
    public async Task Same_file_twice_gives_identical_output(string format, string fileName)
    {
        var content = Samples.ByFormat[format][0];
        var first = await _pipeline.ExtractAsync(content, fileName);
        var second = await _pipeline.ExtractAsync(content, fileName);

        Assert.Equal(first.Text, second.Text);
        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(content), first.Sha256);
        Assert.Equal(content.Length, first.SizeBytes);
        Assert.Equal(first.Segments, second.Segments);
        Assert.Empty(_pipeline.Temp.Files);
    }

    [Theory]
    [MemberData(nameof(NormalFixtures))]
    public async Task Extractors_stop_reading_at_the_character_limit(string format, string fileName)
    {
        using var pipeline = new InProcessPipeline(new() { ["Extraction:MaxExtractedChars"] = "20" });
        var result = await pipeline.ExtractAsync(Samples.ByFormat[format][0], fileName);

        Assert.True(result.Truncated);
        Assert.InRange(result.Text.Length, 1, 20);
        Assert.Contains(result.Warnings, w => w.Contains("truncated"));
    }
}
