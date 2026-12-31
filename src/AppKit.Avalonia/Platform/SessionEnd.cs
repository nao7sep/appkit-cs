using AppKit.Core.Logging;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AppKit.Avalonia.Platform;

/// <summary>
/// Distinguishes OS shutdown/logoff/restart from an interactive user quit so dialogs and
/// unsaved-work prompts never block or veto OS session termination, while still protecting
/// in-flight commits and unsaved drafts during normal app-initiated shutdown (<c>TryShutdown()</c>).
/// </summary>
public static class SessionEnd
{
    /// <summary>Four-character Apple Event attribute keyword <c>'why?'</c> (<c>keyAEQuitReason</c>).</summary>
    internal const uint QuitReasonKeyword = 0x7768793F;

    /// <summary>Returns true when <paramref name="e"/> represents an OS session shutdown/logoff/restart.</summary>
    public static bool Is(WindowClosingEventArgs e) =>
        Is(e.CloseReason, e.IsProgrammatic, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), MacQuitIsSessionEnd);

    internal static bool Is(
        WindowCloseReason reason,
        bool isProgrammatic,
        bool isWindows,
        bool isMacOS,
        Func<bool> macQuitIsSessionEnd) =>
        reason switch
        {
            WindowCloseReason.OSShutdown => true,
            // On Windows, Avalonia reports logoff (WM_QUERYENDSESSION) as non-programmatic
            // ApplicationShutdown while app-initiated TryShutdown() is programmatic.
            // On macOS, logout/shutdown arrives as ApplicationShutdown carrying the 'why?' attribute.
            WindowCloseReason.ApplicationShutdown =>
                (isWindows && !isProgrammatic) || (isMacOS && macQuitIsSessionEnd()),
            _ => false,
        };

    /// <summary>
    /// Pumps the UI dispatcher until <paramref name="work"/> completes during OS session termination,
    /// returning immediately when <paramref name="work"/> is already complete. Must be called on the
    /// UI thread with <paramref name="work"/> already bounded by the caller's exit deadline. Faults
    /// are observed and logged best-effort without rethrowing or delaying frame exit.
    /// </summary>
    public static void RunUntilDone(Task work, IAppLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (work.IsCompleted)
        {
            ObserveFault(work, logger);
            return;
        }

        try
        {
            var frame = new DispatcherFrame();
            _ = work.ContinueWith(
                completed =>
                {
                    // Exit PushFrame first so slow or synchronous diagnostic logging can never
                    // delay OS logout or shutdown after quit work has already settled.
                    Dispatcher.UIThread.Post(() => frame.Continue = false, DispatcherPriority.Send);
                    ObserveFault(completed, logger);
                },
                TaskScheduler.Default);
            Dispatcher.UIThread.PushFrame(frame);
        }
        catch (Exception ex)
        {
            LogBestEffort(logger, "session.end_wait_failed", "Could not wait for quit work as the session ended.", ex);
        }
    }

    private static void ObserveFault(Task task, IAppLogger? logger)
    {
        if (task.IsFaulted && task.Exception is { } ex)
        {
            LogBestEffort(logger, "session.end_work_failed", "Quit work failed as the session ended.", ex.Flatten());
        }
    }

    private static void LogBestEffort(IAppLogger? logger, string eventName, string message, Exception error)
    {
        if (logger is null)
        {
            return;
        }

        try
        {
            logger.Error(eventName, message, error: error);
        }
        catch
        {
            // Never let diagnostic logging failures escape into OS session termination.
        }
    }

    internal static bool QuitEventCarriesReason(IntPtr quitEvent)
    {
        if (!OperatingSystem.IsMacOS() || quitEvent == IntPtr.Zero)
        {
            return false;
        }

        // keyAEQuitReason ('why?') is an Apple Event attribute (not a parameter).
        return ObjC.SendWithCode(quitEvent, "attributeDescriptorForKeyword:", QuitReasonKeyword) != IntPtr.Zero;
    }

    private static bool MacQuitIsSessionEnd()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        try
        {
            var managerClass = ObjC.Class("NSAppleEventManager");
            if (managerClass == IntPtr.Zero)
            {
                return false;
            }

            var manager = ObjC.Send(managerClass, "sharedAppleEventManager");
            if (manager == IntPtr.Zero)
            {
                return false;
            }

            var currentEvent = ObjC.Send(manager, "currentAppleEvent");
            return QuitEventCarriesReason(currentEvent);
        }
        catch
        {
            return false;
        }
    }
}
