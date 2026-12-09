using Avalonia.Controls;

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

    /// <summary>Returns true when <paramref name="reason"/> represents an OS session shutdown/logoff/restart.</summary>
    public static bool Is(WindowCloseReason reason, bool isProgrammatic = false) =>
        Is(reason, isProgrammatic, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), MacQuitIsSessionEnd);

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
