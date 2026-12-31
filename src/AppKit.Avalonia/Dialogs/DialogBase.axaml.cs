using AppKit.Avalonia.Controls;
using AppKit.Avalonia.I18n;
using AppKit.Avalonia.Platform;
using AppKit.Avalonia.Windowing;
using AppKit.Core.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AppKit.Avalonia.Dialogs;

/// <summary>Semantic button role inside a <see cref="DialogBase"/> footer.</summary>
public enum DialogButtonKind
{
    Secondary,
    Primary,
    Destructive,
}

/// <summary>Descriptor for a footer action button in <see cref="DialogBase"/>.</summary>
public sealed record DialogButton(
    string Label,
    string Tag,
    DialogButtonKind Kind = DialogButtonKind.Secondary,
    bool IsDefault = false);

/// <summary>
/// Shared modal dialog base with standard modal sizing, focus, and dismiss behavior:
/// fixed width <c>min(cap, 85% display)</c>, max height <c>min(680 px, 85% display - chrome)</c>,
/// scrollable body with fixed footer, safe initial focus (never on destructive actions),
/// IME-safe Escape / <c>Cmd/Ctrl+W</c> handling, commit-busy locking, and quit/unsaved-draft guards.
/// </summary>
public partial class DialogBase : Window
{
    private Control? _initialFocus;
    private bool _explicitInitialFocus;
    private bool _keepOpeningHeight;
    private bool _isBusy;
    private bool _bypassCloseGuard;
    private Task<bool>? _discardQuestion;
    private TaskCompletionSource<bool>? _commitCompletion;

    /// <summary>Designed width cap in DIPs before applying the 85% display bound.</summary>
    public double DesignedWidth { get; protected set; } = 440.0;

    /// <summary>Whether the user may dismiss this dialog via Escape, Cmd/Ctrl+W, or the window close button.</summary>
    public bool IsDismissable { get; init; } = true;

    /// <summary>Tag of the button that committed or closed the dialog, or <c>null</c> if dismissed.</summary>
    public string? Result { get; protected set; }

    /// <summary>True while an asynchronous commit operation is running and close paths are locked.</summary>
    internal bool IsBusy => _isBusy;

    /// <summary>Override in draft dialogs to report unsaved edits requiring discard confirmation.</summary>
    protected virtual bool HasUnsavedChanges => false;

    /// <summary>Localization keys used for the unsaved-changes confirmation prompt.</summary>
    protected virtual (string TitleKey, string MessageKey, string DiscardLabelKey, string CancelLabelKey) DiscardPrompt =>
        ("common.unsavedTitle", "common.unsavedMessage", "common.discard", "common.cancel");

    public DialogBase()
    {
        InitializeComponent();
        Width = DesignedWidth;
        MaxHeight = WindowMetrics.DialogHeightCap;

        CloseWindowShortcut.Attach(this, () => IsDismissable && !_isBusy);
    }

    /// <summary>Sets the scrollable main body content of the dialog.</summary>
    protected void SetBody(Control content)
    {
        DialogContent.Content = content;
    }

    /// <summary>Sets an optional top chrome band (tab strip, toolbar, filter row) above the scrolling body.</summary>
    protected void SetBand(Control? band)
    {
        BandContent.Content = band;
        var visible = band is not null;
        BandContent.IsVisible = visible;
        BandSeparator.IsVisible = visible;
    }

    /// <summary>Locks the dialog's height to its opening height (for tabbed dialogs so switching tabs never jumps).</summary>
    protected void KeepOpeningHeight() => _keepOpeningHeight = true;

    /// <summary>Explicitly designates which control receives focus when the dialog opens.</summary>
    protected void SetInitialFocus(Control? control)
    {
        _initialFocus = control;
        _explicitInitialFocus = true;
    }

    /// <summary>
    /// Populates the footer button bar using localization keys: secondary/cancel buttons are placed
    /// before primary and destructive buttons, destructive buttons are never default, and initial
    /// focus defaults safely to Cancel on destructive dialogs (or the dialog itself when no safe
    /// button exists).
    /// </summary>
    protected void SetButtons(params DialogButton[] buttons) => SetButtonsCore(buttons, localize: true);

    internal void SetRawButtons(params DialogButton[] buttons) => SetButtonsCore(buttons, localize: false);

