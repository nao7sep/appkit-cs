using AppKit.Core.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AppKit.Avalonia.Dialogs;

/// <summary>User choice when closing or quitting encounters unsaved or still-saving work.</summary>
public enum UnsavedQuitChoice
{
    /// <summary>Cancel, Escape, or window close: abort closing/quitting and keep editing.</summary>
    Stay,

    /// <summary>Wait again for an in-flight save or retry a failed save before closing/quitting.</summary>
    Retry,

    /// <summary>Proceed without saving the pending changes.</summary>
    QuitAnyway,
}

/// <summary>
/// Unified modal message dialog accepting pre-formatted text with static factories for
/// confirmations, single-action notices, startup failures, and unsaved-quit prompts.
/// </summary>
public class MessageDialog : DialogBase
{
    public const string CancelTag = "cancel";
    public const string ConfirmTag = "confirm";
    public const string CloseTag = "close";
    public const string RetryTag = "retry";
    public const string QuitAnywayTag = "quitAnyway";
    public const double DefaultWidth = 440.0;
    public const double WideWidth = 480.0;
    public const int DefaultMaxShownItems = 5;

    private readonly CheckBox? _checkBox;

    /// <summary>True when the optional checkbox was displayed and checked by the user.</summary>
    public bool IsChecked => _checkBox?.IsChecked == true;

    /// <summary>The user's resolved choice after an <see cref="UnsavedQuit"/> dialog closes.</summary>
    public UnsavedQuitChoice QuitChoice => Result switch
    {
        RetryTag => UnsavedQuitChoice.Retry,
        QuitAnywayTag => UnsavedQuitChoice.QuitAnyway,
        _ => UnsavedQuitChoice.Stay,
    };

    public MessageDialog(
        string title,
        string message,
        IReadOnlyList<DialogButton> buttons,
        string? checkBoxLabel = null,
        IReadOnlyList<string>? items = null,
        Func<int, string>? moreItemsFormatter = null,
        bool dismissable = true,
        double width = DefaultWidth)
        : this(title, [message], buttons, checkBoxLabel, items, moreItemsFormatter, dismissable, width)
    {
    }

    private MessageDialog(
        string title,
        IReadOnlyList<string> paragraphs,
        IReadOnlyList<DialogButton> buttons,
        string? checkBoxLabel,
        IReadOnlyList<string>? items,
        Func<int, string>? moreItemsFormatter,
        bool dismissable,
        double width)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        ArgumentNullException.ThrowIfNull(buttons);

        DesignedWidth = width;
        Width = width;
        IsDismissable = dismissable;
        Title = title;

