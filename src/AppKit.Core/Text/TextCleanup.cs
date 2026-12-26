using System.Globalization;
using System.Text;

namespace AppKit.Core.Text;

/// <summary>Result of grapheme-safe single-line preview truncation.</summary>
public readonly record struct TruncateResult(string Text, bool Truncated);

/// <summary>
/// Linear-time Unicode whitespace cleanup and grapheme-safe preview truncation.
/// Acts strictly on Unicode White_Space and CR/LF line breaks, preserving all other
/// code points (emoji joiners, combining marks, direction marks) and normalization form.
/// </summary>
public static class TextCleanup
{
    /// <summary>
    /// Cleans a scalar single-line value: flattens any whitespace run containing a line
    /// break to one ASCII space and trims both ends.
    /// When <paramref name="minify"/> is true, every whitespace run becomes one ASCII space.
    /// </summary>
    public static string SingleLine(string text, bool minify = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        // Trim edges first only conceptually — scanning interior runs after trimming is equivalent
        // because leading/trailing whitespace runs (even containing line breaks) vanish either way.
        var start = 0;
        var end = text.Length;
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        if (start == end)
        {
            return string.Empty;
        }

        StringBuilder? builder = null;
        var lastCopied = start;
        var i = start;

        while (i < end)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            var runStart = i;
            var hasLineBreak = false;
            while (i < end && char.IsWhiteSpace(text[i]))
            {
                if (IsLineBreakChar(text[i]))
                {
                    hasLineBreak = true;
                }

                i++;
            }

            var shouldCollapse = minify
                ? !(i - runStart == 1 && text[runStart] == ' ')
                : hasLineBreak;

            if (shouldCollapse)
            {
                builder ??= new StringBuilder(end - start);
                builder.Append(text, lastCopied, runStart - lastCopied);
                builder.Append(' ');
                lastCopied = i;
            }
        }

        if (builder is null)
        {
            return start == 0 && end == text.Length ? text : text[start..end];
        }

        builder.Append(text, lastCopied, end - lastCopied);
        return builder.ToString();
    }

    /// <summary>
    /// Cleans a multiline body: normalizes CR LF, lone CR, and LF to LF, trims trailing
    /// whitespace per line, and drops leading and trailing whitespace-only lines while
    /// preserving first-line indentation.
    /// </summary>
    public static string Multiline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var lines = SplitLines(text);
        var first = 0;
        var last = lines.Count - 1;

        while (first <= last && IsBlank(lines[first]))
        {
            first++;
        }

        while (last >= first && IsBlank(lines[last]))
        {
            last--;
        }

        if (first > last)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        for (var i = first; i <= last; i++)
        {
            if (i > first)
            {
                builder.Append('\n');
            }

            var line = lines[i];
            var trimmedEnd = line.Length;
            while (trimmedEnd > 0 && char.IsWhiteSpace(line[trimmedEnd - 1]))
            {
                trimmedEnd--;
            }

            builder.Append(line, 0, trimmedEnd);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Produces a single-line preview of at least <paramref name="maxGraphemes"/> extended
    /// grapheme clusters (joining spaces included), collapsing every whitespace run to a
    /// single ASCII space without leading or trailing space.
    /// A joining space is written only together with the following visible grapheme, so the
    /// result may hold <c>maxGraphemes + 1</c> graphemes. Reports <see cref="TruncateResult.Truncated"/>
    /// only when a visible grapheme exists past the stopping point; trailing whitespace never
    /// counts as a cut, and <paramref name="maxGraphemes"/> &lt;= 0 returns empty and uncut.
    /// </summary>
    public static TruncateResult Truncate(string text, int maxGraphemes)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (maxGraphemes <= 0 || text.Length == 0)
        {
            return new TruncateResult(string.Empty, false);
        }

        var builder = new StringBuilder();
        var count = 0;
        var pendingSpace = false;
        var i = 0;
        var n = text.Length;

        while (i < n)
        {
            var sawWhitespace = false;
            while (i < n && char.IsWhiteSpace(text[i]))
            {
                sawWhitespace = true;
                i++;
            }

            if (i >= n)
            {
                break;
            }

            if (sawWhitespace && count > 0)
            {
                pendingSpace = true;
            }

            if (count >= maxGraphemes)
            {
                return new TruncateResult(builder.ToString(), true);
            }

            var chunkStart = i;
            while (i < n && !char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            // Segmenting each non-whitespace chunk separately ensures a space
            // followed by a combining mark (e.g. " \u0301note") never glues
            // the space onto the combining mark.
            var enumerator = StringInfo.GetTextElementEnumerator(text[chunkStart..i]);
            while (enumerator.MoveNext())
            {
                if (count >= maxGraphemes)
                {
                    return new TruncateResult(builder.ToString(), true);
                }

                if (pendingSpace)
                {
                    builder.Append(' ');
                    count++;
                    pendingSpace = false;
                }

                builder.Append(enumerator.GetTextElement());
                count++;
            }
        }

        return new TruncateResult(builder.ToString(), false);
    }

    // Only CR LF, lone CR, and lone LF are line breaks (text-cleanup-conventions).
    // Vertical tab, form feed, U+0085, U+2028, and U+2029 are whitespace only.
    private static bool IsLineBreakChar(char ch) => ch is '\r' or '\n';

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var lineStart = 0;
        var i = 0;

        while (i < text.Length)
        {
            if (text[i] == '\r')
            {
                lines.Add(text[lineStart..i]);
                i += (i + 1 < text.Length && text[i + 1] == '\n') ? 2 : 1;
                lineStart = i;
            }
            else if (text[i] == '\n')
            {
                lines.Add(text[lineStart..i]);
                i++;
                lineStart = i;
            }
            else
            {
                i++;
            }
        }

        lines.Add(text[lineStart..]);
        return lines;
    }

    private static bool IsBlank(string line)
    {
        for (var i = 0; i < line.Length; i++)
        {
            if (!char.IsWhiteSpace(line[i]))
            {
                return false;
            }
        }

        return true;
    }
}
