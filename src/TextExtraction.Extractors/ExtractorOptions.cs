namespace TextExtraction.Extractors;

/// <summary>Bound from <c>Extraction:Pdf</c>.</summary>
public sealed class PdfExtractorOptions
{
    public const string SectionName = "Extraction:Pdf";

    /// <summary>Below this average of non-whitespace characters per page the document is flagged as needing OCR.</summary>
    public int MinCharsPerPage { get; set; } = 10;
}

/// <summary>Bound from <c>Extraction:Xlsx</c>.</summary>
public sealed class XlsxExtractorOptions
{
    public const string SectionName = "Extraction:Xlsx";

    /// <summary>Whether hidden and very hidden worksheets are extracted.</summary>
    public bool IncludeHiddenSheets { get; set; } = true;
}

/// <summary>Bound from <c>Extraction:Pptx</c>.</summary>
public sealed class PptxExtractorOptions
{
    public const string SectionName = "Extraction:Pptx";

    /// <summary>Whether each slide's speaker notes follow its text.</summary>
    public bool IncludeSpeakerNotes { get; set; } = true;

    /// <summary>Whether slides marked as hidden are extracted.</summary>
    public bool IncludeHiddenSlides { get; set; } = true;
}

/// <summary>Bound from <c>Extraction:Xml</c>.</summary>
public sealed class XmlExtractorOptions
{
    public const string SectionName = "Extraction:Xml";

    /// <summary>Whether attribute values are returned as text.</summary>
    public bool IncludeAttributeValues { get; set; }
}
