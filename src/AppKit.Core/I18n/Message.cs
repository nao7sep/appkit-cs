using System.Globalization;
using AppKit.Core.Text;

namespace AppKit.Core.I18n;

/// <summary>Named substitution argument for a localized template.</summary>
public readonly record struct MessageValue(string Name, object? Value)
{
    public static implicit operator MessageValue((string Name, object? Value) pair) =>
        new(pair.Name, pair.Value);
}

/// <summary>
/// Deferred, language-independent localized message carrying a catalogue key, named arguments,
/// and an optional technical <see cref="ErrorDetail"/> suffix.
/// </summary>
public sealed record Message(string Key, IReadOnlyList<MessageValue> Values)
{
    public string? ErrorDetail { get; init; }

    public static Message Of(string key, params MessageValue[] values) =>
        new(key, values);

    public static Message Of(string key, string valueName, Message nested) =>
        new(key, [new MessageValue(valueName, nested)]);

    /// <summary>
    /// Joins one or more messages recursively using <paramref name="joinKey"/> with
    /// <c>first</c> and <c>rest</c> placeholders (for locale-aware list joining).
    /// </summary>
    public static Message Join(string joinKey, IReadOnlyList<Message> parts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(joinKey);
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0)
        {
            throw new ArgumentException("At least one message is required.", nameof(parts));
        }

        var current = parts[^1];
        for (var i = parts.Count - 2; i >= 0; i--)
        {
            current = Of(joinKey, ("first", parts[i]), ("rest", current));
        }

        return current;
    }

    public override string ToString() => Key;
}

/// <summary>
/// Safe grapheme-bounded quoting helpers for user names and file paths interpolated into
/// localized notices and error messages.
/// </summary>
public static class QuotedValue
{
    public const int DefaultLimit = 100;
    private const int DefaultPathPrefix = 20;

    /// <summary>
    /// Collapses line breaks and truncates a display name to at least <paramref name="limit"/>
    /// graphemes (up to <c>limit + 1</c> when a joining space precedes the next grapheme),
    /// appending an ellipsis only when visible text was cut. Returns empty when
    /// <paramref name="limit"/> is zero or negative.
    /// </summary>
    public static string Name(string value, int limit = DefaultLimit)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (limit <= 0)
        {
            return string.Empty;
        }

        var result = TextCleanup.Truncate(value, limit);
        return result.Truncated ? result.Text + "\u2026" : TextCleanup.SingleLine(value);
    }

    /// <summary>
    /// Middle-truncates a long file path by grapheme clusters, preserving the root prefix
    /// and trailing filename segments.
    /// </summary>
    public static string Path(string value, int limit = DefaultLimit, int prefixGraphemes = DefaultPathPrefix)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var clean = TextCleanup.SingleLine(value);
        var graphemes = new List<string>();
        var enumerator = StringInfo.GetTextElementEnumerator(clean);
        while (enumerator.MoveNext())
        {
            graphemes.Add(enumerator.GetTextElement());
        }

        if (graphemes.Count <= limit)
        {
            return clean;
        }

        var headCount = Math.Clamp(prefixGraphemes, 0, limit);
        var tailCount = Math.Max(0, limit - headCount);
        var head = string.Concat(graphemes.GetRange(0, headCount));
        var tail = tailCount > 0
            ? string.Concat(graphemes.GetRange(graphemes.Count - tailCount, tailCount))
            : string.Empty;
        return head + "\u2026" + tail;
    }
}
