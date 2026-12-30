using AppKit.Core.Logging;

namespace AppKit.Avalonia.Platform;

/// <summary>
/// Aligns macOS AppKit's in-process language (<c>AppleLanguages</c>) via the volatile
/// <c>NSArgumentDomain</c> so system-injected menu items (Services, Emoji &amp; Symbols,
/// Start Dictation) and native pickers match the app's resolved language without writing
/// to the user's persistent <c>NSUserDefaults</c> and without clobbering existing launch arguments.
/// </summary>
public static class AppKitLanguageAlign
{
    /// <summary>
    /// Merges <c>AppleLanguages</c> into <c>NSArgumentDomain</c> on macOS; no-op on other platforms.
    /// Must be called before Avalonia initializes <c>NSApplication</c>.
    /// </summary>
    public static void AlignAppKit(string languageTag, IAppLogger? logger = null)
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

                var defaults = ObjC.Send(userDefaultsClass, "standardUserDefaults");
                var existing = ObjC.Send(defaults, "volatileDomainForName:", nsArgumentDomain.Pointer);
                var mutablePtr = existing != IntPtr.Zero
                    ? ObjC.Send(existing, "mutableCopy")
                    : ObjC.Send(ObjC.Send(ObjC.Class("NSMutableDictionary"), "alloc"), "init");
                using var mutableDomain = new ObjC.OwnedObject(mutablePtr);

                var languages = ObjC.Send(ObjC.Class("NSArray"), "arrayWithObject:", nsTag.Pointer);
                ObjC.Send(mutableDomain.Pointer, "setObject:forKey:", languages, nsAppleLanguages.Pointer);
                ObjC.Send(defaults, "setVolatileDomain:forName:", mutableDomain.Pointer, nsArgumentDomain.Pointer);
            }
            finally
            {
                ObjC.AutoreleasePoolPop(pool);
            }
        }
        catch (Exception ex)
        {
            // Non-fatal: only affects AppKit-contributed menu items and native pickers.
            logger?.Warn("platform.language_align_failed", "Could not align AppKit language.", new { languageTag }, ex);
        }
    }
}
