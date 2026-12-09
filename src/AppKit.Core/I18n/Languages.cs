using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace AppKit.Core.I18n;

/// <summary>
/// Supported UI language registry, BCP 47 tag matching, preference normalization,
/// and locale formatting-culture selection.
/// </summary>
public static class Languages
{
    public const string System = "system";
    public const string English = "en";

    /// <summary>Supported languages in picker order with their native autonyms.</summary>
    public static IReadOnlyList<(string Tag, string Name)> All { get; } =
    [
        ("de", "Deutsch"),
        ("en", "English"),
        ("es", "Español"),
        ("fr", "Français"),
        ("it", "Italiano"),
        ("pt-BR", "Português (Brasil)"),
        ("ru", "Русский"),
        ("zh-Hans", "简体中文"),
        ("ja", "日本語"),
        ("ko", "한국어"),
    ];

    /// <summary>Canonical BCP 47 tags for all 10 supported interface languages.</summary>
    public static IReadOnlyList<string> Tags { get; } = All.Select(entry => entry.Tag).ToArray();

    private static readonly Dictionary<string, string> s_namesByTag =
        All.ToDictionary(entry => entry.Tag, entry => entry.Name, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> s_canonicalByTag =
        BuildCanonicalMap();

    private static Dictionary<string, string> BuildCanonicalMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [System] = System,
        };
        foreach (var (tag, _) in All)
        {
            map[tag] = tag;
        }

        return map;
    }

    /// <summary>Returns the native autonym for <paramref name="tag"/>, or the tag itself if unknown.</summary>
    public static string NameOf(string tag) =>
        s_namesByTag.TryGetValue(tag, out var name) ? name : tag;

    /// <summary>Attempts to parse a saved preference (<c>"system"</c> or one of the 10 tags, case-insensitive).</summary>
    public static bool TryParse(string? saved, [NotNullWhen(true)] out string? preference)
    {
        if (string.IsNullOrWhiteSpace(saved))
        {
            preference = null;
            return false;
        }

        var trimmed = saved.Trim();
        return s_canonicalByTag.TryGetValue(trimmed, out preference);
    }

    /// <summary>Normalizes a saved preference, falling back to <see cref="System"/> when unrecognized.</summary>
    public static string NormalizePreference(string? saved) =>
        TryParse(saved, out var canonical) ? canonical : System;

    /// <summary>Resolves a user preference against the computer's preferred UI language list.</summary>
    public static string Resolve(string? preference, IReadOnlyList<string> computerLanguages)
    {
        var normalized = NormalizePreference(preference);
        return normalized == System ? Match(computerLanguages) : normalized;
    }

    /// <summary>Matches the first supported language from <paramref name="computerLanguages"/>, defaulting to English.</summary>
    public static string Match(IReadOnlyList<string> computerLanguages)
    {
        ArgumentNullException.ThrowIfNull(computerLanguages);
        for (var i = 0; i < computerLanguages.Count; i++)
        {
            var matched = MatchOne(computerLanguages[i]);
            if (matched is not null)
            {
                return matched;
            }
        }

        return English;
    }

    /// <summary>Maps a single BCP 47 / POSIX locale identifier to a supported language tag, or <c>null</c>.</summary>
    public static string? MatchOne(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var clean = raw.Trim();
        var dot = clean.IndexOfAny(['.', '@']);
        if (dot >= 0)
        {
            clean = clean[..dot];
        }

        if (clean.Length == 0)
        {
            return null;
        }

        var parts = clean.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        var primary = parts[0].ToLowerInvariant();
        if (primary == "zh")
        {
            // Traditional Chinese scripts/regions fall back to English unless explicitly Simplified.
            for (var i = 1; i < parts.Length; i++)
            {
                var sub = parts[i];
                if (sub.Equals("Hant", StringComparison.OrdinalIgnoreCase) ||
                    sub.Equals("TW", StringComparison.OrdinalIgnoreCase) ||
                    sub.Equals("HK", StringComparison.OrdinalIgnoreCase) ||
                    sub.Equals("MO", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
            }

            return "zh-Hans";
        }

        return primary switch
        {
            "de" => "de",
            "en" => "en",
            "es" => "es",
            "fr" => "fr",
            "it" => "it",
            "pt" => "pt-BR",
            "ru" => "ru",
            "ja" => "ja",
            "ko" => "ko",
            _ => null,
        };
    }

    /// <summary>
    /// Selects the <see cref="CultureInfo"/> used to format dates and numbers for <paramref name="tag"/>.
    /// Preserves <paramref name="computerCulture"/> (and its regional separators/date order) when it
    /// already belongs to the active UI language.
    /// </summary>
    public static CultureInfo FormattingCulture(string tag, CultureInfo computerCulture)
    {
        ArgumentNullException.ThrowIfNull(computerCulture);
        if (MatchOne(computerCulture.Name) == tag)
        {
            return computerCulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(tag);
        }
        catch (CultureNotFoundException)
        {
            try
            {
                return CultureInfo.GetCultureInfo(English);
            }
            catch (CultureNotFoundException)
            {
                // Supports apps running with InvariantGlobalization enabled.
                return CultureInfo.InvariantCulture;
            }
        }
    }
}
