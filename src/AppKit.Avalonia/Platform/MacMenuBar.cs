using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AppKit.Core.I18n;
using AppKit.Core.Logging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AppKit.Avalonia.Platform;

/// <summary>Localized label provider for <see cref="MacMenuBar"/>.</summary>
public sealed record MacMenuBarLabels
{
    public Func<string, string> About { get; init; } = app => $"About {app}";
    public Func<string> Settings { get; init; } = () => "Settings…";
    public Func<string> Services { get; init; } = () => "Services";
    public Func<string, string> Hide { get; init; } = app => $"Hide {app}";
    public Func<string> HideOthers { get; init; } = () => "Hide Others";
    public Func<string> ShowAll { get; init; } = () => "Show All";
    public Func<string, string> Quit { get; init; } = app => $"Quit {app}";

    public Func<string> Edit { get; init; } = () => "Edit";
    public Func<string> Undo { get; init; } = () => "Undo";
    public Func<string> Redo { get; init; } = () => "Redo";
    public Func<string> Cut { get; init; } = () => "Cut";
    public Func<string> Copy { get; init; } = () => "Copy";
    public Func<string> Paste { get; init; } = () => "Paste";
    public Func<string> SelectAll { get; init; } = () => "Select All";

    public Func<string> Window { get; init; } = () => "Window";
    public Func<string> CloseWindow { get; init; } = () => "Close Window";
    public Func<string> Minimize { get; init; } = () => "Minimize";
    public Func<string> Zoom { get; init; } = () => "Zoom";
    public Func<string> BringAllToFront { get; init; } = () => "Bring All to Front";
}

/// <summary>Configuration for <see cref="MacMenuBar.Install"/>.</summary>
public sealed record MacMenuBarOptions
{
    public required string AppName { get; init; }
    public Action? ShowAbout { get; init; }
    public Action? ShowSettings { get; init; }
    public Action? Quit { get; init; }
    public Func<bool>? CanShowAppDialogs { get; init; }
    public bool IncludeCloseWindowItem { get; init; } = true;
    public Func<InputElement, string, Action?>? CustomEditHandler { get; init; }
    public MacMenuBarLabels Labels { get; init; } = new();
    public IAppLogger? Logger { get; init; }
}

/// <summary>
/// Builds and maintains the macOS application menu bar (App, Edit, Window) directly through
/// AppKit so Avalonia's <c>NativeMenu</c> never scrambles menu order across dialog focus changes.
/// Routes Cmd edit shortcuts back to Avalonia <c>AvnView</c> while handling mouse-clicked Edit
/// menu items against the focused <see cref="TextBox"/>, <see cref="SelectableTextBlock"/>, or
/// app-provided <see cref="MacMenuBarOptions.CustomEditHandler"/>.
/// </summary>
public static class MacMenuBar
{
    [Flags]
    internal enum Modifiers : ulong
    {
        None = 0,
        Shift = 1UL << 17,
        Option = 1UL << 19,
        Command = 1UL << 20,
    }

    internal enum EditRoute
    {
        None,
        Forward,
        EditField,
    }

    internal sealed record MenuItemSpec(
        string Title,
        string? Action,
        string Key = "",
        Modifiers Modifiers = Modifiers.None,
        bool TargetsApp = false,
        bool IsServicesSubmenu = false);

    internal sealed record MenuSectionSpec(string Title, IReadOnlyList<MenuItemSpec?> Items);

    private static readonly string[] s_appActions = ["showAbout:", "showSettings:", "quit:"];
    private static readonly string[] s_editActions = ["undo:", "redo:", "cut:", "copy:", "paste:", "selectAll:"];

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ActionImp(IntPtr self, IntPtr selector, IntPtr sender);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ValidateImp(IntPtr self, IntPtr selector, IntPtr menuItem);

    // Keep delegates rooted for the lifetime of the process once registered with ObjC.
    private static ActionImp? s_appActionImp;
    private static ValidateImp? s_appValidateImp;
    private static ActionImp? s_editActionImp;
    private static ValidateImp? s_editValidateImp;

