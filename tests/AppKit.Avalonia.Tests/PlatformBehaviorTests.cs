using AppKit.Avalonia.Platform;
using AppKit.Core.I18n;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace AppKit.Avalonia.Tests;

public sealed class PlatformBehaviorTests
{
    [Fact]
    public void SessionEnd_DistinguishesOsShutdownFromInteractiveQuit()
    {
        // OS shutdown is always a session end on every platform.
        Assert.True(SessionEnd.Is(WindowCloseReason.OSShutdown, isProgrammatic: false, isWindows: false, isMacOS: false, () => false));
        Assert.True(SessionEnd.Is(WindowCloseReason.OSShutdown, isProgrammatic: false, isWindows: true, isMacOS: false, () => false));
        Assert.True(SessionEnd.Is(WindowCloseReason.OSShutdown, isProgrammatic: false, isWindows: false, isMacOS: true, () => false));

        // On Windows, non-programmatic ApplicationShutdown is OS logoff (WM_QUERYENDSESSION),
        // whereas programmatic ApplicationShutdown (TryShutdown) is an interactive app quit.
        Assert.True(SessionEnd.Is(WindowCloseReason.ApplicationShutdown, isProgrammatic: false, isWindows: true, isMacOS: false, () => false));
        Assert.False(SessionEnd.Is(WindowCloseReason.ApplicationShutdown, isProgrammatic: true, isWindows: true, isMacOS: false, () => false));

        // On macOS, ApplicationShutdown is an OS session end only when the Apple Event carries 'why?'.
        Assert.False(SessionEnd.Is(WindowCloseReason.ApplicationShutdown, isProgrammatic: false, isWindows: false, isMacOS: true, () => false));
        Assert.True(SessionEnd.Is(WindowCloseReason.ApplicationShutdown, isProgrammatic: false, isWindows: false, isMacOS: true, () => true));

        // Ordinary window close is never a session end.
        Assert.False(SessionEnd.Is(WindowCloseReason.WindowClosing, isProgrammatic: false, isWindows: false, isMacOS: true, () => true));
        Assert.False(SessionEnd.Is(WindowCloseReason.WindowClosing, isProgrammatic: false, isWindows: true, isMacOS: false, () => true));
    }

    [Fact]
    public void MacDisplayWake_DefersShowWhileAsleepAndFiresOnceOnWake()
    {
        var ready = false;
        var showCount = 0;
        var disposed = false;
        Action? wakeCallback = null;

        using var pending = MacDisplayWake.ShowWhenReady(
            showWindow: () => showCount++,
            isDisplayReady: () => ready,
            subscribeWake: onWake =>
            {
                wakeCallback = onWake;
                return new DisposableAction(() => disposed = true);
            },
            postToUi: action => action());

        Assert.Equal(0, showCount);
        Assert.False(pending.IsCompleted);
        Assert.NotNull(wakeCallback);

        // Waking before ready still waits.
        wakeCallback!();
        Assert.Equal(0, showCount);

        // Once display is ready, fires exactly once and disposes subscription.
        ready = true;
        wakeCallback!();
        wakeCallback!();
        Assert.Equal(1, showCount);
        Assert.True(pending.IsCompleted);
        Assert.True(disposed);
    }

    [AvaloniaFact]
    public void MacMenuBar_BuildsLayoutAndRoutesEditCommandsForTextBoxAndSelectableTextBlock()
    {
        var options = new MacMenuBarOptions
        {
            AppName = "DemoApp",
            ShowAbout = () => { },
            ShowSettings = () => { },
            IncludeCloseWindowItem = true,
        };

        var sections = MacMenuBar.BuildLayout(options, includeEditKeys: true);
        Assert.Equal(3, sections.Count);
        Assert.Equal("DemoApp", sections[0].Title);
        Assert.Equal("Edit", sections[1].Title);
        Assert.Equal("Window", sections[2].Title);
        Assert.Contains(sections[2].Items, item => item?.Action == "performClose:");

        var ja = Catalogue.Parse("ja", """{"nativeMenu.about":"{app} について","nativeMenu.edit":"編集","nativeMenu.window":"ウインドウ","nativeMenu.closeWindow":"ウインドウを閉じる"}""");
        Localizer.Configure(tag => tag == "ja" ? ja : Catalogue.Empty(tag));
        try
        {
            using (Localizer.Speaking("ja"))
            {
                var jaSections = MacMenuBar.BuildLayout(options, includeEditKeys: true);
                Assert.Contains(jaSections[0].Items, item => item?.Title == "DemoApp について");
                Assert.Equal("編集", jaSections[1].Title);
                Assert.Equal("ウインドウ", jaSections[2].Title);
                Assert.Contains(jaSections[2].Items, item => item?.Title == "ウインドウを閉じる");
            }
        }
        finally
        {
            Catalogue.Reset();
            Localizer.Configure(Catalogue.Empty);
            Localizer.Use("en", ["en-US"]);
        }

        var box = new TextBox { Text = "hello" };
        Assert.NotNull(MacMenuBar.ResolveEditCommand(box, "selectAll:"));
        Assert.Null(MacMenuBar.ResolveEditCommand(new TextBox(), "selectAll:"));

        var customInvoked = false;
        var customAction = MacMenuBar.ResolveEditCommand(
            box,
            "copy:",
            (_, action) => action == "copy:" ? () => customInvoked = true : null);
        Assert.NotNull(customAction);
        customAction!();
        Assert.True(customInvoked);

        Assert.Equal(MacMenuBar.EditRoute.Forward, MacMenuBar.RouteEdit(isCommandKeyDownFromMenuItem: true, hasEditTarget: false));
        Assert.Equal(MacMenuBar.EditRoute.EditField, MacMenuBar.RouteEdit(isCommandKeyDownFromMenuItem: false, hasEditTarget: true));
        Assert.Equal(MacMenuBar.EditRoute.None, MacMenuBar.RouteEdit(isCommandKeyDownFromMenuItem: false, hasEditTarget: false));
    }

    private sealed class DisposableAction(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
