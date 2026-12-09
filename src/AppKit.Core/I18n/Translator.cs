using System.Globalization;
using System.Text;

namespace AppKit.Core.I18n;

/// <summary>
/// Immutable translator bound to a single resolved language tag, formatting culture,
/// and English fallback catalogue.
/// </summary>
public sealed class Translator
{
    public const string DefaultErrorDetailKey = "failure.withDetail";

    private readonly Catalogue _catalogue;
    private readonly Catalogue _english;
    private readonly string _errorDetailKey;

    public string Tag { get; }
    public CultureInfo Culture { get; }

    public Translator(
        string tag,
        Catalogue catalogue,
        Catalogue english,
        CultureInfo? computerCulture = null,
        string errorDetailKey = DefaultErrorDetailKey)
    {
        Tag = tag ?? throw new ArgumentNullException(nameof(tag));
        _catalogue = catalogue ?? throw new ArgumentNullException(nameof(catalogue));
        _english = english ?? throw new ArgumentNullException(nameof(english));
        Culture = Languages.FormattingCulture(tag, computerCulture ?? CultureInfo.CurrentCulture);
        _errorDetailKey = string.IsNullOrWhiteSpace(errorDetailKey) ? DefaultErrorDetailKey : errorDetailKey;
    }

    public static Translator For(string tag, CultureInfo? computerCulture = null, string errorDetailKey = DefaultErrorDetailKey)
    {
        var primary = Catalogue.For(tag);
        var english = tag == Languages.English ? primary : Catalogue.For(Languages.English);
        return new Translator(tag, primary, english, computerCulture, errorDetailKey);
    }

    /// <summary>Translates a key with optional named placeholder substitutions and plural selection via <c>count</c>.</summary>
    public string T(string key, params MessageValue[] values) =>
        Render(key, values);

    /// <summary>Translates a deferred <see cref="Message"/>, wrapping its <see cref="Message.ErrorDetail"/> if present.</summary>
    public string Of(Message? message)
    {
        if (message is null)
        {
            return string.Empty;
        }

        var summary = Render(message.Key, message.Values);
        if (string.IsNullOrWhiteSpace(message.ErrorDetail))
        {
            return summary;
        }

        if (_catalogue.TryGet(_errorDetailKey, out _) || _english.TryGet(_errorDetailKey, out _))
        {
            return T(_errorDetailKey, ("summary", summary), ("detail", message.ErrorDetail));
        }

        return $"{summary} ({message.ErrorDetail})";
    }

    /// <summary>Formats an integer using locale grouping separators (<c>N0</c>).</summary>
    public string Number(long value) => value.ToString("N0", Culture);

    /// <summary>Formats an instant in <paramref name="zone"/> with locale short date and short time (date + minute).</summary>
    public string DateAndMinute(DateTimeOffset moment, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(moment, zone);
        var pattern = $"{Culture.DateTimeFormat.ShortDatePattern} {Culture.DateTimeFormat.ShortTimePattern}";
        return local.ToString(pattern, Culture);
    }

    /// <summary>
    /// Formats an instant in <paramref name="zone"/> with locale short date and long time
    /// (date + second, optionally including milliseconds using the locale decimal separator).
    /// </summary>
    public string DateAndSecond(DateTimeOffset moment, TimeZoneInfo zone, bool milliseconds = false)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(moment, zone);
        var timePattern = Culture.DateTimeFormat.LongTimePattern;
        if (milliseconds)
        {
            var sep = Culture.NumberFormat.NumberDecimalSeparator;
            var secondsIndex = timePattern.IndexOf("ss", StringComparison.Ordinal);
            if (secondsIndex >= 0)
            {
                timePattern = timePattern.Insert(secondsIndex + 2, $"'{sep}'fff");
            }
            else
            {
                timePattern += $"'{sep}'fff";
            }
        }

        var pattern = $"{Culture.DateTimeFormat.ShortDatePattern} {timePattern}";
        return local.ToString(pattern, Culture);
    }

    private string Render(string key, IReadOnlyList<MessageValue> values)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        string? template = null;
        if (_catalogue.TryGet(key, out var entry))
        {
            template = PickTemplate(entry, Tag, values);
        }

        if (template is null && _english.TryGet(key, out var fallback))
        {
            template = PickTemplate(fallback, Languages.English, values);
        }

        if (template is null)
        {
            return key;
        }

        return Fill(template, values);
    }

    private static string? PickTemplate(Catalogue.Entry entry, string tag, IReadOnlyList<MessageValue> values)
    {
        if (!entry.IsPlural)
        {
            return entry.Text;
        }

        var forms = entry.Forms!;
        string category = Plural.Other;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i].Name == "count" && values[i].Value is not null)
            {
                try
                {
                    var count = Convert.ToInt64(values[i].Value, CultureInfo.InvariantCulture);
                    category = Plural.CategoryFor(tag, count);
                }
                catch
                {
                    category = Plural.Other;
                }

                break;
            }
        }

        if (forms.TryGetValue(category, out var matched))
        {
            return matched;
        }

        return forms.TryGetValue(Plural.Other, out var other) ? other : null;
    }

    private string Fill(string template, IReadOnlyList<MessageValue> values)
    {
        if (values.Count == 0 || template.IndexOf('{') < 0)
        {
            return template;
        }

        var builder = new StringBuilder(template.Length + 16);
        var i = 0;
        while (i < template.Length)
        {
            var open = template.IndexOf('{', i);
            if (open < 0)
            {
                builder.Append(template, i, template.Length - i);
                break;
            }

            builder.Append(template, i, open - i);
            var close = template.IndexOf('}', open + 1);
            if (close < 0)
            {
                builder.Append(template, open, template.Length - open);
                break;
            }

            var name = template[(open + 1)..close];
            if (TryFindValue(values, name, out var raw))
            {
                builder.Append(FormatValue(raw));
            }
            else
            {
                builder.Append(template, open, close - open + 1);
            }

            i = close + 1;
        }

        return builder.ToString();
    }

    private static bool TryFindValue(IReadOnlyList<MessageValue> values, string name, out object? value)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i].Name == name)
            {
                value = values[i].Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private string FormatValue(object? raw) => raw switch
    {
        null => string.Empty,
        Message nested => Of(nested),
        int number => number.ToString("N0", Culture),
        long number => number.ToString("N0", Culture),
        double number => number.ToString("0.##", Culture),
        float number => number.ToString("0.##", Culture),
        decimal number => number.ToString("0.##", Culture),
        IFormattable formattable => formattable.ToString(null, Culture),
        _ => raw.ToString() ?? string.Empty,
    };
}
