namespace AppKit.Avalonia.Platform;

/// <summary>
/// Aligns macOS AppKit's in-process language (<c>AppleLanguages</c>) via the volatile
/// <c>NSArgumentDomain</c> so system-injected menu items (Services, Emoji &amp; Symbols,
/// Start Dictation) and native pickers match the app's resolved language without writing
/// to the user's persistent <c>NSUserDefaults</c>.
/// </summary>
public static class AppKitLanguageAlign
{
    /// <summary>
    /// Sets <c>AppleLanguages</c> in <c>NSArgumentDomain</c> on macOS; no-op on other platforms.
    /// Must be called before Avalonia initializes <c>NSApplication</c>.
    /// </summary>
    public static void AlignAppKit(string languageTag)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(languageTag))
        {
            return;
        }

        try
        {
            var userDefaultsClass = ObjC.Class("NSUserDefaults");
            if (userDefaultsClass == IntPtr.Zero)
            {
                return;
            }

            var pool = ObjC.AutoreleasePoolPush();
            try
            {
                using var nsTag = new ObjC.OwnedObject(ObjC.NSString(languageTag));
                using var nsAppleLanguages = new ObjC.OwnedObject(ObjC.NSString("AppleLanguages"));
                using var nsArgumentDomain = new ObjC.OwnedObject(ObjC.NSString("NSArgumentDomain"));

                var languages = ObjC.Send(ObjC.Class("NSArray"), "arrayWithObject:", nsTag.Pointer);
                var domain = ObjC.Send(
                    ObjC.Class("NSDictionary"),
                    "dictionaryWithObject:forKey:",
                    languages,
                    nsAppleLanguages.Pointer);
                var defaults = ObjC.Send(userDefaultsClass, "standardUserDefaults");
                ObjC.Send(defaults, "setVolatileDomain:forName:", domain, nsArgumentDomain.Pointer);
            }
            finally
            {
                ObjC.AutoreleasePoolPop(pool);
            }
        }
        catch
        {
            // Non-fatal: only affects AppKit-contributed menu items and native pickers.
        }
    }
}
