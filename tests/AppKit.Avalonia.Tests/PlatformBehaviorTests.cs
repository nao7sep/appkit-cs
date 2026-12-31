using System.Runtime.InteropServices;
using AppKit.Avalonia.Platform;
using AppKit.Core.I18n;
using AppKit.Core.Logging;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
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

    [AvaloniaFact]
    public void SessionEnd_RunUntilDone_ReturnsImmediatelyForCompletedAndObservesFaults()
    {
        var logger = new RecordingLogger();

        SessionEnd.RunUntilDone(Task.CompletedTask, logger);
        Assert.Empty(logger.Errors);

        SessionEnd.RunUntilDone(Task.FromCanceled(new CancellationToken(canceled: true)), logger);
        Assert.Empty(logger.Errors);

        var completedFault = Task.FromException(new InvalidOperationException("already failed"));
        SessionEnd.RunUntilDone(completedFault, logger);
        Assert.Single(logger.Errors);
        Assert.Equal("session.end_work_failed", logger.Errors[0].EventName);
        Assert.IsType<AggregateException>(logger.Errors[0].Error);
    }

    [AvaloniaFact]
    public void SessionEnd_RunUntilDone_PumpsDispatcherUntilAsyncWorkCompletes()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new RecordingLogger();
        var completedOnUiThread = false;

        // Completing the task from a posted UI-thread work item proves PushFrame pumps the
        // dispatcher instead of blocking the UI thread.
        Dispatcher.UIThread.Post(() =>
        {
            completedOnUiThread = true;
            tcs.SetResult();
        });

        SessionEnd.RunUntilDone(tcs.Task, logger);

        Assert.True(completedOnUiThread);
        Assert.Empty(logger.Errors);
    }

    [AvaloniaFact]
    public void SessionEnd_RunUntilDone_ExitsAndLogsWhenAsyncWorkFaults()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new RecordingLogger();

        _ = Task.Run(async () =>
        {
            await Task.Delay(25);
            tcs.SetException(new IOException("disk full"));
        });

        SessionEnd.RunUntilDone(tcs.Task, logger);

        // Logging runs after posting frame exit; wait briefly for the background continuation to record it.
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (logger.Errors.Count == 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(5);
        }

        Assert.Single(logger.Errors);
        Assert.Equal("session.end_work_failed", logger.Errors[0].EventName);
        var aggregate = Assert.IsType<AggregateException>(logger.Errors[0].Error);
        Assert.IsType<IOException>(Assert.Single(aggregate.InnerExceptions));
    }

    [AvaloniaFact]
    public void SessionEnd_RunUntilDone_ExitsEvenIfLoggerThrows()
    {
        var throwingLogger = new ThrowingLogger();

        // Already-completed faulted path must not rethrow from logger.
        SessionEnd.RunUntilDone(Task.FromException(new InvalidOperationException("already boom")), throwingLogger);

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(async () =>
        {
            await Task.Delay(25);
            tcs.SetException(new InvalidOperationException("boom"));
        });

        SessionEnd.RunUntilDone(tcs.Task, throwingLogger);
        Assert.True(tcs.Task.IsFaulted);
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
        Assert.Contains(sections[0].Items, item => item?.Action == "showSettings:" && item.Title == "Settings");
        Assert.Contains(sections[1].Items, item => item?.Action == "redo:" && item.Key == "Z");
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

    [Fact]
    public void MacMenuBar_AvnViewMatchesEditActionInjectionContract()
    {
        Assert.SkipWhen(!OperatingSystem.IsMacOS(), "Requires macOS Objective-C runtime and libAvaloniaNative.dylib.");

        if (OperatingSystem.IsMacOS())
        {
            var nativeLibPath = Path.Combine(AppContext.BaseDirectory, "runtimes", "osx", "native", "libAvaloniaNative.dylib");
            Assert.True(NativeLibrary.TryLoad(nativeLibPath, out _), $"Could not load Avalonia native library at {nativeLibPath}.");

            var avnView = ObjC.Class("AvnView");
            Assert.True(avnView != IntPtr.Zero, "Avalonia native view class 'AvnView' was not found.");
            Assert.True(
                ObjC.SendForBool(avnView, "instancesRespondToSelector:", ObjC.Sel("keyDown:")),
                "AvnView no longer responds to keyDown:.");

            foreach (var selector in MacMenuBar.EditActions.Append("validateMenuItem:"))
            {
                Assert.False(
                    ObjC.SendForBool(avnView, "instancesRespondToSelector:", ObjC.Sel(selector)),
                    $"AvnView already implements '{selector}', conflicting with MacMenuBar Edit action wiring.");
            }

            Assert.True(MacMenuBar.CanTeachEditActions(avnView));
            Assert.False(MacMenuBar.CanTeachEditActions(IntPtr.Zero));
            Assert.False(MacMenuBar.CanTeachEditActions(ObjC.Class("NSObject")));

            var options = new MacMenuBarOptions { AppName = "DemoApp" };
            var withKeys = MacMenuBar.BuildLayout(options, includeEditKeys: true);
            var editWithKeys = withKeys[1].Items.Where(item => item is not null).ToArray();
            Assert.Equal(MacMenuBar.EditActions, editWithKeys.Select(item => item!.Action!).ToArray());
            Assert.All(editWithKeys, item => Assert.NotEmpty(item!.Key));

            var withoutKeys = MacMenuBar.BuildLayout(options, includeEditKeys: false);
            var editWithoutKeys = withoutKeys[1].Items.Where(item => item is not null).ToArray();
            Assert.All(editWithoutKeys, item => Assert.Empty(item!.Key));
        }
    }

    private sealed class DisposableAction(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class RecordingLogger : IAppLogger
    {
        public List<(string EventName, string Message, Exception? Error)> Errors { get; } = [];

        public void Debug(string eventName, string message, object? data = null, Exception? error = null) { }
        public void Info(string eventName, string message, object? data = null, Exception? error = null) { }
        public void Warn(string eventName, string message, object? data = null, Exception? error = null) { }
        public void Error(string eventName, string message, object? data = null, Exception? error = null) =>
            Errors.Add((eventName, message, error));
        public void Flush(TimeSpan timeout) { }
    }

    private sealed class ThrowingLogger : IAppLogger
    {
        public void Debug(string eventName, string message, object? data = null, Exception? error = null) { }
        public void Info(string eventName, string message, object? data = null, Exception? error = null) { }
        public void Warn(string eventName, string message, object? data = null, Exception? error = null) { }
        public void Error(string eventName, string message, object? data = null, Exception? error = null) =>
            throw new InvalidOperationException("logger failed");
        public void Flush(TimeSpan timeout) { }
    }
}
