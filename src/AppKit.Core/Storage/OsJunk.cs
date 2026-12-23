using System.Text;

namespace AppKit.Core.Storage;

/// <summary>
/// Pure, zero-dependency matcher for canonical regenerable OS/NAS junk artifacts,
/// trash and snapshot directories, AppleDouble sidecars, and macOS package directories.
/// Comparisons normalize names to Unicode NFC and match ASCII-insensitively while
/// preserving exact platform syntax (such as literal <c>Icon\r</c>).
/// </summary>
public static class OsJunk
{
    private const string AppleDoublePrefix = "._";
    private const string NfsPrefix = ".nfs";
    private const int NfsMinHexLength = 8;
    private const string FuseHiddenPrefix = ".fuse_hidden";
    private const string TrashPrefix = ".Trash-";
    private const string SynoEaStreamSuffix = "@SynoEAStream";
    private const string SynoResourceSuffix = "@SynoResource";

    // Names that can appear as either a file or a directory.
    private static readonly HashSet<string> s_sharedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store",
        ".AppleDB",
        ".AppleDesktop",
    };

    // File-only regenerable OS/NAS metadata and cache entries.
    private static readonly HashSet<string> s_fileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // macOS
        "Icon\r",
        ".localized",
        ".LSOverride",
        ".VolumeIcon.icns",
        ".metadata_never_index",
        ".com.apple.timemachine.donotpresent",
        ".com.apple.timemachine.supported",
        ".apdisk",

        // Windows
        "Thumbs.db",
        "desktop.ini",
        "ehthumbs.db",
        "ehthumbs_vista.db",
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "DumpStack.log",
        "DumpStack.log.tmp",

        // Linux
        ".directory",
        ".xdg-volume-info",
    };

    // Directory-only regenerable OS/NAS metadata and cache entries.
    private static readonly HashSet<string> s_directoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // macOS
        "__MACOSX",
        ".AppleDouble",
        ".Spotlight-V100",
        ".fseventsd",
        ".TemporaryItems",
        ".DocumentRevisions-V100",
        "Network Trash Folder",
        "Temporary Items",

        // Windows
        "System Volume Information",

        // NAS (Synology / QNAP)
        "@eaDir",
        ".@__thumb",
        ".SynologyWorkingDirectory",
        "@tmp",
    };

    // OS/NAS trash and snapshot directories (always checked case-insensitively).
    private static readonly HashSet<string> s_trashAndSnapshotDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".Trash",
        ".Trashes",
        "$RECYCLE.BIN",
        "#recycle",
        "#snapshot",
        "@Recycle",
        "@Recently-Snapshot",
        "~snapshot",
        ".snapshot",
        ".zfs",
    };

    private static readonly HashSet<string> s_macOsPackageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".photoslibrary",
        ".photolibrary",
        ".migratedphotolibrary",
        ".aplibrary",
        ".lrlibrary",
        ".lrdata",
        ".fcpbundle",
        ".imovielibrary",
        ".tvlibrary",
        ".musiclibrary",
        ".app",
        ".bundle",
        ".framework",
        ".plugin",
        ".appex",
        ".kext",
    };

    /// <summary>
    /// Checks whether <paramref name="name"/> has the AppleDouble prefix (<c>._</c>) followed by
    /// a non-empty sibling filename, returning the raw sibling name so callers can check disk existence.
    /// </summary>
    public static bool TryGetAppleDoubleSiblingName(string name, out string siblingName)
    {
        if (string.IsNullOrEmpty(name) ||
            name.Length <= AppleDoublePrefix.Length ||
            !name.StartsWith(AppleDoublePrefix, StringComparison.Ordinal))
        {
            siblingName = string.Empty;
            return false;
        }

        siblingName = name[AppleDoublePrefix.Length..];
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> matches a canonical OS or NAS
    /// trash or snapshot directory name (including <c>.Trash-[0-9]+</c>).
    /// </summary>
    public static bool IsTrashOrSnapshotDirectory(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        return IsTrashOrSnapshotNormalized(NormalizeSafe(name));
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> matches a canonical regenerable
    /// OS/NAS junk entry (or trash/snapshot directory when <paramref name="isDirectory"/> and
    /// <paramref name="includeTrashAndSnapshots"/> are both <see langword="true"/>).
    /// </summary>
    public static bool IsJunkName(
        string name,
        bool isDirectory = false,
        bool includeAppleDouble = true,
        bool includeTrashAndSnapshots = true)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        var normalized = NormalizeSafe(name);

        if (s_sharedNames.Contains(normalized))
        {
            return true;
        }

        if (isDirectory)
        {
            return s_directoryNames.Contains(normalized) ||
                   (includeTrashAndSnapshots && IsTrashOrSnapshotNormalized(normalized));
        }

        if (s_fileNames.Contains(normalized))
        {
            return true;
        }

        if (includeAppleDouble &&
            normalized.StartsWith(AppleDoublePrefix, StringComparison.Ordinal) &&
            normalized.Length > AppleDoublePrefix.Length)
        {
            return true;
        }

        return IsNfsSillyRename(normalized) ||
               IsFuseHiddenFile(normalized) ||
               IsSynologySidecar(normalized);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> has a non-empty stem and ends
    /// with a recognized macOS package/bundle directory extension (case-insensitive).
    /// </summary>
    public static bool IsMacOsPackageDirectory(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        var normalized = NormalizeSafe(name);
        var dotIndex = normalized.LastIndexOf('.');
        // Require a non-empty stem so bare dot-directories such as ".bundle" are not treated as packages.
        if (dotIndex <= 0)
        {
            return false;
        }

        return s_macOsPackageExtensions.Contains(normalized[dotIndex..]);
    }

    private static string NormalizeSafe(string name)
    {
        try
        {
            return name.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // NTFS file names can hold unpaired UTF-16 surrogates; match them verbatim rather than throwing.
            return name;
        }
    }

    private static bool IsTrashOrSnapshotNormalized(string normalized) =>
        s_trashAndSnapshotDirectories.Contains(normalized) ||
        (normalized.StartsWith(TrashPrefix, StringComparison.OrdinalIgnoreCase) &&
         normalized.Length > TrashPrefix.Length &&
         IsAsciiDigits(normalized.AsSpan(TrashPrefix.Length)));

    private static bool IsNfsSillyRename(string normalized) =>
        normalized.StartsWith(NfsPrefix, StringComparison.OrdinalIgnoreCase) &&
        normalized.Length >= NfsPrefix.Length + NfsMinHexLength &&
        IsAsciiHex(normalized.AsSpan(NfsPrefix.Length));

    private static bool IsFuseHiddenFile(string normalized) =>
        normalized.StartsWith(FuseHiddenPrefix, StringComparison.OrdinalIgnoreCase) &&
        normalized.Length > FuseHiddenPrefix.Length &&
        IsAsciiHex(normalized.AsSpan(FuseHiddenPrefix.Length));

    private static bool IsSynologySidecar(string normalized) =>
        (normalized.Length > SynoEaStreamSuffix.Length &&
         normalized.EndsWith(SynoEaStreamSuffix, StringComparison.OrdinalIgnoreCase)) ||
        (normalized.Length > SynoResourceSuffix.Length &&
         normalized.EndsWith(SynoResourceSuffix, StringComparison.OrdinalIgnoreCase));

    private static bool IsAsciiHex(ReadOnlySpan<char> span)
    {
        foreach (var ch in span)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAsciiDigits(ReadOnlySpan<char> span)
    {
        foreach (var ch in span)
        {
            if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
