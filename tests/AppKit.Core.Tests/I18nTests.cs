using System.Globalization;
using AppKit.Core.I18n;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class I18nTests
{
    [Fact]
    public void Languages_Matches10LocalesIncludingTraditionalChinese()
    {
        Assert.Equal(10, Languages.All.Count);
        Assert.Equal("Português", Languages.NameOf("pt-BR"));
        Assert.Equal("中文", Languages.NameOf("zh-Hans"));
        Assert.Equal("ja", Languages.Match(["ja-JP", "en-US"]));
        Assert.Equal("pt-BR", Languages.Match(["pt-PT"]));
        Assert.Equal("zh-Hans", Languages.Match(["zh-CN"]));
        Assert.Equal("zh-Hans", Languages.Match(["zh-Hans-SG"]));
        Assert.Equal("zh-Hans", Languages.Match(["zh-Hant-TW", "zh-HK"]));
        Assert.Equal("zh-Hans", Languages.Match(["zh-MO"]));
        Assert.Equal("en", Languages.Match(["sv-SE"]));
        Assert.Equal("fr", Languages.NormalizePreference("FR"));
        Assert.Equal(Languages.System, Languages.NormalizePreference("unknown"));
    }

    [Fact]
    public void ComputerLanguages_ParsesWindowsMultiStringBlock()
    {
        var block = "ja-JP\0en-US\0\0ignored\0".ToCharArray();
        var parsed = ComputerLanguages.ParseMultiString(block);
        Assert.Equal(["ja-JP", "en-US"], parsed);
    }

    [Fact]
    public void LanguageOption_BuildsPickerAndSelectsNormalizedValue()
    {
        var options = LanguageOption.All(["ja-JP"], tag => $"Auto ({tag})");
        Assert.Equal(11, options.Count);
        Assert.Equal(Languages.System, options[0].Value);
        Assert.Equal("Auto (ja)", options[0].Name);

        Assert.Equal("fr", LanguageOption.For("fr", options).Value);
        Assert.Equal(Languages.System, LanguageOption.For("invalid", options).Value);
    }

    [Theory]
    [InlineData("en", 0, Plural.Other)]
    [InlineData("en", 1, Plural.One)]
    [InlineData("en", 2, Plural.Other)]
    [InlineData("fr", 0, Plural.One)]
    [InlineData("fr", 1, Plural.One)]
    [InlineData("fr", 1_000_000, Plural.Many)]
    [InlineData("fr", 2, Plural.Other)]
    [InlineData("es", 0, Plural.Other)]
    [InlineData("es", 1, Plural.One)]
    [InlineData("es", 2_000_000, Plural.Many)]
    [InlineData("ru", 1, Plural.One)]
    [InlineData("ru", 21, Plural.One)]
    [InlineData("ru", 11, Plural.Many)]
    [InlineData("ru", 2, Plural.Few)]
    [InlineData("ru", 24, Plural.Few)]
    [InlineData("ru", 12, Plural.Many)]
    [InlineData("ru", 5, Plural.Many)]
    [InlineData("ja", 1, Plural.Other)]
    [InlineData("ko", 0, Plural.Other)]
    [InlineData("zh-Hans", 100, Plural.Other)]
    public void Plural_SelectsCldrCardinalCategory(string tag, long count, string expected)
    {
        Assert.Equal(expected, Plural.CategoryFor(tag, count));
    }

    [Fact]
    public void Plural_HandlesLongMinValueWithoutOverflow()
    {
        Assert.Equal(Plural.Other, Plural.CategoryFor("en", long.MinValue));
        Assert.Equal(Plural.Many, Plural.CategoryFor("ru", long.MinValue));
    }

    [Fact]
    public void Translator_RendersPluralsNestedMessagesErrorDetailsAndDates()
    {
        var en = Catalogue.Parse("en", """
        {
          "greeting": "Hello, {name}!",
          "items": { "one": "{count} item", "other": "{count} items" },
          "list.join": "{first}, {rest}",
          "failure.withDetail": "{summary}: {detail}",
          "only.english": "Fallback {count}"
        }
        """);

        var ru = Catalogue.Parse("ru", """
        {
          "greeting": "Привет, {name}!",
          "items": { "one": "{count} файл", "few": "{count} файла", "many": "{count} файлов", "other": "{count} файлов" },
          "list.join": "{first}, {rest}",
          "failure.withDetail": "{summary} — {detail}"
        }
        """);

        var translator = new Translator("ru", ru, en, CultureInfo.GetCultureInfo("ru-RU"));
        Assert.Equal("Привет, Alice!", translator.T("greeting", ("name", "Alice")));
        Assert.Equal("2 файла", translator.T("items", ("count", 2)));
        Assert.Equal("5 файлов", translator.T("items", ("count", 5)));
        Assert.Equal("Fallback 3", translator.T("only.english", ("count", 3)));
        Assert.Equal("missing.key", translator.T("missing.key"));

        var joined = Message.Join("list.join", [
            Message.Of("greeting", ("name", "A")),
            Message.Of("greeting", ("name", "B")),
        ]);
        Assert.Equal("Привет, A!, Привет, B!", translator.Of(joined));

        var failed = Message.Of("greeting", ("name", "Bob")) with { ErrorDetail = "EACCES" };
        Assert.Equal("Привет, Bob! — EACCES", translator.Of(failed));

        // When neither active nor English catalogue defines failure.withDetail, fall back cleanly.
        var minimalEn = Catalogue.Parse("en", """{"greeting":"Hello, {name}!"}""");
        var minimalTranslator = new Translator("en", minimalEn, minimalEn, CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal("Hello, Bob! (EACCES)", minimalTranslator.Of(failed));

        var instant = new DateTimeOffset(2026, 12, 9, 6, 15, 41, 123, TimeSpan.Zero);
        var enTranslator = new Translator("en", en, en, CultureInfo.GetCultureInfo("en-US"));
        var withMin = enTranslator.DateAndMinute(instant, TimeZoneInfo.Utc);
        Assert.Contains("6:15", withMin);
    }

    [Fact]
    public void QuotedValue_TruncatesLongNamesAndMiddleTruncatesPaths()
    {
        var shortName = "My Binder";
        Assert.Equal(shortName, QuotedValue.Name(shortName, limit: 20));

        // Short name containing newlines is still sanitized to a single line even when uncut.
        Assert.Equal("Line1 Line2", QuotedValue.Name("Line1\nLine2", limit: 100));

        var longName = "Alpha\nBeta Gamma Delta";
        var quotedName = QuotedValue.Name(longName, limit: 10);
        Assert.EndsWith("\u2026", quotedName);
        Assert.DoesNotContain('\n', quotedName);

        // Zero or negative limit never returns the full un-truncated name.
        Assert.Equal(string.Empty, QuotedValue.Name("My Binder", limit: 0));
        Assert.Equal(string.Empty, QuotedValue.Name("My Binder", limit: -3));

        var longPath = "/Users/example/Documents/Projects/Deep/Subfolder/Archive/target-file-name.json";
        var quotedPath = QuotedValue.Path(longPath, limit: 30, prefixGraphemes: 10);
        Assert.StartsWith("/Users/exa", quotedPath);
        Assert.Contains("\u2026", quotedPath);
        Assert.EndsWith("target-file-name.json"[^20..], quotedPath);
    }

    [Fact]
    public void Localizer_SpeakingRestoresStateEvenWhenListenerThrows()
    {
        var en = Catalogue.Parse("en", """{"hello":"Hello"}""");
        var ja = Catalogue.Parse("ja", """{"hello":"こんにちは"}""");
        Localizer.Configure(tag => tag == "ja" ? ja : en);
        Localizer.Use("en", ["en-US"]);
        Assert.Equal("Hello", Localizer.T("hello"));

        using (Localizer.Speaking("ja"))
        {
            Assert.Equal("ja", Localizer.Language);
            Assert.Equal("こんにちは", Localizer.T("hello"));
        }

        Assert.Equal("en", Localizer.Language);

        void Thrower() => throw new InvalidOperationException("listener boom");
        Localizer.Changed += Thrower;
        try
        {
            Assert.Throws<InvalidOperationException>(() => Localizer.Speaking("ja"));
            Assert.Equal("en", Localizer.Language);
        }
        finally
        {
            Localizer.Changed -= Thrower;
        }
    }
}
