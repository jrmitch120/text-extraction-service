using System.Text;
using TextExtraction.Core;

namespace TextExtraction.Tests;

public sealed class TextNormalizerTests
{
    private readonly TextNormalizer _normalizer = new();

    private string N(string text) => _normalizer.Normalize(text);

    [Fact]
    public void Rule_01_removes_control_characters_except_tab_and_line_feed()
    {
        Assert.Equal("abcde\tf\ng", N("a\0b\u0001c\u007Fd\u0085e\tf\ng"));
        Assert.Equal("ab", N("a\u001B\u009Fb"));
    }

    [Fact]
    public void Rule_02_replaces_unpaired_surrogates()
    {
        Assert.Equal("a\uFFFDb", N("a\uD800b"));
        Assert.Equal("a\uFFFDb", N("a\uDC00b"));
        Assert.Equal("\uFFFD", N("\uD83D"));
        Assert.Equal("a\U0001F600b", N("a\U0001F600b"));
    }

    [Fact]
    public void Rule_03_converts_every_line_ending_to_line_feed()
    {
        Assert.Equal("a\nb\nc\nd\ne\nf", N("a\r\nb\rc\fd\u2028e\u2029f"));
        Assert.Equal("a\n\nb", N("a\r\n\r\nb"));
        Assert.Equal("a\n\nb", N("a\r\rb"));
    }

    [Fact]
    public void Rule_04_normalizes_to_form_c()
    {
        Assert.Equal("caf\u00E9", N("cafe\u0301"));
        Assert.True(N("A\u030A o\u0308").IsNormalized(NormalizationForm.FormC));
    }

    [Theory]
    [InlineData("\uFB00", "ff")]
    [InlineData("\uFB01", "fi")]
    [InlineData("\uFB02", "fl")]
    [InlineData("\uFB03", "ffi")]
    [InlineData("\uFB04", "ffl")]
    [InlineData("\uFB05", "st")]
    [InlineData("\uFB06", "st")]
    public void Rule_05_expands_latin_ligatures(string ligature, string letters)
    {
        Assert.Equal($"o{letters}ice", N($"o{ligature}ice"));
    }

    [Fact]
    public void Rule_06_removes_soft_hyphens_zero_width_characters_and_the_byte_order_mark()
    {
        Assert.Equal("soft zero bom", N("\uFEFFso\u00ADft ze\u200Br\u200C\u200Do\u2060 \uFEFFbom"));
    }

    [Fact]
    public void Rule_07_replaces_other_space_separators_with_a_space()
    {
        Assert.Equal("a b c d e f", N("a\u00A0b\u2003c\u3000d\u202Fe\u1680f"));
    }

    [Fact]
    public void Rule_08_collapses_runs_of_spaces_but_leaves_tabs()
    {
        Assert.Equal("a b\t\tc \t d", N("a    b\t\tc  \t  d"));
        Assert.Equal("a b", N("a \u00A0 \u2003 b"));
    }

    [Fact]
    public void Rule_09_trims_trailing_spaces_and_tabs_from_every_line()
    {
        Assert.Equal("a\nb\n c", N("a \t\nb\t \n c\t"));
    }

    [Fact]
    public void Rule_10_collapses_three_or_more_newlines_to_two()
    {
        Assert.Equal("a\n\nb\n\nc\nd", N("a\n\n\n\nb\n\nc\nd"));
        Assert.Equal("a\n\nb", N("a\n \n\t\n \nb"));
    }

    [Fact]
    public void Rule_11_trims_the_segment()
    {
        Assert.Equal("a", N("  \n\t a \n\n\t"));
        Assert.Equal(string.Empty, N(" \n\t\r\n "));
        Assert.Equal(string.Empty, N(string.Empty));
    }

    [Theory]
    [InlineData("\uFB01\u0301x")]            // ligature followed by a combining mark
    [InlineData("e\u200B\u0301")]            // zero-width character between a letter and its accent
    [InlineData("a\u00AD\u0308 b")]
    [InlineData("x \u0001 y")]               // removing a control character leaves two spaces
    [InlineData("a \r\n \r\n \r\n b")]
    public void Is_idempotent_for_tricky_input(string input)
    {
        var once = N(input);
        Assert.Equal(once, N(once));
    }

    [Fact]
    public void Is_idempotent_when_a_control_character_splits_a_surrogate_pair()
    {
        var once = N("a\uD83D\u0000\uDE00b");
        Assert.Equal(once, N(once));
        Assert.DoesNotContain(once, char.IsSurrogate);
    }

    [Fact]
    public void Is_idempotent_and_safe_for_arbitrary_input()
    {
        char[] pool =
        [
            'a', 'e', 'f', 'i', 'Z', '1', ' ', ' ', '\t', '\n', '\r', '\f', '\0', '\u0001', '\u007F', '\u0085',
            '\u00A0', '\u00AD', '\u0301', '\u0308', '\u200B', '\u200D', '\u2028', '\u2029', '\u202F', '\u2060', '\u3000',
            '\uFB00', '\uFB01', '\uFB03', '\uFB06', '\uFEFF', '\uD83D', '\uDE00', '\uD800', '\uDFFF', '\u00E9', '\u65E5',
        ];
        var random = new Random(1125);
        for (var i = 0; i < 5000; i++)
        {
            var chars = new char[random.Next(0, 40)];
            for (var c = 0; c < chars.Length; c++)
            {
                chars[c] = pool[random.Next(pool.Length)];
            }

            var input = new string(chars);
            var once = N(input);

            Assert.Equal(once, N(once));
            Assert.True(once.IsNormalized(NormalizationForm.FormC));
            Assert.DoesNotContain(once, ch => char.IsControl(ch) && ch is not ('\t' or '\n'));
            Assert.DoesNotContain("\n\n\n", once);
            Assert.DoesNotContain("  ", once);
            Assert.Equal(once, once.Trim(' ', '\t', '\n'));
            for (var c = 0; c < once.Length; c++)
            {
                if (char.IsHighSurrogate(once[c]))
                {
                    Assert.True(c + 1 < once.Length && char.IsLowSurrogate(once[c + 1]));
                    c++;
                }
                else
                {
                    Assert.False(char.IsLowSurrogate(once[c]));
                }
            }
        }
    }
}