        var stack = new StackPanel { Spacing = 12 };
        foreach (var paragraph in paragraphs)
        {
            stack.Children.Add(new TextBlock
            {
                Text = paragraph,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (items is { Count: > 0 })
        {
            var listPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 2, 0, 2) };
            var visibleCount = Math.Min(items.Count, DefaultMaxShownItems);
            for (var i = 0; i < visibleCount; i++)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = items[i],
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Opacity = 0.85,
                });
            }

            if (items.Count > visibleCount)
            {
                var remaining = items.Count - visibleCount;
                var moreText = moreItemsFormatter is not null
                    ? moreItemsFormatter(remaining)
                    : $"…and {remaining} more";
                listPanel.Children.Add(new TextBlock
                {
                    Text = moreText,
                    Opacity = 0.7,
                });
            }

            stack.Children.Add(listPanel);
        }

        if (!string.IsNullOrWhiteSpace(checkBoxLabel))
        {
            _checkBox = new CheckBox
            {
                Content = checkBoxLabel,
                Margin = new Thickness(0, 4, 0, 0),
            };
            stack.Children.Add(_checkBox);
        }

        SetBody(stack);
        SetRawButtons([.. buttons]);

        if (!dismissable)
        {
            SetInitialFocus(this);
        }
    }

    /// <summary>Creates a confirmation dialog with safe focus on Cancel when <paramref name="destructive"/> is true.</summary>
    public static MessageDialog Confirm(
        string title,
        string message,
        string confirmLabel,
        string cancelLabel,
        bool destructive = true,
        string? checkBoxLabel = null,
        IReadOnlyList<string>? items = null,
        Func<int, string>? moreItemsFormatter = null,
        double width = DefaultWidth)
    {
        var confirmKind = destructive ? DialogButtonKind.Destructive : DialogButtonKind.Primary;
        return new MessageDialog(
            title,
            message,
            [
                new DialogButton(cancelLabel, CancelTag, DialogButtonKind.Secondary, IsDefault: destructive),
                new DialogButton(confirmLabel, ConfirmTag, confirmKind, IsDefault: !destructive),
            ],
            checkBoxLabel: checkBoxLabel,
            items: items,
            moreItemsFormatter: moreItemsFormatter,
            width: width);
    }

    /// <summary>Shows a confirmation dialog modally and returns <c>true</c> only if the user confirmed.</summary>
    public static async Task<bool> AskConfirmAsync(
        Window? owner,
        string title,
        string message,
        string confirmLabel,
        string cancelLabel,
        bool destructive = true,
        double width = DefaultWidth)
    {
        var dialog = Confirm(title, message, confirmLabel, cancelLabel, destructive, width: width);
        var result = await dialog.ShowBoundedAsync(owner);
        return string.Equals(result, ConfirmTag, StringComparison.Ordinal);
    }

    /// <summary>Creates a single-action informational notice dialog.</summary>
    public static MessageDialog Notice(
        string title,
        string message,
        string closeLabel,
        double width = DefaultWidth) =>
        new(
            title,
            message,
            [new DialogButton(closeLabel, CloseTag, DialogButtonKind.Primary, IsDefault: true)],
            width: width);

    /// <summary>Creates a single-action notice dialog from one or more deferred <see cref="Message"/> paragraphs.</summary>
    public static MessageDialog Notice(
        string title,
        IReadOnlyList<Message> paragraphs,
        string closeLabel,
        double width = DefaultWidth)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        return new MessageDialog(
            title,
            paragraphs.Select(Localizer.Of).ToArray(),
            [new DialogButton(closeLabel, CloseTag, DialogButtonKind.Primary, IsDefault: true)],
            checkBoxLabel: null,
            items: null,
            moreItemsFormatter: null,
            dismissable: true,
            width: width);
    }

    /// <summary>Creates a standalone startup-failure notice window shown when launch cannot continue.</summary>
    public static MessageDialog StartupFailure(
        string title,
        string message,
        string quitLabel,
        double width = WideWidth)
    {
        var dialog = Notice(title, message, quitLabel, width);
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.ShowInTaskbar = true;
        dialog.ApplyBounds(null);
        return dialog;
    }

    /// <summary>Creates a quit/close prompt with Cancel, Retry (default &amp; focused), and Quit anyway (destructive).</summary>
    public static MessageDialog UnsavedQuit(
        string title,
        string message,
        string retryLabel,
        string quitAnywayLabel,
        string cancelLabel,
        double width = WideWidth) =>
        UnsavedQuit(title, [message], retryLabel, quitAnywayLabel, cancelLabel, width);

    /// <summary>Creates a quit/close prompt from one or more deferred <see cref="Message"/> paragraphs.</summary>
    public static MessageDialog UnsavedQuit(
        string title,
        IReadOnlyList<Message> paragraphs,
        string retryLabel,
        string quitAnywayLabel,
        string cancelLabel,
        double width = WideWidth)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        return UnsavedQuit(title, paragraphs.Select(Localizer.Of).ToArray(), retryLabel, quitAnywayLabel, cancelLabel, width);
    }

    /// <summary>Creates a quit/close prompt from one or more pre-formatted paragraphs.</summary>
    public static MessageDialog UnsavedQuit(
        string title,
        IReadOnlyList<string> paragraphs,
        string retryLabel,
        string quitAnywayLabel,
        string cancelLabel,
        double width = WideWidth)
    {
        var dialog = new MessageDialog(
            title,
            paragraphs,
            [
                new DialogButton(cancelLabel, CancelTag, DialogButtonKind.Secondary),
                new DialogButton(retryLabel, RetryTag, DialogButtonKind.Primary, IsDefault: true),
                new DialogButton(quitAnywayLabel, QuitAnywayTag, DialogButtonKind.Destructive),
            ],
            checkBoxLabel: null,
            items: null,
            moreItemsFormatter: null,
            dismissable: true,
            width: width);
        dialog.SetInitialFocus(dialog.FindFooterButton(RetryTag));
        return dialog;
    }
}
