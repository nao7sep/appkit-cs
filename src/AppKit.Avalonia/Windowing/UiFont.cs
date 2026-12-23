using System.Globalization;
using AppKit.Core.I18n;
using Avalonia.Media;

namespace AppKit.Avalonia.Windowing;

/// <summary>
/// Resolves user-configured UI and monospace font-family lists to concrete <see cref="FontFamily"/>
/// instances using Avalonia's <c>TryGetGlyphTypeface</c> matcher (correctly supporting localized
/// CJK family names and routing <c>"Inter"</c> to the bundled <c>fonts:Inter#Inter</c> collection).
/// </summary>
public static class UiFont
{
    public const string DefaultUiFontName = "Inter";
    public const string BundledUiFontUri = "fonts:Inter#Inter";
    public const string DefaultFixedWidthFamilies = "Menlo, Consolas, monospace";

    private const string UnknownFamilyProbe = "AppKit Unknown Family Probe";

    /// <summary>Splits a comma-separated font-family string into trimmed, unquoted names.</summary>
    public static IEnumerable<string> ParseFamilies(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            yield break;
        }

        foreach (var part in value.Split(','))
        {
            var name = part.Trim().Trim('"', '\'').Trim();
            if (name.Length > 0)
            {
                yield return name;
            }
        }
    }

    /// <summary>
    /// Returns the bundled Inter URI with locale-appropriate OS CJK fallback families appended for
    /// <c>ja</c>, <c>zh-Hans</c>, and <c>ko</c> so cross-locale runs avoid wrong-script Han glyphs.
    /// Non-CJK locales return <see cref="BundledUiFontUri"/> unchanged.
    /// </summary>
    public static string DefaultUiFontStack(CultureInfo? culture = null)
    {
        var effective = culture ?? CultureInfo.CurrentUICulture;
        var fallbacks = CjkFallbackFamilies(
            Languages.MatchOne(effective.Name),
            OperatingSystem.IsWindows(),
            OperatingSystem.IsMacOS());

        return fallbacks.Count == 0
            ? BundledUiFontUri
            : $"{BundledUiFontUri}, {string.Join(", ", fallbacks)}";
    }

    /// <summary>
    /// Returns the first installed family from <paramref name="value"/>, or the default bundled Inter
    /// font stack for <see cref="CultureInfo.CurrentUICulture"/>.
    /// </summary>
    public static FontFamily Resolve(string? value) =>
        Resolve(value, culture: null);

    /// <summary>
    /// Returns the first installed family from <paramref name="value"/>, or the default bundled Inter
    /// font stack for <paramref name="culture"/> (defaults to <see cref="CultureInfo.CurrentUICulture"/>).
    /// </summary>
    public static FontFamily Resolve(string? value, CultureInfo? culture)
    {
        var defaultFamily = new FontFamily(DefaultUiFontStack(culture));
        return FindFirst(value, defaultFamily)?.Family ?? defaultFamily;
    }

    /// <summary>
    /// Returns the first installed family from <paramref name="value"/>, falling back to
    /// <paramref name="fallbackFamilies"/> (default <c>Menlo, Consolas, monospace</c>) and then <c>monospace</c>.
    /// </summary>
    public static FontFamily ResolveMonospace(string? value, string fallbackFamilies = DefaultFixedWidthFamilies) =>
        (FindFirst(value) ?? FindFirst(fallbackFamilies))?.Family
        ?? new FontFamily("monospace");

    /// <summary>Returns true when <paramref name="value"/> requested at least one family and none were installed.</summary>
    public static bool FallsBack(string? value) =>
        ParseFamilies(value).Any() && FindFirst(value) is null;

    internal static IReadOnlyList<string> CjkFallbackFamilies(
        string? localeTag,
        bool isWindows,
        bool isMacOS)
    {
        if (isWindows)
        {
            return localeTag switch
            {
                "ja" => ["Yu Gothic UI", "Meiryo UI", "Meiryo"],
                "zh-Hans" => ["Microsoft YaHei UI", "Microsoft YaHei"],
                "ko" => ["Malgun Gothic"],
                _ => [],
            };
        }

        if (isMacOS)
        {
            return localeTag switch
            {
                "ja" => ["Hiragino Sans"],
                "zh-Hans" => ["PingFang SC"],
                "ko" => ["Apple SD Gothic Neo"],
                _ => [],
            };
        }

        return [];
    }

    private static (FontFamily Family, string Name)? FindFirst(string? value, FontFamily? interFamily = null)
    {
        foreach (var name in ParseFamilies(value))
        {
            // "Inter" always routes to Avalonia.Fonts.Inter so bold/semibold weights match
            // (carrying locale CJK fallbacks when resolving the UI font stack).
            if (string.Equals(name, DefaultUiFontName, StringComparison.OrdinalIgnoreCase))
            {
                return (interFamily ?? new FontFamily(BundledUiFontUri), DefaultUiFontName);
            }

            if (FindInstalled(name) is { } installed)
            {
                return (installed, name);
            }
        }

        return null;
    }

    private static FontFamily? FindInstalled(string name)
    {
        try
        {
            var fonts = FontManager.Current;
            var family = new FontFamily(name);
            if (!fonts.TryGetGlyphTypeface(new Typeface(family), out var face))
            {
                return null;
            }

            var isDefaultFace =
                fonts.TryGetGlyphTypeface(new Typeface(new FontFamily(UnknownFamilyProbe)), out var fallback) &&
                string.Equals(face.FamilyName, fallback.FamilyName, StringComparison.Ordinal);

            return isDefaultFace && !Declares(face, name) ? null : family;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="face"/> declares <paramref name="name"/> in any language.</summary>
    internal static bool Declares(GlyphTypeface face, string name) =>
        string.Equals(face.FamilyName, name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(face.TypographicFamilyName, name, StringComparison.OrdinalIgnoreCase) ||
        face.FamilyNames.Values.Any(alias => string.Equals(alias, name, StringComparison.OrdinalIgnoreCase));
}
