using System.Globalization;
using System.Text;
using System.Xml;
using Microsoft.Extensions.Options;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// OpenDocument spreadsheets (.ods, .ots), one segment per sheet, formatted like the Excel
/// extractors: stored values rather than their display form, a tab between cells. Shares the
/// <c>Extraction:Xlsx</c> settings.
/// </summary>
public sealed class OdsTextExtractor(IOptions<XlsxExtractorOptions> options)
    : OpenDocumentTextExtractor("opendocument-spreadsheet", "application/vnd.oasis.opendocument.spreadsheet", ".ods", ".ots")
{
    private const string CalcExtension = "urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0";
    private readonly bool _includeHiddenSheets = options.Value.IncludeHiddenSheets;

    private protected override List<TextSegment> ReadSegments(OpenDocumentPackage package, ExtractionOptions options, CharBudget budget, CancellationToken ct)
    {
        var segments = new List<TextSegment>();
        var hiddenStyles = new HashSet<string>(StringComparer.Ordinal);
        string? currentStyle = null;
        var index = 0;

        using var reader = package.OpenContent();
        while (!budget.Exhausted && reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            switch (reader.NamespaceURI, reader.LocalName)
            {
                // A sheet is hidden through its style, which is declared before the sheets.
                case (Style, "style"):
                    currentStyle = reader.GetAttribute("family", Style) == "table" ? reader.GetAttribute("name", Style) : null;
                    break;
                case (Style, "table-properties") when currentStyle is not null && reader.GetAttribute("display", Table) == "false":
                    hiddenStyles.Add(currentStyle);
                    break;
                case (Table, "table"):
                    index++;
                    ct.ThrowIfCancellationRequested();
                    if (!_includeHiddenSheets && reader.GetAttribute("style-name", Table) is { } style && hiddenStyles.Contains(style))
                    {
                        SkipToEnd(reader);
                        break;
                    }

                    var name = reader.GetAttribute("name", Table);
                    segments.Add(new TextSegment(SegmentKind.Sheet, index, name, ReadSheet(reader, budget, ct)));
                    break;
            }
        }

        return segments;
    }

    private static string ReadSheet(XmlReader reader, CharBudget budget, CancellationToken ct)
    {
        var sheet = new StringBuilder();
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        var depth = reader.Depth;
        var rows = 0;
        while (!budget.Exhausted && reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.NamespaceURI == Table && reader.LocalName == "table-row")
            {
                if (++rows % 256 == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                // Blank rows are skipped; a run of identical rows is stored once with a repeat count.
                var repeat = Repeat(reader, "number-rows-repeated");
                var row = ReadRow(reader, budget, ct);
                for (var i = 0; i < repeat && row.Length > 0 && !budget.Exhausted; i++)
                {
                    if (sheet.Length > 0)
                    {
                        sheet.Append('\n');
                    }

                    sheet.Append(row);
                    budget.Spend(row.Length + 1);
                }
            }
            else if (!(reader.NamespaceURI == Table && reader.LocalName is "table-row-group" or "table-header-rows" or "table-rows"))
            {
                // Columns, shapes, forms: nothing that is cell text. Row groups are entered.
                SkipToEnd(reader);
            }
        }

        return sheet.ToString();
    }

    private static string ReadRow(XmlReader reader, CharBudget budget, CancellationToken ct)
    {
        var row = new StringBuilder();
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        var depth = reader.Depth;
        while (!budget.Exhausted && reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.NamespaceURI == Table && reader.LocalName == "table-cell")
            {
                var repeat = Repeat(reader, "number-columns-repeated");
                var value = ReadCell(reader, ct);
                for (var i = 0; i < repeat && value is not null && row.Length <= budget.Remaining; i++)
                {
                    if (row.Length > 0)
                    {
                        row.Append('\t');
                    }

                    row.Append(value);
                }
            }
            else
            {
                SkipToEnd(reader);
            }
        }

        return row.ToString();
    }

    /// <summary>Culture-invariant text for a cell, or null for an empty or error cell. Leaves the reader on the cell's end tag.</summary>
    private static string? ReadCell(XmlReader reader, CancellationToken ct)
    {
        if (reader.GetAttribute("value-type", CalcExtension) == "error")
        {
            SkipToEnd(reader);
            return null;
        }

        object? typed = reader.GetAttribute("value-type", Office) switch
        {
            "float" or "percentage" or "currency"
                when double.TryParse(reader.GetAttribute("value", Office), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
            "date"
                when DateTime.TryParse(reader.GetAttribute("date-value", Office), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) => date,
            "boolean" when reader.GetAttribute("boolean-value", Office) is { } boolean => boolean == "true",
            "time" when TryParseDuration(reader.GetAttribute("time-value", Office), out var time) => time,
            _ => null,
        };

        if (typed is not null)
        {
            SkipToEnd(reader);
            return WorkbookText.Format(typed);
        }

        // A string cell, or a value this reader does not know: the text as displayed.
        var writer = new FlowWriter();
        ReadFlow(reader, writer, notes: null, new CharBudget(int.MaxValue), ct);
        var text = writer.ToString().Trim();
        return text.Length > 0 ? text : null;
    }

    private static bool TryParseDuration(string? value, out TimeSpan duration)
    {
        try
        {
            duration = value is null ? default : XmlConvert.ToTimeSpan(value);
            return value is not null;
        }
        catch (FormatException)
        {
            duration = default;
            return false;
        }
    }

    private static int Repeat(XmlReader reader, string attribute) =>
        int.TryParse(reader.GetAttribute(attribute, Table), NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 1 ? count : 1;
}
