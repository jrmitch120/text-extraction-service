using System.IO.Compression;
using System.Text;

namespace TextExtraction.Extractors;

/// <summary>Cheap content checks shared by the extractors. Every method leaves the stream position unchanged.</summary>
internal static class ContentProbe
{
    private const int TextProbeBytes = 8 * 1024;
    private const int ZipScanBytes = 1024 * 1024;

    static ContentProbe()
    {
        // Needed on modern .NET for Windows-1252 and the other legacy code pages (ExcelDataReader,
        // HTML and XML with a declared charset, the plain-text fallback). Registering twice is harmless.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Registers the legacy code pages once per process.</summary>
    public static void EnsureCodePages()
    {
        // The static constructor does the work.
    }

    public static byte[] ReadHead(Stream content, int count)
    {
        var position = content.Position;
        try
        {
            content.Position = 0;
            var buffer = new byte[count];
            var read = content.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
            return read == count ? buffer : buffer[..read];
        }
        finally
        {
            content.Position = position;
        }
    }

    /// <summary>The Unicode byte order mark at the start of <paramref name="head"/>, or null.</summary>
    public static Encoding? DetectBom(ReadOnlySpan<byte> head)
    {
        // UTF-32 LE must be tested before UTF-16 LE: its mark starts with the same two bytes.
        if (head.StartsWith<byte>([0xFF, 0xFE, 0x00, 0x00])) return new UTF32Encoding(bigEndian: false, byteOrderMark: true);
        if (head.StartsWith<byte>([0x00, 0x00, 0xFE, 0xFF])) return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        if (head.StartsWith<byte>([0xEF, 0xBB, 0xBF])) return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        if (head.StartsWith<byte>([0xFF, 0xFE])) return new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        if (head.StartsWith<byte>([0xFE, 0xFF])) return new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
        return null;
    }

    /// <summary>True when the content starts with a UTF-16 or UTF-32 byte order mark, or its first 8 KB holds no null byte.</summary>
    public static bool LooksLikeText(Stream content)
    {
        var head = ReadHead(content, TextProbeBytes);
        return DetectBom(head) is UnicodeEncoding or UTF32Encoding || !head.AsSpan().Contains((byte)0);
    }

    /// <summary>
    /// True when the content is a ZIP package holding <paramref name="entryName"/>. A package whose
    /// directory is damaged (for example a truncated upload) is still recognized from the entry's
    /// local header, so the owning extractor can report it as corrupt instead of unsupported.
    /// </summary>
    public static bool IsZipWithEntry(Stream content, string entryName)
    {
        var head = ReadHead(content, 4);
        if (!head.AsSpan().SequenceEqual<byte>([0x50, 0x4B, 0x03, 0x04]))
        {
            return false;
        }

        var position = content.Position;
        try
        {
            content.Position = 0;
            using var archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            return archive.Entries.Any(e => e.FullName.Equals(entryName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            return HasLocalHeaderFor(content, entryName);
        }
        finally
        {
            content.Position = position;
        }
    }

    private static bool HasLocalHeaderFor(Stream content, string entryName)
    {
        // A local file header is "PK\x03\x04", 26 bytes of fields, then the entry name.
        const int nameOffset = 30;
        var data = ReadHead(content, ZipScanBytes).AsSpan();
        var name = Encoding.ASCII.GetBytes(entryName);
        var from = 0;
        while (from < data.Length)
        {
            var found = data[from..].IndexOf(name);
            if (found < 0)
            {
                return false;
            }

            var at = from + found;
            if (at >= nameOffset && data.Slice(at - nameOffset, 4).SequenceEqual<byte>([0x50, 0x4B, 0x03, 0x04]))
            {
                return true;
            }

            from = at + 1;
        }

        return false;
    }
}
