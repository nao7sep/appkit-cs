using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AppKit.Core.Logging;

/// <summary>
/// Masks access credentials (API keys, tokens, passwords, cookies, authorization headers,
/// and URL userinfo) with <c>[REDACTED]</c> before diagnostic strings or JSON objects reach
/// logs, error banners, or stderr.
/// </summary>
public static partial class CredentialMask
{
    public const string Redacted = "[REDACTED]";

    private const string HeaderKeyAlternation =
        "authorization|proxy-authorization|cookie|set-cookie";

    private const string ScalarCredentialKeyAlternation =
        "password|passwd|pwd|api[_-]?key|access[_-]?token|refresh[_-]?token|id[_-]?token|" +
        "token|client[_-]?secret|secret|signature|sig|x-amz-signature|x-goog-signature";

    private const string CredentialKeyAlternation =
        ScalarCredentialKeyAlternation + "|" + HeaderKeyAlternation;

    /// <summary>Returns true when a JSON property name denotes a credential field.</summary>
    public static bool IsCredentialKey(string key) =>
        !string.IsNullOrEmpty(key) && CredentialKeyRegex().IsMatch(key);

    /// <summary>Redacts credentials in free text while preserving schemes, quotes, and surrounding context.</summary>
    public static string Apply(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        // 1. Quoted key/value assignments (e.g. JSON strings, shell/config assignments).
        var result = QuotedCredentialRegex().Replace(text, match =>
        {
            var prefix = match.Groups[1].Value;
            var rawValue = match.Groups[2].Value;
            var quote = rawValue[0];
            var inner = rawValue.Length >= 2 ? rawValue[1..^1] : string.Empty;
            var scheme = SchemePrefixRegex().Match(inner);
            return scheme.Success
                ? $"{prefix}{quote}{scheme.Value}{Redacted}{quote}"
                : $"{prefix}{quote}{Redacted}{quote}";
        });

        // 2. Unquoted multi-token HTTP headers (Authorization / Cookie / Set-Cookie to end of line).
        result = AuthHeaderLineRegex().Replace(result, $"$1{Redacted}");
        result = CookieHeaderLineRegex().Replace(result, $"$1{Redacted}");

        // 3. Unquoted key/value credentials (query params, env assignments, error text).
        result = UnquotedCredentialRegex().Replace(result, $"$1{Redacted}");

        // 4. Standalone Bearer / Basic authorization tokens.
        result = StandaloneAuthSchemeRegex().Replace(result, $"$1{Redacted}");

        // 5. URL userinfo (scheme://user:pass@host or scheme://token@host).
        result = UrlUserInfoRegex().Replace(result, $"$1{Redacted}@");

        return result;
    }

    /// <summary>
    /// Recursively masks credential fields and embedded credential strings in a <see cref="JsonNode"/>
    /// in place, returning the masked node.
    /// </summary>
    public static JsonNode? Apply(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;

            case JsonObject obj:
                foreach (var key in obj.Select(kv => kv.Key).ToArray())
                {
                    if (IsCredentialKey(key))
                    {
                        var existing = obj[key];
                        if (existing is JsonValue val && val.TryGetValue<string>(out var str))
                        {
                            var scheme = SchemePrefixRegex().Match(str);
                            obj[key] = scheme.Success ? $"{scheme.Value}{Redacted}" : Redacted;
                        }
                        else if (existing is not null)
                        {
                            obj[key] = Redacted;
                        }
                    }
                    else
                    {
                        var maskedChild = Apply(obj[key]);
                        if (!ReferenceEquals(maskedChild, obj[key]))
                        {
                            obj[key] = maskedChild;
                        }
                    }
                }

                return obj;

            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    var maskedItem = Apply(array[i]);
                    if (!ReferenceEquals(maskedItem, array[i]))
                    {
                        array[i] = maskedItem;
                    }
                }

                return array;

            case JsonValue value when value.TryGetValue<string>(out var text):
                var masked = Apply(text);
                return ReferenceEquals(masked, text) || masked == text ? value : JsonValue.Create(masked);

            default:
                return node;
        }
    }

    [GeneratedRegex(
        "^(?:" + CredentialKeyAlternation + ")$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialKeyRegex();

    [GeneratedRegex(
        @"([""']?\b(?:" + CredentialKeyAlternation + @")[""']?\s*[:=]\s*)(""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedCredentialRegex();

    [GeneratedRegex(
        @"^(?:Bearer|Basic)\s+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SchemePrefixRegex();

    [GeneratedRegex(
        @"(?<![""'])\b((?:authorization|proxy-authorization)\s*[:=]\s*(?:(?:Bearer|Basic)\s+)?)(?![""'])[^\r\n]+",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AuthHeaderLineRegex();

    [GeneratedRegex(
        @"(?<![""'])\b((?:cookie|set-cookie)\s*[:=]\s*)(?![""'])[^\r\n]+",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CookieHeaderLineRegex();

    [GeneratedRegex(
        @"([""']?\b(?:" + ScalarCredentialKeyAlternation + @")[""']?\s*[:=]\s*(?:(?:Bearer|Basic)\s+)?)(?!\[REDACTED\])[^\s&;,""'<>)\]}]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnquotedCredentialRegex();

    [GeneratedRegex(
        @"(\b(?:Bearer|Basic)\s+)(?!\[REDACTED\])[^\s""',;<>)\]}]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneAuthSchemeRegex();

    [GeneratedRegex(
        @"(\b[a-z][a-z0-9+.-]*://)[^\s/@?#]+@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlUserInfoRegex();
}
