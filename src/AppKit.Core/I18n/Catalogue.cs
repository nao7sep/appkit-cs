using System.Reflection;
using System.Text.Json;

namespace AppKit.Core.I18n;

/// <summary>
/// Immutable per-language translation catalogue loaded from embedded JSON resources
/// (<c>&lt;resourcePrefix&gt;.&lt;tag&gt;.json</c>) or parsed directly from JSON strings.
/// </summary>
public sealed class Catalogue
{
    public readonly record struct Entry(string? Text, IReadOnlyDictionary<string, string>? Forms)
    {
        public bool IsPlural => Forms is not null;
    }

    private static readonly Lock s_gate = new();
    private static Func<string, Catalogue>? s_loader;
    private static readonly Dictionary<string, Catalogue> s_loaded = new(StringComparer.Ordinal);

    public string Tag { get; }
    public IReadOnlyDictionary<string, Entry> Entries { get; }

    public Catalogue(string tag, IReadOnlyDictionary<string, Entry> entries)
    {
        Tag = tag ?? throw new ArgumentNullException(nameof(tag));
        Entries = entries ?? throw new ArgumentNullException(nameof(entries));
    }

    public bool TryGet(string key, out Entry entry) => Entries.TryGetValue(key, out entry);

    /// <summary>Creates an empty catalogue (useful when no embedded locale resources are configured).</summary>
    public static Catalogue Empty(string tag) =>
        new(tag, new Dictionary<string, Entry>(StringComparer.Ordinal));

    /// <summary>Configures the default embedded-resource source for <see cref="For"/> and <see cref="Localizer"/>.</summary>
    public static void Configure(Assembly assembly, string resourcePrefix)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourcePrefix);
        var prefix = resourcePrefix.TrimEnd('.');
        Configure(tag => Load(assembly, prefix, tag));
    }

    /// <summary>Configures a custom catalogue loader (e.g. in-memory catalogues in unit tests).</summary>
    public static void Configure(Func<string, Catalogue> loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        lock (s_gate)
        {
            s_loader = loader;
            s_loaded.Clear();
        }
    }

    /// <summary>Clears any configured loader and cached catalogues.</summary>
    internal static void Reset()
    {
        lock (s_gate)
        {
            s_loader = null;
            s_loaded.Clear();
        }
    }

    /// <summary>Returns the cached catalogue for <paramref name="tag"/> using the configured loader.</summary>
    public static Catalogue For(string tag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        lock (s_gate)
        {
            if (s_loaded.TryGetValue(tag, out var existing))
            {
                return existing;
            }

            var catalogue = s_loader is not null ? s_loader(tag) : Empty(tag);
            s_loaded[tag] = catalogue;
            return catalogue;
        }
    }

    /// <summary>Loads all 10 supported language catalogues from the configured source.</summary>
    public static IEnumerable<Catalogue> All()
    {
        foreach (var tag in Languages.Tags)
        {
            yield return For(tag);
        }
    }

    /// <summary>Loads a single catalogue from an assembly's embedded JSON resource.</summary>
    public static Catalogue Load(Assembly assembly, string resourcePrefix, string tag)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourcePrefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);

        var resourceName = $"{resourcePrefix.TrimEnd('.')}.{tag}.json";
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Missing embedded locale resource '{resourceName}' in assembly '{assembly.GetName().Name}'.");
        using var reader = new StreamReader(stream);
        return Parse(tag, reader.ReadToEnd());
    }

    /// <summary>Parses a flat JSON locale file (string values or plural-category string maps).</summary>
    public static Catalogue Parse(string tag, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentNullException.ThrowIfNull(json);

        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowDuplicateProperties = false,
            CommentHandling = JsonCommentHandling.Skip,
        });

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"Locale catalogue '{tag}' root must be a JSON object.");
        }

        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            switch (property.Value.ValueKind)
            {
                case JsonValueKind.String:
                    entries[property.Name] = new Entry(property.Value.GetString() ?? string.Empty, null);
                    break;

                case JsonValueKind.Object:
                    var forms = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var form in property.Value.EnumerateObject())
                    {
                        if (form.Value.ValueKind != JsonValueKind.String)
                        {
                            throw new InvalidOperationException(
                                $"Plural form '{property.Name}.{form.Name}' in '{tag}' must be a string.");
                        }

                        forms[form.Name] = form.Value.GetString() ?? string.Empty;
                    }

                    entries[property.Name] = new Entry(null, forms);
                    break;

                default:
                    throw new InvalidOperationException(
                        $"Locale entry '{property.Name}' in '{tag}' must be a string or plural object.");
            }
        }

        return new Catalogue(tag, entries);
    }
}
