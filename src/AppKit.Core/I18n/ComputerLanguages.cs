using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AppKit.Core.I18n;

/// <summary>
/// Reads the operating system's ordered list of preferred UI languages
/// (<c>NSLocale.preferredLanguages</c> on macOS, <c>GetUserPreferredUILanguages</c> on Windows,
/// falling back to <see cref="CultureInfo.CurrentUICulture"/> / <see cref="CultureInfo.CurrentCulture"/>).
/// </summary>
public static class ComputerLanguages
{
    private const uint MuiLanguageName = 0x8;

    public static IReadOnlyList<string> Read()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var mac = MacPreferred();
                if (mac.Count > 0)
                {
                    return mac;
                }
            }
            else if (OperatingSystem.IsWindows())
            {
                var win = WindowsPreferred();
                if (win.Count > 0)
                {
                    return win;
                }
            }
        }
        catch
        {
            // Fall through to .NET culture fallback when native OS queries are unavailable.
        }

        var fallback = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(CultureInfo.CurrentUICulture.Name))
        {
            fallback.Add(CultureInfo.CurrentUICulture.Name);
        }

        if (!string.IsNullOrWhiteSpace(CultureInfo.CurrentCulture.Name) &&
            !fallback.Contains(CultureInfo.CurrentCulture.Name, StringComparer.OrdinalIgnoreCase))
        {
            fallback.Add(CultureInfo.CurrentCulture.Name);
        }

        return fallback;
    }

    internal static IReadOnlyList<string> ParseMultiString(ReadOnlySpan<char> buffer)
    {
        var result = new List<string>();
        var start = 0;

        for (var i = 0; i < buffer.Length; i++)
        {
            if (buffer[i] != '\0')
            {
                continue;
            }

            if (i == start)
            {
                break;
            }

            result.Add(buffer[start..i].ToString());
            start = i + 1;
        }

        return result;
    }

    [SupportedOSPlatform("macos")]
    private static IReadOnlyList<string> MacPreferred()
    {
        var localeClass = objc_getClass("NSLocale");
        if (localeClass == IntPtr.Zero)
        {
            return [];
        }

        var preferredSel = sel_registerName("preferredLanguages");
        var countSel = sel_registerName("count");
        var objectAtIndexSel = sel_registerName("objectAtIndex:");
        var utf8Sel = sel_registerName("UTF8String");

        var array = objc_msgSend(localeClass, preferredSel);
        if (array == IntPtr.Zero)
        {
            return [];
        }

        var count = objc_msgSend_ulong(array, countSel);
        if (count == 0)
        {
            return [];
        }

        var result = new List<string>((int)Math.Min(count, 64));
        for (ulong i = 0; i < count && i < 64; i++)
        {
            var nsString = objc_msgSend_index(array, objectAtIndexSel, i);
            if (nsString == IntPtr.Zero)
            {
                continue;
            }

            var utf8 = objc_msgSend(nsString, utf8Sel);
            var text = Marshal.PtrToStringUTF8(utf8);
            if (!string.IsNullOrWhiteSpace(text))
            {
                result.Add(text);
            }
        }

        return result;
    }

    [SupportedOSPlatform("windows")]
    internal static IReadOnlyList<string> WindowsPreferred()
    {
        uint numLanguages = 0;
        uint bufferSize = 0;
        if (!GetUserPreferredUILanguages(MuiLanguageName, out numLanguages, null, ref bufferSize) ||
            bufferSize == 0)
        {
            return [];
        }

        var buffer = new char[bufferSize];
        if (!GetUserPreferredUILanguages(MuiLanguageName, out numLanguages, buffer, ref bufferSize))
        {
            return [];
        }

        return ParseMultiString(buffer);
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass", CharSet = CharSet.Ansi)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName", CharSet = CharSet.Ansi)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern ulong objc_msgSend_ulong(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend_index(IntPtr receiver, IntPtr selector, ulong index);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserPreferredUILanguages(
        uint dwFlags,
        out uint pulNumLanguages,
        char[]? pwszLanguagesBuffer,
        ref uint pcchLanguagesBuffer);
}
