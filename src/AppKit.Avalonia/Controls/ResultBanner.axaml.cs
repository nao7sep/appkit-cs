using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AppKit.Avalonia.Controls;

/// <summary>Visual and assistive-technology severity for <see cref="ResultBanner"/>.</summary>
public enum ResultBannerSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>
/// Reusable inline error/warning/info banner (<c>Border &gt; Grid(*,Auto) &gt; [ScrollViewer &gt; TextBlock, Close Button]</c>)
/// used across main windows and dialogs. Automatically hides when <see cref="Message"/> is empty.
/// </summary>
public partial class ResultBanner : UserControl
{
    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<ResultBanner, string?>(nameof(Message));

    public static readonly StyledProperty<ResultBannerSeverity> SeverityProperty =
        AvaloniaProperty.Register<ResultBanner, ResultBannerSeverity>(
            nameof(Severity),
            defaultValue: ResultBannerSeverity.Error);

    public static readonly StyledProperty<string?> DismissLabelProperty =
        AvaloniaProperty.Register<ResultBanner, string?>(nameof(DismissLabel), defaultValue: "Dismiss");

    public static readonly StyledProperty<bool> IsDismissibleProperty =
        AvaloniaProperty.Register<ResultBanner, bool>(nameof(IsDismissible), defaultValue: true);

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public ResultBannerSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public string? DismissLabel
    {
        get => GetValue(DismissLabelProperty);
        set => SetValue(DismissLabelProperty, value);
    }

    public bool IsDismissible
    {
        get => GetValue(IsDismissibleProperty);
        set => SetValue(IsDismissibleProperty, value);
    }

    /// <summary>Raised when the user clicks the banner's dismiss button.</summary>
    public event EventHandler? Dismissed;

    public ResultBanner()
    {
        InitializeComponent();
        SyncState();
    }

    /// <summary>Shows the banner with the specified message and severity.</summary>
    public void Show(string message, ResultBannerSeverity severity = ResultBannerSeverity.Error)
    {
        Severity = severity;
        Message = message;
    }

    /// <summary>Clears the message and hides the banner without detaching an active binding.</summary>
    public void Clear() => SetCurrentValue(MessageProperty, null);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MessageProperty ||
            change.Property == SeverityProperty ||
            change.Property == DismissLabelProperty ||
            change.Property == IsDismissibleProperty)
        {
            SyncState();
        }
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Clear();
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void SyncState()
    {
        var hasMessage = !string.IsNullOrWhiteSpace(Message);
        IsVisible = hasMessage;
        MessageText.Text = Message ?? string.Empty;
        CloseButton.IsVisible = IsDismissible;

        var dismissText = string.IsNullOrWhiteSpace(DismissLabel) ? "Dismiss" : DismissLabel;
        AutomationProperties.SetName(CloseButton, dismissText);
        ToolTip.SetTip(CloseButton, dismissText);

        BannerBorder.Classes.Set("error", Severity == ResultBannerSeverity.Error);
        BannerBorder.Classes.Set("warning", Severity == ResultBannerSeverity.Warning);
        BannerBorder.Classes.Set("info", Severity == ResultBannerSeverity.Info);

        var liveSetting = Severity == ResultBannerSeverity.Error
            ? AutomationLiveSetting.Assertive
            : AutomationLiveSetting.Polite;
        // Keep a single leaf live region on MessageText (TextBlockAutomationPeer emits UIA
        // LiveRegionChanged); BannerBorder holds only the accessible region name.
        AutomationProperties.SetName(BannerBorder, Message ?? string.Empty);
        AutomationProperties.SetLiveSetting(BannerBorder, AutomationLiveSetting.Off);
        AutomationProperties.SetLiveSetting(MessageText, liveSetting);
    }
}
