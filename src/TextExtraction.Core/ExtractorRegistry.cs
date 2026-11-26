namespace TextExtraction.Core;

internal sealed class ExtractorRegistry : IExtractorRegistry
{
    // Encrypted Office files are wrapped in a compound file (OLE2) with this signature.
    private static readonly byte[] CompoundFileSignature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly string[] EncryptableOfficeExtensions = 
    [
        ".docx", ".docm", ".dotx", ".dotm",
        ".xlsx", ".xlsm", ".xlsb", ".xltx", ".xltm",
        ".pptx", ".pptm", ".ppsx", ".ppsm", ".potx", ".potm",
    ];

    public ExtractorRegistry(IEnumerable<ITextExtractor> extractors)
    {
        Extractors = extractors.ToArray();

        var duplicateId = Extractors.GroupBy(e => e.FormatId, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicateId is not null)
        {
            throw new InvalidOperationException(
                $"More than one text extractor is registered with FormatId '{duplicateId.Key}': " +
                string.Join(", ", duplicateId.Select(e => e.GetType().Name)) + ".");
        }

        var duplicateExtension = Extractors
            .Where(e => e.Detection == DetectionMode.Extension)
            .SelectMany(e => e.FileExtensions.Distinct(StringComparer.OrdinalIgnoreCase).Select(ext => (Extension: ext.ToLowerInvariant(), Extractor: e)))
            .GroupBy(x => x.Extension, StringComparer.Ordinal)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateExtension is not null)
        {
            throw new InvalidOperationException(
                $"More than one extension-mode text extractor claims '{duplicateExtension.Key}': " +
                string.Join(", ", duplicateExtension.Select(x => x.Extractor.GetType().Name)) + ".");
        }
    }

    public IReadOnlyList<ITextExtractor> Extractors { get; }

    public async ValueTask<ITextExtractor> ResolveAsync(Stream content, string? fileName, CancellationToken ct)
    {
        var extension = GetExtension(fileName);

        // Signature pass: content decides. Extractors hinted by the extension are probed first.
        var signatureExtractors = Extractors.Where(e => e.Detection == DetectionMode.Signature).ToArray();
        var probeOrder = signatureExtractors.Where(e => Claims(e, extension))
            .Concat(signatureExtractors.Where(e => !Claims(e, extension)));
        foreach (var extractor in probeOrder)
        {
            if (await ProbeAsync(extractor, content, ct).ConfigureAwait(false))
            {
                return extractor;
            }
        }

        if (StartsWithCompoundFileSignature(content))
        {
            if (extension is not null && EncryptableOfficeExtensions.Contains(extension))
            {
                throw new PasswordProtectedException();
            }

            throw new UnsupportedFileTypeException();
        }

        // Extension pass: text formats have no signature, so the file name selects and the content confirms.
        if (extension is not null)
        {
            var byExtension = Extractors.FirstOrDefault(e => e.Detection == DetectionMode.Extension && Claims(e, extension));
            if (byExtension is not null && await ProbeAsync(byExtension, content, ct).ConfigureAwait(false))
            {
                return byExtension;
            }
        }

        throw new UnsupportedFileTypeException();
    }

    internal static string? GetExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var extension = Path.GetExtension(fileName.AsSpan().Trim());
        return extension.Length > 1 ? extension.ToString().ToLowerInvariant() : null;
    }

    internal static bool Claims(ITextExtractor extractor, string? extension) =>
        extension is not null && extractor.FileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    private static async ValueTask<bool> ProbeAsync(ITextExtractor extractor, Stream content, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        content.Position = 0;
        try
        {
            return await extractor.CanHandleAsync(content, ct).ConfigureAwait(false);
        }
        finally
        {
            content.Position = 0;
        }
    }

    private static bool StartsWithCompoundFileSignature(Stream content)
    {
        content.Position = 0;
        Span<byte> head = stackalloc byte[8];
        var read = content.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        content.Position = 0;
        return read == head.Length && head.SequenceEqual(CompoundFileSignature);
    }
}
