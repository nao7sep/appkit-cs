using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace AppKit.Core.Tests;

public sealed partial class NoPrivateRepoRefsTests
{
    private const string SelfRelativePath = "tests/AppKit.Core.Tests/NoPrivateRepoRefsTests.cs";

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".icns", ".ico", ".car",
        ".woff2", ".dll", ".exe", ".pdb", ".nupkg", ".snupkg", ".zip",
    };

    private static readonly HashSet<string> AllowedUnixUserPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "example", "demo", "test", "alice", "bob",
    };

    // SHA-256 hex digests (lowercase UTF-8) of private repository, handbook, and internal tool identifiers
    // so no private names appear in plain text inside this public repository test.
    private static readonly HashSet<string> ForbiddenSegmentHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        "f168ccdd91548c5a8c871bd4b9b757c5e889a1672e774bddef4a2714759a7a8f",
        "4a0a339b0c6d0553897752a84115adc81c75812e1743eb2519258e5000f70deb",
        "5f9afd005f063fdf8c19f74068aaac2ad9e05f6eb1dde43a24a33ea31b102141",
        "0017dea7770f7ecff7ab3c20506546129e96bdeba2f544bb8e5414eb79786122",
        "085154084c7427596104bc42f51f59f6d3ffd3d5f49f098210c20449fb7b2c71",
        "a5e748f515fc060f9baf9feb8e2871c97cd5657858b78f583c6c025c7e49f176",
        "29a6d6284d35a59a7c23b7af078d55be5852e2c171c92f271b98a1c70c11b17f",
        "55dc830eca9f10ea6edbbdf70a2716757163fc12c1e624dd774de7cecdc557d0",
    };

    // SHA-256 hex digest (lowercase UTF-8) of private local user handle for bare /Users/<handle> references.
    private static readonly HashSet<string> ForbiddenUserHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        "1cbe7d5dfecb77418d394427c11eaedd2ac6d7a0186be030b0571d639abf3bba",
    };

    [GeneratedRegex(@"/Users/(?<name>[A-Za-z0-9._-]+)(?<trail>[/\\]|\\\\)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnixUserPathRegex();

    [GeneratedRegex(@"[A-Za-z]:(?:[/\\]|\\\\)Users(?=[/\\]|\\\\|$|\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"\b20\d{6}-\d{6}-utc-[a-z][a-z0-9-]+-(?:conventions|workflow|blueprint|release)\.md\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DatedInternalDocRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9._-])(?<seg>[A-Za-z0-9._-]+)(?:[/\\]|\\\\)(?=[A-Za-z0-9._~-])", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingPathSegmentRegex();

    [GeneratedRegex(@"(?<=[A-Za-z0-9._~:-](?:[/\\]|\\\\))(?<seg>[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*)(?=$|[\s""'),;\]:#?>`!]|[.!?](?:$|[\s""'),;\]:>`]))", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingPathSegmentRegex();

    [GeneratedRegex(@"\b(?<token>[A-Za-z0-9][A-Za-z0-9._-]*\.[A-Za-z0-9]{1,8})\b", RegexOptions.CultureInvariant)]
    private static partial Regex FileNameTokenRegex();

    [Fact]
    public void RepositoryFiles_ContainNoPrivateRepositoryReferencesOrLocalMachinePaths()
    {
        var repoRoot = FindRepositoryRoot();
        var scannedFiles = new List<string>();
        var violations = new List<string>();

        foreach (var filePath in ListTrackedFiles(repoRoot))
        {
            var relPath = Path.GetRelativePath(repoRoot, filePath).Replace('\\', '/');
            scannedFiles.Add(relPath);

            var lineNumber = 0;
            foreach (var line in File.ReadLines(filePath))
            {
                lineNumber++;
                var violation = FindFirstViolation(line);
                if (violation is not null)
                {
                    violations.Add($"{relPath}:{lineNumber}: {violation}");
                }
            }
        }

        Assert.Contains("Directory.Build.props", scannedFiles);
        Assert.Contains("README.md", scannedFiles);
        Assert.Contains("CHANGELOG.md", scannedFiles);
        Assert.Contains("src/AppKit.Core/AppKit.Core.csproj", scannedFiles);
        Assert.Contains(SelfRelativePath, scannedFiles);
        Assert.Empty(violations);
    }

    private static string? FindFirstViolation(string line)
    {
        foreach (Match match in UnixUserPathRegex().Matches(line))
        {
            var name = match.Groups["name"].Value;
            if (match.Groups["trail"].Success)
            {
                if (!AllowedUnixUserPlaceholders.Contains(name))
                {
                    return $"unix-user-path '{match.Value}'";
                }
            }
            else if (ForbiddenUserHashes.Contains(ComputeSha256Hex(name.ToLowerInvariant())))
            {
                return $"unix-user-handle '{match.Value}'";
            }
        }

        var winMatch = WindowsUserPathRegex().Match(line);
        if (winMatch.Success)
        {
            return $"windows-user-path '{winMatch.Value}'";
        }

        var docMatch = DatedInternalDocRegex().Match(line);
        if (docMatch.Success)
        {
            return $"dated-internal-doc '{docMatch.Value}'";
        }

        foreach (Match match in LeadingPathSegmentRegex().Matches(line))
        {
            var segment = match.Groups["seg"].Value;
            if (IsForbiddenSegment(segment))
            {
                return $"forbidden-path-segment (sha256:{ComputeSha256Hex(segment.ToLowerInvariant())[..12]}...)";
            }
        }

        foreach (Match match in TrailingPathSegmentRegex().Matches(line))
        {
            var segment = match.Groups["seg"].Value;
            if (IsForbiddenSegment(segment))
            {
                return $"forbidden-path-segment (sha256:{ComputeSha256Hex(segment.ToLowerInvariant())[..12]}...)";
            }
        }

        foreach (Match match in FileNameTokenRegex().Matches(line))
        {
            var hash = ComputeSha256Hex(match.Groups["token"].Value.ToLowerInvariant());
            if (ForbiddenSegmentHashes.Contains(hash))
            {
                return $"forbidden-filename-token (sha256:{hash[..12]}...)";
            }
        }

        return null;
    }

    private static bool IsForbiddenSegment(string segment)
    {
        var normalized = segment.ToLowerInvariant();
        if (ForbiddenSegmentHashes.Contains(ComputeSha256Hex(normalized)))
        {
            return true;
        }

        return normalized.EndsWith(".git", StringComparison.Ordinal) &&
               normalized.Length > 4 &&
               ForbiddenSegmentHashes.Contains(ComputeSha256Hex(normalized[..^4]));
    }

    private static string ComputeSha256Hex(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AppKit.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            $"Could not locate repository root (AppKit.sln) above '{AppContext.BaseDirectory}'.");
    }

    private static IEnumerable<string> ListTrackedFiles(string root)
    {
        var startInfo = new ProcessStartInfo("git", ["ls-files", "-z"])
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start 'git ls-files'.");
        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        var stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"'git ls-files -z' failed ({process.ExitCode}): {stderr}");
        }

        foreach (var relPath in stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var fullPath = Path.GetFullPath(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(fullPath) && !BinaryExtensions.Contains(Path.GetExtension(fullPath)))
            {
                yield return fullPath;
            }
        }
    }
}
