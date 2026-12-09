using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AppKit.Core.Logging;
using Avalonia.Threading;

namespace AppKit.Avalonia.Platform;

/// <summary>
/// Prevents macOS startup crashes when all displays are asleep: Avalonia's
/// <c>AvaloniaNativeRenderTimer</c> calls <c>CVDisplayLinkCreateWithActiveCGDisplays</c> on
/// the first <c>Window.Show()</c>, which throws when no active display is awake.
/// Probes CoreVideo first and, if displays are asleep, defers showing the window until
/// CoreGraphics reconfiguration or <c>NSWorkspace</c> wake notifications fire.
/// </summary>
public static class MacDisplayWake
{
    private const string CoreVideo = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DisplayReconfigCallback(uint display, uint flags, IntPtr userInfo);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NotificationCallback(IntPtr self, IntPtr selector, IntPtr notification);

    private static readonly Lock s_wakeGate = new();
    private static readonly List<Action> s_wakeListeners = [];
    private static DisplayReconfigCallback? s_reconfigCallback;
    private static NotificationCallback? s_notificationCallback;
    private static IntPtr s_observerClass;

    /// <summary>
    /// Probes whether macOS can create a <c>CVDisplayLink</c> for active displays right now.
    /// Always returns <c>true</c> on non-macOS platforms.
    /// </summary>
    public static bool CanStartRenderTimer()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return true;
        }

        try
        {
            var result = CVDisplayLinkCreateWithActiveCGDisplays(out var link);
            if (result == 0 && link != IntPtr.Zero)
            {
                CVDisplayLinkRelease(link);
                return true;
            }

            return false;
        }
        catch
        {
            // Never block unusual test hosts if CoreVideo cannot be invoked.
            return true;
        }
    }

    /// <summary>
    /// Runs <paramref name="showWindow"/> immediately if displays are awake; otherwise defers it
    /// until the next macOS display wake signal (posting back to the Avalonia UI thread).
    /// </summary>
    public static PendingDisplayWake ShowWhenReady(
        Action showWindow,
        IAppLogger? logger = null,
        Func<bool>? isDisplayReady = null,
        Func<Action, IDisposable>? subscribeWake = null,
        Action<Action>? postToUi = null)
    {
        ArgumentNullException.ThrowIfNull(showWindow);

        var checkReady = isDisplayReady ?? CanStartRenderTimer;
        if (checkReady())
        {
            showWindow();
            return PendingDisplayWake.Completed;
        }

        logger?.Info("app.display_asleep", "Deferring initial window show until macOS displays wake.");

        var post = postToUi ?? (action => Dispatcher.UIThread.Post(action));
        var pending = new PendingDisplayWake(showWindow, checkReady, logger);
        var subscribe = subscribeWake ?? SubscribeMacWakeSignals;
        var subscription = subscribe(() => post(pending.TryComplete));
        pending.Attach(subscription);

        // Close the race window if displays woke between the initial probe and observer registration.
        post(pending.TryComplete);
        return pending;
    }

    /// <summary>Represents a deferred initial window presentation waiting for display wake.</summary>
    public sealed class PendingDisplayWake : IDisposable
    {
        public static PendingDisplayWake Completed { get; } = new();

        private readonly Action? _showWindow;
        private readonly Func<bool>? _checkReady;
        private readonly IAppLogger? _logger;
        private IDisposable? _subscription;
        private int _completed;

        private PendingDisplayWake()
        {
            _completed = 1;
        }

        internal PendingDisplayWake(Action showWindow, Func<bool> checkReady, IAppLogger? logger)
        {
            _showWindow = showWindow;
            _checkReady = checkReady;
            _logger = logger;
        }

        public bool IsCompleted => Volatile.Read(ref _completed) != 0;

        internal void Attach(IDisposable subscription)
        {
            if (IsCompleted)
            {
                subscription.Dispose();
                return;
            }

            var prior = Interlocked.Exchange(ref _subscription, subscription);
            prior?.Dispose();

            if (IsCompleted)
            {
                Interlocked.Exchange(ref _subscription, null)?.Dispose();
            }
        }

        /// <summary>Re-checks display readiness and runs the deferred window show once ready.</summary>
        public void TryComplete()
        {
            if (IsCompleted)
            {
                return;
            }

            if (_checkReady is not null && !_checkReady())
            {
                return;
            }

            if (Interlocked.Exchange(ref _completed, 1) != 0)
            {
                return;
            }

            Interlocked.Exchange(ref _subscription, null)?.Dispose();
            _logger?.Info("app.display_woke", "Display is ready; presenting deferred initial window.");
            _showWindow?.Invoke();
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _completed, 1);
            Interlocked.Exchange(ref _subscription, null)?.Dispose();
        }
    }

    private static IDisposable SubscribeMacWakeSignals(Action onWake)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return EmptyDisposable.Instance;
        }

        return new MacWakeSubscription(onWake);
    }

    [SupportedOSPlatform("macos")]
    private sealed class MacWakeSubscription : IDisposable
    {
        private readonly Action _onWake;
        private IntPtr _observer;
        private int _disposed;

        public MacWakeSubscription(Action onWake)
        {
            _onWake = onWake;
            lock (s_wakeGate)
            {
                s_wakeListeners.Add(onWake);
                if (s_reconfigCallback is null)
                {
                    s_reconfigCallback = OnDisplayReconfiguration;
                    CGDisplayRegisterReconfigurationCallback(s_reconfigCallback, IntPtr.Zero);
                }
            }

            try
            {
                var pool = ObjC.AutoreleasePoolPush();
                try
                {
                    IntPtr observerClass;
                    lock (s_wakeGate)
                    {
                        if (s_observerClass == IntPtr.Zero)
                        {
                            s_notificationCallback = OnWorkspaceWakeNotification;
                            s_observerClass = ObjC.DefineClass("AppKitDisplayWakeObserver", "NSObject", cls =>
                            {
                                ObjC.AddMethod(cls, "onDisplayWake:", s_notificationCallback, ObjC.ActionMethodTypes);
                            });
                        }

                        observerClass = s_observerClass;
                    }

                    _observer = ObjC.Send(ObjC.Send(observerClass, "alloc"), "init");
                    var workspace = ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace");
                    var center = ObjC.Send(workspace, "notificationCenter");
                    if (center != IntPtr.Zero && _observer != IntPtr.Zero)
                    {
                        using var screensWake = new ObjC.OwnedObject(ObjC.NSString("NSWorkspaceScreensDidWakeNotification"));
                        using var systemWake = new ObjC.OwnedObject(ObjC.NSString("NSWorkspaceDidWakeNotification"));
                        var sel = ObjC.Sel("onDisplayWake:");
                        ObjC.Send(center, "addObserver:selector:name:object:", _observer, sel, screensWake.Pointer, IntPtr.Zero);
                        ObjC.Send(center, "addObserver:selector:name:object:", _observer, sel, systemWake.Pointer, IntPtr.Zero);
                    }
                }
                finally
                {
                    ObjC.AutoreleasePoolPop(pool);
                }
            }
            catch
            {
                // CoreGraphics reconfiguration callback remains registered even if NSWorkspace setup fails.
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            lock (s_wakeGate)
            {
                s_wakeListeners.Remove(_onWake);
                if (s_wakeListeners.Count == 0 && s_reconfigCallback is not null)
                {
                    CGDisplayRemoveReconfigurationCallback(s_reconfigCallback, IntPtr.Zero);
                    s_reconfigCallback = null;
                }
            }

            var observer = Interlocked.Exchange(ref _observer, IntPtr.Zero);
            if (observer != IntPtr.Zero)
            {
                try
                {
                    var workspace = ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace");
                    var center = ObjC.Send(workspace, "notificationCenter");
                    if (center != IntPtr.Zero)
                    {
                        ObjC.Send(center, "removeObserver:", observer);
                    }

                    ObjC.Send(observer, "release");
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }
        }

        private static void OnDisplayReconfiguration(uint display, uint flags, IntPtr userInfo) =>
            NotifyListeners();

        private static void OnWorkspaceWakeNotification(IntPtr self, IntPtr selector, IntPtr notification) =>
            NotifyListeners();

        private static void NotifyListeners()
        {
            Action[] snapshot;
            lock (s_wakeGate)
            {
                snapshot = s_wakeListeners.ToArray();
            }

            foreach (var listener in snapshot)
            {
                try
                {
                    listener();
                }
                catch
                {
                    // Isolate individual listener exceptions.
                }
            }
        }
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static EmptyDisposable Instance { get; } = new();
        public void Dispose() { }
    }

    [DllImport(CoreVideo)]
    private static extern int CVDisplayLinkCreateWithActiveCGDisplays(out IntPtr displayLink);

    [DllImport(CoreVideo)]
    private static extern void CVDisplayLinkRelease(IntPtr displayLink);

    [DllImport(CoreGraphics)]
    private static extern int CGDisplayRegisterReconfigurationCallback(DisplayReconfigCallback callback, IntPtr userInfo);

    [DllImport(CoreGraphics)]
    private static extern int CGDisplayRemoveReconfigurationCallback(DisplayReconfigCallback callback, IntPtr userInfo);
}
