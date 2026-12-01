using Microsoft.Extensions.Options;
using TextExtraction.Core;
using TextExtraction.Extractors;
using TextExtraction.Tests.Fixtures;

namespace TextExtraction.Tests;

/// <summary>
/// The contract every extractor must honor. A new extractor's tests inherit this class and
/// supply the extractor and its fixtures.
/// </summary>
public abstract class ExtractorConformanceTests
{
    private static readonly ExtractionOptions Options = new(MaxExtractedChars: 20_000_000, MaxPages: 5000);

    protected abstract ITextExtractor CreateExtractor();

    /// <summary>Valid files of this extractor's own format.</summary>
    protected abstract IReadOnlyList<byte[]> OwnFixtures { get; }

    /// <summary>Fixtures of every other format: a signature-mode extractor must turn them all down.</summary>
    protected virtual IEnumerable<byte[]> ForeignFixtures =>
        Samples.ByFormat.Where(f => f.Key != CreateExtractor().FormatId).SelectMany(f => f.Value);

    [Fact]
    public void Describes_itself_consistently()
    {
        var extractor = CreateExtractor();
        Assert.Matches("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", extractor.FormatId);
        Assert.NotEmpty(extractor.FileExtensions);
        Assert.All(extractor.FileExtensions, e => Assert.Matches(@"^\.[a-z0-9]+$", e));
    }

    [Fact]
    public async Task Accepts_its_own_fixtures()
    {
        var extractor = CreateExtractor();
        Assert.NotEmpty(OwnFixtures);
        foreach (var fixture in OwnFixtures)
        {
            Assert.True(await extractor.CanHandleAsync(new MemoryStream(fixture), CancellationToken.None));
        }
    }

    [Fact]
    public async Task Rejects_random_bytes_and_empty_content_without_throwing()
    {
        var extractor = CreateExtractor();
        Assert.False(await extractor.CanHandleAsync(new MemoryStream(Samples.RandomBytes), CancellationToken.None));
        if (extractor.Detection == DetectionMode.Signature)
        {
            Assert.False(await extractor.CanHandleAsync(new MemoryStream([]), CancellationToken.None));
        }
    }

    [Fact]
    public async Task Signature_extractor_rejects_every_other_format()
    {
        var extractor = CreateExtractor();
        if (extractor.Detection != DetectionMode.Signature)
        {
            return;
        }

        foreach (var foreign in ForeignFixtures.Append(Samples.PlainZip))
        {
            Assert.False(await extractor.CanHandleAsync(new MemoryStream(foreign), CancellationToken.None));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public async Task Probing_leaves_the_stream_position_unchanged(int position)
    {
        var extractor = CreateExtractor();
        foreach (var content in OwnFixtures.Concat(ForeignFixtures).Append(Samples.RandomBytes))
        {
            var stream = new MemoryStream(content) { Position = Math.Min(position, content.Length) };
            var before = stream.Position;
            await extractor.CanHandleAsync(stream, CancellationToken.None);
            Assert.Equal(before, stream.Position);
        }
    }

    [Fact]
    public async Task Honors_cancellation()
    {
        var extractor = CreateExtractor();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => extractor.ExtractAsync(new MemoryStream(OwnFixtures[0]), Options, cts.Token));
    }

    [Fact]
    public async Task Concurrent_extraction_gives_identical_results()
    {
        var extractor = CreateExtractor();
        foreach (var fixture in OwnFixtures)
        {
            var runs = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                var raw = await extractor.ExtractAsync(new MemoryStream(fixture), Options, CancellationToken.None);
                return (Segments: raw.Segments.ToArray(), raw.Metadata, raw.LikelyNeedsOcr, Warnings: raw.Warnings.ToArray());
            })));

            Assert.All(runs, run =>
            {
                Assert.Equal(runs[0].Segments, run.Segments);
                Assert.Equal(runs[0].Metadata, run.Metadata);
                Assert.Equal(runs[0].LikelyNeedsOcr, run.LikelyNeedsOcr);
                Assert.Equal(runs[0].Warnings, run.Warnings);
            });
        }
    }

    [Fact]
    public async Task Segments_are_indexed_from_one_in_order()
    {
        var extractor = CreateExtractor();
        foreach (var fixture in OwnFixtures)
        {
            var raw = await extractor.ExtractAsync(new MemoryStream(fixture), Options, CancellationToken.None);
            var indexes = raw.Segments.Select(s => s.Index).ToArray();
            Assert.Equal(indexes.OrderBy(i => i), indexes);
            Assert.All(indexes, i => Assert.True(i >= 1));
        }
    }
}

public sealed class PdfConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new PdfTextExtractor(Microsoft.Extensions.Options.Options.Create(new PdfExtractorOptions()));

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["pdf"];
}

public sealed class DocxConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new DocxTextExtractor();

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["word"];
}

public sealed class XlsxConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new XlsxTextExtractor(Microsoft.Extensions.Options.Options.Create(new XlsxExtractorOptions()));

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["excel"];
}

public sealed class XlsConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new XlsTextExtractor(Microsoft.Extensions.Options.Options.Create(new XlsxExtractorOptions()));

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["excel-legacy"];

    // Encrypted modern Office files share the compound-file signature but hold no workbook stream.
    protected override IEnumerable<byte[]> ForeignFixtures =>
        base.ForeignFixtures.Append(Samples.DocxPasswordProtected).Append(Samples.XlsxPasswordProtected);
}

public sealed class PptxConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new PptxTextExtractor(Microsoft.Extensions.Options.Options.Create(new PptxExtractorOptions()));

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["powerpoint"];
}

public sealed class CsvConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new CsvTextExtractor();

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["csv"];
}

public sealed class OdtConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new OdtTextExtractor();

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["opendocument-text"];
}

public sealed class OdsConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new OdsTextExtractor(Microsoft.Extensions.Options.Options.Create(new XlsxExtractorOptions()));

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["opendocument-spreadsheet"];
}

public sealed class OdpConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new OdpTextExtractor(Microsoft.Extensions.Options.Options.Create(new PptxExtractorOptions()));

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["opendocument-presentation"];
}

public sealed class EmlConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new EmlTextExtractor();

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["email"];
}

public sealed class HtmlConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new HtmlTextExtractor();

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["html"];
}

public sealed class XmlConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new XmlTextExtractor(Microsoft.Extensions.Options.Options.Create(new XmlExtractorOptions()));

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["xml"];
}

public sealed class PlainTextConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new PlainTextExtractor();

    protected override IReadOnlyList<byte[]> OwnFixtures => Samples.ByFormat["text"];
}

/// <summary>The made-up format used for the extensibility proof passes the same suite.</summary>
public sealed class NoteConformanceTests : ExtractorConformanceTests
{
    protected override ITextExtractor CreateExtractor() => new NoteTextExtractor();

    protected override IReadOnlyList<byte[]> OwnFixtures => [NoteTextExtractor.Sample("first note"), NoteTextExtractor.Sample(string.Empty)];
}