    private void SetButtonsCore(DialogButton[] buttons, bool localize)
    {
        ArgumentNullException.ThrowIfNull(buttons);
        ButtonPanel.Children.Clear();

        var ordered = buttons
            .OrderBy(b => b.Kind switch
            {
                DialogButtonKind.Secondary => 0,
                DialogButtonKind.Primary => 1,
                DialogButtonKind.Destructive => 2,
                _ => 1,
            })
            .ToArray();

        var hasDestructive = ordered.Any(b => b.Kind == DialogButtonKind.Destructive);
        Button? firstSecondary = null;
        Button? firstPrimary = null;
        Button? explicitDefault = null;

        foreach (var spec in ordered)
        {
            var button = new Button
            {
                Tag = spec.Tag,
                MinWidth = 84,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };

            if (localize)
            {
                Localized.SetContent(button, spec.Label);
            }
            else
            {
                button.Content = spec.Label;
            }

            switch (spec.Kind)
            {
                case DialogButtonKind.Primary:
                    button.Classes.Add("accent");
                    firstPrimary ??= button;
                    break;
                case DialogButtonKind.Destructive:
                    button.Classes.Add("destructive");
                    break;
                default:
                    firstSecondary ??= button;
                    break;
            }

            // Safety rule: a destructive button is never the Enter default action.
            if (spec.IsDefault && spec.Kind != DialogButtonKind.Destructive)
            {
                button.IsDefault = true;
                explicitDefault ??= button;
            }

            button.Click += OnFooterButtonClick;
            ButtonPanel.Children.Add(button);
        }

        if (!_explicitInitialFocus)
        {
            if (hasDestructive)
            {
                // Focus Cancel/Secondary when present; otherwise focus the dialog itself (never destructive).
                _initialFocus = firstSecondary ?? (Control)this;
            }
            else
            {
                _initialFocus = explicitDefault ?? firstPrimary ?? firstSecondary ?? (Control)this;
            }
        }
    }

    /// <summary>Finds a rendered footer button by its <see cref="DialogButton.Tag"/>.</summary>
    public Button? FindFooterButton(string tag)
    {
        foreach (var child in ButtonPanel.Children)
        {
            if (child is Button button && string.Equals(button.Tag as string, tag, StringComparison.Ordinal))
            {
                return button;
            }
        }

        return null;
    }

    /// <summary>
    /// Applies target-display bounds (<c>min(cap, 85% display)</c> x <c>min(680, 85% display - chrome)</c>)
    /// before showing the dialog modally over <paramref name="owner"/> (or standalone when no visible,
    /// non-minimized owner is available).
    /// </summary>
    public async Task<string?> ShowBoundedAsync(Window? owner)
    {
        ApplyBounds(owner);

        if (ShowsOver(owner))
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            await ShowDialog(owner!);
        }
        else
        {
            await ShowStandaloneAsync(owner);
        }

