using AppKit.Avalonia.Controls;
using AppKit.Avalonia.Dialogs;
using AppKit.Core.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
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

        // Omitting optional XUrl / Email / Copyright / License renders no personal default links or notices.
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
            Assert.Null(FindVisualOrLogical<Button>(minimal, "EmailCopyButton"));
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
    public async Task AboutDialog_RendersTwoRowButtonsWithEmailCopyAndTransientCopiedStatus()
    {
        var launchedUris = new List<Uri>();
        string? copiedText = null;
        var shouldFailCopy = false;
        Action? scheduledReset = null;
        var timerDisposeCount = 0;

        var dialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            Description = "A compact sample application.",
            GitHubUrl = "https://github.com/example/sample",
            XUrl = "https://x.com/example",
            Email = "  yoshinao@inoguchi.com  ",
            Copyright = "Copyright © 2026 Example",
            License = "MIT License",
            LaunchUriAsync = uri =>
            {
                launchedUris.Add(uri);
                return Task.FromResult(true);
            },
            CopyTextAsync = text =>
            {
                if (shouldFailCopy)
                {
                    return Task.FromException(new InvalidOperationException("Clipboard unavailable"));
                }

                copiedText = text;
                return Task.CompletedTask;
            },
        })
        {
            ScheduleOnce = (_, callback) =>
            {
                scheduledReset = callback;
                return new ActionDisposable(() => timerDisposeCount++);
            },
        };

        dialog.Show();
        try
        {
            var linksRow = FindVisualOrLogical<StackPanel>(dialog, "LinksRow");
            var emailRow = FindVisualOrLogical<StackPanel>(dialog, "EmailRow");
            var gitHubButton = FindVisualOrLogical<Button>(dialog, "GitHubLinkButton");
            var xButton = FindVisualOrLogical<Button>(dialog, "XLinkButton");
            var emailButton = FindVisualOrLogical<Button>(dialog, "EmailCopyButton");
            var copiedStatus = FindVisualOrLogical<TextBlock>(dialog, "EmailCopiedStatus");

            Assert.NotNull(linksRow);
            Assert.NotNull(emailRow);
            Assert.NotNull(gitHubButton);
            Assert.NotNull(xButton);
            Assert.NotNull(emailButton);
            Assert.NotNull(copiedStatus);

            Assert.Same(gitHubButton, linksRow!.Children[0]);
            Assert.Same(xButton, linksRow.Children[1]);
            Assert.Same(emailButton, emailRow!.Children[0]);
            Assert.Same(copiedStatus, emailRow.Children[1]);
            Assert.NotSame(linksRow, emailRow);
            Assert.Equal("GitHub", ExtractButtonLabel(gitHubButton!));
            Assert.Equal("X", ExtractButtonLabel(xButton!));
            Assert.Equal("yoshinao@inoguchi.com", ExtractButtonLabel(emailButton!));
            Assert.False(copiedStatus!.IsVisible);

            emailButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Yield();
            Assert.Equal("yoshinao@inoguchi.com", copiedText);
            Assert.Empty(launchedUris);
            Assert.True(copiedStatus.IsVisible);
            Assert.Equal("Copied", copiedStatus.Text);
            Assert.False(dialog.ErrorBanner.IsVisible);

            scheduledReset?.Invoke();
            Assert.False(copiedStatus.IsVisible);

            shouldFailCopy = true;
            await dialog.CopyEmailAsync();
            Assert.False(copiedStatus.IsVisible);
            Assert.True(dialog.ErrorBanner.IsVisible);
            Assert.Contains("Clipboard unavailable", dialog.ErrorBanner.Message);

            shouldFailCopy = false;
            await dialog.CopyEmailAsync();
            Assert.True(copiedStatus.IsVisible);
            Assert.False(dialog.ErrorBanner.IsVisible);
            Assert.Equal(1, timerDisposeCount);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }

        Assert.Equal(2, timerDisposeCount);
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
    public void UnsavedQuitDialog_OrdersButtonsFocusesRetryAndMapsAllChoices()
    {
        var dialog = UnsavedQuitDialog.CreateRaw(
            title: "Changes not saved",
            paragraphs: ["First detail line.", "Second warning line."],
            retryLabel: "Retry",
            quitAnywayLabel: "Quit anyway",
            cancelLabel: "Cancel");

        Assert.Equal(UnsavedQuitDialog.DefaultWidth, dialog.DesignedWidth);
        var buttons = dialog.GetLogicalDescendants().OfType<Button>()
            .Where(b => b.Tag is string)
            .ToArray();
        Assert.Equal(
            [UnsavedQuitDialog.CancelTag, UnsavedQuitDialog.RetryTag, UnsavedQuitDialog.QuitAnywayTag],
            buttons.Select(b => (string)b.Tag!).ToArray());

        var cancel = dialog.FindFooterButton(UnsavedQuitDialog.CancelTag)!;
        var retry = dialog.FindFooterButton(UnsavedQuitDialog.RetryTag)!;
        var quitAnyway = dialog.FindFooterButton(UnsavedQuitDialog.QuitAnywayTag)!;

        Assert.False(cancel.IsDefault);
        Assert.True(retry.IsDefault);
        Assert.False(quitAnyway.IsDefault);
        Assert.Contains("destructive", quitAnyway.Classes);
        Assert.Equal(UnsavedQuitChoice.Stay, dialog.Choice);

        dialog.Show();
        try
        {
            dialog.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                Source = dialog,
            });
            Assert.False(dialog.IsVisible);
            Assert.Null(dialog.Result);
            Assert.Equal(UnsavedQuitChoice.Stay, dialog.Choice);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }

        var retryDialog = UnsavedQuitDialog.CreateRaw("Title", "Body");
        retryDialog.Show();
        try
        {
            retryDialog.FindFooterButton(UnsavedQuitDialog.RetryTag)!
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(UnsavedQuitChoice.Retry, retryDialog.Choice);
        }
        finally
        {
            if (retryDialog.IsVisible)
            {
                retryDialog.CloseUnanswered();
            }
        }

        var quitDialog = UnsavedQuitDialog.Create(
            "Title",
            [Message.Of("quit.detail")],
            "Retry",
            "Quit anyway",
            "Cancel");
        quitDialog.Show();
        try
        {
            quitDialog.FindFooterButton(UnsavedQuitDialog.QuitAnywayTag)!
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(UnsavedQuitChoice.QuitAnyway, quitDialog.Choice);
        }
        finally
        {
            if (quitDialog.IsVisible)
            {
                quitDialog.CloseUnanswered();
            }
        }
    }

    [AvaloniaFact]
    public void UnsavedQuitDialog_LocalizedConstructorUpdatesOnLanguageSwitch()
    {
        var en = Catalogue.Parse("en", """{"t":"Not saved","m":"Changes failed.","r":"Retry","q":"Quit anyway","c":"Cancel"}""");
        var ja = Catalogue.Parse("ja", """{"t":"未保存","m":"保存に失敗しました。","r":"再試行","q":"このまま終了","c":"キャンセル"}""");
        Localizer.Configure(tag => tag == "ja" ? ja : en);
        Localizer.Use("en", ["en-US"]);

        var dialog = new UnsavedQuitDialog("t", "m", "r", "q", "c");
        dialog.Show();
        try
        {
            Assert.Equal("Not saved", dialog.Title);
            Assert.Equal("Retry", ExtractButtonLabel(dialog.FindFooterButton(UnsavedQuitDialog.RetryTag)!));

            using (Localizer.Speaking("ja"))
            {
                Assert.Equal("未保存", dialog.Title);
                Assert.Equal("再試行", ExtractButtonLabel(dialog.FindFooterButton(UnsavedQuitDialog.RetryTag)!));
            }

            Assert.Equal("Not saved", dialog.Title);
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

    [AvaloniaFact]
    public void DialogBase_DisablesHorizontalBodyScrollAndAppKitStylesDoNotLeakButtonColors()
    {
        var app = Application.Current!;
        var previousTheme = app.RequestedThemeVariant;
        try
        {
            app.RequestedThemeVariant = ThemeVariant.Light;
            var notice = NoticeDialog.CreateStartupFailure("Launch blocked", "A long wrapping diagnostic message that must constrain horizontally inside the dialog.", "Close");
            notice.Show();
            try
            {
                var scroll = FindVisualOrLogical<ScrollViewer>(notice, "BodyScrollViewer");
                Assert.NotNull(scroll);
                Assert.Equal(ScrollBarVisibility.Disabled, scroll!.HorizontalScrollBarVisibility);

                var plainButton = new Button { Content = "Plain" };
                var disabledButton = new Button { Content = "Disabled", IsEnabled = false };
                var accentButton = new Button { Content = "Accent" };
                accentButton.Classes.Add("accent");
                var disabledAccentButton = new Button { Content = "DisabledAccent", IsEnabled = false };
                disabledAccentButton.Classes.Add("accent");
                var host = new Window
                {
                    Width = 320,
                    Height = 200,
                    Content = new StackPanel { Children = { plainButton, disabledButton, accentButton, disabledAccentButton } },
                };
                host.Show();
                try
                {
                    var plainFg = Assert.IsAssignableFrom<ISolidColorBrush>(plainButton.Foreground);
                    Assert.NotEqual(Colors.White, plainFg.Color);
                    var disabledFg = Assert.IsAssignableFrom<ISolidColorBrush>(disabledButton.Foreground);
                    Assert.NotEqual(Colors.White, disabledFg.Color);
                    var disabledPresenter = disabledButton.GetVisualDescendants()
                        .OfType<ContentPresenter>()
                        .FirstOrDefault(c => string.Equals(c.Name, "PART_ContentPresenter", StringComparison.Ordinal));
                    Assert.NotNull(disabledPresenter);
                    Assert.NotEqual(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(disabledPresenter!)).Color);

                    var lightAccentFg = Assert.IsAssignableFrom<ISolidColorBrush>(accentButton.Foreground);
                    Assert.Equal(Colors.White, lightAccentFg.Color);
                    var accentPresenter = accentButton.GetVisualDescendants()
                        .OfType<ContentPresenter>()
                        .FirstOrDefault(c => string.Equals(c.Name, "PART_ContentPresenter", StringComparison.Ordinal));
                    Assert.NotNull(accentPresenter);
                    Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(accentPresenter!)).Color);

                    var disabledAccentPresenter = disabledAccentButton.GetVisualDescendants()
                        .OfType<ContentPresenter>()
                        .FirstOrDefault(c => string.Equals(c.Name, "PART_ContentPresenter", StringComparison.Ordinal));
                    Assert.NotNull(disabledAccentPresenter);
                    Assert.NotEqual(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(disabledAccentPresenter!)).Color);

                    app.RequestedThemeVariant = ThemeVariant.Dark;
                    var darkAccentFg = Assert.IsAssignableFrom<ISolidColorBrush>(accentButton.Foreground);
                    Assert.Equal(Color.Parse("#111114"), darkAccentFg.Color);
                    Assert.Equal(Color.Parse("#111114"), Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(accentPresenter!)).Color);
                    Assert.NotEqual(Color.Parse("#111114"), Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(disabledAccentPresenter!)).Color);
                }
                finally
                {
                    host.Close();
                }
            }
            finally
            {
                if (notice.IsVisible)
                {
                    notice.CloseUnanswered();
                }
            }
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
        }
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

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
