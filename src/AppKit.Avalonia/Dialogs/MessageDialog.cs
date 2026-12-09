using AppKit.Avalonia.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AppKit.Avalonia.Dialogs;

/// <summary>
/// Flexible multi-choice message dialog supporting arbitrary <see cref="DialogButton"/> choices,
/// optional checkbox, and non-dismissible fatal halts.
/// </summary>
public class MessageDialog : DialogBase
{
    private readonly CheckBox? _checkBox;

    public bool IsChecked => _checkBox?.IsChecked == true;

    public MessageDialog(
        string title,
        string message,
        IReadOnlyList<DialogButton> buttons,
        bool isRawTitleAndMessage = true,
        string? checkBoxLabel = null,
        bool dismissable = true,
        double width = 440.0)
    {
        ArgumentNullException.ThrowIfNull(buttons);
        DesignedWidth = width;
        IsDismissable = dismissable;

        if (isRawTitleAndMessage)
        {
            Title = title;
        }
        else
        {
            Localized.SetTitle(this, title);
        }

        var stack = new StackPanel { Spacing = 12 };
        var bodyText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (isRawTitleAndMessage)
        {
            bodyText.Text = message;
        }
        else
        {
            Localized.SetText(bodyText, message);
        }

        stack.Children.Add(bodyText);

        if (!string.IsNullOrWhiteSpace(checkBoxLabel))
        {
            _checkBox = new CheckBox { Margin = new Thickness(0, 4, 0, 0) };
            if (isRawTitleAndMessage)
            {
                _checkBox.Content = checkBoxLabel;
            }
            else
            {
                Localized.SetContent(_checkBox, checkBoxLabel);
            }

            stack.Children.Add(_checkBox);
        }

        SetBody(stack);
        SetButtons([.. buttons]);

        if (!dismissable)
        {
            SetInitialFocus(this);
        }
    }
}
