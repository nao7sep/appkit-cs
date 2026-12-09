using AppKit.Avalonia.I18n;
using AppKit.Core.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AppKit.Avalonia.Dialogs;

/// <summary>
/// Standardized confirmation dialog with safe initial focus on Cancel whenever the confirmation
/// action is destructive, optional "Don't ask again" checkbox, and optional bounded target list.
/// </summary>
public class ConfirmDialog : DialogBase
{
    public const string CancelTag = "cancel";
    public const string ConfirmTag = "confirm";
    public const int DefaultMaxShownItems = 5;

    private CheckBox? _checkBox;

    /// <summary>True when the optional checkbox was displayed and checked by the user.</summary>
    public bool IsChecked => _checkBox?.IsChecked == true;

    public ConfirmDialog(
        string titleKey,
        string messageKey,
        string confirmLabelKey,
        string cancelLabelKey,
        bool destructive = true,
        string? checkBoxKey = null,
        IReadOnlyList<string>? items = null,
        Func<int, string>? moreItemsFormatter = null,
        double width = 440.0)
    {
        DesignedWidth = width;
        Localized.SetTitle(this, titleKey);

        var body = BuildBody(
            isRaw: false,
            messageTextOrKey: messageKey,
            checkBoxTextOrKey: checkBoxKey,
            items: items,
            moreItemsFormatter: moreItemsFormatter);
        SetBody(body);

        ConfigureButtons(confirmLabelKey, cancelLabelKey, destructive, isRawLabels: false);
    }

    private ConfirmDialog(
        string title,
        string message,
        string confirmLabel,
        string cancelLabel,
        bool destructive,
        string? checkBoxLabel,
        IReadOnlyList<string>? items,
        Func<int, string>? moreItemsFormatter,
        double width,
        bool rawMarker)
    {
        _ = rawMarker;
        DesignedWidth = width;
        Title = title;

        var body = BuildBody(
            isRaw: true,
            messageTextOrKey: message,
            checkBoxTextOrKey: checkBoxLabel,
            items: items,
            moreItemsFormatter: moreItemsFormatter);
        SetBody(body);

        ConfigureButtons(confirmLabel, cancelLabel, destructive, isRawLabels: true);
    }

    /// <summary>Creates a confirmation dialog from already-formatted strings (or localized <see cref="Message"/> values).</summary>
    public static ConfirmDialog CreateRaw(
        string title,
        string message,
        string confirmLabel,
        string cancelLabel = "Cancel",
        bool destructive = true,
        string? checkBoxLabel = null,
        IReadOnlyList<string>? items = null,
        Func<int, string>? moreItemsFormatter = null,
        double width = 440.0) =>
        new(title, message, confirmLabel, cancelLabel, destructive, checkBoxLabel, items, moreItemsFormatter, width, rawMarker: true);

    public static async Task<bool> AskAsync(
        Window? owner,
        string title,
        string message,
        string confirmLabel,
        string cancelLabel = "Cancel",
        bool destructive = true,
        double width = 440.0)
    {
        var dialog = CreateRaw(title, message, confirmLabel, cancelLabel, destructive, width: width);
        var result = await dialog.ShowBoundedAsync(owner);
        return string.Equals(result, ConfirmTag, StringComparison.Ordinal);
    }

    private void ConfigureButtons(string confirmLabel, string cancelLabel, bool destructive, bool isRawLabels)
    {
        var confirmKind = destructive ? DialogButtonKind.Destructive : DialogButtonKind.Primary;
        SetButtons(
            new DialogButton(cancelLabel, CancelTag, DialogButtonKind.Secondary, IsDefault: destructive, IsRawLabel: isRawLabels),
            new DialogButton(confirmLabel, ConfirmTag, confirmKind, IsDefault: !destructive, IsRawLabel: isRawLabels));
    }

    private Control BuildBody(
        bool isRaw,
        string messageTextOrKey,
        string? checkBoxTextOrKey,
        IReadOnlyList<string>? items,
        Func<int, string>? moreItemsFormatter)
    {
        var stack = new StackPanel { Spacing = 12 };

        var messageBlock = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (isRaw)
        {
            messageBlock.Text = messageTextOrKey;
        }
        else
        {
            Localized.SetText(messageBlock, messageTextOrKey);
        }

        stack.Children.Add(messageBlock);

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

        if (!string.IsNullOrWhiteSpace(checkBoxTextOrKey))
        {
            _checkBox = new CheckBox { Margin = new Thickness(0, 4, 0, 0) };
            if (isRaw)
            {
                _checkBox.Content = checkBoxTextOrKey;
            }
            else
            {
                Localized.SetContent(_checkBox, checkBoxTextOrKey);
            }

            stack.Children.Add(_checkBox);
        }

        return stack;
    }
}
