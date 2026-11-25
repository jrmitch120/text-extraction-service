using System.IO.Compression;

namespace TextExtraction.Core;

/// <summary>
/// ZIP bomb protection. Reads only the archive directory, never the entry data. The pipeline runs
/// it on every upload that starts with the ZIP signature, before any extractor sees the file;
/// extractors used outside the pipeline can call it themselves.
/// </summary>
public static class ZipArchiveGuard
{
    /// <summary>True when the content starts with the ZIP local-file signature <c>PK\x03\x04</c>.</summary>
    public static bool LooksLikeZip(Stream content)
    {
        var position = content.Position;
        try
        {
            content.Position = 0;
            Span<byte> head = stackalloc byte[4];
            return content.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4
                && head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04;
        }
        finally
        {
            content.Position = position;
        }
    }

    /// <summary>
    /// Raises <see cref="LimitExceededException"/> when the archive's entry count, total uncompressed
    /// size or any entry's compression ratio is over its limit. An archive whose directory cannot be
    /// read is left for the extractor to reject. The stream position is left unchanged.
    /// </summary>
    public static void EnsureWithinLimits(Stream content, long maxUncompressedBytes, int maxEntries, int maxCompressionRatio)
    {
        var position = content.Position;
        try
        {
            content.Position = 0;
            ZipArchive archive;
            try
            {
                archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            }
            catch (InvalidDataException)
            {
                return;
            }

            using (archive)
            {
                if (archive.Entries.Count > maxEntries)
                {
                    throw new LimitExceededException(LimitKind.ArchiveEntries,
                        $"The archive has {archive.Entries.Count} entries; the limit is {maxEntries}.");
                }

                long total = 0;
                foreach (var entry in archive.Entries)
                {
                    total += entry.Length;
                    if (total > maxUncompressedBytes)
                    {
                        throw new LimitExceededException(LimitKind.UncompressedSize,
                            $"The archive expands to more than {maxUncompressedBytes} bytes.");
                    }

                    if (entry.Length > 0 && entry.Length / Math.Max(entry.CompressedLength, 1) > maxCompressionRatio)
                    {
                        throw new LimitExceededException(LimitKind.CompressionRatio,
                            $"An archive entry is compressed more than {maxCompressionRatio} to 1.");
                    }
                }
            }
        }
        finally
        {
            content.Position = position;
        }
    }
}