    private static MacMenuBarOptions? s_options;
    private static IntPtr s_actionTarget;
    private static bool s_editActionsTaught;

    public static bool Installed { get; private set; }

    /// <summary>Returns the required Avalonia macOS platform options disabling Avalonia's own <c>NativeMenu</c>.</summary>
    public static MacOSPlatformOptions PlatformOptions() => new() { DisableNativeMenus = true };

    /// <summary>Installs the macOS App/Edit/Window menu bar and subscribes to <see cref="Localizer.Changed"/>.</summary>
    public static void Install(MacMenuBarOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!OperatingSystem.IsMacOS() || Installed)
        {
            return;
        }

        s_options = options;
        try
        {
            InstallNative();
            Installed = true;
            Localizer.Changed += OnLanguageChanged;
        }
        catch (Exception ex)
        {
            options.Logger?.Warn("mac_menu.install_failed", "Could not install macOS menu bar.", error: ex);
        }
    }

    /// <summary>Computes the pure menu structure for <paramref name="options"/> (testable on all OSes).</summary>
    internal static IReadOnlyList<MenuSectionSpec> BuildLayout(MacMenuBarOptions options, bool includeEditKeys)
    {
        var labels = options.Labels;
        var appItems = new List<MenuItemSpec?>();

        if (options.ShowAbout is not null)
        {
            appItems.Add(new MenuItemSpec(labels.About(options.AppName), "showAbout:", TargetsApp: true));
            appItems.Add(null);
        }

        if (options.ShowSettings is not null)
        {
            appItems.Add(new MenuItemSpec(labels.Settings(), "showSettings:", ",", Modifiers.Command, TargetsApp: true));
            appItems.Add(null);
        }

        appItems.Add(new MenuItemSpec(labels.Services(), null, IsServicesSubmenu: true));
        appItems.Add(null);
        appItems.Add(new MenuItemSpec(labels.Hide(options.AppName), "hide:", "h", Modifiers.Command));
        appItems.Add(new MenuItemSpec(labels.HideOthers(), "hideOtherApplications:", "h", Modifiers.Command | Modifiers.Option));
        appItems.Add(new MenuItemSpec(labels.ShowAll(), "unhideAllApplications:"));
        appItems.Add(null);
        appItems.Add(new MenuItemSpec(labels.Quit(options.AppName), "quit:", "q", Modifiers.Command, TargetsApp: true));

        var editItems = new List<MenuItemSpec?>
        {
            new MenuItemSpec(labels.Undo(), "undo:", includeEditKeys ? "z" : "", includeEditKeys ? Modifiers.Command : Modifiers.None),
            new MenuItemSpec(labels.Redo(), "redo:", includeEditKeys ? "z" : "", includeEditKeys ? Modifiers.Command | Modifiers.Shift : Modifiers.None),
            null,
            new MenuItemSpec(labels.Cut(), "cut:", includeEditKeys ? "x" : "", includeEditKeys ? Modifiers.Command : Modifiers.None),
            new MenuItemSpec(labels.Copy(), "copy:", includeEditKeys ? "c" : "", includeEditKeys ? Modifiers.Command : Modifiers.None),
            new MenuItemSpec(labels.Paste(), "paste:", includeEditKeys ? "v" : "", includeEditKeys ? Modifiers.Command : Modifiers.None),
            new MenuItemSpec(labels.SelectAll(), "selectAll:", includeEditKeys ? "a" : "", includeEditKeys ? Modifiers.Command : Modifiers.None),
        };

        var windowItems = new List<MenuItemSpec?>();
        if (options.IncludeCloseWindowItem)
        {
            windowItems.Add(new MenuItemSpec(labels.CloseWindow(), "performClose:", "w", Modifiers.Command));
            windowItems.Add(null);
        }

        windowItems.Add(new MenuItemSpec(labels.Minimize(), "performMiniaturize:", "m", Modifiers.Command));
        windowItems.Add(new MenuItemSpec(labels.Zoom(), "performZoom:"));
        windowItems.Add(null);
        windowItems.Add(new MenuItemSpec(labels.BringAllToFront(), "arrangeInFront:"));

        return
        [
            new MenuSectionSpec(options.AppName, appItems),
            new MenuSectionSpec(labels.Edit(), editItems),
            new MenuSectionSpec(labels.Window(), windowItems),
        ];
    }

    /// <summary>Resolves an edit action against a focused Avalonia control (pure helper testable on all platforms).</summary>
    internal static Action? ResolveEditCommand(
        InputElement? target,
        string action,
        Func<InputElement, string, Action?>? customHandler = null)
    {
        if (target is null)
        {
            return null;
        }

        if (customHandler?.Invoke(target, action) is { } customAction)
        {
            return customAction;
        }

        if (target is SelectableTextBlock selectable)
        {
            return action == "copy:" && selectable.CanCopy ? selectable.Copy : null;
        }

        if (target is TextBox box)
        {
            return action switch
            {
                "undo:" when box.CanUndo => box.Undo,
                "redo:" when box.CanRedo => box.Redo,
                "cut:" when box.CanCut => box.Cut,
                "copy:" when box.CanCopy => box.Copy,
                "paste:" when box.CanPaste => box.Paste,
                "selectAll:" when !string.IsNullOrEmpty(box.Text) => box.SelectAll,
                _ => null,
            };
        }

        return null;
    }

    internal static EditRoute RouteEdit(bool isCommandKeyDownFromMenuItem, bool hasEditTarget) =>
        isCommandKeyDownFromMenuItem ? EditRoute.Forward
        : hasEditTarget ? EditRoute.EditField
        : EditRoute.None;

    [SupportedOSPlatform("macos")]
    private static void InstallNative()
    {
        s_appActionImp ??= OnAppAction;
        s_appValidateImp ??= ValidateAppItem;
        s_editActionImp ??= OnEditAction;
        s_editValidateImp ??= ValidateEditItem;

        var cls = ObjC.DefineClass("AppKitMenuActions", "NSObject", type =>
        {
            foreach (var action in s_appActions)
            {
                ObjC.AddMethod(type, action, s_appActionImp, ObjC.ActionMethodTypes);
            }

            ObjC.AddMethod(type, "validateMenuItem:", s_appValidateImp, ObjC.BoolMethodTypes);
        });

        s_actionTarget = ObjC.Send(ObjC.Send(cls, "alloc"), "init");

        var avnView = ObjC.Class("AvnView");
        if (CanTeachEditActions(avnView))
        {
            foreach (var action in s_editActions)
            {
                ObjC.AddMethod(avnView, action, s_editActionImp, ObjC.ActionMethodTypes);
            }

            ObjC.AddMethod(avnView, "validateMenuItem:", s_editValidateImp, ObjC.BoolMethodTypes);
            s_editActionsTaught = true;
        }

        ApplyBar();
    }

    [SupportedOSPlatform("macos")]
    private static bool CanTeachEditActions(IntPtr viewClass)
    {
        if (viewClass == IntPtr.Zero)
        {
            return false;
        }

        if (!ObjC.SendForBool(viewClass, "instancesRespondToSelector:", ObjC.Sel("keyDown:")))
        {
            return false;
        }

        foreach (var selector in s_editActions.Append("validateMenuItem:"))
        {
            if (ObjC.SendForBool(viewClass, "instancesRespondToSelector:", ObjC.Sel(selector)))
            {
                return false;
            }
        }

        return true;
    }

    [SupportedOSPlatform("macos")]
    private static void OnLanguageChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnLanguageChanged);
            return;
        }

        try
        {
            ApplyBar();
        }
        catch (Exception ex)
        {
            s_options?.Logger?.Warn("mac_menu.retranslate_failed", "Could not update macOS menu bar after language change.", error: ex);
        }
    }

    [SupportedOSPlatform("macos")]
    private static void ApplyBar()
    {
        if (s_options is null)
        {
            return;
        }

        var pool = ObjC.AutoreleasePoolPush();
        try
        {
            var app = ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication");
            if (app == IntPtr.Zero)
            {
                return;
            }

            var layout = BuildLayout(s_options, includeEditKeys: s_editActionsTaught);
            using var mainBar = CreateMenu(string.Empty);

            for (var i = 0; i < layout.Count; i++)
            {
                var section = layout[i];
                using var submenu = CreateMenu(section.Title);

                foreach (var item in section.Items)
                {
                    if (item is null)
                    {
                        ObjC.Send(submenu.Pointer, "addItem:", ObjC.Send(ObjC.Class("NSMenuItem"), "separatorItem"));
                        continue;
                    }

                    using var nativeItem = CreateMenuItem(item);
                    if (item.IsServicesSubmenu)
                    {
                        using var services = CreateMenu(item.Title);
                        ObjC.Send(nativeItem.Pointer, "setSubmenu:", services.Pointer);
                        ObjC.Send(app, "setServicesMenu:", services.Pointer);
                    }

                    ObjC.Send(submenu.Pointer, "addItem:", nativeItem.Pointer);
                }

                using var topItem = CreateMenuItem(new MenuItemSpec(section.Title, null));
                ObjC.Send(topItem.Pointer, "setSubmenu:", submenu.Pointer);
                ObjC.Send(mainBar.Pointer, "addItem:", topItem.Pointer);

                // Register the Window menu so macOS appends open windows automatically.
                if (i == layout.Count - 1)
                {
                    ObjC.Send(app, "setWindowsMenu:", submenu.Pointer);
                }
            }

            ObjC.Send(app, "setMainMenu:", mainBar.Pointer);
        }
        finally
        {
            ObjC.AutoreleasePoolPop(pool);
        }
    }

    [SupportedOSPlatform("macos")]
    private static ObjC.OwnedObject CreateMenu(string title)
    {
        using var nsTitle = new ObjC.OwnedObject(ObjC.NSString(title));
        var menu = ObjC.Send(ObjC.Send(ObjC.Class("NSMenu"), "alloc"), "initWithTitle:", nsTitle.Pointer);
        return new ObjC.OwnedObject(menu);
    }

    [SupportedOSPlatform("macos")]
    private static ObjC.OwnedObject CreateMenuItem(MenuItemSpec spec)
    {
        using var nsTitle = new ObjC.OwnedObject(ObjC.NSString(spec.Title));
        using var nsKey = new ObjC.OwnedObject(ObjC.NSString(spec.Key));
        var selector = spec.Action is null ? IntPtr.Zero : ObjC.Sel(spec.Action);
        var item = ObjC.Send(
            ObjC.Send(ObjC.Class("NSMenuItem"), "alloc"),
            "initWithTitle:action:keyEquivalent:",
            nsTitle.Pointer,
            selector,
            nsKey.Pointer);

        if (spec.Key.Length > 0)
        {
            ObjC.SendUInt(item, "setKeyEquivalentModifierMask:", (ulong)spec.Modifiers);
        }

        if (spec.TargetsApp && s_actionTarget != IntPtr.Zero)
        {
            ObjC.Send(item, "setTarget:", s_actionTarget);
        }

        return new ObjC.OwnedObject(item);
    }

    [SupportedOSPlatform("macos")]
    private static void OnAppAction(IntPtr self, IntPtr selector, IntPtr sender)
    {
        if (s_options is null)
        {
            return;
        }

        try
        {
            switch (ObjC.SelectorName(selector))
            {
                case "showAbout:":
                    if (s_options.CanShowAppDialogs?.Invoke() ?? true)
                    {
                        s_options.ShowAbout?.Invoke();
                    }

                    break;

                case "showSettings:":
                    if (s_options.CanShowAppDialogs?.Invoke() ?? true)
                    {
                        s_options.ShowSettings?.Invoke();
                    }

                    break;

                case "quit:":
                    if (s_options.Quit is not null)
                    {
                        s_options.Quit();
                    }
                    else
                    {
                        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.TryShutdown();
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            s_options.Logger?.Warn("mac_menu.action_failed", "Menu action threw an exception.", error: ex);
        }
    }

    [SupportedOSPlatform("macos")]
    private static byte ValidateAppItem(IntPtr self, IntPtr selector, IntPtr menuItem)
    {
        if (s_options is null || menuItem == IntPtr.Zero)
        {
            return 0;
        }

        try
        {
            var action = ObjC.SelectorName(ObjC.Send(menuItem, "action"));
            return action switch
            {
                "showAbout:" => (byte)(s_options.ShowAbout is not null && (s_options.CanShowAppDialogs?.Invoke() ?? true) ? 1 : 0),
                "showSettings:" => (byte)(s_options.ShowSettings is not null && (s_options.CanShowAppDialogs?.Invoke() ?? true) ? 1 : 0),
                "quit:" => 1,
                _ => 0,
            };
        }
        catch
        {
            return 0;
        }
    }

    [SupportedOSPlatform("macos")]
    private static void OnEditAction(IntPtr view, IntPtr selector, IntPtr sender)
    {
        try
        {
            var action = ObjC.SelectorName(selector);
            var shortcutEvent = CurrentCommandKeyDownEvent(sender);
            var command = ResolveEditCommand(FocusedElementOfView(view), action, s_options?.CustomEditHandler);
            var route = RouteEdit(shortcutEvent != IntPtr.Zero, command is not null);

            if (route == EditRoute.Forward)
            {
                ObjC.Send(view, "keyDown:", shortcutEvent);
            }
            else if (route == EditRoute.EditField)
            {
                command?.Invoke();
            }
        }
        catch (Exception ex)
        {
            s_options?.Logger?.Warn("mac_menu.edit_action_failed", "Edit menu action failed.", error: ex);
        }
    }

    [SupportedOSPlatform("macos")]
    private static byte ValidateEditItem(IntPtr view, IntPtr selector, IntPtr menuItem)
    {
        try
        {
            if (menuItem == IntPtr.Zero)
            {
                return 0;
            }

            var action = ObjC.SelectorName(ObjC.Send(menuItem, "action"));
            var isKeyShortcut = CurrentCommandKeyDownEvent(menuItem) != IntPtr.Zero;
            var command = ResolveEditCommand(FocusedElementOfView(view), action, s_options?.CustomEditHandler);
            return RouteEdit(isKeyShortcut, command is not null) != EditRoute.None ? (byte)1 : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [SupportedOSPlatform("macos")]
    private static IntPtr CurrentCommandKeyDownEvent(IntPtr sender)
    {
        if (sender == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        if (!ObjC.SendForBool(sender, "isKindOfClass:", ObjC.Class("NSMenuItem")))
        {
            return IntPtr.Zero;
        }

        var app = ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication");
        if (app == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var current = ObjC.Send(app, "currentEvent");
        if (current == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        // NSEventTypeKeyDown == 10.
        if (ObjC.SendForUInt(current, "type") != 10UL)
        {
            return IntPtr.Zero;
        }

        var flags = ObjC.SendForUInt(current, "modifierFlags");
        return (flags & (ulong)Modifiers.Command) != 0 ? current : IntPtr.Zero;
    }

    private static InputElement? FocusedElementOfView(IntPtr nsView)
    {
        if (nsView == IntPtr.Zero ||
            Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        foreach (var window in desktop.Windows)
        {
            if (window.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle handle &&
                handle.NSView == nsView)
            {
                return window.FocusManager?.GetFocusedElement() as InputElement;
            }
        }

        return null;
    }
}
