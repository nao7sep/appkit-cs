using AppKit.Avalonia.Dialogs;
using AppKit.Avalonia.Windowing;
using AppKit.Core.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Xunit;

namespace AppKit.Avalonia.Tests;

public sealed class DialogsBehaviorTests
{
    [AvaloniaFact]
    public void MessageDialog_ConfirmPlacesCancelBeforeDestructiveAndNeverMakesDestructiveDefault()
    {
        var dialog = MessageDialog.Confirm(
            title: "Delete note",
            message: "This permanently deletes the note.",
            confirmLabel: "Delete",
            cancelLabel: "Cancel",
            destructive: true,
            checkBoxLabel: "Don't ask again",
            items: ["a.txt", "b.txt", "c.txt", "d.txt", "e.txt", "f.txt"]);

        var cancel = dialog.FindFooterButton(MessageDialog.CancelTag);
        var confirm = dialog.FindFooterButton(MessageDialog.ConfirmTag);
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
                new DialogButton("Cancel", "cancel", DialogButtonKind.Secondary),
                new DialogButton("Quit", "quit", DialogButtonKind.Primary),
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
            DescriptionKey = "about.description",
            GitHubUrl = "https://github.com/example/sample",
            XUrl = "https://x.com/example",
            LicenseKey = "about.licence",
            FormatLaunchError = (url, ex) => $"Open failed: {url} ({ex.Message})",
            FormatCopyError = (email, ex) => $"Copy failed: {email} ({ex.Message})",
            LaunchUriAsync = uri =>
            {
                opened = uri;
                return Task.FromResult(true);
            },
        });

        await okDialog.OpenLinkAsync("https://github.com/example/sample");
        Assert.Equal(new Uri("https://github.com/example/sample"), opened);
        Assert.False(okDialog.ErrorBanner.IsVisible);

        // Omitting optional XUrl / Email / LicenseKey renders no personal default links or notices.
        var minimal = new AboutDialog(new AboutInfo
        {
            AppName = "MinimalApp",
            Version = "1.0.0",
            FormatLaunchError = (url, ex) => $"Open failed: {url} ({ex.Message})",
            FormatCopyError = (email, ex) => $"Copy failed: {email} ({ex.Message})",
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
            FormatLaunchError = (url, ex) => $"Open failed: {url} ({ex.Message})",
            FormatCopyError = (email, ex) => $"Copy failed: {email} ({ex.Message})",
            LaunchUriAsync = _ => Task.FromResult(false),
        });

        await failingDialog.OpenLinkAsync("https://x.com/example?token=topsecret123");
        Assert.True(failingDialog.ErrorBanner.IsVisible);
        Assert.Contains("https://x.com/example?token=[REDACTED]", failingDialog.ErrorBanner.Message);
        Assert.DoesNotContain("topsecret123", failingDialog.ErrorBanner.Message);
    }

    [AvaloniaFact]
    public async Task AboutDialog_RendersTwoRowButtonsWithEmailCopyAndTransientCopiedStatus()
    {
        var en = Catalogue.Parse("en", """{"about.title":"About","about.description":"Sample","about.copied":"Copied","about.licence":"MIT","common.close":"Close"}""");
        Localizer.Configure(_ => en);
        Localizer.Use("en", ["en-US"]);

        var launchedUris = new List<Uri>();
        string? copiedText = null;
        var shouldFailCopy = false;
        Action? scheduledReset = null;
        var timerDisposeCount = 0;

        var dialog = new AboutDialog(new AboutInfo
        {
            AppName = "SampleApp",
            Version = "1.2.3",
            DescriptionKey = "about.description",
            GitHubUrl = "https://github.com/example/sample",
            XUrl = "https://x.com/example",
            Email = "  yoshinao@inoguchi.com  ",
            LicenseKey = "about.licence",
            FormatLaunchError = (url, ex) => $"Open failed: {url} ({ex.Message})",
            FormatCopyError = (email, ex) => $"Copy failed: {email} ({ex.Message})",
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

            Catalogue.Reset();
            Localizer.Configure(Catalogue.Empty);
            Localizer.Use("en", ["en-US"]);
        }

        Assert.Equal(2, timerDisposeCount);
    }

    [AvaloniaFact]
    public void ShortcutsDialog_BalancesTwoColumnsAndSupportsSingleColumn()
    {
        var sections = new[]
        {
            new ShortcutSection("shortcuts.nav", [
                new ShortcutEntry("Cmd+1", "shortcuts.first"),
                new ShortcutEntry("Cmd+2", "shortcuts.second"),
            ]),
            new ShortcutSection("shortcuts.edit", [
                new ShortcutEntry("Cmd+S", "shortcuts.save"),
                new ShortcutEntry("Cmd+Z", "shortcuts.undo"),
                new ShortcutEntry("Cmd+Shift+Z", "shortcuts.redo"),
            ]),
            new ShortcutSection("shortcuts.app", [
                new ShortcutEntry("Cmd+,", "shortcuts.settings"),
                new ShortcutEntry("Cmd+/", "shortcuts.help"),
            ]),
        };

        var (left, right) = ShortcutsDialog.BalancedSplit(sections);
        Assert.NotEmpty(left);
        Assert.NotEmpty(right);
        Assert.Equal(sections.Length, left.Count + right.Count);

        var oneCol = new ShortcutsDialog("shortcuts.title", sections, twoColumns: false);
        Assert.Equal(540.0, oneCol.DesignedWidth);

        var twoCol = new ShortcutsDialog("shortcuts.title", sections, twoColumns: true);
        Assert.Equal(780.0, twoCol.DesignedWidth);
    }

    [AvaloniaFact]
    public void ShortcutsDialog_AlignsDescriptionsStartKeycapsTrailingAndSplitsAlternativeChords()
    {
        var en = Catalogue.Parse("en", """
        {
          "shortcuts.title": "Shortcuts",
          "shortcuts.edit": "Editing",
          "shortcuts.save": "Save",
          "shortcuts.zoom": "Zoom in or out",
          "shortcuts.help": "Open shortcuts",
          "shortcuts.drag": "Reorder items",
          "common.close": "Close"
        }
        """);
        Localizer.Configure(_ => en);
        Localizer.Use("en", ["en-US"]);

        var dialog = new ShortcutsDialog(
            "shortcuts.title",
            [
                new ShortcutSection("shortcuts.edit", [
                    new ShortcutEntry("Cmd+S", "shortcuts.save"),
                    new ShortcutEntry("Cmd+Plus/Minus", "shortcuts.zoom"),
                    new ShortcutEntry("Cmd+Slash / F1", "shortcuts.help"),
                    new ShortcutEntry("Drag rows", "shortcuts.drag", ShowAsKeycap: false),
                ]),
            ]);

        dialog.Show();
        try
        {
            dialog.UpdateLayout();

            var rowsGrid = dialog.GetVisualDescendants()
                .OfType<Grid>()
                .FirstOrDefault(g => g.RowDefinitions.Count == 4 && g.ColumnDefinitions.Count == 2);
            Assert.NotNull(rowsGrid);
            Assert.True(rowsGrid!.ColumnDefinitions[0].Width.IsStar);
            Assert.True(rowsGrid.ColumnDefinitions[1].Width.IsAuto);

            // Row 0: single chord keycap on trailing edge with generous padding and rounded corners.
            var saveDesc = rowsGrid.Children.OfType<TextBlock>().Single(c => Grid.GetRow(c) == 0 && Grid.GetColumn(c) == 0);
            var saveKeycap = rowsGrid.Children.OfType<Border>().Single(c => Grid.GetRow(c) == 0 && Grid.GetColumn(c) == 1);
            Assert.Equal("Save", saveDesc.Text);
            Assert.Equal(HorizontalAlignment.Right, saveKeycap.HorizontalAlignment);
            Assert.Equal(new Thickness(8, 3), saveKeycap.Padding);
            Assert.Equal(new CornerRadius(5), saveKeycap.CornerRadius);
            Assert.Equal("Cmd+S", Assert.IsType<TextBlock>(saveKeycap.Child).Text);
            Assert.True(saveDesc.Bounds.Right <= saveKeycap.Bounds.Left);

            // Row 1: tight "/" shared-modifier chord stays inside a single keycap.
            var zoomKeycap = rowsGrid.Children.OfType<Border>().Single(c => Grid.GetRow(c) == 1 && Grid.GetColumn(c) == 1);
            Assert.Equal("Cmd+Plus/Minus", Assert.IsType<TextBlock>(zoomKeycap.Child).Text);

            // Row 2: spaced " / " independent chords split into separate padded keycap pills.
            var helpGroup = rowsGrid.Children.OfType<StackPanel>().Single(c => Grid.GetRow(c) == 2 && Grid.GetColumn(c) == 1);
            Assert.Equal(Orientation.Horizontal, helpGroup.Orientation);
            Assert.Equal(HorizontalAlignment.Right, helpGroup.HorizontalAlignment);
            Assert.True(helpGroup.Spacing >= 4);
            var helpPills = helpGroup.Children.OfType<Border>().ToArray();
            Assert.Equal(2, helpPills.Length);
            Assert.Equal("Cmd+Slash", Assert.IsType<TextBlock>(helpPills[0].Child).Text);
            Assert.Equal("F1", Assert.IsType<TextBlock>(helpPills[1].Child).Text);
            Assert.All(helpPills, pill =>
            {
                Assert.Equal(new Thickness(8, 3), pill.Padding);
                Assert.Equal(new CornerRadius(5), pill.CornerRadius);
            });
            Assert.Equal("/", helpGroup.Children.OfType<TextBlock>().Single().Text);

            // Row 3: non-keycap text aligns on the trailing edge as well.
            var dragText = rowsGrid.Children.OfType<TextBlock>().Single(c => Grid.GetRow(c) == 3 && Grid.GetColumn(c) == 1);
            Assert.Equal("Drag rows", dragText.Text);
            Assert.Equal(HorizontalAlignment.Right, dragText.HorizontalAlignment);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }

            Catalogue.Reset();
            Localizer.Configure(Catalogue.Empty);
            Localizer.Use("en", ["en-US"]);
        }
    }

    [AvaloniaFact]
    public void MessageDialog_UnsavedQuitOrdersButtonsFocusesRetryAndMapsAllChoices()
    {
        var dialog = MessageDialog.UnsavedQuit(
            title: "Changes not saved",
            paragraphs: ["First detail line.", "Second warning line."],
            retryLabel: "Retry",
            quitAnywayLabel: "Quit anyway",
            cancelLabel: "Cancel");

        Assert.Equal(MessageDialog.WideWidth, dialog.DesignedWidth);
        var buttons = dialog.GetLogicalDescendants().OfType<Button>()
            .Where(b => b.Tag is string)
            .ToArray();
        Assert.Equal(
            [MessageDialog.CancelTag, MessageDialog.RetryTag, MessageDialog.QuitAnywayTag],
            buttons.Select(b => (string)b.Tag!).ToArray());

        var cancel = dialog.FindFooterButton(MessageDialog.CancelTag)!;
        var retry = dialog.FindFooterButton(MessageDialog.RetryTag)!;
        var quitAnyway = dialog.FindFooterButton(MessageDialog.QuitAnywayTag)!;

        Assert.False(cancel.IsDefault);
        Assert.True(retry.IsDefault);
        Assert.False(quitAnyway.IsDefault);
        Assert.Contains("destructive", quitAnyway.Classes);
        Assert.Equal(UnsavedQuitChoice.Stay, dialog.QuitChoice);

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
            Assert.Equal(UnsavedQuitChoice.Stay, dialog.QuitChoice);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.CloseUnanswered();
            }
        }

        var retryDialog = MessageDialog.UnsavedQuit("Title", "Body", "Retry", "Quit anyway", "Cancel");
        retryDialog.Show();
        try
        {
            retryDialog.FindFooterButton(MessageDialog.RetryTag)!
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(UnsavedQuitChoice.Retry, retryDialog.QuitChoice);
        }
        finally
        {
            if (retryDialog.IsVisible)
            {
                retryDialog.CloseUnanswered();
            }
        }

        var quitDialog = MessageDialog.UnsavedQuit(
            "Title",
            [Message.Of("quit.detail")],
            "Retry",
            "Quit anyway",
            "Cancel");
        quitDialog.Show();
        try
        {
            quitDialog.FindFooterButton(MessageDialog.QuitAnywayTag)!
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(UnsavedQuitChoice.QuitAnyway, quitDialog.QuitChoice);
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
    public void MessageDialog_StartupFailureAppliesBoundsAndShowInTaskbar()
    {
        var notice = MessageDialog.StartupFailure("Launch blocked", "Newer config format found.", "Quit");
        var primary = notice.Screens?.Primary;
        Assert.NotNull(primary);
        Assert.Equal(WindowStartupLocation.CenterScreen, notice.WindowStartupLocation);
        Assert.True(notice.ShowInTaskbar);
        Assert.Equal(MessageDialog.WideWidth, notice.DesignedWidth);
        Assert.Equal(
            WindowMetrics.DialogWidth(MessageDialog.WideWidth, primary!.WorkingArea.Width, primary.Scaling),
            notice.Width);
        Assert.Equal(
            WindowMetrics.DialogMaxHeight(primary.WorkingArea.Height, primary.Scaling),
            notice.MaxHeight);
        var quit = notice.FindFooterButton(MessageDialog.CloseTag);
        Assert.NotNull(quit);
        Assert.True(quit!.IsDefault);

        // Oversized width cap clamps against the primary display working area.
        const double oversizedWidth = 2400.0;
        var wideNotice = MessageDialog.StartupFailure("Launch blocked", "Wide message.", "Quit", width: oversizedWidth);
        var expectedClampedWidth = WindowMetrics.DialogWidth(oversizedWidth, primary.WorkingArea.Width, primary.Scaling);
        Assert.True(expectedClampedWidth < oversizedWidth);
        Assert.Equal(expectedClampedWidth, wideNotice.Width);
        Assert.Equal(
            WindowMetrics.DialogMaxHeight(primary.WorkingArea.Height, primary.Scaling),
            wideNotice.MaxHeight);
        Assert.Equal(WindowStartupLocation.CenterScreen, wideNotice.WindowStartupLocation);
        Assert.True(wideNotice.ShowInTaskbar);
    }

    [AvaloniaFact]
    public async Task DialogBase_ShowBoundedAsyncWithoutOwnerAndApplyBoundsClampToDisplayWorkingArea()
    {
        const double oversizedWidth = 2400.0;
        var dialog = MessageDialog.Notice("Standalone", "No owner window.", "Close", width: oversizedWidth);
        var primary = dialog.Screens?.Primary;
        Assert.NotNull(primary);

        WindowStartupLocation? openedLocation = null;
        bool? openedShowInTaskbar = null;
        double? openedWidth = null;
        double? openedMaxHeight = null;
        dialog.Opened += (_, _) =>
        {
            openedLocation = dialog.WindowStartupLocation;
            openedShowInTaskbar = dialog.ShowInTaskbar;
            openedWidth = dialog.Width;
            openedMaxHeight = dialog.MaxHeight;
            dialog.CloseUnanswered();
        };

        var result = await dialog.ShowBoundedAsync(null);
        Assert.Null(result);
        Assert.Equal(WindowStartupLocation.CenterScreen, openedLocation);
        Assert.True(openedShowInTaskbar);
        var expectedWidth = WindowMetrics.DialogWidth(oversizedWidth, primary!.WorkingArea.Width, primary.Scaling);
        Assert.True(expectedWidth < oversizedWidth);
        Assert.Equal(expectedWidth, openedWidth);
        Assert.Equal(WindowMetrics.DialogMaxHeight(primary.WorkingArea.Height, primary.Scaling), openedMaxHeight);

        // Compact 1x and HiDPI working areas clamp both Width and MaxHeight (below DialogHeightCap).
        var bounded = MessageDialog.Notice("Compact", "Screen bound check.", "Close", width: 780.0);
        bounded.ApplyScreenBounds((new PixelRect(0, 0, 800, 600), 1.0));
        Assert.Equal(680.0, bounded.Width);
        Assert.Equal(478.0, bounded.MaxHeight);
        Assert.True(bounded.MaxHeight < WindowMetrics.DialogHeightCap);

        bounded.ApplyScreenBounds((new PixelRect(0, 0, 1600, 1000), 2.0));
        Assert.Equal(680.0, bounded.Width);
        Assert.Equal(393.0, bounded.MaxHeight);

        // Missing screen falls back cleanly to DesignedWidth and DialogHeightCap.
        bounded.ApplyScreenBounds(null);
        Assert.Equal(780.0, bounded.Width);
        Assert.Equal(WindowMetrics.DialogHeightCap, bounded.MaxHeight);
    }

    [AvaloniaFact]
    public void DialogBase_DisablesHorizontalBodyScrollAndStylesDoNotLeakPlainButtonForeground()
    {
        var app = Application.Current!;
        var previousTheme = app.RequestedThemeVariant;
        try
        {
            app.RequestedThemeVariant = ThemeVariant.Light;
            var notice = MessageDialog.StartupFailure("Launch blocked", "A long wrapping diagnostic message.", "Close");
            notice.Show();
            try
            {
                var scroll = FindVisualOrLogical<ScrollViewer>(notice, "BodyScrollViewer");
                Assert.NotNull(scroll);
                Assert.Equal(ScrollBarVisibility.Disabled, scroll!.HorizontalScrollBarVisibility);

                var plainButton = new Button { Content = "Plain" };
                var host = new Window { Content = plainButton };
                host.Show();
                try
                {
                    var plainFg = Assert.IsAssignableFrom<ISolidColorBrush>(plainButton.Foreground);
                    Assert.NotEqual(Colors.White, plainFg.Color);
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
            SetRawButtons(
                new DialogButton("Cancel", "cancel", DialogButtonKind.Secondary),
                new DialogButton("Save", "save", DialogButtonKind.Primary, IsDefault: true));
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
            SetRawButtons(
                new DialogButton("Cancel", "cancel", DialogButtonKind.Secondary),
                new DialogButton("Save", "save", DialogButtonKind.Primary, IsDefault: true));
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
