using AppKit.Core.Text;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class TextCleanupTests
{
    [Fact]
    public void SingleLine_FlattensLineBreaksAndTrimsUnicodeWhitespace()
    {
        var raw = "\u3000  hello \r\n\t world\n\u00A0foo  \r\n";
        var cleaned = TextCleanup.SingleLine(raw);
        Assert.Equal("hello world foo", cleaned);
        Assert.Equal(cleaned, TextCleanup.SingleLine(cleaned));

        // Unicode line/paragraph separators, NEL, VT, and FF are flattened as line breaks too.
        Assert.Equal("a b c d e f", TextCleanup.SingleLine("a\u2028b\u2029c\u0085d\ve\ff"));
    }

    [Fact]
    public void SingleLine_PreservesInteriorHorizontalSpacingUnlessMinified()
    {
        var japaneseName = "山田\u3000太郎";
        Assert.Equal(japaneseName, TextCleanup.SingleLine(japaneseName));
        Assert.Equal("山田 太郎", TextCleanup.SingleLine(japaneseName, minify: true));

        var keepBreaks = "  a\r\n  b  ";
        Assert.Equal("a\r\n  b", TextCleanup.SingleLine(keepBreaks, keepLineBreaks: true));
        // Minify wins over keepLineBreaks.
        Assert.Equal("a b", TextCleanup.SingleLine(keepBreaks, minify: true, keepLineBreaks: true));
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
    public void Multiline_HandlesLineBreakPairsAndOptions()
    {
        // LF+CR is two breaks; CR+CRLF is two breaks.
        Assert.Equal("a\n\nb", TextCleanup.Multiline("a\n\rb"));
        Assert.Equal("a\n\nb", TextCleanup.Multiline("a\r\r\nb"));

        // Markdown hard line breaks: trimLineEnds: false preserves trailing spaces, still drops edge blank lines.
        Assert.Equal("a  \nb", TextCleanup.Multiline("\n  \na  \nb\n\u3000\n", trimLineEnds: false));

        // Collapsing interior blank runs keeps one blank line.
        Assert.Equal("a\n\nb", TextCleanup.Multiline("a\n\n\n   \nb", collapseBlankRuns: true));
    }

    [Fact]
    public void Multiline_PreservesZeroWidthAndDirectionMarks()
    {
        var rtl = "\u200Fمرحبا\u200Dعالم";
        Assert.Equal(rtl, TextCleanup.Multiline(rtl));
        Assert.Equal(rtl, TextCleanup.SingleLine(rtl));
    }

    [Fact]
    public void Truncate_RespectsGraphemeClustersAndHonestCut()
    {
        // Family emoji with ZWJ + combining acute accent must never be split mid-grapheme.
        var text = "\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301   ";
        var exact = TextCleanup.Truncate(text, 3);
        Assert.Equal("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301", exact.Text);
        Assert.False(exact.Truncated); // Trailing spaces are not a cut.

        var cut = TextCleanup.Truncate("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301 more", 3);
        Assert.Equal("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 e\u0301", cut.Text);
        Assert.True(cut.Truncated);

        // Never exceeds maxGraphemes when a joining space precedes the next grapheme.
        var strict = TextCleanup.Truncate("a b c", 2);
        Assert.Equal("a", strict.Text);
        Assert.True(strict.Truncated);

        Assert.Equal(new TruncateResult(string.Empty, false), TextCleanup.Truncate("hello", 0));
        Assert.Equal(new TruncateResult(string.Empty, false), TextCleanup.Truncate("hello", -3));
    }
}
