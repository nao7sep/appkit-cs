namespace AppKit.Core.I18n;

/// <summary>One item in a UI language picker (either <c>"system"</c> or a BCP 47 tag).</summary>
public sealed record LanguageOption(string Value, string Name)
{
    public override string ToString() => Name;

    /// <summary>
    /// Builds the full picker list: the localized System option first, followed by all 10 languages
    /// in their native names.
    /// </summary>
    /// <param name="computerLanguages">OS preferred language list used to display which language System resolves to.</param>
    /// <param name="systemLabelFormatter">
    /// Optional formatter taking the resolved language tag (e.g. <c>"ja"</c>) and returning the localized
    /// system option label (e.g. <c>"System (Japanese)"</c>). Defaults to <c>"System (&lt;native name&gt;)"</c>.
    /// </param>
    public static IReadOnlyList<LanguageOption> All(
        IReadOnlyList<string> computerLanguages,
        Func<string, string>? systemLabelFormatter = null)
    {
        var resolved = Languages.Match(computerLanguages);
        var systemLabel = systemLabelFormatter is not null
            ? systemLabelFormatter(resolved)
            : $"System ({Languages.NameOf(resolved)})";

        var options = new List<LanguageOption>(Languages.All.Count + 1)
        {
            new(Languages.System, systemLabel),
        };

        foreach (var (tag, name) in Languages.All)
        {
            options.Add(new LanguageOption(tag, name));
        }

        return options;
    }

    /// <summary>Finds the option matching a saved preference, defaulting to the first option (<c>"system"</c>).</summary>
    public static LanguageOption For(string? preference, IReadOnlyList<LanguageOption> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count == 0)
        {
            throw new ArgumentException("Language options list cannot be empty.", nameof(options));
        }

        var normalized = Languages.NormalizePreference(preference);
        for (var i = 0; i < options.Count; i++)
        {
            if (options[i].Value == normalized)
            {
                return options[i];
            }
        }

        return options[0];
    }
}
