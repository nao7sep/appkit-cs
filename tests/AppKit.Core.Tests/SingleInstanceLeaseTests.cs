using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AppKit.Core.Logging;
using AppKit.Core.Platform;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class SingleInstanceLeaseTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"appkit-lease-tests-{Guid.NewGuid():N}");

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

    private string CreateRoot(string name)
    {
        var path = Path.Combine(_tempDir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void TryAcquire_MissingRootThrowsDirectoryNotFoundWithoutCreatingDirectory()
    {
        var missing = Path.Combine(_tempDir, "never-created");
        Assert.Throws<DirectoryNotFoundException>(() => SingleInstanceLease.TryAcquire(missing, out _));
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void TryAcquire_SecondClaimActivatesOwnerAndAllowsReacquireAfterDispose()
    {
        var root = CreateRoot("owner");
        var otherRoot = CreateRoot("other");
        using var acquired = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var activated = new ManualResetEventSlim();
        Exception? ownerFailure = null;

        var ownerThread = new Thread(() =>
        {
            try
            {
                Assert.True(SingleInstanceLease.TryAcquire(root, out var owner));
                using (owner)
                {
                    owner!.RegisterActivationHandler(activated.Set);
                    acquired.Set();
                    release.Wait();
                }
            }
            catch (Exception ex)
            {
                ownerFailure = ex;
                acquired.Set();
            }
        });

        ownerThread.Start();
        try
        {
            Assert.True(acquired.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Null(ownerFailure);

            if (!OperatingSystem.IsWindows())
            {
                var lockMode = File.GetUnixFileMode(Path.Combine(root, "instance.lock"));
                var endpointMode = File.GetUnixFileMode(Path.Combine(root, "instance.endpoint"));
                var ownerRw = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                Assert.Equal(ownerRw, lockMode);
                Assert.Equal(ownerRw, endpointMode);
            }

            Assert.False(SingleInstanceLease.TryAcquire(root, out var duplicate));
            Assert.Null(duplicate);
            Assert.True(activated.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            Assert.True(SingleInstanceLease.TryAcquire(otherRoot, out var independent));
            independent!.Dispose();

            release.Set();
            ownerThread.Join();
            Assert.Null(ownerFailure);

            Assert.True(SingleInstanceLease.TryAcquire(root, out var successor));
            successor!.Dispose();
        }
        finally
        {
            release.Set();
            ownerThread.Join();
        }
    }

    [Fact]
    public void RegisterOwnerActivationHandler_ActivatesCurrentProcessLease()
    {
        var root = CreateRoot("static-handler");
        using var activated = new ManualResetEventSlim();

        Assert.True(SingleInstanceLease.TryAcquire(root, out var lease));
        using (lease)
        {
            SingleInstanceLease.RegisterOwnerActivationHandler(activated.Set);
            Assert.False(SingleInstanceLease.TryAcquire(root, out var duplicate));
            Assert.Null(duplicate);
            Assert.True(activated.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task ActivationSentBeforeHandlerRegistered_WaitsInBacklogUntilRegistered()
    {
        var root = CreateRoot("early-activation");
        using var activated = new ManualResetEventSlim();

        Assert.True(SingleInstanceLease.TryAcquire(root, out var lease));
        using (lease)
        {
            using var early = await ConnectActivationClientAsync(root);
            await early.GetStream().WriteAsync("activate"u8.ToArray(), TestContext.Current.CancellationToken);

            lease!.RegisterActivationHandler(activated.Set);
            Assert.True(activated.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task CompleteFrameActivatesWithoutEof_AndPartialOrHogClientsNeverBlockNextLaunch()
    {
        var root = CreateRoot("resilient-listener");
        using var activated = new ManualResetEventSlim();

        Assert.True(SingleInstanceLease.TryAcquire(root, out var lease));
        using (lease)
        {
            lease!.RegisterActivationHandler(activated.Set);

            // Partial client that never sends EOF or remaining bytes times out cleanly after 1s.
            using var incomplete = await ConnectActivationClientAsync(root);
            await incomplete.GetStream().WriteAsync("act"u8.ToArray(), TestContext.Current.CancellationToken);

            // Hog client that streams unrelated bytes stays bounded to 8 bytes and does not starve valid client.
            using var hog = await ConnectActivationClientAsync(root);
            using var stopHog = new CancellationTokenSource();
            var hogTask = Task.Run(async () =>
            {
                try
                {
                    while (!stopHog.IsCancellationRequested)
                    {
                        await hog.GetStream().WriteAsync("xxxxxxxx"u8.ToArray(), stopHog.Token);
                    }
                }
                catch
                {
                    // Owner closed the connection as expected.
                }
            }, TestContext.Current.CancellationToken);

            // Valid client keeps its socket open without sending EOF.
            using var valid = await ConnectActivationClientAsync(root);
            await valid.GetStream().WriteAsync("activate"u8.ToArray(), TestContext.Current.CancellationToken);

            Assert.True(activated.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            await stopHog.CancelAsync();
            await hogTask;
        }
    }

    [Fact]
    public async Task CrossProcessHandoff_IsolatesDifferentRootsAndRejectsAliases()
    {
        var parent = CreateRoot("cross-proc");
        var root = Path.Combine(parent, "OwnedRoot");
        var otherRoot = Path.Combine(parent, "OtherRoot");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(otherRoot);

        using var activated = new ManualResetEventSlim();
        Assert.True(SingleInstanceLease.TryAcquire(root, out var lease));
        using (lease)
        {
            lease!.RegisterActivationHandler(activated.Set);

            var rejected = await ClaimInChildAsync(root);
            Assert.Contains("LEASE-REJECTED", rejected, StringComparison.Ordinal);
            Assert.True(activated.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            var otherClaimed = await ClaimInChildAsync(otherRoot);
            Assert.Contains("LEASE-CLAIMED", otherClaimed, StringComparison.Ordinal);

            if (!OperatingSystem.IsWindows())
            {
                var alias = Path.Combine(parent, "alias-root");
                Directory.CreateSymbolicLink(alias, root);
                try
                {
                    activated.Reset();
                    var aliasRejected = await ClaimInChildAsync(alias, disableManagedLocking: true);
                    Assert.Contains("LEASE-REJECTED", aliasRejected, StringComparison.Ordinal);
                    Assert.True(activated.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
                }
                finally
                {
                    Directory.Delete(alias);
                }

                var caseAlias = Path.Combine(parent, "ownedroot");
                if (Directory.Exists(caseAlias))
                {
                    Assert.False(SingleInstanceLease.TryAcquire(caseAlias, out var caseDuplicate));
                    Assert.Null(caseDuplicate);
                }
            }
            else
            {
                Assert.False(SingleInstanceLease.TryAcquire(root.ToLowerInvariant(), out var caseDuplicate));
                Assert.Null(caseDuplicate);
            }
        }

        // After disposing the owner, a child process can claim the root cleanly.
        var reclaimed = await ClaimInChildAsync(root);
        Assert.Contains("LEASE-CLAIMED", reclaimed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnsupportedNativeLocking_ThrowsIOExceptionAndLeavesRootUnclaimed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = CreateRoot("unsupported-flock");
        Assert.Throws<IOException>(() =>
            SingleInstanceLease.TryAcquire(root, out _, logger: null, lockUnix: _ => 45));

        var claimed = await ClaimInChildAsync(root);
        Assert.Contains("LEASE-CLAIMED", claimed, StringComparison.Ordinal);
    }

    [Fact]
    public void Dispose_IsIdempotentAndClampsZeroOrNegativeDrainTimeouts()
    {
        var root = CreateRoot("dispose-timeouts");
        Assert.True(SingleInstanceLease.TryAcquire(root, out var lease));
        lease!.RegisterActivationHandler(() => { });

        lease.Dispose(TimeSpan.FromMilliseconds(-5));
        lease.Dispose(TimeSpan.Zero);
        lease.Dispose();

        Assert.True(SingleInstanceLease.TryAcquire(root, out var successor));
        successor!.Dispose(TimeSpan.Zero);
    }

    [Fact]
    public void TryAcquire_NotifyTimeoutLogsWarningWhenEndpointUnreachable()
    {
        var root = CreateRoot("unreachable-endpoint");
        var logOutput = new StringWriter();
        using var sink = new TextWriterLogSink(logOutput);
        using var logger = new SessionLogger(new SessionLoggerOptions { Sink = sink });

        Assert.True(SingleInstanceLease.TryAcquire(root, out var lease));
        try
        {
            // Point endpoint to a closed port so notification times out quickly.
            File.WriteAllText(Path.Combine(root, "instance.endpoint"), "1");
            Assert.False(SingleInstanceLease.TryAcquire(
                root,
                out var duplicate,
                logger,
                lockUnix: null,
                notifyTimeout: TimeSpan.FromMilliseconds(80)));
            Assert.Null(duplicate);
            logger.Flush(TimeSpan.FromSeconds(2));
            Assert.Contains("instance.notify_timeout", logOutput.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            lease!.Dispose();
        }
    }

    private static async Task<TcpClient> ConnectActivationClientAsync(string root)
    {
        var port = int.Parse(
            File.ReadAllText(Path.Combine(root, "instance.endpoint")).Trim(),
            CultureInfo.InvariantCulture);
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<string> ClaimInChildAsync(string root, bool disableManagedLocking = false)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(typeof(SingleInstanceLeaseTests).Assembly.Location);
        start.ArgumentList.Add("--lease-claim-harness");
        start.ArgumentList.Add(root);
        start.Environment["DOTNET_SYSTEM_IO_DISABLEFILELOCKING"] = disableManagedLocking ? "1" : "0";

        using var process = Process.Start(start)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        try
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            var stderr = await stderrTask;
            Assert.True(process.ExitCode == 0, stderr);
            return await stdoutTask;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }
}
