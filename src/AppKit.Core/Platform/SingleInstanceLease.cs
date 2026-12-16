using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using AppKit.Core.Logging;
using AppKit.Core.Storage;

namespace AppKit.Core.Platform;

/// <summary>
/// Owns one application storage root via an OS kernel file lock (<c>instance.lock</c>) and
/// activates the running owner over a root-scoped loopback endpoint (<c>instance.endpoint</c>)
/// when a second instance launches against the same root (across aliases, symlinks, and platforms).
/// </summary>
public sealed class SingleInstanceLease : IDisposable
{
    private const string LeaseFileName = "instance.lock";
    private const string EndpointFileName = "instance.endpoint";
    private const int LockExclusive = 2;
    private const int LockNonBlocking = 4;
    private const int UnixInterrupted = 4;
    private static readonly TimeSpan DefaultNotifyTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ActivationReadTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DefaultDisposeTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(20);
    private static readonly byte[] ActivationFrame = "activate"u8.ToArray();

    private static SingleInstanceLease? s_current;

    private readonly Lock _gate = new();
    private readonly TcpListener _listener;
    private readonly string _endpointPath;
    private readonly CancellationTokenSource _stopping = new();
    private readonly IAppLogger? _logger;
    private FileStream? _ownership;
    private Thread? _listenerThread;
    private Action? _activate;
    private bool _disposed;

    private SingleInstanceLease(FileStream ownership, TcpListener listener, string endpointPath, IAppLogger? logger)
    {
        _ownership = ownership;
        _listener = listener;
        _endpointPath = endpointPath;
        _logger = logger;
    }

    /// <summary>
    /// Claims <paramref name="root"/> for this process, or asks the existing owner to activate
    /// its window and returns <c>false</c>. Callers must ensure <paramref name="root"/> exists first
    /// (for example via <see cref="Storage.StorageRoot.EnsureCreated"/>); a missing root throws
    /// <see cref="DirectoryNotFoundException"/> rather than silently creating directories.
    /// </summary>
    public static bool TryAcquire(string root, out SingleInstanceLease? lease, IAppLogger? logger = null) =>
        TryAcquire(root, out lease, logger, lockUnix: null, notifyTimeout: DefaultNotifyTimeout);

    internal static bool TryAcquire(
        string root,
        out SingleInstanceLease? lease,
        IAppLogger? logger,
        Func<FileStream, int>? lockUnix,
        TimeSpan? notifyTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        var effectiveTimeout = notifyTimeout ?? DefaultNotifyTimeout;
        var leasePath = Path.Combine(root, LeaseFileName);
        var endpointPath = Path.Combine(root, EndpointFileName);

        var started = Stopwatch.GetTimestamp();
        FileStream? ownership = null;
        while (!TryOpenOwnership(root, leasePath, lockUnix, out ownership))
        {
            var remaining = effectiveTimeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                logger?.Warn("instance.notify_timeout", "Could not reach running instance to activate its window.", new { endpointPath });
                lease = null;
                return false;
            }

            if (TryNotifyPrimaryOnce(endpointPath, remaining))
            {
                lease = null;
                return false;
            }

            remaining = effectiveTimeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                logger?.Warn("instance.notify_timeout", "Could not reach running instance to activate its window.", new { endpointPath });
                lease = null;
                return false;
            }

