using System.Collections;
using System.Text.Json.Nodes;

namespace AppKit.Core.Logging;

/// <summary>
/// Serializes exceptions into the universal masked JSON diagnostic structure
/// (<c>name</c>, <c>message</c>, optional <c>stack</c>, <c>data</c>, and <c>cause</c>/<c>causes</c>)
/// with depth bounding to guard against pathological inner-exception chains.
/// </summary>
public static class ErrorDiagnostic
{
    private const int MaxDepth = 16;

    /// <summary>Builds a credential-masked <see cref="JsonObject"/> describing <paramref name="error"/> and its cause chain.</summary>
    public static JsonObject ToJsonObject(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Build(error, 0);
    }

    /// <summary>Returns a masked, human-readable one-line summary for user-facing failure details.</summary>
    public static string SafeMessage(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return CredentialMask.Apply(error.Message);
    }

    private static JsonObject Build(Exception error, int depth)
    {
        var obj = new JsonObject
        {
            ["name"] = error.GetType().FullName ?? error.GetType().Name,
            ["message"] = CredentialMask.Apply(error.Message),
        };

        if (!string.IsNullOrWhiteSpace(error.StackTrace))
        {
            obj["stack"] = CredentialMask.Apply(error.StackTrace);
        }

        if (error.Data.Count > 0)
        {
            var data = new JsonObject();
            foreach (DictionaryEntry entry in error.Data)
            {
                var key = entry.Key?.ToString();
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                data[key] = CredentialMask.IsCredentialKey(key)
                    ? CredentialMask.Redacted
                    : CredentialMask.Apply(entry.Value?.ToString() ?? string.Empty);
            }

            if (data.Count > 0)
            {
                obj["data"] = data;
            }
        }

        if (depth >= MaxDepth)
        {
            return obj;
        }

        if (error is AggregateException aggregate && aggregate.InnerExceptions.Count > 1)
        {
            var causes = new JsonArray();
            foreach (var inner in aggregate.InnerExceptions)
            {
                causes.Add(Build(inner, depth + 1));
            }

            obj["causes"] = causes;
        }
        else if (error.InnerException is { } inner)
        {
            obj["cause"] = Build(inner, depth + 1);
        }

        return obj;
    }
}
