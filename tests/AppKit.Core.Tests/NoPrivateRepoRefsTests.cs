using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class NoPrivateRepoRefsTests
{
    private static readonly HashSet<string> BinaryExts = new([".png", ".jpg", ".jpeg", ".webp", ".gif", ".icns", ".ico", ".car", ".woff2", ".dll", ".exe", ".pdb", ".nupkg", ".snupkg", ".zip"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AllowedUsers = new(["example", "demo", "test", "alice", "bob"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ForbiddenUsers = new(["1cbe7d5dfecb77418d394427c11eaedd2ac6d7a0186be030b0571d639abf3bba"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ForbiddenSegments = new([
        "f168ccdd91548c5a8c871bd4b9b757c5e889a1672e774bddef4a2714759a7a8f", "4a0a339b0c6d0553897752a84115adc81c75812e1743eb2519258e5000f70deb",
        "5f9afd005f063fdf8c19f74068aaac2ad9e05f6eb1dde43a24a33ea31b102141", "0017dea7770f7ecff7ab3c20506546129e96bdeba2f544bb8e5414eb79786122",
        "085154084c7427596104bc42f51f59f6d3ffd3d5f49f098210c20449fb7b2c71", "a5e748f515fc060f9baf9feb8e2871c97cd5657858b78f583c6c025c7e49f176",
        "29a6d6284d35a59a7c23b7af078d55be5852e2c171c92f271b98a1c70c11b17f", "55dc830eca9f10ea6edbbdf70a2716757163fc12c1e624dd774de7cecdc557d0",
    ], StringComparer.OrdinalIgnoreCase);
    private static readonly Regex UnixUserRx = new(@"/Users/(?<name>[A-Za-z0-9._-]+)(?<trail>[/\\]|\\\\)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex WinUserRx = new(@"[A-Za-z]:(?:[/\\]|\\\\)Users(?=[/\\]|\\\\|$|\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DatedDocRx = new(@"\b20\d{6}-\d{6}-utc-[a-z][a-z0-9-]+-(?:conventions|workflow|blueprint|release)\.md\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex[] SegmentRxs =
    [
        new(@"(?<![A-Za-z0-9._-])(?<seg>[A-Za-z0-9._-]+)(?:[/\\]|\\\\)(?=[A-Za-z0-9._~-])", RegexOptions.CultureInvariant),
        new(@"(?<=[A-Za-z0-9._~:-](?:[/\\]|\\\\))(?<seg>[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*)(?=$|[\s""'),;\]:#?>`!]|[.!?](?:$|[\s""'),;\]:>`]))", RegexOptions.CultureInvariant),
        new(@"\b(?<seg>[A-Za-z0-9][A-Za-z0-9._-]*\.[A-Za-z0-9]{1,8})\b", RegexOptions.CultureInvariant),
    ];

    [Fact]
    public void RepositoryFiles_ContainNoPrivateRepositoryReferencesOrLocalMachinePaths()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AppKit.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        using var git = Process.Start(new ProcessStartInfo("git", ["ls-files", "-z"])
            { WorkingDirectory = root!.FullName, RedirectStandardOutput = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 })!;
        var tracked = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);
        var files = tracked.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(rel => (rel, path: Path.GetFullPath(Path.Combine(root.FullName, rel.Replace('/', Path.DirectorySeparatorChar)))))
            .Where(x => File.Exists(x.path) && !BinaryExts.Contains(Path.GetExtension(x.path)))
            .ToList();
        Assert.Contains(files, x => x.rel == "README.md");
        var violations = files
            .SelectMany(x => File.ReadLines(x.path).Select((line, i) => (x.rel, lineNum: i + 1, hit: FindViolation(line))))
            .Where(x => x.hit is not null)
            .Select(x => $"{x.rel}:{x.lineNum}: {x.hit}")
            .ToList();
        Assert.Empty(violations);
    }

    private static string? FindViolation(string line)
    {
        foreach (Match m in UnixUserRx.Matches(line))
            if (m.Groups["trail"].Success ? !AllowedUsers.Contains(m.Groups["name"].Value) : ForbiddenUsers.Contains(Sha256(m.Groups["name"].Value)))
                return $"unix-user '{m.Value}'";
        if (WinUserRx.Match(line) is { Success: true } wm) return $"windows-user-path '{wm.Value}'";
        if (DatedDocRx.Match(line) is { Success: true } dm) return $"dated-internal-doc '{dm.Value}'";
        foreach (var seg in SegmentRxs.SelectMany(rx => rx.Matches(line)).Select(m => m.Groups["seg"].Value))
            if (ForbiddenSegments.Contains(Sha256(seg)) || (seg.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && seg.Length > 4 && ForbiddenSegments.Contains(Sha256(seg[..^4]))))
                return $"forbidden-segment (sha256:{Sha256(seg)[..12]}...)";
        return null;
    }

    private static string Sha256(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToLowerInvariant())));
}
