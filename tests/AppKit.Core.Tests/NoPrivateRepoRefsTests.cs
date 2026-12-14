using System.Text.RegularExpressions;
using Xunit;

namespace AppKit.Core.Tests;

public sealed partial class NoPrivateRepoRefsTests
{
    private static readonly string SelfRelativePath = "tests/AppKit.Core.Tests/NoPrivateRepoRefsTests.cs";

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

    [GeneratedRegex(
        @"(?:" +
        @"~[/\\]code[/\\](?:company|personal|j-vila|pub|tasks)\b" +
        @"|(?:^|[\s""'(\[/\\])(?:\.\.?[/\\])?code[/\\](?:company|personal|j-vila|pub|tasks)(?:[/\\]|$|\b)" +
        @"|nao7sep/(?:company|personal|j-vila|pub|tasks)\b" +
        @"|(?:^|[\s""'(\[/\\])(?:\.\.?[/\\])?(?:company|personal|j-vila|pub|tasks)[/\\]" +
        @"|\bPLAYBOOK\.md\b" +
        @"|-conventions\b" +
        @"|\b\d{8}-\d{6}-utc-[a-z][a-z0-9-]+\b" +
        @"|/Users/nao7sep(?=[/\\]|$|\s|[""')\]])" +
        @"|[A-Za-z]:[/\\]Users(?:[/\\]|$)" +
        @")",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenRefRegex();

    [Fact]
    public void ForbiddenPattern_DetectsPrivateReposAndLocalMachinePaths_AndAllowsNeutralText()
    {
        var pattern = ForbiddenRefRegex();

        Assert.Matches(pattern, "~/code/company/tools/test_runway.py");
        Assert.Matches(pattern, "../company/PLAYBOOK.md");
        Assert.Matches(pattern, "company/conventions/doc.md");
        Assert.Matches(pattern, "personal/secrets/app.env");
        Assert.Matches(pattern, "j-vila/plans/plan.md");
        Assert.Matches(pattern, "pub/tools/script.ts");
        Assert.Matches(pattern, "tasks/backlog.md");
        Assert.Matches(pattern, "https://github.com/nao7sep/company");
        Assert.Matches(pattern, "20260616-071801-utc-tests-folder-conventions.md");
        Assert.Matches(pattern, "/Users/nao7sep/code/appkit-cs");
        Assert.Matches(pattern, @"C:\Users\nao7sep\code\appkit-cs");
        Assert.Matches(pattern, "C:/Users/dev/project");

        Assert.DoesNotMatch(pattern, "ordinary company prose");
        Assert.DoesNotMatch(pattern, "personal internal shared foundation");
        Assert.DoesNotMatch(pattern, "/Users/example/Documents/file.json");
        Assert.DoesNotMatch(pattern, "/Users/test/doc.md");
        Assert.DoesNotMatch(pattern, "20261209-063000-utc-2.jsonl");
        Assert.DoesNotMatch(pattern, "TimestampConventions");
    }

    [Fact]
    public void RepositoryFiles_ContainNoPrivateRepositoryReferencesOrLocalMachinePaths()
    {
        var repoRoot = FindRepositoryRoot();
        var pattern = ForbiddenRefRegex();
        var scannedFiles = new List<string>();
        var violations = new List<string>();

        foreach (var filePath in EnumerateRepositoryFiles(repoRoot))
        {
            var relPath = Path.GetRelativePath(repoRoot, filePath).Replace('\\', '/');
            scannedFiles.Add(relPath);
            if (string.Equals(relPath, SelfRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var lineNumber = 0;
            foreach (var line in File.ReadLines(filePath))
            {
                lineNumber++;
                var match = pattern.Match(line);
                if (match.Success)
                {
                    violations.Add($"{relPath}:{lineNumber}: '{match.Value}'");
                }
            }
        }

        Assert.Contains("Directory.Build.props", scannedFiles);
        Assert.Contains("README.md", scannedFiles);
        Assert.Contains("CHANGELOG.md", scannedFiles);
        Assert.Contains("src/AppKit.Core/AppKit.Core.csproj", scannedFiles);
        Assert.Empty(violations);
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
                var fileName = Path.GetFileName(file);
                if (SkippedFileNames.Contains(fileName))
                {
                    continue;
                }

                var extension = Path.GetExtension(file);
                if (!BinaryExtensions.Contains(extension))
                {
                    yield return file;
                }
            }
        }
    }
}
