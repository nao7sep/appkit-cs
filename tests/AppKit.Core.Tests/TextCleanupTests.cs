using AppKit.Core.Text;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class TextCleanupTests
{
    [Fact]
    public void SingleLine_FlattensOnlyCrLfLineBreaksAndTrimsUnicodeWhitespace()
    {
        var raw = "\u3000  hello \r\n\t world\n\u00A0foo  \r\n";
        var cleaned = TextCleanup.SingleLine(raw);
        Assert.Equal("hello world foo", cleaned);
        Assert.Equal(cleaned, TextCleanup.SingleLine(cleaned));

        // Only CR LF, CR, and LF are line breaks; VT, FF, NEL, LS, and PS are whitespace only.
        const string nonBreakWs = "a\u2028b\u2029c\u0085d\ve\ff";
        Assert.Equal(nonBreakWs, TextCleanup.SingleLine(nonBreakWs));
        Assert.Equal("a b c d e f", TextCleanup.SingleLine(nonBreakWs, minify: true));
    }

    [Fact]
    public void SingleLine_PreservesInteriorHorizontalSpacingUnlessMinified()
    {
        var japaneseName = "山田\u3000太郎";
        Assert.Equal(japaneseName, TextCleanup.SingleLine(japaneseName));
        Assert.Equal("山田 太郎", TextCleanup.SingleLine(japaneseName, minify: true));
    }

    [Fact]
    public void Multiline_NormalizesLineEndingsPreservesIndentAndDropsBlankEdges()
    {
        var raw = "  \u3000\r\n\n    indented line   \rsecond\u00A0\r\n\r\n  third  \r\n\t\n";
        var cleaned = TextCleanup.Multiline(raw);
        Assert.Equal("    indented line\nsecond\n\n  third", cleaned);
        Assert.Equal(cleaned, TextCleanup.Multiline(cleaned));
    }

    [Fact]
    public void Multiline_HandlesLineBreakPairs()
    {
        // LF+CR is two breaks; CR+CRLF is two breaks.
        Assert.Equal("a\n\nb", TextCleanup.Multiline("a\n\rb"));
        Assert.Equal("a\n\nb", TextCleanup.Multiline("a\r\r\nb"));
        // Non-CR/LF whitespace characters do not split lines.
        Assert.Equal("a\u2028b\u2029c\u0085d", TextCleanup.Multiline("a\u2028b\u2029c\u0085d"));
    }

    [Fact]
    public void Multiline_PreservesZeroWidthAndDirectionMarks()
    {
        var rtl = "\u200Fمرحبا\u200Dعالم";
        Assert.Equal(rtl, TextCleanup.Multiline(rtl));
        Assert.Equal(rtl, TextCleanup.SingleLine(rtl));
    }

    [Fact]
    public void Truncate_RespectsGraphemeClustersMinimumLengthAndHonestCut()
    {
        // Family emoji with ZWJ + combining acute accent must never be split mid-grapheme.
        var text = "\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301   ";
        var exact = TextCleanup.Truncate(text, 3);
        Assert.Equal("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301", exact.Text);
        Assert.False(exact.Truncated); // Trailing spaces are not a cut.

        var cut = TextCleanup.Truncate("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301 more", 3);
        Assert.Equal("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301", cut.Text);
        Assert.True(cut.Truncated);

        // Minimum length n: joining space + next grapheme are written together (n + 1 allowed).
        var minLength = TextCleanup.Truncate("a b c", 2);
        Assert.Equal("a b", minLength.Text);
        Assert.True(minLength.Truncated);

        var trailingAfterPlusOne = TextCleanup.Truncate("hello w   ", 6);
        Assert.Equal("hello w", trailingAfterPlusOne.Text);
        Assert.False(trailingAfterPlusOne.Truncated);

        // Leading and interior whitespace before combining marks never leak extra spaces.
        Assert.Equal(new TruncateResult("\u0301note", false), TextCleanup.Truncate(" \u0301note", 10));
        Assert.Equal(new TruncateResult("a \u0301b", false), TextCleanup.Truncate("a  \u0301b", 10));

        // Zero or negative budget returns empty and uncut.
        Assert.Equal(new TruncateResult(string.Empty, false), TextCleanup.Truncate("hello", 0));
        Assert.Equal(new TruncateResult(string.Empty, false), TextCleanup.Truncate("hello", -3));
    }
}
