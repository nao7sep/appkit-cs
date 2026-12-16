using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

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

    public static readonly StyledProperty<string?> CountTextProperty =
        AvaloniaProperty.Register<ResultBanner, string?>(nameof(CountText));

    public static readonly StyledProperty<bool> IsBarProperty =
        AvaloniaProperty.Register<ResultBanner, bool>(nameof(IsBar));

    public static readonly StyledProperty<ICommand?> DismissCommandProperty =
        AvaloniaProperty.Register<ResultBanner, ICommand?>(nameof(DismissCommand));

    public static readonly StyledProperty<AutomationLiveSetting?> LiveSettingProperty =
        AvaloniaProperty.Register<ResultBanner, AutomationLiveSetting?>(nameof(LiveSetting));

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

    /// <summary>Optional secondary count text shown before the dismiss button (for stacked errors).</summary>
    public string? CountText
    {
        get => GetValue(CountTextProperty);
        set => SetValue(CountTextProperty, value);
    }

    /// <summary>Renders as a full-width docked bar (bottom hairline only, square corners) instead of an inset card.</summary>
    public bool IsBar
    {
        get => GetValue(IsBarProperty);
        set => SetValue(IsBarProperty, value);
    }

    /// <summary>Optional command executed when the user clicks the dismiss button.</summary>
    public ICommand? DismissCommand
    {
        get => GetValue(DismissCommandProperty);
        set => SetValue(DismissCommandProperty, value);
    }

    /// <summary>Optional explicit assistive-technology live setting; null derives from <see cref="Severity"/>.</summary>
    public AutomationLiveSetting? LiveSetting
    {
        get => GetValue(LiveSettingProperty);
        set => SetValue(LiveSettingProperty, value);
    }

    /// <summary>Raised when the user clicks the banner's dismiss button.</summary>
    public event EventHandler? Dismissed;

    private ICommand? _subscribedCommand;
    private bool _attached;

    public ResultBanner()
    {
        InitializeComponent();
        SyncState();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        SubscribeCommand(DismissCommand);
        SyncDismissEnabled();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        SubscribeCommand(null);
        base.OnDetachedFromVisualTree(e);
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
        if (change.Property == DismissCommandProperty)
        {
            if (_attached)
            {
                SubscribeCommand(DismissCommand);
            }
            SyncDismissEnabled();
            return;
        }

        if (change.Property == MessageProperty ||
            change.Property == SeverityProperty ||
            change.Property == DismissLabelProperty ||
            change.Property == IsDismissibleProperty ||
            change.Property == CountTextProperty ||
            change.Property == IsBarProperty ||
            change.Property == LiveSettingProperty)
        {
            SyncState();
        }
    }

    private void SubscribeCommand(ICommand? command)
    {
        if (ReferenceEquals(_subscribedCommand, command))
        {
            return;
        }

        if (_subscribedCommand is not null)
        {
            _subscribedCommand.CanExecuteChanged -= OnCommandCanExecuteChanged;
        }

        _subscribedCommand = command;
        if (_subscribedCommand is not null)
        {
            _subscribedCommand.CanExecuteChanged += OnCommandCanExecuteChanged;
        }
    }

    private void OnCommandCanExecuteChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            SyncDismissEnabled();
        }
        else
        {
            Dispatcher.UIThread.Post(SyncDismissEnabled);
        }
    }

    private void SyncDismissEnabled()
    {
        CloseButton.IsEnabled = DismissCommand is null || DismissCommand.CanExecute(null);
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        if (DismissCommand is { } command)
        {
            if (!command.CanExecute(null))
            {
                return;
            }

            command.Execute(null);
        }
        else
        {
            Clear();
        }

        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void SyncState()
    {
        var hasMessage = !string.IsNullOrWhiteSpace(Message);
        IsVisible = hasMessage;
        MessageText.Text = Message ?? string.Empty;
        var hasCount = !string.IsNullOrWhiteSpace(CountText);
        CountLabel.IsVisible = hasCount;
        CountLabel.Text = CountText ?? string.Empty;
        CloseButton.IsVisible = IsDismissible;
        SyncDismissEnabled();

        var dismissText = string.IsNullOrWhiteSpace(DismissLabel) ? "Dismiss" : DismissLabel;
        AutomationProperties.SetName(CloseButton, dismissText);
        ToolTip.SetTip(CloseButton, dismissText);

        BannerBorder.Classes.Set("bar", IsBar);
        BannerBorder.Classes.Set("error", Severity == ResultBannerSeverity.Error);
        BannerBorder.Classes.Set("warning", Severity == ResultBannerSeverity.Warning);
        BannerBorder.Classes.Set("info", Severity == ResultBannerSeverity.Info);

        var liveSetting = LiveSetting ?? (Severity == ResultBannerSeverity.Error
            ? AutomationLiveSetting.Assertive
            : AutomationLiveSetting.Polite);
        // Keep a single leaf live region on MessageText (TextBlockAutomationPeer emits UIA
        // LiveRegionChanged); BannerBorder holds only the accessible region name.
        AutomationProperties.SetName(BannerBorder, Message ?? string.Empty);
        AutomationProperties.SetLiveSetting(BannerBorder, AutomationLiveSetting.Off);
        AutomationProperties.SetLiveSetting(MessageText, liveSetting);
    }
}
