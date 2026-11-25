using Microsoft.Extensions.Options;

namespace TextExtraction.Core;

/// <summary>Pipeline settings, bound from the <c>Extraction</c> configuration section.</summary>
public sealed class TextExtractionOptions
{
    public const string SectionName = "Extraction";

    public long MaxFileSizeBytes { get; set; } = 104_857_600;
    public int TimeoutSeconds { get; set; } = 120;
    public int MaxConcurrentExtractions { get; set; } = Environment.ProcessorCount;
    public int MaxQueuedExtractions { get; set; } = 100;
    public int MaxExtractedChars { get; set; } = 20_000_000;
    public int MaxPages { get; set; } = 5000;
    public long MaxUncompressedBytes { get; set; } = 1_073_741_824;
    public int MaxArchiveEntries { get; set; } = 10_000;
    public int MaxCompressionRatio { get; set; } = 200;

    /// <summary>Where uploads are buffered. Null or empty means the system temp path.</summary>
    public string? TempDirectory { get; set; }

    public string ResolveTempDirectory() =>
        string.IsNullOrWhiteSpace(TempDirectory) ? Path.GetTempPath() : TempDirectory;
}

internal sealed class TextExtractionOptionsValidator : IValidateOptions<TextExtractionOptions>
{
    public ValidateOptionsResult Validate(string? name, TextExtractionOptions o)
    {
        var errors = new List<string>();
        void AtLeast(long value, long min, string setting)
        {
            if (value < min)
            {
                errors.Add($"{TextExtractionOptions.SectionName}:{setting} must be {min} or greater, but was {value}.");
            }
        }

        AtLeast(o.MaxFileSizeBytes, 1, nameof(o.MaxFileSizeBytes));
        AtLeast(o.TimeoutSeconds, 1, nameof(o.TimeoutSeconds));
        AtLeast(o.MaxConcurrentExtractions, 1, nameof(o.MaxConcurrentExtractions));
        AtLeast(o.MaxQueuedExtractions, 0, nameof(o.MaxQueuedExtractions));
        AtLeast(o.MaxExtractedChars, 1, nameof(o.MaxExtractedChars));
        AtLeast(o.MaxPages, 1, nameof(o.MaxPages));
        AtLeast(o.MaxUncompressedBytes, 1, nameof(o.MaxUncompressedBytes));
        AtLeast(o.MaxArchiveEntries, 1, nameof(o.MaxArchiveEntries));
        AtLeast(o.MaxCompressionRatio, 1, nameof(o.MaxCompressionRatio));
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
