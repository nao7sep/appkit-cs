using AppKit.Avalonia.Controls;
using AppKit.Avalonia.Dialogs;
using AppKit.Core.I18n;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace AppKit.Avalonia.Tests;

public sealed class DialogsBehaviorTests
{
    [AvaloniaFact]
    public void ConfirmDialog_PlacesCancelBeforeDestructiveAndNeverMakesDestructiveDefault()
    {
        var dialog = ConfirmDialog.CreateRaw(
            title: "Delete note",
            message: "This permanently deletes the note.",
            confirmLabel: "Delete",
            cancelLabel: "Cancel",
            destructive: true,
            checkBoxLabel: "Don't ask again",
            items: ["a.txt", "b.txt", "c.txt", "d.txt", "e.txt", "f.txt"]);

        var cancel = dialog.FindFooterButton(ConfirmDialog.CancelTag);
        var confirm = dialog.FindFooterButton(ConfirmDialog.ConfirmTag);
        Assert.NotNull(cancel);
        Assert.NotNull(confirm);
        Assert.True(cancel!.IsDefault);
        Assert.False(confirm!.IsDefault);
        Assert.Contains("destructive", confirm.Classes);
        Assert.False(dialog.IsChecked);

        dialog.Show();
        try
        {
            // Pressing Escape dismisses cleanly with null result.
            dialog.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                Source = dialog,
            });
            Assert.False(dialog.IsVisible);
            Assert.Null(dialog.Result);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public async Task DialogBase_RespectsNonDismissableAndCommitBusyGuards()
    {
        var gate = new TaskCompletionSource<bool>();
        var dialog = new BusyTestDialog(gate);
        dialog.Show();
        try
        {
            var save = dialog.FindFooterButton("save")!;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(dialog.IsBusy);

            // Escape while busy must not close the dialog.
            dialog.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                Source = dialog,
            });
            Assert.True(dialog.IsVisible);

