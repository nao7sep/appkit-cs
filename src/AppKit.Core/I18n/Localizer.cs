using System.Globalization;
using System.Reflection;

namespace AppKit.Core.I18n;

/// <summary>
/// Process-wide active UI translator with live language switching and an exception-safe
/// <see cref="Speaking"/> test scope.
/// </summary>
public static class Localizer
{
    private static volatile Translator s_translator = Translator.For(Languages.English);
    private static volatile string s_preference = Languages.System;
    private static volatile IReadOnlyList<string> s_computerLanguages = [];

    public static Translator Current => s_translator;
    public static string Language => s_translator.Tag;
    public static string Preference => s_preference;
    public static IReadOnlyList<string> ComputerLanguages => s_computerLanguages;
    public static string SystemLanguage => Languages.Match(s_computerLanguages);

    public static event Action? Changed;

    /// <summary>
    /// Configures the embedded resource assembly and prefix for locale files and refreshes
    /// the current translator immediately.
    /// </summary>
    public static void Configure(Assembly assembly, string resourcePrefix)
    {
        Catalogue.Configure(assembly, resourcePrefix);
        s_translator = Translator.For(s_translator.Tag, CultureInfo.CurrentCulture);
    }

    /// <summary>Configures a custom catalogue loader (e.g. for tests) and refreshes the current translator.</summary>
    internal static void Configure(Func<string, Catalogue> loader)
    {
        Catalogue.Configure(loader);
        s_translator = Translator.For(s_translator.Tag, CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Applies a language preference (<c>"system"</c> or one of the 10 tags) against
    /// <paramref name="computerLanguages"/>, firing <see cref="Changed"/> when the resolved tag changes.
    /// </summary>
    public static string Use(string? preference, IReadOnlyList<string>? computerLanguages = null)
    {
        var normalized = Languages.NormalizePreference(preference);
        var hostLanguages = computerLanguages ?? s_computerLanguages;
        s_preference = normalized;
        s_computerLanguages = hostLanguages;

        var resolved = Languages.Resolve(normalized, hostLanguages);
        if (resolved == s_translator.Tag)
        {
            return resolved;
        }

        s_translator = Translator.For(resolved, CultureInfo.CurrentCulture);
        Changed?.Invoke();
        return resolved;
    }

    public static string T(string key, params MessageValue[] values) =>
        s_translator.T(key, values);

    public static string Of(Message? message) =>
        s_translator.Of(message);

    /// <summary>
    /// Temporarily switches the active language for the duration of a test scope and restores the
    /// previous state on <see cref="IDisposable.Dispose"/> (or immediately if a <see cref="Changed"/>
    /// listener throws).
    /// </summary>
    public static IDisposable Speaking(string tag, CultureInfo? computerCulture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var previousTranslator = s_translator;
        var previousPreference = s_preference;
        var previousComputer = s_computerLanguages;

        void Restore()
        {
            var changed = s_translator.Tag != previousTranslator.Tag;
            s_translator = previousTranslator;
            s_preference = previousPreference;
            s_computerLanguages = previousComputer;
            if (changed)
            {
                Changed?.Invoke();
            }
        }

        var resolved = Languages.Resolve(tag, previousComputer);
        var changed = resolved != previousTranslator.Tag;
        s_preference = resolved;
        s_translator = Translator.For(resolved, computerCulture ?? CultureInfo.CurrentCulture);

        try
        {
            if (changed)
            {
                Changed?.Invoke();
            }
        }
        catch
        {
            s_translator = previousTranslator;
            s_preference = previousPreference;
            s_computerLanguages = previousComputer;
            throw;
        }

        return new Scope(Restore);
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        private Action? _restore = restore;

        public void Dispose() => Interlocked.Exchange(ref _restore, null)?.Invoke();
    }
}
