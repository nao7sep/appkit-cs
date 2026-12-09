using AppKit.Core.Platform;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class ExternalLaunchTests
{
    [Fact]
    public void BuildFileManagerStartInfo_UsesPlatformRevealArguments()
    {
        var fileInfo = ExternalLaunch.BuildFileManagerStartInfo("/tmp/logs/session.jsonl", revealFile: true);
        var dirInfo = ExternalLaunch.BuildFileManagerStartInfo("/tmp/logs", revealFile: false);

        if (OperatingSystem.IsMacOS())
        {
            Assert.Equal("open", fileInfo.FileName);
            Assert.Equal(["-R", "/tmp/logs/session.jsonl"], fileInfo.ArgumentList);
            Assert.Equal("open", dirInfo.FileName);
            Assert.Equal(["/tmp/logs"], dirInfo.ArgumentList);
        }
        else if (OperatingSystem.IsWindows())
        {
            Assert.Equal("explorer.exe", fileInfo.FileName);
            Assert.Equal("/select,\"/tmp/logs/session.jsonl\"", fileInfo.Arguments);
            Assert.Equal("explorer.exe", dirInfo.FileName);
            Assert.Equal(["/tmp/logs"], dirInfo.ArgumentList);
        }
        else
        {
            Assert.Equal("xdg-open", fileInfo.FileName);
            Assert.Equal(["/tmp/logs"], fileInfo.ArgumentList);
            Assert.Equal("xdg-open", dirInfo.FileName);
            Assert.Equal(["/tmp/logs"], dirInfo.ArgumentList);
        }
    }

    [Fact]
    public async Task RequireSuccessAsync_ThrowsIOExceptionWhenLauncherDeclines()
    {
        await ExternalLaunch.RequireSuccessAsync(Task.FromResult(true), "https://example.com");
        await Assert.ThrowsAsync<IOException>(() =>
            ExternalLaunch.RequireSuccessAsync(Task.FromResult(false), "https://example.com"));
    }
}
