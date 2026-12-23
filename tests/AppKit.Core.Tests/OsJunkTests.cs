using AppKit.Core.Storage;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class OsJunkTests
{
    [Theory]
    // Shared (file and directory)
    [InlineData(".DS_Store")]
    [InlineData(".ds_store")]
    [InlineData(".AppleDB")]
    [InlineData(".appledb")]
    [InlineData(".AppleDesktop")]
    [InlineData(".appledesktop")]
    public void IsJunkName_MatchesSharedNamesForFilesAndDirectories(string name)
    {
        Assert.True(OsJunk.IsJunkName(name, isDirectory: false));
        Assert.True(OsJunk.IsJunkName(name, isDirectory: true));
    }

    [Theory]
    // macOS files
    [InlineData("._photo.jpg")]
    [InlineData("._.DS_Store")]
    [InlineData("._a")]
    [InlineData("Icon\r")]
    [InlineData("icon\r")]
    [InlineData(".localized")]
    [InlineData(".LSOVERRIDE")]
    [InlineData(".VolumeIcon.icns")]
    [InlineData(".metadata_never_index")]
    [InlineData(".com.apple.timemachine.donotpresent")]
    [InlineData(".com.apple.timemachine.supported")]
    [InlineData(".apdisk")]
    // Windows files
    [InlineData("Thumbs.db")]
    [InlineData("THUMBS.DB")]
    [InlineData("desktop.ini")]
    [InlineData("DESKTOP.INI")]
    [InlineData("ehthumbs.db")]
    [InlineData("ehthumbs_vista.db")]
    [InlineData("pagefile.sys")]
    [InlineData("hiberfil.sys")]
    [InlineData("swapfile.sys")]
    [InlineData("DumpStack.log")]
    [InlineData("DumpStack.log.tmp")]
    // Linux files
    [InlineData(".directory")]
    [InlineData(".nfs01234567")]
    [InlineData(".NFS0123456789abcdef")]
    [InlineData(".fuse_hidden0")]
    [InlineData(".fuse_hidden00001a2B")]
    [InlineData(".xdg-volume-info")]
    // NAS files
    [InlineData("photo.jpg@SynoEAStream")]
    [InlineData("photo.jpg@synoeastream")]
    [InlineData("doc.pdf@SynoResource")]
    [InlineData("doc.pdf@SYNORESOURCE")]
    public void IsJunkName_MatchesRegenerableFilesOnlyWhenNotDirectory(string name)
    {
        Assert.True(OsJunk.IsJunkName(name, isDirectory: false));
        Assert.False(OsJunk.IsJunkName(name, isDirectory: true));
    }

    [Theory]
    // macOS directories
    [InlineData("__MACOSX")]
    [InlineData("__macosx")]
    [InlineData(".AppleDouble")]
    [InlineData(".Spotlight-V100")]
    [InlineData(".fseventsd")]
    [InlineData(".TemporaryItems")]
    [InlineData(".DocumentRevisions-V100")]
    [InlineData("Network Trash Folder")]
    [InlineData("Temporary Items")]
    // Windows directories
    [InlineData("System Volume Information")]
    [InlineData("system volume information")]
    // NAS directories
    [InlineData("@eaDir")]
    [InlineData("@eadir")]
    [InlineData(".@__thumb")]
    [InlineData(".SynologyWorkingDirectory")]
    [InlineData("@tmp")]
    public void IsJunkName_MatchesRegenerableDirectoriesOnlyWhenDirectory(string name)
    {
        Assert.True(OsJunk.IsJunkName(name, isDirectory: true));
        Assert.False(OsJunk.IsJunkName(name, isDirectory: false));
    }

    [Theory]
    [InlineData(".Trash")]
    [InlineData(".trash")]
    [InlineData(".Trashes")]
    [InlineData("$RECYCLE.BIN")]
    [InlineData("$recycle.bin")]
    [InlineData(".Trash-0")]
    [InlineData(".Trash-501")]
    [InlineData(".trash-1000")]
    [InlineData("#recycle")]
    [InlineData("#snapshot")]
    [InlineData("@Recycle")]
    [InlineData("@Recently-Snapshot")]
    [InlineData("~snapshot")]
    [InlineData(".snapshot")]
    [InlineData(".zfs")]
    public void TrashAndSnapshotDirectories_RespectDirectoryFlagAndGate(string name)
    {
        Assert.True(OsJunk.IsTrashOrSnapshotDirectory(name));
        Assert.True(OsJunk.IsJunkName(name, isDirectory: true, includeTrashAndSnapshots: true));
        Assert.False(OsJunk.IsJunkName(name, isDirectory: true, includeTrashAndSnapshots: false));
        Assert.False(OsJunk.IsJunkName(name, isDirectory: false, includeTrashAndSnapshots: true));
    }

    [Fact]
    public void IncludeAppleDouble_GatesOnlyAppleDoubleFiles()
    {
        Assert.True(OsJunk.IsJunkName("._photo.jpg", isDirectory: false, includeAppleDouble: true));
        Assert.False(OsJunk.IsJunkName("._photo.jpg", isDirectory: false, includeAppleDouble: false));
        Assert.False(OsJunk.IsJunkName("._", isDirectory: false, includeAppleDouble: true));
        Assert.False(OsJunk.IsJunkName("._photo.jpg", isDirectory: true, includeAppleDouble: true));
        Assert.True(OsJunk.IsJunkName(".DS_Store", isDirectory: false, includeAppleDouble: false));
    }

    [Theory]
    [InlineData("._photo.jpg", true, "photo.jpg")]
    [InlineData("._.DS_Store", true, ".DS_Store")]
    [InlineData("._a", true, "a")]
    [InlineData("._cafe\u0301.jpg", true, "cafe\u0301.jpg")]
    [InlineData("._", false, "")]
    [InlineData("", false, "")]
    [InlineData(".DS_Store", false, "")]
    [InlineData("photo.jpg", false, "")]
    [InlineData("_photo.jpg", false, "")]
    public void TryGetAppleDoubleSiblingName_ReturnsExpectedResult(
        string name,
        bool expectedMatch,
        string expectedSibling)
    {
        var matched = OsJunk.TryGetAppleDoubleSiblingName(name, out var siblingName);
        Assert.Equal(expectedMatch, matched);
        Assert.Equal(expectedSibling, siblingName);
    }

    [Theory]
    [InlineData("Icon1")]
    [InlineData("Icons")]
    [InlineData("Icon?")]
    [InlineData("Icon")]
    [InlineData("Icon\n")]
    [InlineData("Icon\r\n")]
    [InlineData("Icon\r ")]
    public void IsJunkName_MatchesLiteralIconCarriageReturnOnly(string name)
    {
        Assert.False(OsJunk.IsJunkName(name, isDirectory: false));
        Assert.False(OsJunk.IsJunkName(name, isDirectory: true));
    }

    [Theory]
    [InlineData("cafe\u0301@SynoEAStream", false)]
    [InlineData("e\u0301@SynoResource", false)]
    [InlineData("._cafe\u0301.jpg", false)]
    public void IsJunkName_HandlesDecomposedUnicodeInputs(string name, bool isDirectory)
    {
        Assert.True(OsJunk.IsJunkName(name, isDirectory));
    }

    [Theory]
    [InlineData(".nfs0123456")]
    [InlineData(".nfs0123456g")]
    [InlineData(".nfs01234567\n")]
    [InlineData(".fuse_hidden")]
    [InlineData(".fuse_hiddenXYZ")]
    [InlineData(".fuse_hidden1a2b\n")]
    [InlineData("@SynoEAStream")]
    [InlineData("@SynoResource")]
    [InlineData(".Trash-")]
    [InlineData(".Trash-abc")]
    [InlineData(".Trash-501x")]
    [InlineData(".Trash-501\n")]
    [InlineData(".Trash-\u0661\u0662")]
    public void DynamicPatterns_RejectMalformedOrPartialMatches(string name)
    {
        Assert.False(OsJunk.IsJunkName(name, isDirectory: false));
        Assert.False(OsJunk.IsJunkName(name, isDirectory: true));
        Assert.False(OsJunk.IsTrashOrSnapshotDirectory(name));
    }

    [Theory]
    // Obsolete names deliberately excluded
    [InlineData("RECYCLER")]
    [InlineData("RECYCLED")]
    [InlineData("Desktop DB")]
    [InlineData("Desktop DF")]
    [InlineData(".MobileBackups")]
    // Non-junk names that must never be auto-ignored
    [InlineData("Recycled")]
    [InlineData(".git")]
    [InlineData("node_modules")]
    [InlineData(".venv")]
    [InlineData("target")]
    [InlineData("notes.bak")]
    [InlineData("~$doc.docx")]
    [InlineData("draft.tmp")]
    [InlineData("file~")]
    [InlineData(".notes.swp")]
    [InlineData("photo.icloud")]
    [InlineData(".dropbox")]
    [InlineData(".stignore")]
    [InlineData(".stversions")]
    [InlineData("lost+found")]
    [InlineData("FOUND.000")]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public void IsJunkName_DoesNotMatchObsoleteOrProtectedNames(string name)
    {
        Assert.False(OsJunk.IsJunkName(name, isDirectory: false));
        Assert.False(OsJunk.IsJunkName(name, isDirectory: true));
        Assert.False(OsJunk.IsTrashOrSnapshotDirectory(name));
    }

    [Theory]
    [InlineData("Photos Library.photoslibrary")]
    [InlineData("Archive.2026.PHOTOSLIBRARY")]
    [InlineData("Legacy.photolibrary")]
    [InlineData("Old.migratedphotolibrary")]
    [InlineData("Aperture.aplibrary")]
    [InlineData("Lightroom.lrlibrary")]
    [InlineData("Catalog Previews.lrdata")]
    [InlineData("Project.fcpbundle")]
    [InlineData("Clips.imovielibrary")]
    [InlineData("Shows.tvlibrary")]
    [InlineData("Audio.musiclibrary")]
    [InlineData("MyApp.app")]
    [InlineData("cafe\u0301.APP")]
    [InlineData("Resource.bundle")]
    [InlineData("Core.framework")]
    [InlineData("Audio.plugin")]
    [InlineData("Share.appex")]
    [InlineData("Driver.kext")]
    public void IsMacOsPackageDirectory_MatchesAllRecognizedExtensionsCaseInsensitively(string name)
    {
        Assert.True(OsJunk.IsMacOsPackageDirectory(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".app")]
    [InlineData(".bundle")]
    [InlineData(".photoslibrary")]
    [InlineData("app")]
    [InlineData("notes.txt")]
    [InlineData("archive.zip")]
    [InlineData("MyApp.app.bak")]
    [InlineData("MyApp.app ")]
    [InlineData("MyApp.app/")]
    public void IsMacOsPackageDirectory_RejectsNonPackageNamesAndBareDotDirectories(string name)
    {
        Assert.False(OsJunk.IsMacOsPackageDirectory(name));
    }

    [Fact]
    public void Helpers_HandleUnpairedUtf16SurrogatesWithoutThrowing()
    {
        var unpaired = "bad\uD800name";
        Assert.False(OsJunk.IsJunkName(unpaired, isDirectory: false));
        Assert.False(OsJunk.IsJunkName(unpaired, isDirectory: true));
        Assert.False(OsJunk.IsTrashOrSnapshotDirectory(unpaired));
        Assert.False(OsJunk.IsMacOsPackageDirectory(unpaired));
        Assert.True(OsJunk.IsJunkName("._" + unpaired, isDirectory: false));
        Assert.True(OsJunk.TryGetAppleDoubleSiblingName("._" + unpaired, out var sibling));
        Assert.Equal(unpaired, sibling);
    }
}
