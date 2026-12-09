using System.Text.RegularExpressions;
using AppKit.Core.Logging;

namespace AppKit.Core.Storage;

/// <summary>
/// Resolves and hardens an application's single home-anchored storage root (<c>~/.&lt;app&gt;/</c>
/// or <c>&lt;APP&gt;_DATA_DIR</c>): expands <c>~</c>, <c>$VAR</c>, <c>${VAR}</c>, and <c>%VAR%</c>
/// against the user's home directory (never the current working directory), creates the root with
/// POSIX <c>0700</c> permissions, and tightens overly broad existing directories with a warning.
/// </summary>
public static partial class StorageRoot
{
    private const UnixFileMode OwnerOnly =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Returns the user's home directory without ever falling back to the current working directory.</summary>
    public static string HomeDirectory()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            return profile;
        }

        var envHome = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrWhiteSpace(envHome))
        {
            return envHome;
        }

        throw new InvalidOperationException("Unable to determine the user's home directory.");
    }

    /// <summary>
    /// Resolves the storage root for <paramref name="appFolderName"/> (e.g. <c>".daynote"</c> or <c>"daynote"</c>)
    /// using <paramref name="overrideEnvVar"/> (e.g. <c>"DAYNOTE_DATA_DIR"</c>) when set.
    /// </summary>
    public static string Resolve(string appFolderName, string overrideEnvVar)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appFolderName);
        ArgumentException.ThrowIfNullOrWhiteSpace(overrideEnvVar);

        var home = HomeDirectory();
        var overrideValue = Environment.GetEnvironmentVariable(overrideEnvVar);
        return ResolveRoot(appFolderName, overrideValue, home, Environment.GetEnvironmentVariable);
    }

    /// <summary>
    /// Pure, testable storage-root resolver expanding <c>$VAR</c>, <c>${VAR}</c>, <c>%VAR%</c>,
    /// and leading <c>~</c> against <paramref name="home"/> (never <c>cwd</c>).
    /// </summary>
    public static string ResolveRoot(
        string appFolderName,
        string? overrideValue,
        string home,
        Func<string, string?>? getEnvVar = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appFolderName);
        ArgumentException.ThrowIfNullOrWhiteSpace(home);

        var dotFolder = appFolderName.StartsWith('.') ? appFolderName : "." + appFolderName;
        if (string.IsNullOrWhiteSpace(overrideValue))
        {
            return Path.GetFullPath(Path.Combine(home, dotFolder));
        }

        var lookup = getEnvVar ?? Environment.GetEnvironmentVariable;
        var expanded = ExpandEnvReferences(overrideValue, lookup).Trim();
        if (expanded.Length == 0)
        {
            throw new InvalidOperationException(
                $"Storage root override '{overrideValue}' expanded to an empty path.");
        }

        if (expanded == "~")
        {
            expanded = home;
        }
        else if (expanded.StartsWith("~/", StringComparison.Ordinal) ||
                 expanded.StartsWith("~" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            expanded = Path.Combine(home, expanded[2..]);
        }

        // Path.GetFullPath(path, basePath) anchors relative, drive-relative (C:foo), and
        // root-relative (\foo) Windows paths against home instead of the current working directory.
        return Path.GetFullPath(expanded, home);
    }

    /// <summary>Expands <c>${VAR}</c>, <c>$VAR</c>, and <c>%VAR%</c> references; unset variables expand to empty.</summary>
    public static string ExpandEnvReferences(string value, Func<string, string?>? getEnvVar = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        var lookup = getEnvVar ?? Environment.GetEnvironmentVariable;
        return EnvVarRegex().Replace(value, match =>
        {
            var name = match.Groups["braced"].Success ? match.Groups["braced"].Value
                : match.Groups["bare"].Success ? match.Groups["bare"].Value
                : match.Groups["win"].Value;
            return lookup(name) ?? string.Empty;
        });
    }

    /// <summary>
    /// Idempotently creates <paramref name="root"/> (owner-only <c>0700</c> on POSIX) and tightens
    /// any existing broader POSIX directory permissions, warning via <paramref name="log"/> or
    /// <paramref name="onWarning"/> if the filesystem refuses or ignores the permission change.
    /// </summary>
    public static void EnsureCreated(string root, IAppLogger? log = null, Action<string>? onWarning = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(root);
            return;
        }

        if (!Directory.Exists(root))
        {
            Directory.CreateDirectory(root, OwnerOnly);
        }

        TightenToOwnerOnly(root, TryGetHomeDirectory(), log, onWarning);
    }

    internal static bool IsUnsafeToTighten(string root, string? home)
    {
        var fullRoot = NormalizeForComparison(root);
        var pathRoot = NormalizeForComparison(Path.GetPathRoot(fullRoot) ?? string.Empty);
        if (string.Equals(fullRoot, pathRoot, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(home))
        {
            var fullHome = NormalizeForComparison(home);
            var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (string.Equals(fullRoot, fullHome, comparison))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeForComparison(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        return string.Equals(full, root, StringComparison.Ordinal)
            ? full
            : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static string? TryGetHomeDirectory()
    {
        try
        {
            return HomeDirectory();
        }
        catch
        {
            return null;
        }
    }

    private static void TightenToOwnerOnly(string root, string? home, IAppLogger? log, Action<string>? onWarning)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        void Warn(string eventName, string message, Exception? error = null)
        {
            if (log is not null)
            {
                log.Warn(eventName, message, new { path = root }, error);
            }
            else if (onWarning is not null)
            {
                onWarning(message);
            }
            else
            {
                Console.Error.WriteLine($"AppKit.StorageRoot: {message}");
            }
        }

        if (IsUnsafeToTighten(root, home))
        {
            Warn(
                "storage.permissions_skipped",
                $"Refusing to chmod 0700 on home or filesystem root '{root}'.");
            return;
        }

        UnixFileMode current;
        try
        {
            current = File.GetUnixFileMode(root);
        }
        catch (Exception ex)
        {
            Warn("storage.permissions_failed", $"Could not inspect permissions on '{root}'.", ex);
            return;
        }

        if ((current & ~OwnerOnly) == 0)
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(root, OwnerOnly);
            var after = File.GetUnixFileMode(root);
            if ((after & ~OwnerOnly) != 0)
            {
                Warn(
                    "storage.permissions_broad",
                    $"Storage root '{root}' kept broader permissions ({Convert.ToString((int)after, 8)}) after tightening to 0700.");
            }
        }
        catch (Exception ex)
        {
            Warn("storage.permissions_failed", $"Could not tighten storage root '{root}' to 0700.", ex);
        }
    }

    [GeneratedRegex(
        @"\$\{(?<braced>[A-Za-z_][A-Za-z0-9_]*)\}|\$(?<bare>[A-Za-z_][A-Za-z0-9_]*)|%(?<win>[A-Za-z_][A-Za-z0-9_]*)%",
        RegexOptions.CultureInvariant)]
    private static partial Regex EnvVarRegex();
}
