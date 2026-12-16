using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppKit.Core.Storage;

/// <summary>
/// UTC timestamp formatting, strict ISO-8601 parsing (rejecting offset-less values),
/// and filename-safe UTC stamps.
/// </summary>
public static class UtcTimestamps
{
    public const string Iso8601MillisFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    private const string FileStampFormat = "yyyyMMdd-HHmmss";

    private static readonly string[] s_acceptedIsoFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.f'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.ff'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.ffff'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.fffff'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.fzzz",
        "yyyy-MM-dd'T'HH:mm:ss.ffzzz",
        "yyyy-MM-dd'T'HH:mm:ss.fffzzz",
        "yyyy-MM-dd'T'HH:mm:ss.ffffzzz",
        "yyyy-MM-dd'T'HH:mm:ss.fffffzzz",
        "yyyy-MM-dd'T'HH:mm:ss.ffffffzzz",
        "yyyy-MM-dd'T'HH:mm:ss.fffffffzzz",
    ];

    /// <summary>Formats an instant as UTC ISO-8601 with milliseconds and <c>Z</c> (e.g. <c>2026-12-09T06:15:41.123Z</c>).</summary>
    public static string IsoMillis(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString(Iso8601MillisFormat, CultureInfo.InvariantCulture);

    /// <summary>Formats an instant as a filename-safe UTC stamp (e.g. <c>20261209-061541-utc</c>).</summary>
    public static string FileStamp(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString(FileStampFormat, CultureInfo.InvariantCulture) + "-utc";

    /// <summary>
    /// Parses an ISO-8601 timestamp requiring an explicit UTC <c>Z</c> or numeric offset,
    /// converting the result to UTC. Rejects offset-less strings.
    /// </summary>
    public static bool TryParseIso(string? text, out DateTimeOffset value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = default;
            return false;
        }

        // AssumeUniversal ensures literal 'Z' formats parse as UTC regardless of host timezone,
        // while TryParseExact with explicit 'Z' / 'zzz' formats strictly rejects offset-less inputs.
        return DateTimeOffset.TryParseExact(
            text.Trim(),
            s_acceptedIsoFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out value);
    }
}

/// <summary>
/// <see cref="System.Text.Json"/> converter that writes <see cref="DateTimeOffset"/> as
/// <see cref="UtcTimestamps.IsoMillis"/> and rejects offset-less timestamps on read.
/// </summary>
public sealed class UtcMillisDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected an ISO-8601 UTC timestamp string.");
        }

        var raw = reader.GetString();
        if (!UtcTimestamps.TryParseIso(raw, out var value))
        {
            throw new JsonException($"Invalid ISO-8601 timestamp (explicit offset or 'Z' required): '{raw}'.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(UtcTimestamps.IsoMillis(value));
}
