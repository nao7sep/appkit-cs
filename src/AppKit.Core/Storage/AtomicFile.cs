using System.Security.Cryptography;
using System.Text;

namespace AppKit.Core.Storage;

/// <summary>
/// Atomic sibling-staged file publication using <c>&lt;fileName&gt;.&lt;id&gt;.tmp</c> sibling temps:
/// stages UTF-8 (no BOM) or raw bytes beside the target with POSIX <c>0600</c> creation mode,
/// flushes to disk, preserves existing POSIX permissions on replacement, and atomically publishes.
/// </summary>
public static class AtomicFile
{
    private const string TempTokenAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>Fixed length of the lowercase alphanumeric discriminator token in sibling temp filenames.</summary>
    internal const int TempTokenLength = 16;

    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Atomically writes UTF-8 (no BOM) text to <paramref name="path"/>.
    /// Returns the encoded bytes and whether disk was actually written (<c>false</c> when
    /// <paramref name="skipIfUnchanged"/> is true and the existing file is already byte-identical).
    /// </summary>
    public static (byte[] Bytes, bool Written) WriteAllText(
        string path,
        string content,
        bool flushToDisk = true,
        bool skipIfUnchanged = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);

        var bytes = s_utf8NoBom.GetBytes(content);
        var written = WriteAllBytes(path, bytes, flushToDisk, skipIfUnchanged);
        return (bytes, written);
    }

    /// <summary>Atomically writes <paramref name="bytes"/> to <paramref name="path"/> via a sibling temp file.</summary>
    public static bool WriteAllBytes(
        string path,
        ReadOnlySpan<byte> bytes,
        bool flushToDisk = true,
        bool skipIfUnchanged = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);

        if (skipIfUnchanged && HoldsExactly(fullPath, bytes))
        {
            return false;
        }

        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = TempPathFor(fullPath);
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = OwnerReadWrite;
            }

            using (var stream = new FileStream(tempPath, options))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk);
            }

            PublishTemp(tempPath, fullPath);
            return true;
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/> via a flushed sibling
    /// staging file without ever overwriting an existing destination.
    /// </summary>
    public static void CopyNew(string source, string destination) =>
        CopyNew(source, destination, FlushCopiedFile);

    internal static void CopyNew(string source, string destination, Action<string> flushFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentNullException.ThrowIfNull(flushFile);

        var fullDestination = Path.GetFullPath(destination);
        var directory = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = TempPathFor(fullDestination);
        try
        {
            File.Copy(source, tempPath, overwrite: false);
            if (!OperatingSystem.IsWindows())
            {
                // Tighten copied temp to owner-only 0600 rather than inheriting source permissions (e.g. 0644/0444).
                File.SetUnixFileMode(tempPath, OwnerReadWrite);
            }

            flushFile(tempPath);
            File.Move(tempPath, fullDestination, overwrite: false);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>
    /// Builds a sibling temp path preserving the target's full filename and ending in <c>.tmp</c>:
    /// <c>&lt;fileName&gt;.&lt;16-char lowercase [a-z0-9]&gt;.tmp</c>.
    /// </summary>
    public static string TempPathFor(string targetPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var directory = Path.GetDirectoryName(targetPath) ?? string.Empty;
        var fileName = Path.GetFileName(targetPath);
        var token = RandomNumberGenerator.GetString(TempTokenAlphabet, TempTokenLength);
        var name = $"{fileName}.{token}.tmp";
        return string.IsNullOrEmpty(directory) ? name : Path.Combine(directory, name);
    }

    /// <summary>
    /// Returns true when <paramref name="fileName"/> matches the sibling temp naming shape
    /// (<c>&lt;targetFileName&gt;.&lt;16-char lowercase [a-z0-9]&gt;.tmp</c>), optionally restricted
    /// to a specific <paramref name="targetFileName"/> (compared case-insensitively).
    /// </summary>
    public static bool IsTempName(string fileName, string? targetFileName = null)
    {
        if (string.IsNullOrEmpty(fileName) ||
            !fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var body = fileName.AsSpan(0, fileName.Length - 4);
        const int suffixLen = TempTokenLength + 1;
        if (body.Length <= suffixLen)
        {
            return false;
        }

        var dotIndex = body.Length - suffixLen;
        if (body[dotIndex] != '.')
        {
            return false;
        }

        if (!IsLowerAlnumToken(body[(dotIndex + 1)..]))
        {
            return false;
        }

        var prefix = body[..dotIndex];
        if (targetFileName is not null)
        {
            return prefix.Equals(targetFileName.AsSpan(), StringComparison.OrdinalIgnoreCase);
        }

        return !prefix.IsEmpty;
    }

    private static bool IsLowerAlnumToken(ReadOnlySpan<char> span)
    {
        if (span.Length != TempTokenLength)
        {
            return false;
        }

        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            var valid = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Best-effort removal of stranded sibling <c>*.tmp</c> files matching any filename in <paramref name="targetFileNames"/>.</summary>
    public static void SweepLeftoverTemps(string directory, IReadOnlyCollection<string> targetFileNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(targetFileNames);

        if (targetFileNames.Count == 0 || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*.tmp"))
            {
                var name = Path.GetFileName(path);
                foreach (var targetFileName in targetFileNames)
                {
                    if (IsTempName(name, targetFileName))
                    {
                        TryDelete(path);
                        break;
                    }
                }
            }
        }
        catch
        {
            // Startup sweep is strictly best-effort.
        }
    }

    private static void PublishTemp(string tempPath, string fullPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (File.Exists(fullPath))
            {
                try
                {
                    var existingMode = File.GetUnixFileMode(fullPath);
                    File.SetUnixFileMode(tempPath, existingMode);
                }
                catch
                {
                    // Best-effort mode preservation on filesystems that don't support POSIX modes.
                }
            }

            File.Move(tempPath, fullPath, overwrite: true);
            return;
        }

        if (File.Exists(fullPath))
        {
            File.Replace(tempPath, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, fullPath, overwrite: false);
        }
    }

    private static void FlushCopiedFile(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            using var readHandle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            RandomAccess.FlushToDisk(readHandle);
            return;
        }

        // Windows FlushFileBuffers requires write access; temporarily clear ReadOnly if copied from source.
        var originalAttributes = File.GetAttributes(path);
        var clearedReadOnly = false;
        if ((originalAttributes & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(path, originalAttributes & ~FileAttributes.ReadOnly);
            clearedReadOnly = true;
        }

        try
        {
            using var writeHandle = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.None);
            RandomAccess.FlushToDisk(writeHandle);
        }
        finally
        {
            if (clearedReadOnly)
            {
                File.SetAttributes(path, originalAttributes);
            }
        }
    }

    private static bool HoldsExactly(string path, ReadOnlySpan<byte> expected)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != expected.Length)
            {
                return false;
            }

            var current = File.ReadAllBytes(path);
            return current.AsSpan().SequenceEqual(expected);
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
