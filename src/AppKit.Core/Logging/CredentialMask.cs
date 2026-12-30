using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AppKit.Core.Logging;

/// <summary>
/// Masks access credentials (API keys, tokens, passwords, private keys, cookies, authorization
/// headers, and URL userinfo) with <c>[REDACTED]</c> before diagnostic strings or JSON objects
/// reach logs, error banners, or stderr.
/// </summary>
public static partial class CredentialMask
{
    public const string Redacted = "[REDACTED]";

    // Matches secret key fragments across snake_case, SCREAMING_SNAKE, kebab-case, and camelCase
    // while avoiding benign token-count/metadata keys (e.g. input_tokens, maxTokens, tokenCount, token_type).
    private const string SecretKeyFragment =
        @"password|passwd|api[_-]?key|private[_-]?key|secret(?!ar(?:y|ial))|credential(?!s?[_-]?path\b)|bearer|" +
        @"x-(?:amz|goog)-signature|signature|(?<![A-Za-z])(?:pwd|sig)(?![A-Za-z])|" +
        @"(?<!(?:input|output|prompt|completion|total|max|cache|cached)[_-]?)tokens?(?![_-]?(?:count|usage|limit|type)\b)";

    private const string HeaderKeyFragment =
        @"authorization|cookie";

    private const string AnyKeyToken =
        @"[A-Za-z0-9_-]{0,64}(?:" + SecretKeyFragment + @"|" + HeaderKeyFragment + @")[A-Za-z0-9_-]{0,64}";

    private const string ScalarKeyToken =
        @"[A-Za-z0-9_-]{0,64}(?:" + SecretKeyFragment + @")[A-Za-z0-9_-]{0,64}";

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

        // 1. Quoted key/value assignments (JSON, shell/config assignments, kebab/camel/SCREAMING_SNAKE).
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

        // 2. Unquoted multi-token HTTP headers (Authorization / Proxy-Authorization / Cookie / Set-Cookie).
        result = AuthHeaderLineRegex().Replace(result, $"$1{Redacted}");
        result = CookieHeaderLineRegex().Replace(result, $"$1{Redacted}");

        // 3. Unquoted key/value credentials (env vars, query params, HTTP headers like x-api-key, error text).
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
        SecretKeyFragment + "|" + HeaderKeyFragment,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialKeyRegex();

    [GeneratedRegex(
        @"((?<![A-Za-z0-9_-])[""']?" + AnyKeyToken + @"[""']?\s*[:=]\s*)(""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedCredentialRegex();

    [GeneratedRegex(
        @"^(?:Bearer|Basic)\s+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SchemePrefixRegex();

    [GeneratedRegex(
        @"((?<![A-Za-z0-9_.""'`])(?:proxy-)?authorization\s*[:=]\s*(?:(?:Bearer|Basic)\s+)?)(?![""'])[^\r\n]+",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AuthHeaderLineRegex();

    [GeneratedRegex(
        @"((?<![A-Za-z0-9_.""'`])(?:set-)?cookie\s*[:=]\s*)(?![""'])[^\r\n]+",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CookieHeaderLineRegex();

    [GeneratedRegex(
        @"((?<![A-Za-z0-9_-])[""']?" + ScalarKeyToken + @"[""']?\s*[:=]\s*(?:(?:Bearer|Basic)\s+)?)(?!\[REDACTED\])[^\s&;,""'<>)\]}]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnquotedCredentialRegex();

    [GeneratedRegex(
        @"((?<![A-Za-z0-9])(?:Bearer|Basic)\s+)(?!\[REDACTED\])[^\s""',;<>)\]}]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneAuthSchemeRegex();

    [GeneratedRegex(
        @"((?<![A-Za-z0-9])[a-z][a-z0-9+.-]*://)[^\s/@?#]+@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlUserInfoRegex();
}
