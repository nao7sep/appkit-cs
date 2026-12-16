using AppKit.Avalonia.I18n;
using AppKit.Core.I18n;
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
/// Standardized quit/close prompt when saving failed or has not finished by the exit deadline:
/// Cancel, Retry (default and initially focused so pending work is protected), and Quit anyway (destructive).
/// </summary>
public class UnsavedQuitDialog : DialogBase
{
    public const string CancelTag = "cancel";
    public const string RetryTag = "retry";
    public const string QuitAnywayTag = "quitAnyway";
    public const double DefaultWidth = 480.0;

    /// <summary>Creates a localized quit prompt bound to live <see cref="Localizer"/> resource keys.</summary>
    public UnsavedQuitDialog(
        string titleKey,
        string messageKey,
        string retryLabelKey,
        string quitAnywayLabelKey,
        string cancelLabelKey = "common.cancel",
        double width = DefaultWidth)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(titleKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(retryLabelKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(quitAnywayLabelKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(cancelLabelKey);

        DesignedWidth = width;
        Width = width;
        Localized.SetTitle(this, titleKey);

        var body = new StackPanel { Spacing = 10 };
        var text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
        };
        Localized.SetText(text, messageKey);
        body.Children.Add(text);
        SetBody(body);

        ConfigureButtons(retryLabelKey, quitAnywayLabelKey, cancelLabelKey, isRawLabels: false);
    }

    private UnsavedQuitDialog(
        string title,
        IReadOnlyList<string> paragraphs,
        string retryLabel,
        string quitAnywayLabel,
        string cancelLabel,
        double width,
        bool rawMarker)
    {
        _ = rawMarker;
        ArgumentNullException.ThrowIfNull(paragraphs);

        DesignedWidth = width;
        Width = width;
        Title = title;

        var body = new StackPanel { Spacing = 10 };
        foreach (var paragraph in paragraphs)
        {
            body.Children.Add(new TextBlock
            {
                Text = paragraph,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
            });
        }

        SetBody(body);
        ConfigureButtons(retryLabel, quitAnywayLabel, cancelLabel, isRawLabels: true);
    }

    /// <summary>The user's resolved choice after the dialog closes.</summary>
    public UnsavedQuitChoice Choice => Result switch
    {
        RetryTag => UnsavedQuitChoice.Retry,
        QuitAnywayTag => UnsavedQuitChoice.QuitAnyway,
        _ => UnsavedQuitChoice.Stay,
    };

    /// <summary>Creates a quit prompt from pre-formatted raw strings.</summary>
    public static UnsavedQuitDialog CreateRaw(
        string title,
        IReadOnlyList<string> paragraphs,
        string retryLabel = "Retry",
        string quitAnywayLabel = "Quit anyway",
        string cancelLabel = "Cancel",
        double width = DefaultWidth) =>
        new(title, paragraphs, retryLabel, quitAnywayLabel, cancelLabel, width, rawMarker: true);

    /// <summary>Creates a quit prompt from a single pre-formatted message string.</summary>
    public static UnsavedQuitDialog CreateRaw(
        string title,
        string message,
        string retryLabel = "Retry",
        string quitAnywayLabel = "Quit anyway",
        string cancelLabel = "Cancel",
        double width = DefaultWidth) =>
        CreateRaw(title, [message], retryLabel, quitAnywayLabel, cancelLabel, width);

    /// <summary>Creates a quit prompt by formatting one or more <see cref="Message"/> paragraphs via <see cref="Localizer"/>.</summary>
    public static UnsavedQuitDialog Create(
        string title,
        IReadOnlyList<Message> paragraphs,
        string retryLabel = "Retry",
        string quitAnywayLabel = "Quit anyway",
        string cancelLabel = "Cancel",
        double width = DefaultWidth)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        var formatted = paragraphs.Select(Localizer.Of).ToArray();
        return CreateRaw(title, formatted, retryLabel, quitAnywayLabel, cancelLabel, width);
    }

    /// <summary>Shows a formatted <see cref="Message"/>-paragraph quit prompt modally and returns the chosen action.</summary>
    public static async Task<UnsavedQuitChoice> AskAsync(
        Window? owner,
        string title,
        IReadOnlyList<Message> paragraphs,
        string retryLabel = "Retry",
        string quitAnywayLabel = "Quit anyway",
        string cancelLabel = "Cancel",
        double width = DefaultWidth)
    {
        var dialog = Create(title, paragraphs, retryLabel, quitAnywayLabel, cancelLabel, width);
        await dialog.ShowBoundedAsync(owner);
        return dialog.Choice;
    }

    /// <summary>Shows a raw-text quit prompt modally and returns the chosen action.</summary>
    public static async Task<UnsavedQuitChoice> AskRawAsync(
        Window? owner,
        string title,
        IReadOnlyList<string> paragraphs,
        string retryLabel = "Retry",
        string quitAnywayLabel = "Quit anyway",
        string cancelLabel = "Cancel",
        double width = DefaultWidth)
    {
        var dialog = CreateRaw(title, paragraphs, retryLabel, quitAnywayLabel, cancelLabel, width);
        await dialog.ShowBoundedAsync(owner);
        return dialog.Choice;
    }

    /// <summary>Shows a single-message raw-text quit prompt modally and returns the chosen action.</summary>
    public static Task<UnsavedQuitChoice> AskRawAsync(
        Window? owner,
        string title,
        string message,
        string retryLabel = "Retry",
        string quitAnywayLabel = "Quit anyway",
        string cancelLabel = "Cancel",
        double width = DefaultWidth) =>
        AskRawAsync(owner, title, [message], retryLabel, quitAnywayLabel, cancelLabel, width);

    private void ConfigureButtons(string retryLabel, string quitAnywayLabel, string cancelLabel, bool isRawLabels)
    {
        SetButtons(
            new DialogButton(cancelLabel, CancelTag, DialogButtonKind.Secondary, IsRawLabel: isRawLabels),
            new DialogButton(retryLabel, RetryTag, DialogButtonKind.Primary, IsDefault: true, IsRawLabel: isRawLabels),
            new DialogButton(quitAnywayLabel, QuitAnywayTag, DialogButtonKind.Destructive, IsRawLabel: isRawLabels));

        SetInitialFocus(FindFooterButton(RetryTag));
    }
}
