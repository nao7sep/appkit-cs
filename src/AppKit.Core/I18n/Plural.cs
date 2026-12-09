namespace AppKit.Core.I18n;

/// <summary>CLDR cardinal plural category rules for the 10 supported interface languages.</summary>
public static class Plural
{
    public const string One = "one";
    public const string Few = "few";
    public const string Many = "many";
    public const string Other = "other";

    private static readonly string[] s_otherOnly = [Other];
    private static readonly string[] s_oneOther = [One, Other];
    private static readonly string[] s_romance = [One, Many, Other];
    private static readonly string[] s_russian = [One, Few, Many, Other];

    /// <summary>Returns the CLDR cardinal plural category for an integer <paramref name="count"/>.</summary>
    public static string CategoryFor(string tag, long count)
    {
        // Avoid Math.Abs(long.MinValue) overflow by computing unsigned magnitude directly.
        var n = count < 0 ? (ulong)(-(count + 1)) + 1UL : (ulong)count;

        return tag switch
        {
            "ja" or "ko" or "zh-Hans" => Other,
            "en" or "de" => n == 1 ? One : Other,
            "it" or "es" => n == 1 ? One : RomanceNonOne(n),
            "fr" or "pt-BR" => n is 0 or 1 ? One : RomanceNonOne(n),
            "ru" => Russian(n),
            _ => n == 1 ? One : Other,
        };
    }

    /// <summary>Returns the required CLDR cardinal categories for a supported language tag.</summary>
    public static IReadOnlyList<string> CategoriesOf(string tag) => tag switch
    {
        "ja" or "ko" or "zh-Hans" => s_otherOnly,
        "en" or "de" => s_oneOther,
        "es" or "fr" or "it" or "pt-BR" => s_romance,
        "ru" => s_russian,
        _ => throw new ArgumentOutOfRangeException(nameof(tag), tag, "Unsupported language tag."),
    };

    private static string RomanceNonOne(ulong n) =>
        n != 0 && n % 1_000_000 == 0 ? Many : Other;

    private static string Russian(ulong n)
    {
        var mod10 = n % 10;
        var mod100 = n % 100;
        if (mod10 == 1 && mod100 != 11)
        {
            return One;
        }

        if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14)
        {
            return Few;
        }

        return Many;
    }
}
