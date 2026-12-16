using System.Security.Cryptography;

namespace AppKit.Core;

/// <summary>
/// Cryptographically secure URL-safe NanoId generator built directly on .NET 10's
/// <see cref="RandomNumberGenerator.GetString"/> (64-character alphabet, uniform selection).
/// </summary>
public static class IdGenerator
{
    public const string UrlSafeAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-";
    public const int DefaultLength = 21;
    private const int MaxUniqueAttempts = 1000;

    /// <summary>Generates a cryptographically random URL-safe identifier.</summary>
    public static string New(int length = DefaultLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        return RandomNumberGenerator.GetString(UrlSafeAlphabet, length);
    }

    /// <summary>
    /// Generates an identifier that does not collide with <paramref name="existingIds"/>
    /// under case-insensitive comparison (safe for case-insensitive filesystems).
    /// </summary>
    public static string NewUnique(IEnumerable<string> existingIds, int length = DefaultLength)
    {
        ArgumentNullException.ThrowIfNull(existingIds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);

        var taken = new HashSet<string>(existingIds, StringComparer.OrdinalIgnoreCase);
        for (var attempt = 0; attempt < MaxUniqueAttempts; attempt++)
        {
            var candidate = New(length);
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Could not generate a unique {length}-character identifier after {MaxUniqueAttempts} attempts.");
    }
}