            // Rejecting commit keeps dialog open and clears busy state.
            gate.SetResult(false);
            await Task.Yield();
            Assert.False(dialog.IsBusy);
            Assert.True(dialog.IsVisible);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }

        // Non-dismissible dialog blocks Escape, but an explicit Cancel footer button click still closes it.
        var fatal = new MessageDialog(
            "Startup halted",
            "Configuration file is unreadable.",
            [
                new DialogButton("Cancel", "cancel", DialogButtonKind.Secondary, IsRawLabel: true),
                new DialogButton("Quit", "quit", DialogButtonKind.Primary, IsRawLabel: true),
            ],
            dismissable: false);
        fatal.Show();
        try
        {
            fatal.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                Source = fatal,
            });
            Assert.True(fatal.IsVisible);

            var cancelBtn = fatal.FindFooterButton("cancel")!;
            cancelBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(fatal.IsVisible);
            Assert.Null(fatal.Result);
        }
        finally
        {
            if (fatal.IsVisible)
            {
                fatal.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public async Task DialogBase_CatchesTryCommitExceptionClearsBusyAndKeepsDialogOpen()
    {
        var dialog = new ThrowingCommitDialog();
        dialog.Show();
        try
        {
            var save = dialog.FindFooterButton("save")!;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Yield();

            Assert.NotNull(dialog.CaughtException);
            Assert.IsType<IOException>(dialog.CaughtException);
            Assert.False(dialog.IsBusy);
            Assert.True(dialog.IsVisible);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public async Task AboutDialog_LaunchesLinksAndSurfacesFailureInResultBanner()
    {
        Uri? opened = null;
        var okDialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Description = "A compact sample application.",
            GitHubUrl = "https://github.com/example/sample",
            XUrl = "https://x.com/example",
            Copyright = "Copyright © 2026 Example",
            License = "MIT License",
            LaunchUriAsync = uri =>
            {
                opened = uri;
                return Task.FromResult(true);
            },
        });

        await okDialog.OpenLinkAsync("https://github.com/example/sample");
        Assert.Equal(new Uri("https://github.com/example/sample"), opened);
        Assert.False(okDialog.ErrorBanner.IsVisible);

        // Omitting optional XUrl / Email / Copyright / License renders no personal default links, email row, or notices.
        var minimal = new AboutDialog(new AboutInfo
        {
            AppName = "MinimalApp",
            Version = "1.0.0",
        });
        minimal.Show();
        try
        {
            Assert.Null(FindVisualOrLogical<Button>(minimal, "XLinkButton"));
            Assert.Null(FindVisualOrLogical<Button>(minimal, "GitHubLinkButton"));
            Assert.Null(FindVisualOrLogical<SelectableTextBlock>(minimal, "EmailTextBlock"));
            Assert.Null(FindVisualOrLogical<Button>(minimal, "CopyEmailButton"));
        }
        finally
        {
            if (minimal.IsVisible)
            {
                minimal.CloseUnanswered();
            }
        }

        var failingDialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            XUrl = "https://x.com/example",
            LaunchUriAsync = _ => Task.FromResult(false),
        });

        await failingDialog.OpenLinkAsync("https://x.com/example");
        Assert.True(failingDialog.ErrorBanner.IsVisible);
        Assert.Contains("https://x.com/example", failingDialog.ErrorBanner.Message);
    }

    [AvaloniaFact]
    public async Task AboutDialog_RendersSelectableEmailAndCopiesWithoutLaunchingMailtoUri()
    {
        var launchedUris = new List<Uri>();
        string? copiedText = null;
        Action? scheduledReset = null;
        TimeSpan? scheduledDelay = null;
        var timerSpy = new DisposableTimerSpy();

        var dialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Description = "A compact sample application.",
            GitHubUrl = "https://github.com/example/sample",
            XUrl = "https://x.com/example",
            Email = "yoshinao@inoguchi.com",
            Copyright = "Copyright © 2026 Example",
            License = "MIT License",
            LaunchUriAsync = uri =>
            {
                launchedUris.Add(uri);
                return Task.FromResult(true);
            },
            CopyTextAsync = text =>
            {
                copiedText = text;
                return Task.CompletedTask;
            },
        })
        {
            ScheduleOnce = (delay, callback) =>
            {
                scheduledDelay = delay;
                scheduledReset = callback;
                return timerSpy;
            },
        };

        dialog.Show();
        try
        {
            var linksRow = FindVisualOrLogical<StackPanel>(dialog, "LinksRow");
            var gitHubButton = FindVisualOrLogical<Button>(dialog, "GitHubLinkButton");
            var xButton = FindVisualOrLogical<Button>(dialog, "XLinkButton");
            var emailRow = FindVisualOrLogical<Grid>(dialog, "EmailRow");
            var emailText = FindVisualOrLogical<SelectableTextBlock>(dialog, "EmailTextBlock");
            var copyButton = FindVisualOrLogical<Button>(dialog, "CopyEmailButton");

            Assert.NotNull(linksRow);
            Assert.NotNull(gitHubButton);
            Assert.NotNull(xButton);
            Assert.NotNull(emailRow);
            Assert.NotNull(emailText);
            Assert.NotNull(copyButton);

            // External link order stays GitHub (left) then X (right) with minimal untranslated defaults.
            Assert.Same(gitHubButton, linksRow!.Children[0]);
            Assert.Same(xButton, linksRow.Children[1]);
            Assert.Equal("GitHub", ExtractButtonLabel(gitHubButton!));
            Assert.Equal("X", ExtractButtonLabel(xButton!));

            // Email row sits directly below the external link buttons and above legal notices.
            var bodyRoot = Assert.IsType<StackPanel>(linksRow.Parent);
            var linksIndex = bodyRoot.Children.IndexOf(linksRow);
            var emailIndex = bodyRoot.Children.IndexOf(emailRow!);
            var bannerIndex = bodyRoot.Children.IndexOf(dialog.ErrorBanner);
            Assert.Equal(linksIndex + 1, emailIndex);
            Assert.True(bannerIndex > emailIndex);

            Assert.Equal("yoshinao@inoguchi.com", emailText!.Text);
            Assert.Equal("Copy", copyButton!.Content);
            Assert.DoesNotContain("accent", copyButton.Classes);
            Assert.DoesNotContain("destructive", copyButton.Classes);

            // Clicking Copy writes to clipboard, shows Copied feedback, and never launches mailto:.
            copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Yield();

            Assert.Equal("yoshinao@inoguchi.com", copiedText);
            Assert.Empty(launchedUris);
            Assert.Equal("Copied", copyButton.Content);
            Assert.False(dialog.ErrorBanner.IsVisible);
            Assert.NotNull(scheduledDelay);
            Assert.True(scheduledDelay > TimeSpan.Zero);
            Assert.NotNull(scheduledReset);

            // Elapsed feedback timer restores Copy label cleanly.
            scheduledReset!();
            Assert.Equal("Copy", copyButton.Content);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public async Task AboutDialog_StopsAndDisposesCopyFeedbackTimerOnClose()
    {
        Action? scheduledReset = null;
        var timerSpy = new DisposableTimerSpy();

        var dialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Email = "yoshinao@inoguchi.com",
            CopyTextAsync = _ => Task.CompletedTask,
        })
        {
            ScheduleOnce = (_, callback) =>
            {
                scheduledReset = callback;
                return timerSpy;
            },
        };

        dialog.Show();
        await dialog.CopyEmailAsync();

        var copyButton = FindVisualOrLogical<Button>(dialog, "CopyEmailButton");
        Assert.NotNull(copyButton);
        Assert.Equal("Copied", copyButton!.Content);
        Assert.Equal(0, timerSpy.DisposeCount);

        dialog.Close();
        Assert.False(dialog.IsVisible);
        Assert.Equal(1, timerSpy.DisposeCount);

        // Even if an external timer callback fires after close, it is ignored cleanly.
        scheduledReset?.Invoke();
        Assert.Equal("Copied", copyButton.Content);

        // Smoke-check real DispatcherTimer path opens, schedules, and closes without throwing.
        var realTimerDialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Email = "yoshinao@inoguchi.com",
            CopyTextAsync = _ => Task.CompletedTask,
        });
        realTimerDialog.Show();
        await realTimerDialog.CopyEmailAsync();
        realTimerDialog.Close();
        Assert.False(realTimerDialog.IsVisible);
    }

    [AvaloniaFact]
    public async Task AboutDialog_SurfacesCopyFailureInResultBanner()
    {
        var shouldFail = true;
        var dialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Email = "yoshinao@inoguchi.com",
            CopyTextAsync = _ => shouldFail
                ? Task.FromException(new InvalidOperationException("Clipboard unavailable"))
                : Task.CompletedTask,
        });

        dialog.Show();
        try
        {
            var copyButton = FindVisualOrLogical<Button>(dialog, "CopyEmailButton");
            Assert.NotNull(copyButton);

            // Async failure surfaces in ResultBanner and keeps Copy label.
            copyButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Yield();

            Assert.True(dialog.ErrorBanner.IsVisible);
            Assert.Equal(ResultBannerSeverity.Error, dialog.ErrorBanner.Severity);
            Assert.Contains("yoshinao@inoguchi.com", dialog.ErrorBanner.Message);
            Assert.Contains("Clipboard unavailable", dialog.ErrorBanner.Message);
            Assert.Equal("Copy", copyButton.Content);

            // Subsequent successful copy clears the error banner and shows Copied feedback.
            shouldFail = false;
            await dialog.CopyEmailAsync();
            Assert.False(dialog.ErrorBanner.IsVisible);
            Assert.Equal("Copied", copyButton.Content);

            // A later failure resets Copied feedback back to Copy and surfaces the new error.
            shouldFail = true;
            await dialog.CopyEmailAsync();
            Assert.True(dialog.ErrorBanner.IsVisible);
            Assert.Equal("Copy", copyButton.Content);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }

        // Default clipboard path (no CopyTextAsync override) writes to TopLevel.Clipboard.
        var defaultClipboardDialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Email = "yoshinao@inoguchi.com",
        });

        defaultClipboardDialog.Show();
        try
        {
            await defaultClipboardDialog.CopyEmailAsync();
            Assert.False(defaultClipboardDialog.ErrorBanner.IsVisible);
            Assert.Equal("Copied", FindVisualOrLogical<Button>(defaultClipboardDialog, "CopyEmailButton")!.Content);

            var clipboard = TopLevel.GetTopLevel(defaultClipboardDialog)?.Clipboard;
            Assert.NotNull(clipboard);
            Assert.Equal("yoshinao@inoguchi.com", await clipboard!.TryGetTextAsync());
        }
        finally
        {
            if (defaultClipboardDialog.IsVisible)
            {
                defaultClipboardDialog.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public async Task AboutDialog_SupportsLocalizedCopyAndCopiedLabels()
    {
        var en = Catalogue.Parse("en", """{"about.copy":"Copy","about.copied":"Copied"}""");
        var ja = Catalogue.Parse("ja", """{"about.copy":"コピー","about.copied":"コピーしました"}""");
        Localizer.Configure(tag => tag == "ja" ? ja : en);
        Localizer.Use("en", ["en-US"]);

        Action? scheduledReset = null;
        var dialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Email = "yoshinao@inoguchi.com",
            CopyEmailLabelKey = "about.copy",
            EmailCopiedLabelKey = "about.copied",
            CopyTextAsync = _ => Task.CompletedTask,
        })
        {
            ScheduleOnce = (_, callback) =>
            {
                scheduledReset = callback;
                return new DisposableTimerSpy();
            },
        };

        dialog.Show();
        try
        {
            var copyButton = FindVisualOrLogical<Button>(dialog, "CopyEmailButton")!;
            Assert.Equal("Copy", copyButton.Content);

            using (Localizer.Speaking("ja"))
            {
                Assert.Equal("コピー", copyButton.Content);

                await dialog.CopyEmailAsync();
                Assert.Equal("コピーしました", copyButton.Content);
            }

            // Switching back while Copied feedback is visible retranslates the active copied label.
            Assert.Equal("Copied", copyButton.Content);

            scheduledReset?.Invoke();
            Assert.Equal("Copy", copyButton.Content);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public void ShortcutsDialog_BalancesTwoColumnsAndSupportsSingleColumn()
    {
        var sections = new[]
        {
            new ShortcutSection("Navigation", [
                new ShortcutEntry("Cmd+1", "First", IsDescriptionRaw: true),
                new ShortcutEntry("Cmd+2", "Second", IsDescriptionRaw: true),
            ], IsHeadingRaw: true),
            new ShortcutSection("Editing", [
                new ShortcutEntry("Cmd+S", "Save", IsDescriptionRaw: true),
                new ShortcutEntry("Cmd+Z", "Undo", IsDescriptionRaw: true),
                new ShortcutEntry("Cmd+Shift+Z", "Redo", IsDescriptionRaw: true),
            ], IsHeadingRaw: true),
            new ShortcutSection("App", [
                new ShortcutEntry("Cmd+,", "Settings", IsDescriptionRaw: true),
                new ShortcutEntry("Cmd+/", "Shortcuts", IsDescriptionRaw: true),
            ], IsHeadingRaw: true),
        };

        var (left, right) = ShortcutsDialog.BalancedSplit(sections);
        Assert.NotEmpty(left);
        Assert.NotEmpty(right);
        Assert.Equal(sections.Length, left.Count + right.Count);

        var oneCol = new ShortcutsDialog("Shortcuts", sections, twoColumns: false);
        Assert.Equal(540.0, oneCol.DesignedWidth);

        var twoCol = new ShortcutsDialog("Shortcuts", sections, twoColumns: true);
        Assert.Equal(780.0, twoCol.DesignedWidth);
    }

    [AvaloniaFact]
    public async Task DialogBase_SettleForQuitAsyncWaitsForInFlightCommitAndClosesUnanswered()
    {
        var gate = new TaskCompletionSource<bool>();
        var dialog = new BusyTestDialog(gate);
        dialog.Show();
        try
        {
            var save = dialog.FindFooterButton("save")!;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(dialog.IsBusy);

            var settleTask = dialog.SettleForQuitAsync();
            Assert.False(settleTask.IsCompleted);

            gate.SetResult(false);
            var settled = await settleTask;
            Assert.True(settled);
            Assert.False(dialog.IsVisible);
            Assert.Null(dialog.Result);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public void NoticeDialog_CreateStartupFailureAppliesBoundsAndShowInTaskbar()
    {
        var notice = NoticeDialog.CreateStartupFailure("Launch blocked", "Newer config format found.", "Quit");
        Assert.True(notice.ShowInTaskbar);
        Assert.Equal(480.0, notice.DesignedWidth);
        var quit = notice.FindFooterButton(NoticeDialog.CloseTag);
        Assert.NotNull(quit);
        Assert.True(quit!.IsDefault);
    }

    private sealed class BusyTestDialog : DialogBase
    {
        private readonly TaskCompletionSource<bool> _gate;

        public BusyTestDialog(TaskCompletionSource<bool> gate)
        {
            _gate = gate;
            Title = "Busy test";
            SetBody(new TextBlock { Text = "Saving…" });
            SetButtons(
                new DialogButton("Cancel", "cancel", DialogButtonKind.Secondary, IsRawLabel: true),
                new DialogButton("Save", "save", DialogButtonKind.Primary, IsDefault: true, IsRawLabel: true));
        }

        protected override Task<bool> TryCommitAsync(string tag) => _gate.Task;
    }

    private sealed class ThrowingCommitDialog : DialogBase
    {
        public Exception? CaughtException { get; private set; }

        public ThrowingCommitDialog()
        {
            Title = "Throwing commit test";
            SetBody(new TextBlock { Text = "Saving…" });
            SetButtons(
                new DialogButton("Cancel", "cancel", DialogButtonKind.Secondary, IsRawLabel: true),
                new DialogButton("Save", "save", DialogButtonKind.Primary, IsDefault: true, IsRawLabel: true));
        }

        protected override Task<bool> TryCommitAsync(string tag) =>
            Task.FromException<bool>(new IOException("disk full"));

        protected override void OnCommitException(Exception exception) =>
            CaughtException = exception;
    }

    private static T? FindVisualOrLogical<T>(Control root, string name) where T : Control =>
        root.FindControl<T>(name)
        ?? root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.Ordinal));

    private static string? ExtractButtonLabel(Button button)
    {
        if (button.Content is string text)
        {
            return text;
        }

        if (button.Content is TextBlock { Inlines: { Count: > 0 } inlines } && inlines[0] is Run run)
        {
            return run.Text;
        }

        return null;
    }

    private sealed class DisposableTimerSpy : IDisposable
    {
        public int DisposeCount { get; private set; }

        public void Dispose() => DisposeCount++;
    }
}
