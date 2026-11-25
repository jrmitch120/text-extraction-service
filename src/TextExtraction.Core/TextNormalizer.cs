using System.Buffers;
using System.Globalization;
using System.Text;

namespace TextExtraction.Core;

/// <summary>The default <see cref="ITextNormalizer"/>. Stateless and thread-safe.</summary>
public sealed class TextNormalizer : ITextNormalizer
{
    // Ligatures U+FB00\u2013U+FB06, soft hyphen, zero-width characters and the byte order mark.
    private static readonly SearchValues<char> ExpandedOrRemoved =
        SearchValues.Create("\uFB00\uFB01\uFB02\uFB03\uFB04\uFB05\uFB06\u00AD\u200B\u200C\u200D\u2060\uFEFF");

    private static readonly string[] Ligatures = ["ff", "fi", "fl", "ffi", "ffl", "st", "st"];

    public string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // Rules 1\u20133: control characters, unpaired surrogates, line endings.
        var s = CleanControlsSurrogatesAndNewlines(text);

        // Rule 4: NFC.
        s = ToNfc(s);

        // Rules 5\u20136: ligatures and invisible characters. Removing them can bring a base letter and a
        // combining mark together, so NFC is applied again to keep the normalizer idempotent.
        if (s.AsSpan().ContainsAny(ExpandedOrRemoved))
        {
            s = ToNfc(ExpandLigaturesAndRemoveInvisibles(s));
        }

        // Rules 7\u201311: spaces, line trimming, blank-line runs, outer trim.
        return NormalizeWhitespace(s);
    }

    private static string ToNfc(string s) => s.IsNormalized(NormalizationForm.FormC) ? s : s.Normalize(NormalizationForm.FormC);

    private static string CleanControlsSurrogatesAndNewlines(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '\t' or '\n':
                    sb.Append(c);
                    break;
                case '\r':
                    sb.Append('\n');
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    break;
                case '\f' or '\u2028' or '\u2029':
                    sb.Append('\n');
                    break;
                default:
                    if (char.IsControl(c))
                    {
                        // C0, DEL and C1.
                    }
                    else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        sb.Append(c).Append(text[++i]);
                    }
                    else if (char.IsSurrogate(c))
                    {
                        sb.Append('\uFFFD');
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    private static string ExpandLigaturesAndRemoveInvisibles(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var c in s)
        {
            if (c is >= '\uFB00' and <= '\uFB06')
            {
                sb.Append(Ligatures[c - '\uFB00']);
            }
            else if (c is not ('\u00AD' or '\u200B' or '\u200C' or '\u200D' or '\u2060' or '\uFEFF'))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static string NormalizeWhitespace(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var raw in s)
        {
            var c = raw != ' ' && char.GetUnicodeCategory(raw) == UnicodeCategory.SpaceSeparator ? ' ' : raw;
            if (c == ' ')
            {
                if (sb.Length > 0 && sb[^1] == ' ')
                {
                    continue;
                }

                sb.Append(' ');
            }
            else if (c == '\n')
            {
                TrimTrailingSpacesAndTabs(sb);
                if (sb.Length >= 2 && sb[^1] == '\n' && sb[^2] == '\n')
                {
                    continue;
                }

                sb.Append('\n');
            }
            else
            {
                sb.Append(c);
            }
        }

        TrimTrailingSpacesAndTabs(sb);
        return sb.ToString().Trim(' ', '\t', '\n');
    }

    private static void TrimTrailingSpacesAndTabs(StringBuilder sb)
    {
        var length = sb.Length;
        while (length > 0 && sb[length - 1] is ' ' or '\t')
        {
            length--;
        }

        sb.Length = length;
    }
}
