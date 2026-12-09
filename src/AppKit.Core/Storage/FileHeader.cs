using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AppKit.Core.Storage;

/// <summary>Identifies a durable file format (<c>"&lt;owner&gt;/&lt;kind&gt;@&lt;version&gt;"</c>).</summary>
public sealed record FileFormat(string Owner, string Kind, int Version)
{
    public string Id => $"{Owner}/{Kind}@{Version}";
    public override string ToString() => Id;
}

/// <summary>Thrown when a durable file carries a higher format version than this build supports.</summary>
public sealed class NewerFormatException(string path, long foundVersion, int supportedVersion)
    : Exception($"'{path}' uses format version {foundVersion}, which is newer than supported version {supportedVersion}.")
{
    public string Path { get; } = path;
    public long FoundVersion { get; } = foundVersion;
    public int SupportedVersion { get; } = supportedVersion;
}

/// <summary>Thrown when a durable store cannot be read, parsed, or validated.</summary>
public sealed class UnreadableStoreException(string path, Exception innerException, string? label = null)
    : Exception(
        label is null ? $"Could not read '{path}'." : $"Could not read {label} ('{path}').",
        innerException)
{
    public string Path { get; } = path;
    public string? Label { get; } = label;

    public bool IsContentFailure => InnerException is JsonException or InvalidDataException or FormatException;
    public bool IsAccessFailure => InnerException is IOException or UnauthorizedAccessException;
}

/// <summary>
/// Reads, validates, and writes the durable <c>format = "&lt;owner&gt;/&lt;kind&gt;@&lt;version&gt;"</c>
/// identity header for JSON and TOML files with zero third-party parser dependencies.
/// </summary>
public static partial class FileHeader
{
    public const string FormatKey = "format";

    /// <summary>Formats the canonical <c>"&lt;owner&gt;/&lt;kind&gt;@&lt;version&gt;"</c> header value.</summary>
    public static string FormatString(FileFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (!ValidIdentifier(format.Owner) || !ValidKind(format.Kind) || format.Version < 1)
        {
            throw new ArgumentException($"Invalid file format specification '{format.Id}'.", nameof(format));
        }

        return format.Id;
    }

    /// <summary>Produces the leading TOML header line (<c>format = "owner/kind@1"\n</c>).</summary>
    public static string TomlLine(FileFormat format) =>
        $"{FormatKey} = \"{FormatString(format)}\"\n";

    /// <summary>
    /// Parses a raw header value and verifies <see cref="FileFormat.Owner"/> and <see cref="FileFormat.Kind"/>.
    /// Returns the parsed positive version (<see cref="long.MaxValue"/> if the digits overflow <see cref="long"/>),
    /// or <c>null</c> if missing, malformed, or belonging to a different owner/kind.
    /// </summary>
    public static long? ParseVersion(string? value, FileFormat expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var match = HeaderRegex().Match(value);
        if (!match.Success)
        {
            return null;
        }

        var owner = match.Groups[1].Value;
        var kind = match.Groups[2].Value;
        if (!string.Equals(owner, expected.Owner, StringComparison.Ordinal) ||
            !string.Equals(kind, expected.Kind, StringComparison.Ordinal))
        {
            return null;
        }

        return long.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            ? version
            : long.MaxValue;
    }

    /// <summary>
    /// Validates a raw header string against <paramref name="expected"/>, throwing
    /// <see cref="NewerFormatException"/> if newer or <see cref="InvalidDataException"/> if missing,
    /// malformed, wrong owner/kind, or an unsupported older version.
    /// </summary>
    public static void Validate(string? value, FileFormat expected, string path)
    {
        var version = ParseVersion(value, expected);
        if (version is null)
        {
            throw new InvalidDataException($"Missing or invalid format header in '{path}' (expected '{expected.Id}').");
        }

        if (version.Value > expected.Version)
        {
            throw new NewerFormatException(path, version.Value, expected.Version);
        }

        if (version.Value != expected.Version)
        {
            throw new InvalidDataException(
                $"Unsupported older format version {version.Value} in '{path}' (expected {expected.Version}).");
        }
    }

    /// <summary>Creates a new <see cref="JsonObject"/> with <c>"format"</c> as its first property.</summary>
    public static JsonObject JsonRoot(FileFormat format) =>
        new() { [FormatKey] = FormatString(format) };

    /// <summary>Inserts or moves <c>"format"</c> to position 0 of an existing <see cref="JsonObject"/>.</summary>
    public static void WriteJson(JsonObject document, FileFormat format)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Remove(FormatKey);
        document.Insert(0, FormatKey, FormatString(format));
    }

    /// <summary>
    /// Validates and removes <c>"format"</c> from <paramref name="document"/> so typed deserialization
    /// sees only payload fields. Throws <see cref="NewerFormatException"/> or <see cref="InvalidDataException"/>.
    /// </summary>
    public static void ReadJson(JsonObject document, FileFormat expected, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(expected);

        string? raw = null;
        if (document.TryGetPropertyValue(FormatKey, out var node) &&
            node is JsonValue val &&
            val.TryGetValue<string>(out var str))
        {
            raw = str;
        }

        Validate(raw, expected, path);
        document.Remove(FormatKey);
    }

    /// <summary>
    /// Validates <c>"format"</c> on a <see cref="JsonElement"/> root object without mutating it.
    /// Throws <see cref="NewerFormatException"/> or <see cref="InvalidDataException"/>.
    /// </summary>
    public static void CheckJson(JsonElement root, FileFormat expected, string path)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"Expected JSON object root in '{path}'.");
        }

        string? raw = null;
        if (root.TryGetProperty(FormatKey, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            raw = prop.GetString();
        }

        Validate(raw, expected, path);
    }

    private static bool ValidIdentifier(string owner) =>
        !string.IsNullOrEmpty(owner) && OwnerRegex().IsMatch(owner);

    private static bool ValidKind(string kind) =>
        !string.IsNullOrEmpty(kind) && KindRegex().IsMatch(kind);

    [GeneratedRegex(@"^([a-z0-9]+)/([a-z0-9]+(?:-[a-z0-9]+)*)@([1-9][0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex HeaderRegex();

    [GeneratedRegex(@"^[a-z0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerRegex();

    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex KindRegex();
}