        return Result;
    }

    /// <summary>Applies the modal display bounds for <paramref name="owner"/>'s screen prior to showing.</summary>
    internal void ApplyBounds(Window? owner)
    {
        var screen = owner?.Screens?.ScreenFromWindow(owner) ?? Screens?.Primary;
        ApplyScreenBounds(screen is null ? null : (screen.WorkingArea, screen.Scaling));
    }

    internal void ApplyScreenBounds((PixelRect WorkingArea, double Scaling)? screen)
    {
        if (screen is { } target)
        {
            Width = WindowMetrics.DialogWidth(DesignedWidth, target.WorkingArea.Width, target.Scaling);
            MaxHeight = WindowMetrics.DialogMaxHeight(target.WorkingArea.Height, target.Scaling);
        }
        else
        {
            Width = DesignedWidth;
            MaxHeight = WindowMetrics.DialogHeightCap;
        }
    }

    /// <summary>
    /// Settles an open dialog during application quit: waits for an in-flight commit or prompts
    /// the user to discard unsaved edits, closing the dialog without committing once settled.
    /// Returns <c>true</c> if quit may proceed, <c>false</c> if the user chose to keep editing.
    /// </summary>
    public async Task<bool> SettleForQuitAsync()
    {
        if (_commitCompletion is { } pendingCommit)
        {
            await pendingCommit.Task;
            if (!IsVisible)
            {
                return true;
            }
        }

        if (HasUnsavedChanges)
        {
            var discard = await ConfirmDiscardAsync();
            if (!discard)
            {
                return false;
            }
        }

        CloseUnanswered();
        return true;
    }

    /// <summary>Closes the dialog programmatically without committing and without triggering the dirty prompt.</summary>
    public void CloseUnanswered()
    {
        Result = null;
        _bypassCloseGuard = true;
        try
        {
            Close();
        }
        finally
        {
            _bypassCloseGuard = false;
        }
    }

    /// <summary>Commits the dialog with <paramref name="tag"/> and closes it cleanly.</summary>
    protected void Complete(string tag)
    {
        Result = tag;
        _bypassCloseGuard = true;
        try
        {
            Close();
        }
        finally
        {
            _bypassCloseGuard = false;
        }
    }

    /// <summary>Locks or unlocks dialog controls while an asynchronous commit is in progress.</summary>
    protected void SetBusy(bool busy)
    {
        _isBusy = busy;
        BandContent.IsEnabled = !busy;
        DialogContent.IsEnabled = !busy;
        ButtonPanel.IsEnabled = !busy;
    }

    /// <summary>
    /// Called when a footer button is clicked. Return <c>true</c> to accept and close with
    /// <paramref name="tag"/>, or <c>false</c> to keep the dialog open (e.g. inline validation failure).
    /// </summary>
    protected virtual Task<bool> TryCommitAsync(string tag) => Task.FromResult(true);

    /// <summary>
    /// Called when <see cref="TryCommitAsync"/> throws an unexpected exception so subclasses can
    /// present an inline error banner or log the failure without crashing the Avalonia dispatcher.
    /// </summary>
    protected virtual void OnCommitException(Exception exception)
    {
        Console.Error.WriteLine($"AppKit.DialogBase commit failed: {AppKit.Core.Logging.CredentialMask.Apply(exception.Message)}");
    }

    private static bool IsDismissTag(string tag) =>
        string.Equals(tag, "cancel", StringComparison.OrdinalIgnoreCase);

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        if (_keepOpeningHeight && Bounds.Height > 0)
        {
            Height = Math.Min(Bounds.Height, MaxHeight);
            SizeToContent = SizeToContent.Manual;
        }

        if (_initialFocus is { } target)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (IsVisible)
                {
                    target.Focus();
                }
            }, DispatcherPriority.Input);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled)
        {
            if (ComposingTextBox.IsFocusedElementComposing(this))
            {
                base.OnKeyDown(e);
                return;
            }

            e.Handled = true;
            if (IsDismissable && !_isBusy)
            {
                Close();
            }

            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);

        if (_bypassCloseGuard || SessionEnd.Is(e))
        {
            return;
        }

        if ((_isBusy || !IsDismissable) && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            return;
        }

        if (HasUnsavedChanges && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            _ = PromptAndCloseAsync();
        }
    }

    private async void OnFooterButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button { Tag: string tag })
        {
            return;
        }

        if (IsDismissTag(tag))
        {
            // An explicit footer Cancel button click is allowed even when IsDismissable == false
            // (which blocks window-chrome × and Escape); unsaved drafts still confirm discard.
            if (HasUnsavedChanges)
            {
                await PromptAndCloseAsync();
            }
            else
            {
                CloseUnanswered();
            }

            return;
        }

        _commitCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetBusy(true);
        try
        {
            var committed = await TryCommitAsync(tag);
            if (committed)
            {
                Complete(tag);
            }
        }
        catch (Exception ex)
        {
            OnCommitException(ex);
        }
        finally
        {
            SetBusy(false);
            _commitCompletion?.TrySetResult(true);
            _commitCompletion = null;
        }
    }

    private async Task PromptAndCloseAsync()
    {
        try
        {
            if (await ConfirmDiscardAsync())
            {
                CloseUnanswered();
            }
        }
        catch (Exception ex)
        {
            OnCommitException(ex);
        }
    }

    private Task<bool> ConfirmDiscardAsync()
    {
        if (_discardQuestion is not null)
        {
            return _discardQuestion;
        }

        var task = ShowDiscardConfirmationAsync();
        _discardQuestion = task;
        _ = task.ContinueWith(_ =>
        {
            if (ReferenceEquals(_discardQuestion, task))
            {
                _discardQuestion = null;
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return task;
    }

    private async Task<bool> ShowDiscardConfirmationAsync()
    {
        var (titleKey, messageKey, discardKey, cancelKey) = DiscardPrompt;
        var confirm = MessageDialog.Confirm(
            Localizer.T(titleKey),
            Localizer.T(messageKey),
            Localizer.T(discardKey),
            Localizer.T(cancelKey),
            destructive: true);
        var answer = await confirm.ShowBoundedAsync(this);
        return string.Equals(answer, MessageDialog.ConfirmTag, StringComparison.Ordinal);
    }

    private static bool ShowsOver(Window? owner) =>
        owner is not null && owner.IsVisible && owner.WindowState != WindowState.Minimized;

    private async Task ShowStandaloneAsync(Window? owner)
    {
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;

        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnSelfClosed(object? sender, EventArgs args) => closed.TrySetResult(true);
        void OnOwnerClosed(object? sender, EventArgs args) => CloseUnanswered();

        Closed += OnSelfClosed;
        if (owner is not null)
        {
            owner.Closed += OnOwnerClosed;
        }

        try
        {
            Show();
            await closed.Task;
        }
        finally
        {
            Closed -= OnSelfClosed;
            if (owner is not null)
            {
                owner.Closed -= OnOwnerClosed;
            }
        }
    }
}
