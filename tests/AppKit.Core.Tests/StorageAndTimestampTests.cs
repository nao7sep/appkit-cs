using System.Text.Json;
using System.Text.Json.Nodes;
using AppKit.Core.Storage;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class StorageAndTimestampTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"appkit-storage-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    [Fact]
    public void StorageRoot_ExpandsTildeAndEnvVarsAnchoredToHome()
    {
        var home = Path.Combine(_tempDir, "home");
        var env = new Dictionary<string, string?>
        {
            ["BASE"] = Path.Combine(_tempDir, "relocated"),
            ["SUB"] = "profile-1",
        };
        string? Lookup(string key) => env.GetValueOrDefault(key);

        Assert.Equal(
            Path.GetFullPath(Path.Combine(home, ".myapp")),
            StorageRoot.ResolveRoot("myapp", null, home, Lookup));

        Assert.Equal(
            Path.GetFullPath(Path.Combine(home, "custom-dir")),
            StorageRoot.ResolveRoot("myapp", "~/custom-dir", home, Lookup));

        Assert.Equal(
            Path.GetFullPath(Path.Combine(home, "relative/dir")),
            StorageRoot.ResolveRoot("myapp", "relative/dir", home, Lookup));

        Assert.Equal(
            Path.GetFullPath(Path.Combine(_tempDir, "relocated", "profile-1")),
            StorageRoot.ResolveRoot("myapp", "${BASE}/%SUB%", home, Lookup));

        Assert.Throws<InvalidOperationException>(() =>
            StorageRoot.ResolveRoot("myapp", "$UNSET_VAR", home, Lookup));
    }

    [Fact]
    public void StorageRoot_EnsureCreatedTightensPosixPermissionsTo0700()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Path.Combine(_tempDir, "root-perm");
        Directory.CreateDirectory(root);
        File.SetUnixFileMode(
            root,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        StorageRoot.EnsureCreated(root);

        var mode = File.GetUnixFileMode(root);
        var expected = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Assert.Equal(expected, mode);

        // Guard refuses tightening home directory itself or filesystem root.
        var fakeHome = Path.Combine(_tempDir, "user-home");
        Assert.True(StorageRoot.IsUnsafeToTighten(fakeHome, fakeHome));
        Assert.True(StorageRoot.IsUnsafeToTighten(fakeHome + Path.DirectorySeparatorChar, fakeHome));
        Assert.True(StorageRoot.IsUnsafeToTighten(Path.GetPathRoot(_tempDir)!, fakeHome));
        Assert.False(StorageRoot.IsUnsafeToTighten(Path.Combine(fakeHome, ".myapp"), fakeHome));
    }

    [Fact]
    public void StorageRoot_EnsureCreatedSkipsChmodOnSymlinkedRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var target = Path.Combine(_tempDir, "external-target");
        var link = Path.Combine(_tempDir, "symlink-root");
        Directory.CreateDirectory(target);
        var originalMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                           UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                           UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        File.SetUnixFileMode(target, originalMode);
        Directory.CreateSymbolicLink(link, target);

        StorageRoot.EnsureCreated(link);
        Assert.Equal(originalMode, File.GetUnixFileMode(target));

        StorageRoot.EnsureCreated(link + Path.DirectorySeparatorChar);
        Assert.Equal(originalMode, File.GetUnixFileMode(target));

        // Symlinked parent pointing to the home directory's parent must also be caught as unsafe.
        var parentDir = Path.Combine(_tempDir, "real-users");
        var fakeHome = Path.Combine(parentDir, "alice");
        var aliasParent = Path.Combine(_tempDir, "alias-users");
        Directory.CreateDirectory(fakeHome);
        Directory.CreateSymbolicLink(aliasParent, parentDir);
        Assert.True(StorageRoot.IsUnsafeToTighten(Path.Combine(aliasParent, "alice"), fakeHome));
    }

    [Fact]
    public void AtomicFile_WritesAtomicallySkipsUnchangedPreservesPosixModeAndCopiesNew()
    {
        var target = Path.Combine(_tempDir, "config.json");
        var (_, firstWritten) = AtomicFile.WriteAllText(target, "{\"a\":1}\n");
        Assert.True(firstWritten);
        Assert.Equal("{\"a\":1}\n", File.ReadAllText(target));

        var (_, secondWritten) = AtomicFile.WriteAllText(target, "{\"a\":1}\n");
        Assert.False(secondWritten);

        if (!OperatingSystem.IsWindows())
        {
            var customMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
            File.SetUnixFileMode(target, customMode);
            var (_, thirdWritten) = AtomicFile.WriteAllText(target, "{\"a\":2}\n");
            Assert.True(thirdWritten);
            Assert.Equal(customMode, File.GetUnixFileMode(target));
        }

        var copyDest = Path.Combine(_tempDir, "copied.json");
        AtomicFile.CopyNew(target, copyDest);
        Assert.Equal(File.ReadAllText(target), File.ReadAllText(copyDest));
        if (!OperatingSystem.IsWindows())
        {
            // CopyNew tightens copied files to owner-only 0600 rather than copying source group/other read bits.
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(copyDest));
        }

        Assert.Throws<IOException>(() => AtomicFile.CopyNew(target, copyDest));

        var generatedTempName = Path.GetFileName(AtomicFile.TempPathFor(target));
        Assert.Matches($"^config\\.json\\.[a-z0-9]{{{AtomicFile.TempTokenLength}}}\\.tmp$", generatedTempName);
        Assert.True(AtomicFile.IsTempName(generatedTempName, "config.json"));
        Assert.False(AtomicFile.IsTempName(generatedTempName, "config.txt"));
        Assert.True(AtomicFile.IsTempName(generatedTempName));
        // Strict 16-char lowercase alphanumeric token check: other files or short/mixed tokens must never match.
        Assert.False(AtomicFile.IsTempName("config.json.abc123.tmp", "config.json"));
        Assert.False(AtomicFile.IsTempName("config.json.UPPERCASE1234567.tmp", "config.json"));
        Assert.False(AtomicFile.IsTempName("notes.txt.a1b2c3d4e5f6g7h8.tmp", "config.json"));
        Assert.False(AtomicFile.IsTempName("config.json.tmp", "config.json"));

        var jpgTemp = Path.GetFileName(AtomicFile.TempPathFor(Path.Combine(_tempDir, "photo.jpg")));
        var jsonTemp = Path.GetFileName(AtomicFile.TempPathFor(Path.Combine(_tempDir, "photo.json")));
        Assert.True(AtomicFile.IsTempName(jpgTemp, "photo.jpg"));
        Assert.False(AtomicFile.IsTempName(jpgTemp, "photo.json"));
        Assert.True(AtomicFile.IsTempName(jsonTemp, "photo.json"));
    }

    [Fact]
    public void AtomicFile_SweepLeftoverTempsRemovesMatchingTempsAndPreservesOtherFiles()
    {
        var sweepDir = Path.Combine(_tempDir, "sweep");
        Directory.CreateDirectory(sweepDir);

        var liveConfig = Path.Combine(sweepDir, "config.json");
        var liveOther = Path.Combine(sweepDir, "other.json");
        AtomicFile.WriteAllText(liveConfig, "{\"live\":true}\n");
        AtomicFile.WriteAllText(liveOther, "{\"other\":true}\n");

        var matchingTemp1 = AtomicFile.TempPathFor(liveConfig);
        var matchingTemp2 = AtomicFile.TempPathFor(liveConfig);
        var otherTargetTemp = AtomicFile.TempPathFor(liveOther);
        var stemOnlyTemp = Path.Combine(sweepDir, "config.0123456789abcdef.tmp");
        var shortTokenTemp = Path.Combine(sweepDir, "config.json.abc123.tmp");
        var uppercaseTokenTemp = Path.Combine(sweepDir, "config.json.UPPERCASE1234567.tmp");
        var bareTmpFile = Path.Combine(sweepDir, "config.json.tmp");
        var backupFile = Path.Combine(sweepDir, "config.json.bak");

        foreach (var file in new[]
        {
            matchingTemp1,
            matchingTemp2,
            otherTargetTemp,
            stemOnlyTemp,
            shortTokenTemp,
            uppercaseTokenTemp,
            bareTmpFile,
            backupFile,
        })
        {
            File.WriteAllText(file, "temp-or-sidecar");
        }

        // Empty target list or missing directory must be safe no-ops.
        AtomicFile.SweepLeftoverTemps(sweepDir, []);
        AtomicFile.SweepLeftoverTemps(Path.Combine(_tempDir, "missing-dir"), ["config.json"]);
        Assert.True(File.Exists(matchingTemp1));

        AtomicFile.SweepLeftoverTemps(sweepDir, ["config.json"]);

        Assert.False(File.Exists(matchingTemp1));
        Assert.False(File.Exists(matchingTemp2));
        Assert.True(File.Exists(liveConfig));
        Assert.Equal("{\"live\":true}\n", File.ReadAllText(liveConfig));
        Assert.True(File.Exists(liveOther));
        Assert.True(File.Exists(otherTargetTemp));
        Assert.True(File.Exists(stemOnlyTemp));
        Assert.True(File.Exists(shortTokenTemp));
        Assert.True(File.Exists(uppercaseTokenTemp));
        Assert.True(File.Exists(bareTmpFile));
        Assert.True(File.Exists(backupFile));
    }

    [Fact]
    public void FileHeader_ValidatesJsonAndTomlHeadersAndHandlesNewerVersions()
    {
        var format = new FileFormat("myapp", "config", 1);
        Assert.Equal("format = \"myapp/config@1\"\n", FileHeader.TomlLine(format));

        var root = new JsonObject { ["theme"] = "dark" };
        FileHeader.WriteJson(root, format);
        Assert.Equal("format", root.First().Key);

        FileHeader.ReadJson(root, format, "config.json");
        Assert.False(root.ContainsKey("format"));
        Assert.Equal("dark", root["theme"]!.GetValue<string>());

        // Newer version (including > long.MaxValue overflow) throws NewerFormatException.
        var newer = new JsonObject { ["format"] = "myapp/config@2" };
        var ex = Assert.Throws<NewerFormatException>(() => FileHeader.ReadJson(newer, format, "config.json"));
        Assert.Equal(2, ex.FoundVersion);
        Assert.Equal(1, ex.SupportedVersion);

        var hugeNewer = new JsonObject { ["format"] = "myapp/config@99999999999999999999999999" };
        var hugeEx = Assert.Throws<NewerFormatException>(() => FileHeader.ReadJson(hugeNewer, format, "config.json"));
        Assert.Equal(long.MaxValue, hugeEx.FoundVersion);

        // Wrong owner/kind or missing header throws InvalidDataException.
        var wrongKind = new JsonObject { ["format"] = "myapp/state@1" };
        Assert.Throws<InvalidDataException>(() => FileHeader.ReadJson(wrongKind, format, "config.json"));

        // Older version rejected as unreadable.
        var v2 = new FileFormat("myapp", "config", 2);
        var v1 = new JsonObject { ["format"] = "myapp/config@1" };
        Assert.Throws<InvalidDataException>(() => FileHeader.ReadJson(v1, v2, "config.json"));
    }

    [Fact]
    public void UtcTimestamps_FormatsUtcAndRejectsOffsetLessIsoStrings()
    {
        var offsetTime = new DateTimeOffset(2026, 12, 9, 15, 30, 45, 7, TimeSpan.FromHours(9));
        Assert.Equal("2026-12-09T06:30:45.007Z", UtcTimestamps.IsoMillis(offsetTime));
        Assert.Equal("20261209-063045-utc", UtcTimestamps.FileStamp(offsetTime));

        Assert.True(UtcTimestamps.TryParseIso("2026-12-09T15:30:45.007+09:00", out var parsed));
        Assert.Equal(TimeSpan.Zero, parsed.Offset);
        Assert.Equal(offsetTime.ToUniversalTime(), parsed);

        // Offset-less timestamps must be rejected strictly.
        Assert.False(UtcTimestamps.TryParseIso("2026-12-09T06:30:45", out _));

        var options = new JsonSerializerOptions();
        options.Converters.Add(new UtcMillisDateTimeOffsetConverter());
        var json = JsonSerializer.Serialize(offsetTime, options);
        Assert.Equal("\"2026-12-09T06:30:45.007Z\"", json);
        Assert.Equal(offsetTime.ToUniversalTime(), JsonSerializer.Deserialize<DateTimeOffset>(json, options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateTimeOffset>("\"2026-12-09T06:30:45\"", options));
    }
}
