using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace AppKit.Core.Tests;

public sealed partial class NoPrivateRepoRefsTests
{
    private const string SelfRelativePath = "tests/AppKit.Core.Tests/NoPrivateRepoRefsTests.cs";

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        ".git",
        ".vs",
        ".idea",
        "TestResults",
        "coverage",
        "dist",
    };

    private static readonly HashSet<string> SkippedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store",
    };

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".gif",
        ".icns",
        ".ico",
        ".car",
        ".woff2",
        ".dll",
        ".exe",
        ".pdb",
        ".nupkg",
        ".snupkg",
        ".zip",
    };

    private static readonly HashSet<string> AllowedUnixUserPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "example",
        "demo",
        "test",
        "alice",
        "bob",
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

    [GeneratedRegex(
        @"/Users/(?<name>[A-Za-z0-9._-]+)(?<trail>[/\\]|\\\\)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnixUserPathRegex();

    [GeneratedRegex(
        @"[A-Za-z]:(?:[/\\]|\\\\)Users(?=[/\\]|\\\\|$|\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(
        @"\b20\d{6}-\d{6}-utc-[a-z][a-z0-9-]+-(?:conventions|workflow|blueprint|release)\.md\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DatedInternalDocRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9._-])(?<seg>[A-Za-z0-9._-]+)(?:[/\\]|\\\\)(?=[A-Za-z0-9._~-])",
        RegexOptions.CultureInvariant)]
    private static partial Regex LeadingPathSegmentRegex();

    [GeneratedRegex(
        @"(?<=[A-Za-z0-9._~:-](?:[/\\]|\\\\))(?<seg>[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*)(?=$|[\s""'),;\]:#?>`!]|[.!?](?:$|[\s""'),;\]:>`]))",
        RegexOptions.CultureInvariant)]
    private static partial Regex TrailingPathSegmentRegex();

    [GeneratedRegex(
        @"\b(?<token>[A-Za-z0-9][A-Za-z0-9._-]*\.[A-Za-z0-9]{1,8})\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex FileNameTokenRegex();

    [Fact]
    public void ForbiddenHashTables_ContainValidSha256DigestsOnly()
    {
        Assert.NotEmpty(ForbiddenSegmentHashes);
        Assert.NotEmpty(ForbiddenUserHashes);

        foreach (var digest in ForbiddenSegmentHashes.Concat(ForbiddenUserHashes))
        {
            Assert.Matches("^[0-9a-f]{64}$", digest);
        }
    }

    [Fact]
    public void ForbiddenPattern_DetectsHashedSegmentsAndStructuralPaths_AndAllowsFictionalNeutralText()
    {
        var extraSegmentHashes = new HashSet<string>(ForbiddenSegmentHashes, StringComparer.OrdinalIgnoreCase)
        {
            ComputeSha256Hex("secret-vault"),
            ComputeSha256Hex("internal-handbook.md"),
            ComputeSha256Hex("private_runner.py"),
        };
        var extraUserHashes = new HashSet<string>(ForbiddenUserHashes, StringComparer.OrdinalIgnoreCase)
        {
            ComputeSha256Hex("bob-private"),
        };

        // Hashed segment and filename matches (fictional tokens exercising production extraction rules).
        Assert.NotNull(FindFirstViolation("~/code/secret-vault/tools/private_runner.py", extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation("../secret-vault/internal-handbook.md", extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation("secret-vault/docs/guide.md", extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation("https://github.com/alice/secret-vault", extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation("https://github.com/alice/secret-vault.git", extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation("code/secret-vault", extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation("See internal-handbook.md for details", extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation("python3 private_runner.py", extraSegmentHashes, extraUserHashes));

        // Structural local machine paths and dated internal doc slugs (constructed so this test file stays clean on self-scan).
        var unixNonPlaceholderPath = string.Concat("/Us", "ers/charlie/code/project");
        var unixHashedHandle = string.Concat("/Us", "ers/bob-private");
        var windowsSingleBackslashPath = string.Concat("C:", "\\", "Users", "\\", "bob", "\\", "project");
        var windowsEscapedBackslashPath = string.Concat("C:", "\\\\", "Users", "\\\\", "bob", "\\\\", "project");
        var windowsForwardSlashPath = string.Concat("C:", "/", "Users", "/", "bob", "/", "project");
        var datedInternalSlug = string.Concat("20990101-000000-utc-", "sample-architecture-conventions.md");

        Assert.NotNull(FindFirstViolation(unixNonPlaceholderPath, extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation(unixHashedHandle, extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation(windowsSingleBackslashPath, extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation(windowsEscapedBackslashPath, extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation(windowsForwardSlashPath, extraSegmentHashes, extraUserHashes));
        Assert.NotNull(FindFirstViolation(datedInternalSlug, extraSegmentHashes, extraUserHashes));

        // Allowed neutral prose, placeholders, public repo URLs, and session log filenames.
        Assert.Null(FindFirstViolation("ordinary prose about secret-vault concepts", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("naming-conventions, SampleConventions, and UtcTimestamps", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("/Users/example/Documents/file.json", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("/Users/demo/workspace/app.json", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("/Users/test/doc.md", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("/Users/alice/notes.md", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("/Users/bob/project/readme.md", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("/Users/exa", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("https://github.com/alice/appkit-cs", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("20261209-063000-utc-2.jsonl", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("20261209-063000-utc-app-release.jsonl", extraSegmentHashes, extraUserHashes));
        Assert.Null(FindFirstViolation("<Organization>Alice Dev</Organization>", extraSegmentHashes, extraUserHashes));
    }

    [Fact]
    public void RepositoryFiles_ContainNoPrivateRepositoryReferencesOrLocalMachinePaths()
    {
        var repoRoot = FindRepositoryRoot();
        var scannedFiles = new List<string>();
        var violations = new List<string>();

        foreach (var filePath in EnumerateRepositoryFiles(repoRoot))
        {
            var relPath = Path.GetRelativePath(repoRoot, filePath).Replace('\\', '/');
            scannedFiles.Add(relPath);

            var lineNumber = 0;
            foreach (var line in File.ReadLines(filePath))
            {
                lineNumber++;
                var violation = FindFirstViolation(line, ForbiddenSegmentHashes, ForbiddenUserHashes);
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

    [Fact]
    public void DirectoryWalkFallback_SkipsIgnoredBuildDirectoriesAndBinaryFiles()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"appkit-walk-tests-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempRoot, "src"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "bin"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "obj"));
            Directory.CreateDirectory(Path.Combine(tempRoot, ".git"));

            var keptFile = Path.Combine(tempRoot, "src", "Program.cs");
            File.WriteAllText(keptFile, "// ok\n");
            File.WriteAllText(Path.Combine(tempRoot, "src", "icon.png"), "not-a-text-file");
            File.WriteAllText(Path.Combine(tempRoot, ".DS_Store"), "junk");
            File.WriteAllText(Path.Combine(tempRoot, "bin", "ignored.txt"), "ignored");
            File.WriteAllText(Path.Combine(tempRoot, "obj", "ignored.txt"), "ignored");
            File.WriteAllText(Path.Combine(tempRoot, ".git", "HEAD"), "ref: refs/heads/main");

            var walked = EnumerateFilesViaDirectoryWalk(tempRoot)
                .Select(p => Path.GetRelativePath(tempRoot, p).Replace('\\', '/'))
                .ToList();

            Assert.Equal(["src/Program.cs"], walked);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static string? FindFirstViolation(
        string line,
        IReadOnlySet<string> segmentHashes,
        IReadOnlySet<string> userHashes)
    {
        foreach (Match match in UnixUserPathRegex().Matches(line))
        {
            var name = match.Groups["name"].Value;
            var hasTrail = match.Groups["trail"].Success;
            if (hasTrail)
            {
                if (!AllowedUnixUserPlaceholders.Contains(name))
                {
                    return $"unix-user-path '{match.Value}'";
                }
            }
            else if (userHashes.Contains(ComputeSha256Hex(name.ToLowerInvariant())))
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
            if (IsForbiddenSegment(segment, segmentHashes))
            {
                return $"forbidden-path-segment (sha256:{ComputeSha256Hex(segment.ToLowerInvariant())[..12]}...)";
            }
        }

        foreach (Match match in TrailingPathSegmentRegex().Matches(line))
        {
            var segment = match.Groups["seg"].Value;
            if (IsForbiddenSegment(segment, segmentHashes))
            {
                return $"forbidden-path-segment (sha256:{ComputeSha256Hex(segment.ToLowerInvariant())[..12]}...)";
            }
        }

        foreach (Match match in FileNameTokenRegex().Matches(line))
        {
            var token = match.Groups["token"].Value;
            var hash = ComputeSha256Hex(token.ToLowerInvariant());
            if (segmentHashes.Contains(hash))
            {
                return $"forbidden-filename-token (sha256:{hash[..12]}...)";
            }
        }

        return null;
    }

    private static bool IsForbiddenSegment(string segment, IReadOnlySet<string> segmentHashes)
    {
        var normalized = segment.ToLowerInvariant();
        if (segmentHashes.Contains(ComputeSha256Hex(normalized)))
        {
            return true;
        }

        if (normalized.EndsWith(".git", StringComparison.Ordinal) && normalized.Length > 4)
        {
            return segmentHashes.Contains(ComputeSha256Hex(normalized[..^4]));
        }

        return false;
    }

    private static string ComputeSha256Hex(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexStringLower(bytes);
    }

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

    private static IEnumerable<string> EnumerateRepositoryFiles(string root)
    {
        var gitMarker = Path.Combine(root, ".git");
        if ((Directory.Exists(gitMarker) || File.Exists(gitMarker)) &&
            TryListGitTrackedFiles(root, out var trackedFiles))
        {
            return trackedFiles;
        }

        return EnumerateFilesViaDirectoryWalk(root);
    }

    private static bool TryListGitTrackedFiles(string root, out List<string> files)
    {
        files = [];
        try
        {
            var startInfo = new ProcessStartInfo("git", ["ls-files", "-z"])
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            var stderrTask = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(milliseconds: 10_000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore process cleanup failure.
                }

                return false;
            }

            stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                return false;
            }

            foreach (var relPath in stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var nativeRelPath = relPath.Replace('/', Path.DirectorySeparatorChar);
                var fullPath = Path.GetFullPath(Path.Combine(root, nativeRelPath));
                if (!File.Exists(fullPath) || !ShouldScanFile(fullPath))
                {
                    continue;
                }

                files.Add(fullPath);
            }

            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumerateFilesViaDirectoryWalk(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            foreach (var subDir in Directory.EnumerateDirectories(current))
            {
                var dirName = Path.GetFileName(subDir);
                if (!SkippedDirectories.Contains(dirName))
                {
                    stack.Push(subDir);
                }
            }

            foreach (var file in Directory.EnumerateFiles(current))
            {
                if (ShouldScanFile(file))
                {
                    yield return file;
                }
            }
        }
    }

    private static bool ShouldScanFile(string filePath)
    {
        var fileName = Path.GetFileName(filePath);
        if (SkippedFileNames.Contains(fileName))
        {
            return false;
        }

        var extension = Path.GetExtension(filePath);
        return !BinaryExtensions.Contains(extension);
    }
}
