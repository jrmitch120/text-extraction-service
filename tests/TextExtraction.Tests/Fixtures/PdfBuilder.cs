using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TextExtraction.Tests.Fixtures;

/// <summary>
/// Writes small PDFs by hand, so fixtures need no fonts, no tools and no committed binaries.
/// Text uses a Type 3 font whose every glyph is a box, with a ToUnicode map, so a page can carry
/// any Unicode text (CJK, emoji, ligatures) as far as a text extractor is concerned.
/// </summary>
internal sealed class PdfBuilder
{
    private static readonly byte[] PasswordPadding =
    [
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    ];

    private readonly List<(string Content, bool HasImage)> _pages = [];
    private readonly Dictionary<string, byte> _codes = [];
    private string? _info;
    private (string User, string Owner)? _passwords;

    /// <summary>Adds a page with one line of text per entry, top to bottom.</summary>
    public PdfBuilder Page(params string[] lines) =>
        PageAt(lines.Select((line, i) => (72, 720 - (i * 18), line)).ToArray());

    /// <summary>Adds a page with text placed at explicit positions.</summary>
    public PdfBuilder PageAt(params (int X, int Y, string Text)[] items)
    {
        var sb = new StringBuilder("BT /F1 12 Tf\n");
        foreach (var (x, y, text) in items)
        {
            sb.Append(CultureInfo.InvariantCulture, $"1 0 0 1 {x} {y} Tm <{Convert.ToHexString(Encode(text))}> Tj\n");
        }

        _pages.Add((sb.Append("ET").ToString(), false));
        return this;
    }

    /// <summary>Adds a page that only paints an image: no text layer, like a scan.</summary>
    public PdfBuilder ImagePage()
    {
        _pages.Add(("q 400 0 0 500 100 150 cm /Im1 Do Q", true));
        return this;
    }

    public PdfBuilder Info(string title, string author, string created, string modified)
    {
        _info = $"<< /Title ({title}) /Author ({author}) /CreationDate ({created}) /ModDate ({modified}) >>";
        return this;
    }

    /// <summary>Encrypts with the standard security handler (RC4, 40-bit).</summary>
    public PdfBuilder Encrypt(string userPassword, string ownerPassword)
    {
        _passwords = (userPassword, ownerPassword);
        return this;
    }

