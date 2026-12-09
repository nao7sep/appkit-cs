using Avalonia.Controls;

namespace AppKit.Avalonia.Platform;

/// <summary>
/// Distinguishes OS shutdown/logoff/restart from an interactive user quit so dialogs and
/// unsaved-work prompts never block or veto OS session termination.
/// </summary>
public static class SessionEnd
{
    /// <summary>Four-character Apple Event attribute keyword <c>'why?'</c> (<c>keyAEQuitReason</c>).</summary>
    internal const uint QuitReasonKeyword = 0x7768793F;

    /// <summary>Returns true when <paramref name="reason"/> represents an OS session shutdown/restart.</summary>
    public static bool Is(WindowCloseReason reason) =>
        Is(reason, OperatingSystem.IsWindows(), MacQuitIsSessionEnd);

    internal static bool Is(WindowCloseReason reason, bool isWindows, Func<bool> macQuitIsSessionEnd) =>
        reason switch
        {
            WindowCloseReason.OSShutdown => true,
            WindowCloseReason.ApplicationShutdown => isWindows || macQuitIsSessionEnd(),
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
