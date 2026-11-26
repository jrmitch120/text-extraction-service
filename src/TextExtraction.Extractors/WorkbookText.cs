using System.Globalization;
using System.Text;
using ExcelDataReader;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>Turns an open workbook into one segment per worksheet. Shared by the Excel extractors.</summary>
internal static class WorkbookText
{
    private const int RowsPerCancellationCheck = 256;

    public static List<TextSegment> Read(IExcelDataReader reader, bool includeHiddenSheets, ExtractionOptions options, List<string> warnings, CancellationToken ct)
    {
        var segments = new List<TextSegment>();
        long totalChars = 0;
        var limitReached = false;
        var index = 0;
        do
        {
            ct.ThrowIfCancellationRequested();
            index++;
            var hidden = reader.VisibleState is { } state && !state.Equals("visible", StringComparison.OrdinalIgnoreCase);
            if (hidden && !includeHiddenSheets)
            {
                continue;
            }

            var sb = new StringBuilder();
            var rows = 0;
            while (!limitReached && reader.Read())
            {
                if (++rows % RowsPerCancellationCheck == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                var lengthBefore = sb.Length;
                var any = false;
                for (var column = 0; column < reader.FieldCount; column++)
                {
                    var text = Format(reader.GetValue(column));
                    if (text is null)
                    {
                        continue;
                    }

                    if (any)
                    {
                        sb.Append('\t');
                    }
                    else if (sb.Length > 0)
                    {
                        sb.Append('\n');
                    }

                    sb.Append(text);
                    any = true;
                }

                totalChars += sb.Length - lengthBefore;
                limitReached = totalChars > options.MaxExtractedChars;
            }

            segments.Add(new TextSegment(SegmentKind.Sheet, index, reader.Name, sb.ToString()));
        }
        while (!limitReached && reader.NextResult());

        if (limitReached)
        {
            warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
        }

        return segments;
    }

    /// <summary>Culture-invariant text for a cached cell value, or null for an empty or error cell.</summary>
    private static string? Format(object? value) => value switch
    {
        null or DBNull => null,
        string s => string.IsNullOrWhiteSpace(s) ? null : s,
        bool b => b ? "TRUE" : "FALSE",
        DateTime d => FormatDate(d),
        TimeSpan t => t.ToString("c", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static string FormatDate(DateTime value)
    {
        // Excel stores dates as fractional days, so a time can come back a hair off the second.
        var rounded = new DateTime((value.Ticks + (TimeSpan.TicksPerSecond / 2)) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);
        return rounded.ToString(rounded.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
