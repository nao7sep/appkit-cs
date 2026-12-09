using AppKit.Avalonia.I18n;
using AppKit.Core.I18n;
using Avalonia.Controls;
using Avalonia.Media;

namespace AppKit.Avalonia.Dialogs;

/// <summary>
/// Single-action informational or startup-failure notice dialog (<c>Close</c> or <c>Quit</c> footer).
/// </summary>
public class NoticeDialog : DialogBase
{
    public const string CloseTag = "close";

    public NoticeDialog(
        string titleKey,
        string messageKey,
        string closeLabelKey,
        double width = 440.0)
    {
        DesignedWidth = width;
        Localized.SetTitle(this, titleKey);

        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        Localized.SetText(text, messageKey);
        SetBody(text);

        SetButtons(new DialogButton(closeLabelKey, CloseTag, DialogButtonKind.Primary, IsDefault: true));
    }

    private NoticeDialog(string title, string message, string closeLabel, double width, bool rawMarker)
    {
        _ = rawMarker;
        DesignedWidth = width;
        Title = title;

        SetBody(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
        });

        SetButtons(new DialogButton(closeLabel, CloseTag, DialogButtonKind.Primary, IsDefault: true, IsRawLabel: true));
    }

    /// <summary>Creates a notice dialog from pre-formatted strings (or joined paragraphs).</summary>
    public static NoticeDialog CreateRaw(
        string title,
        string message,
        string closeLabel = "Close",
        double width = 440.0) =>
        new(title, message, closeLabel, width, rawMarker: true);

    /// <summary>Creates a notice dialog from one or more deferred <see cref="Message"/> paragraphs.</summary>
    public static NoticeDialog Create(
        string title,
        IReadOnlyList<Message> paragraphs,
        string closeLabel = "Close",
        double width = 440.0)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        var body = string.Join("\n\n", paragraphs.Select(Localizer.Of));
        return CreateRaw(title, body, closeLabel, width);
    }

    /// <summary>Creates a standalone startup-failure notice window shown when launch cannot continue.</summary>
    public static NoticeDialog CreateStartupFailure(
        string title,
        string message,
        string quitLabel = "Quit",
        double width = 480.0)
    {
        var dialog = CreateRaw(title, message, quitLabel, width);
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.ShowInTaskbar = true;
        dialog.ApplyBounds(null);
        return dialog;
    }
}