    public byte[] Build()
    {
        // Object numbers: 1 catalog, 2 pages, 3 font, 4 ToUnicode, 5 glyph, 6 image, then page + content pairs.
        var objects = new List<(string Dictionary, byte[]? Stream)>();
        var kids = string.Join(" ", _pages.Select((_, i) => $"{7 + (i * 2)} 0 R"));
        objects.Add(("<< /Type /Catalog /Pages 2 0 R >>", null));
        objects.Add(($"<< /Type /Pages /Kids [{kids}] /Count {_pages.Count} >>", null));
        var glyphNames = string.Concat(Enumerable.Repeat("/box ", 224));
        var widths = string.Concat(Enumerable.Repeat("500 ", 224));
        objects.Add(("<< /Type /Font /Subtype /Type3 /FontBBox [0 0 500 700] /FontMatrix [0.001 0 0 0.001 0 0] " +
            "/CharProcs << /box 5 0 R >> /Resources << >> " +
            $"/Encoding << /Type /Encoding /Differences [32 {glyphNames}] >> /FirstChar 32 /LastChar 255 /Widths [{widths}] /ToUnicode 4 0 R >>", null));
        objects.Add(("<< >>", Encoding.ASCII.GetBytes(ToUnicodeMap())));
        objects.Add(("<< >>", Encoding.ASCII.GetBytes("500 0 50 0 450 700 d1 50 0 400 700 re f")));
        objects.Add(("<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 >>", [0x80]));
        for (var i = 0; i < _pages.Count; i++)
        {
            var xobject = _pages[i].HasImage ? " /XObject << /Im1 6 0 R >>" : string.Empty;
            objects.Add(($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >>{xobject} >> /Contents {8 + (i * 2)} 0 R >>", null));
            objects.Add(("<< >>", Encoding.ASCII.GetBytes(_pages[i].Content)));
        }

        var trailerExtras = string.Empty;
        byte[]? key = null;
        if (_passwords is { } passwords)
        {
            // An encrypted file would need its Info strings encrypted too, so it simply has none.
            var id = MD5.HashData(Encoding.ASCII.GetBytes("fixture-" + passwords.User + passwords.Owner));
            var owner = OwnerEntry(passwords.User, passwords.Owner);
            const int permissions = -4;
            key = FileKey(passwords.User, owner, permissions, id);
            var user = Rc4(key, PasswordPadding);
            objects.Add(($"<< /Filter /Standard /V 1 /R 2 /O <{Convert.ToHexString(owner)}> /U <{Convert.ToHexString(user)}> /P {permissions} >>", null));
            trailerExtras = $" /Encrypt {objects.Count} 0 R /ID [<{Convert.ToHexString(id)}> <{Convert.ToHexString(id)}>]";
        }
        else if (_info is not null)
        {
            objects.Add((_info, null));
            trailerExtras = $" /Info {objects.Count} 0 R";
        }

        using var output = new MemoryStream();
        void Write(string s) => output.Write(Encoding.Latin1.GetBytes(s));

        Write("%PDF-1.4\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            var number = i + 1;
            var (dictionary, stream) = objects[i];
            offsets.Add(output.Position);
            Write($"{number} 0 obj\n");
            if (stream is null)
            {
                Write(dictionary + "\n");
            }
            else
            {
                var data = key is null ? stream : Rc4(ObjectKey(key, number), stream);
                Write(dictionary[..^2] + $"/Length {data.Length} >>\nstream\n");
                output.Write(data);
                Write("\nendstream\n");
            }

            Write("endobj\n");
        }

        var xref = output.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            Write($"{offset:D10} 00000 n \n");
        }

        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R{trailerExtras} >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    /// <summary>One byte per text element; every code is listed in the ToUnicode map.</summary>
    private byte[] Encode(string text)
    {
        var bytes = new List<byte>();
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = (string)elements.Current;
            if (!_codes.TryGetValue(element, out var code))
            {
                // Printable ASCII keeps its own code; everything else takes the next free code from 0xA1.
                code = element.Length == 1 && element[0] is >= ' ' and <= '~'
                    ? (byte)element[0]
                    : (byte)(0xA1 + _codes.Keys.Count(k => !(k.Length == 1 && k[0] is >= ' ' and <= '~')));
                _codes[element] = code;
            }

            bytes.Add(code);
        }

        return [.. bytes];
    }

    private string ToUnicodeMap()
    {
        var sb = new StringBuilder();
        sb.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        sb.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
        sb.Append("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n");
        sb.Append("1 begincodespacerange\n<00> <FF>\nendcodespacerange\n");
        foreach (var chunk in _codes.OrderBy(c => c.Value).Chunk(100))
        {
            sb.Append(CultureInfo.InvariantCulture, $"{chunk.Length} beginbfchar\n");
            foreach (var (element, code) in chunk)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<{code:X2}> <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(element))}>\n");
            }

            sb.Append("endbfchar\n");
        }

        sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend");
        return sb.ToString();
    }

    private static byte[] Pad(string password) =>
        [.. Encoding.Latin1.GetBytes(password).Concat(PasswordPadding).Take(32)];

    private static byte[] OwnerEntry(string userPassword, string ownerPassword) =>
        Rc4(MD5.HashData(Pad(ownerPassword))[..5], Pad(userPassword));

    private static byte[] FileKey(string userPassword, byte[] ownerEntry, int permissions, byte[] id) =>
        MD5.HashData([.. Pad(userPassword), .. ownerEntry, .. BitConverter.GetBytes(permissions), .. id])[..5];

    private static byte[] ObjectKey(byte[] fileKey, int objectNumber) =>
        MD5.HashData([.. fileKey, (byte)objectNumber, (byte)(objectNumber >> 8), (byte)(objectNumber >> 16), 0, 0])[..10];

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        var s = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            s[i] = (byte)i;
        }

        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
        }

        var result = new byte[data.Length];
        for (int n = 0, i = 0, j = 0; n < data.Length; n++)
        {
            i = (i + 1) & 0xFF;
            j = (j + s[i]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
            result[n] = (byte)(data[n] ^ s[(s[i] + s[j]) & 0xFF]);
        }

        return result;
    }
}