            Thread.Sleep(remaining < RetryDelay ? remaining : RetryDelay);
        }

        TcpListener? listener = null;
        try
        {
            // Start listening before publishing the endpoint so early second launches wait in the
            // TCP backlog until RegisterActivationHandler / RegisterOwnerActivationHandler runs.
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            PublishEndpoint(endpointPath, port);

            lease = new SingleInstanceLease(ownership!, listener, endpointPath, logger);
            Interlocked.CompareExchange(ref s_current, lease, null);
            return true;
        }
        catch
        {
            listener?.Stop();
            ownership!.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Registers the window activation callback on the current process lease (no-op if no lease
    /// is held or a handler was already registered). <paramref name="handler"/> is invoked on a
    /// background listener thread; UI callers should dispatch to the UI thread (for example via
    /// <c>Dispatcher.UIThread.Post</c>).
    /// </summary>
    public static void RegisterOwnerActivationHandler(Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Volatile.Read(ref s_current)?.RegisterActivationHandler(handler);
    }

    /// <summary>
    /// Starts listening for second-launch activation requests and invokes <paramref name="handler"/>
    /// on a background listener thread whenever another instance contacts this lease (UI callers
    /// should dispatch to the UI thread, for example via <c>Dispatcher.UIThread.Post</c>).
    /// Idempotent after the first call.
    /// </summary>
    public void RegisterActivationHandler(Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_gate)
        {
            if (_disposed || _listenerThread is not null)
            {
                return;
            }

            _activate = handler;
            _listenerThread = new Thread(ListenForActivation)
            {
                IsBackground = true,
                Name = "AppKit.SingleInstanceActivation",
            };
            _listenerThread.Start();
        }
    }

    /// <summary>Releases the lease and waits up to 2 seconds for the activation listener to stop.</summary>
    public void Dispose() => Dispose(DefaultDisposeTimeout);

    /// <summary>
    /// Releases the lease, waiting at most <paramref name="drainTimeout"/> for any in-flight
    /// activation connection to finish so OS session-end deadlines are respected.
    /// </summary>
    public void Dispose(TimeSpan drainTimeout)
    {
        FileStream? ownership;
        Thread? listenerThread;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ownership = _ownership;
            _ownership = null;
            listenerThread = _listenerThread;
            _listenerThread = null;
        }

        Interlocked.CompareExchange(ref s_current, null, this);

        var joined = listenerThread is null;
        try
        {
            _stopping.Cancel();
            _listener.Stop();
            if (listenerThread is not null && Thread.CurrentThread != listenerThread)
            {
                var clamped = drainTimeout < TimeSpan.Zero && drainTimeout != Timeout.InfiniteTimeSpan
                    ? TimeSpan.Zero
                    : drainTimeout;
                joined = listenerThread.Join(clamped);
            }
        }
        finally
        {
            if (ownership is not null)
            {
                TryDeleteEndpoint(_endpointPath);
                ownership.Dispose();
            }

            if (joined)
            {
                _stopping.Dispose();
            }
        }
    }

    private static bool TryOpenOwnership(
        string root,
        string leasePath,
        Func<FileStream, int>? lockUnix,
        out FileStream? ownership)
    {
        FileStream stream;
        try
        {
            // Keep instance.lock stable on disk and never unlink it: aliases, symlinks, and
            // concurrent openers must contend on the exact same inode / file handle.
            var options = new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            stream = new FileStream(leasePath, options);
        }
        catch (IOException error) when (IsSharingConflict(error))
        {
            ownership = null;
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            try
            {
                // Verify native kernel flock directly so disabled managed file locking cannot admit
                // two competing writers on the same storage root or directory alias.
                var lockingError = (lockUnix ?? LockUnix)(stream);
                if (lockingError != 0)
                {
                    stream.Dispose();
                    if (IsWouldBlock(lockingError))
                    {
                        ownership = null;
                        return false;
                    }

                    throw new IOException(
                        $"Could not reserve storage root '{root}'.",
                        new Win32Exception(lockingError));
                }
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        ownership = stream;
        return true;
    }

    private static bool IsSharingConflict(IOException error) => OperatingSystem.IsWindows()
        ? error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
        : IsWouldBlock(error.HResult);

    private static bool IsWouldBlock(int error) =>
        error == (OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD() ? 35 : 11);

    private static int LockUnix(FileStream ownership)
    {
        var added = false;
        try
        {
            ownership.SafeFileHandle.DangerousAddRef(ref added);
            var fd = checked((int)ownership.SafeFileHandle.DangerousGetHandle());
            while (Flock(fd, LockExclusive | LockNonBlocking) != 0)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error != UnixInterrupted)
                {
                    return error;
                }
            }

            return 0;
        }
        finally
        {
            if (added)
            {
                ownership.SafeFileHandle.DangerousRelease();
            }
        }
    }

    [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    private static extern int Flock(int descriptor, int operation);

    private static void PublishEndpoint(string endpointPath, int port)
    {
        var bytes = Encoding.ASCII.GetBytes(port.ToString(CultureInfo.InvariantCulture));
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                AtomicFile.WriteAllBytes(endpointPath, bytes, flushToDisk: true, skipIfUnchanged: false);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Stopwatch.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(500))
                {
                    throw;
                }

                Thread.Sleep(20);
            }
        }
    }

    private static void TryDeleteEndpoint(string endpointPath)
    {
        try
        {
            File.Delete(endpointPath);
        }
        catch
        {
            // Best-effort cleanup while instance.lock is still held.
        }
    }

    private static bool TryNotifyPrimaryOnce(string endpointPath, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
        {
            return false;
        }

        try
        {
            string text;
            using (var file = new FileStream(
                       endpointPath,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file, Encoding.ASCII))
            {
                text = reader.ReadToEnd().Trim();
            }

            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) &&
                port is > 0 and <= 65535)
            {
                using var client = new TcpClient();
                using var cts = new CancellationTokenSource(timeout);
                client.ConnectAsync(IPAddress.Loopback, port, cts.Token).AsTask().GetAwaiter().GetResult();
                client.GetStream().WriteAsync(ActivationFrame.AsMemory(), cts.Token).AsTask().GetAwaiter().GetResult();
                return true;
            }
        }
        catch (OperationCanceledException)
        {
            // Remaining notification budget expired while connecting or writing.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Owner may still be creating, replacing, or removing the endpoint file; retry briefly.
        }
        catch (SocketException)
        {
            // Stale endpoint from an earlier run or owner still binding/shutting down; retry briefly.
        }

        return false;
    }

    private void ListenForActivation()
    {
        var stopping = _stopping.Token;
        var failures = 0;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                using var client = _listener.AcceptTcpClient();
                if (failures > 0)
                {
                    _logger?.Info("instance.listener_recovered", "Activation listener recovered.", new { failures });
                    failures = 0;
                }

                if (ReadsActivationFrame(client.GetStream(), stopping))
                {
                    try
                    {
                        _activate?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warn("instance.activate_failed", "Activation handler threw an exception.", error: ex);
                    }
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException && stopping.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                // Single client failed to send a complete frame within ActivationReadTimeout.
            }
            catch (IOException)
            {
                // Client disconnected mid-frame or timed out; keep accepting legitimate launches.
            }
            catch (SocketException ex)
            {
                // Transient loopback error: warn once and back off exponentially up to 5 seconds.
                if (failures++ == 0)
                {
                    _logger?.Warn("instance.listener_retry", "Activation listener failed to accept a connection; retrying.", error: ex);
                }

                var backoffMs = Math.Min(100 << Math.Min(failures - 1, 6), 5000);
                stopping.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(backoffMs));
            }
        }
    }

    private static bool ReadsActivationFrame(NetworkStream stream, CancellationToken stopping)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        deadline.CancelAfter(ActivationReadTimeout);
        var buffer = new byte[ActivationFrame.Length];
        // Read the exact fixed-size frame without waiting for peer EOF or buffering unbounded bytes.
        stream.ReadExactlyAsync(buffer, deadline.Token).AsTask().GetAwaiter().GetResult();
        return buffer.AsSpan().SequenceEqual(ActivationFrame);
    }
}
