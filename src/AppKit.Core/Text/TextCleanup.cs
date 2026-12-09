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
    /// When <paramref name="minify"/> is true, every whitespace run becomes one ASCII space
    /// (winning over <paramref name="keepLineBreaks"/>).
    /// When <paramref name="keepLineBreaks"/> is true (and <paramref name="minify"/> is false),
    /// only leading and trailing whitespace is trimmed.
    /// </summary>
    public static string SingleLine(string text, bool minify = false, bool keepLineBreaks = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        if (keepLineBreaks && !minify)
        {
            return text.Trim();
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
                if (text[i] is '\r' or '\n')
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
    /// Cleans a multiline body: normalizes CR LF, lone CR, and LF to LF; optionally trims
    /// trailing whitespace per line; optionally drops leading and trailing whitespace-only
    /// lines while preserving first-line indentation; optionally collapses runs of blank lines.
    /// </summary>
    public static string Multiline(
        string text,
        bool trimLineEnds = true,
        bool dropEdgeBlankLines = true,
        bool collapseBlankRuns = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var lines = SplitLines(text);
        var first = 0;
        var last = lines.Count - 1;

        if (dropEdgeBlankLines)
        {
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
        }

        var builder = new StringBuilder(text.Length);
        var previousBlank = false;
        var wroteAny = false;

        for (var i = first; i <= last; i++)
        {
            var line = lines[i];
            var blank = IsBlank(line);
            if (collapseBlankRuns && blank && previousBlank)
            {
                continue;
            }

            if (wroteAny)
            {
                builder.Append('\n');
            }

            if (trimLineEnds)
            {
                var trimmedEnd = line.Length;
                while (trimmedEnd > 0 && char.IsWhiteSpace(line[trimmedEnd - 1]))
                {
                    trimmedEnd--;
                }

                builder.Append(line, 0, trimmedEnd);
            }
            else
            {
                builder.Append(line);
            }

            previousBlank = blank;
            wroteAny = true;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Produces a single-line preview of at least <paramref name="maxGraphemes"/> extended
    /// grapheme clusters (at most one over when a joining space precedes the final grapheme),
    /// collapsing every whitespace run to a single ASCII space.
    /// Reports <see cref="TruncateResult.Truncated"/> only when a visible grapheme exists past
    /// the stopping point; trailing whitespace never counts as a cut.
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
        var budgetMet = false;

        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            if (IsWhitespaceElement(element))
            {
                if (count > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (budgetMet)
            {
                return new TruncateResult(builder.ToString(), true);
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                count++;
                pendingSpace = false;
            }

            builder.Append(element);
            count++;

            if (count >= maxGraphemes)
            {
                budgetMet = true;
            }
        }

        return new TruncateResult(builder.ToString(), false);
    }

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

    private static bool IsWhitespaceElement(string element)
    {
        for (var i = 0; i < element.Length; i++)
        {
            if (!char.IsWhiteSpace(element[i]))
            {
                return false;
            }
        }

        return element.Length > 0;
    }
}
