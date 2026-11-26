using System.Buffers.Binary;
using System.Text;

namespace TextExtraction.Extractors;

/// <summary>
/// Just enough of the compound file (OLE2) format to tell what a container holds. Legacy Office
/// files, encrypted modern Office files, Outlook messages and installers all share its signature,
/// so the signature alone identifies nothing.
/// </summary>
internal static class CompoundFile
{
    private const int HeaderSize = 512;
    private const int DirectoryEntrySize = 128;
    private const int HeaderDifatEntries = 109;
    private const uint MaxRegularSector = 0xFFFFFFF9;
    private const uint NoStream = 0xFFFFFFFF;
    private const byte StreamEntry = 2;
    private const int MaxDirectorySectors = 16 * 1024;
    private const int MaxEntriesVisited = 4096;
    private const int WorkbookScanBytes = 1024 * 1024;

    private static readonly byte[] Signature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly string[] WorkbookStreamNames = ["Workbook", "Book"];

    /// <summary>
    /// True when the content is a compound file whose root storage holds an Excel workbook stream
    /// ("Workbook" since Excel 97, "Book" before). A workbook embedded in another document sits in
    /// a sub-storage and does not count. When the directory cannot be read (a truncated upload),
    /// the file is still recognized from the start of the workbook stream, so the extractor can
    /// report it as corrupt instead of unsupported. Leaves the stream position unchanged.
    /// </summary>
    public static bool HoldsExcelWorkbook(Stream content)
    {
        var position = content.Position;
        try
        {
            var header = new byte[HeaderSize];
            content.Position = 0;
            if (content.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) < HeaderSize || !header.AsSpan().StartsWith(Signature))
            {
                return false;
            }

            return HasRootStream(content, header, WorkbookStreamNames) ?? StartsAWorkbookStream(content, header);
        }
        catch (IOException)
        {
            return false;
        }
        finally
        {
            content.Position = position;
        }
    }

    /// <summary>Null when the directory is damaged or out of reach.</summary>
    private static bool? HasRootStream(Stream content, byte[] header, string[] names)
    {
        var sectorShift = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(30));
        if (sectorShift is not (9 or 12))
        {
            return null;
        }

        var reader = new SectorReader(content, header, 1 << sectorShift);

        // The directory is a chain of sectors; its entries form a tree, the root storage's children
        // hanging off entry 0.
        var directorySectors = new List<uint>();
        for (var sector = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(48)); sector <= MaxRegularSector;)
        {
            if (directorySectors.Count == MaxDirectorySectors)
            {
                return null;
            }

            directorySectors.Add(sector);
            if (reader.NextInChain(sector) is not { } next)
            {
                return null;
            }

            sector = next;
        }

        var entry = new byte[DirectoryEntrySize];
        if (!reader.TryReadDirectoryEntry(directorySectors, 0, entry))
        {
            return null;
        }

        var pending = new Stack<uint>();
        pending.Push(BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(76)));
        for (var visited = 0; pending.TryPop(out var id);)
        {
            if (id == NoStream)
            {
                continue;
            }

            if (++visited > MaxEntriesVisited || !reader.TryReadDirectoryEntry(directorySectors, id, entry))
            {
                return null;
            }

            var nameBytes = BinaryPrimitives.ReadUInt16LittleEndian(entry.AsSpan(64));
            if (entry[66] == StreamEntry && nameBytes is >= 2 and <= 64)
            {
                var name = Encoding.Unicode.GetString(entry, 0, nameBytes - 2);
                if (names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            pending.Push(BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(68)));
            pending.Push(BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(72)));
        }

        return false;
    }

    /// <summary>Looks for a sector that opens with the first record of a workbook stream (BOF, workbook globals).</summary>
    private static bool StartsAWorkbookStream(Stream content, byte[] header)
    {
        var sectorShift = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(30));
        var sectorSize = sectorShift == 12 ? 4096 : 512;
        var data = ContentProbe.ReadHead(content, WorkbookScanBytes).AsSpan();
        for (var at = sectorSize; at + 8 <= data.Length; at += sectorSize)
        {
            // Record 0x0809, then its size, then BIFF version 0x0600 (or 0x0500) and substream type 0x0005.
            var record = data.Slice(at, 8);
            if (record[0] == 0x09 && record[1] == 0x08 && record[3] == 0x00 && record[4] == 0x00
                && record[5] is 0x05 or 0x06 && record[6] == 0x05 && record[7] == 0x00)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class SectorReader(Stream content, byte[] header, int sectorSize)
    {
        private readonly byte[] _four = new byte[4];

        /// <summary>The sector that follows <paramref name="sector"/> in its chain, or null when the allocation table cannot be read.</summary>
        public uint? NextInChain(uint sector)
        {
            var entriesPerSector = sectorSize / 4;
            return FatSector(sector / (uint)entriesPerSector) is { } fatSector
                ? ReadUInt32(SectorOffset(fatSector) + ((sector % (uint)entriesPerSector) * 4))
                : null;
        }

        public bool TryReadDirectoryEntry(List<uint> directorySectors, uint id, byte[] entry)
        {
            var perSector = (uint)(sectorSize / DirectoryEntrySize);
            if (id / perSector >= directorySectors.Count)
            {
                return false;
            }

            content.Position = SectorOffset(directorySectors[(int)(id / perSector)]) + ((id % perSector) * DirectoryEntrySize);
            return content.ReadAtLeast(entry, DirectoryEntrySize, throwOnEndOfStream: false) == DirectoryEntrySize;
        }

        private long SectorOffset(uint sector) => ((long)sector + 1) * sectorSize;

        /// <summary>Location of the n-th allocation table sector: the first 109 are listed in the header, the rest in a chain of their own.</summary>
        private uint? FatSector(uint index)
        {
            if (index < HeaderDifatEntries)
            {
                return Regular(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(76 + ((int)index * 4))));
            }

            var perSector = (uint)(sectorSize / 4) - 1;
            var remaining = index - HeaderDifatEntries;
            var sector = Regular(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(68)));
            for (; sector is { } current && remaining >= perSector; remaining -= perSector)
            {
                sector = Regular(ReadUInt32(SectorOffset(current) + (perSector * 4)));
            }

            return sector is { } found ? Regular(ReadUInt32(SectorOffset(found) + (remaining * 4))) : null;
        }

        private static uint? Regular(uint? sector) => sector <= MaxRegularSector ? sector : null;

        private uint? ReadUInt32(long offset)
        {
            content.Position = offset;
            return content.ReadAtLeast(_four, 4, throwOnEndOfStream: false) == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(_four) : null;
        }
    }
}
