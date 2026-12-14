using AppKit.Avalonia.Controls;
using AppKit.Avalonia.I18n;
using AppKit.Core.Logging;
using AppKit.Core.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AppKit.Avalonia.Dialogs;

/// <summary>Metadata and optional localized label/link overrides for <see cref="AboutDialog"/>.</summary>
public sealed record AboutInfo
{
    public required string AppName { get; init; }
    public required string Version { get; init; }
    public string? Description { get; init; }
    public string? DescriptionKey { get; init; }

    public string? Title { get; init; }
    public string? TitleKey { get; init; }

    public string? GitHubUrl { get; init; }
    public string? XUrl { get; init; }
    public string? Email { get; init; }

    public string GitHubLabel { get; init; } = "GitHub";
    public string? GitHubLabelKey { get; init; }
    public string XLabel { get; init; } = "X";
    public string? XLabelKey { get; init; }

    public string CopyEmailLabel { get; init; } = "Copy";
    public string? CopyEmailLabelKey { get; init; }
    public string EmailCopiedLabel { get; init; } = "Copied";
    public string? EmailCopiedLabelKey { get; init; }

    public string CloseLabel { get; init; } = "Close";
    public string? CloseLabelKey { get; init; }

    public string? Copyright { get; init; }
    public string? License { get; init; }
    public string? LicenseKey { get; init; }

    public double Width { get; init; } = 420.0;

    /// <summary>Formats a user-facing inline error message when launching an external link fails.</summary>
    public Func<string, Exception, string>? FormatLaunchError { get; init; }

    /// <summary>Formats a user-facing inline error message when copying the email address fails.</summary>
    public Func<string, Exception, string>? FormatCopyError { get; init; }

    /// <summary>Optional URI launcher override for unit testing (defaults to <c>TopLevel.Launcher.LaunchUriAsync</c>).</summary>
    public Func<Uri, Task<bool>>? LaunchUriAsync { get; init; }

    /// <summary>Optional clipboard writer override for unit testing (defaults to <c>TopLevel.Clipboard.SetTextAsync</c>, throwing <see cref="InvalidOperationException"/> when unavailable).</summary>
    public Func<string, Task>? CopyTextAsync { get; init; }

    public IAppLogger? Logger { get; init; }
}

/// <summary>
/// Standardized localized About dialog displaying product name, version, description,
/// side-by-side GitHub &amp; X external link buttons using Avalonia's built-in <c>TopLevel.Launcher</c>,
/// optional selectable public email address paired with a compact Copy button,
/// an inline <see cref="ResultBanner"/> for launch/copy failures, and copyright/MIT notice.
/// </summary>
public class AboutDialog : DialogBase
{
    public const string CloseTag = "close";
    private const string ExternalLinkGeometryData =
        "M7.8,6.1 V10.35 H0.65 V3.2 H5.0 M6.3,0.65 H10.35 V4.7 M10.35,0.65 L5.2,5.8";
    private static readonly TimeSpan CopiedFeedbackDuration = TimeSpan.FromSeconds(2);

    private readonly AboutInfo _info;
    private readonly ResultBanner _errorBanner;
    private readonly Button? _copyEmailButton;
    private IDisposable? _copiedFeedbackTimer;
    private int _copyGeneration;
    private bool _isClosed;

    /// <summary>Inline launch- and copy-error banner exposed for testing and inspection.</summary>
    public ResultBanner ErrorBanner => _errorBanner;

    internal Func<TimeSpan, Action, IDisposable> ScheduleOnce { get; set; } =
        static (delay, callback) => DispatcherTimer.RunOnce(callback, delay);

    public AboutDialog(AboutInfo info)
    {
        _info = info ?? throw new ArgumentNullException(nameof(info));
        DesignedWidth = info.Width;

        if (!string.IsNullOrWhiteSpace(info.TitleKey))
        {
            Localized.SetTitle(this, info.TitleKey);
        }
        else
        {
            Title = info.Title ?? $"About {info.AppName}";
        }

        _errorBanner = new ResultBanner
        {
            Margin = new Thickness(0, 4, 0, 0),
        };

        var root = new StackPanel { Spacing = 12 };

        // Product name + version
        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(new TextBlock
        {
            Text = info.AppName,
            FontSize = 20,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
        });
        header.Children.Add(new TextBlock
        {
            Text = info.Version,
            Opacity = 0.72,
        });
        root.Children.Add(header);

        // Introduction line
        if (!string.IsNullOrWhiteSpace(info.DescriptionKey) || !string.IsNullOrWhiteSpace(info.Description))
        {
            var description = new TextBlock { TextWrapping = TextWrapping.Wrap };
            if (!string.IsNullOrWhiteSpace(info.DescriptionKey))
            {
                Localized.SetText(description, info.DescriptionKey);
            }
            else
            {
                description.Text = info.Description;
            }

            root.Children.Add(description);
        }

        // Side-by-side contact / repository links (project-specific left, developer identity right)
        var links = new StackPanel
        {
            Name = "LinksRow",
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 4, 0, 0),
        };

        if (!string.IsNullOrWhiteSpace(info.GitHubUrl))
        {
            links.Children.Add(CreateLinkButton("GitHubLinkButton", info.GitHubLabel, info.GitHubLabelKey, info.GitHubUrl));
        }

        if (!string.IsNullOrWhiteSpace(info.XUrl))
        {
            links.Children.Add(CreateLinkButton("XLinkButton", info.XLabel, info.XLabelKey, info.XUrl));
        }

        if (links.Children.Count > 0)
        {
            root.Children.Add(links);
        }

        // Public contact email rendered as selectable text paired with a compact Copy button (never mailto:)
        if (!string.IsNullOrWhiteSpace(info.Email))
        {
            var emailText = new SelectableTextBlock
            {
                Name = "EmailTextBlock",
                Text = info.Email.Trim(),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };

            _copyEmailButton = new Button
            {
                Name = "CopyEmailButton",
                FontSize = 12,
                Padding = new Thickness(10, 4),
                MinHeight = 26,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            ApplyCopyButtonLabel(copied: false);
            _copyEmailButton.Click += async (_, _) => await CopyEmailAsync();

            var emailRow = new Grid
            {
                Name = "EmailRow",
                HorizontalAlignment = HorizontalAlignment.Left,
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 8,
                Margin = new Thickness(0, links.Children.Count > 0 ? 0 : 4, 0, 0),
            };
            Grid.SetColumn(emailText, 0);
            Grid.SetColumn(_copyEmailButton, 1);
            emailRow.Children.Add(emailText);
            emailRow.Children.Add(_copyEmailButton);
            root.Children.Add(emailRow);
        }

        root.Children.Add(_errorBanner);

        // Copyright & license notice
        var legal = new StackPanel { Spacing = 2, Margin = new Thickness(0, 4, 0, 0) };
        if (!string.IsNullOrWhiteSpace(info.Copyright))
        {
            legal.Children.Add(new TextBlock
            {
                Text = info.Copyright,
                FontSize = 12,
                Opacity = 0.72,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (!string.IsNullOrWhiteSpace(info.LicenseKey) || !string.IsNullOrWhiteSpace(info.License))
        {
            var licenseText = new TextBlock
            {
                FontSize = 12,
                Opacity = 0.72,
                TextWrapping = TextWrapping.Wrap,
            };
            if (!string.IsNullOrWhiteSpace(info.LicenseKey))
            {
                Localized.SetText(licenseText, info.LicenseKey);
            }
            else
            {
                licenseText.Text = info.License;
            }

            legal.Children.Add(licenseText);
        }

        if (legal.Children.Count > 0)
        {
            root.Children.Add(legal);
        }

        SetBody(root);

        var closeButton = !string.IsNullOrWhiteSpace(info.CloseLabelKey)
            ? new DialogButton(info.CloseLabelKey, CloseTag, DialogButtonKind.Primary, IsDefault: true)
            : new DialogButton(info.CloseLabel, CloseTag, DialogButtonKind.Primary, IsDefault: true, IsRawLabel: true);
        SetButtons(closeButton);
    }

    /// <summary>Opens <paramref name="url"/> via Avalonia's built-in launcher and surfaces any failure inline in <see cref="ErrorBanner"/>.</summary>
    public async Task OpenLinkAsync(string url)
    {
        _errorBanner.Clear();
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                throw new UriFormatException($"Invalid URL '{url}'.");
            }

            var launchTask = _info.LaunchUriAsync is not null
                ? _info.LaunchUriAsync(uri)
                : Launcher.LaunchUriAsync(uri);
            await ExternalLaunch.RequireSuccessAsync(launchTask, url);
        }
        catch (Exception ex)
        {
            _info.Logger?.Warn("about.link_open_failed", "Failed to open About link.", new { url }, ex);
            var message = _info.FormatLaunchError is not null
                ? _info.FormatLaunchError(url, ex)
                : $"Could not open {url}: {ErrorDiagnostic.SafeMessage(ex)}";
            _errorBanner.Show(message, ResultBannerSeverity.Error);
        }
    }

    /// <summary>Copies <see cref="AboutInfo.Email"/> to the clipboard and briefly shows <see cref="AboutInfo.EmailCopiedLabel"/> feedback.</summary>
    public async Task CopyEmailAsync()
    {
        if (string.IsNullOrWhiteSpace(_info.Email))
        {
            return;
        }

        var email = _info.Email.Trim();
        var generation = ++_copyGeneration;
        _errorBanner.Clear();
        try
        {
            var copyTask = _info.CopyTextAsync is not null
                ? _info.CopyTextAsync(email)
                : CopyToClipboardAsync(email);
            await copyTask;

            if (_isClosed || generation != _copyGeneration)
            {
                return;
            }

            ShowCopiedFeedback(generation);
        }
        catch (Exception ex)
        {
            if (_isClosed || generation != _copyGeneration)
            {
                return;
            }

            StopCopiedFeedbackTimer();
            ApplyCopyButtonLabel(copied: false);
            _info.Logger?.Warn("about.email_copy_failed", "Failed to copy About email.", error: ex);
            var message = _info.FormatCopyError is not null
                ? _info.FormatCopyError(email, ex)
                : $"Could not copy {email}: {ErrorDiagnostic.SafeMessage(ex)}";
            _errorBanner.Show(message, ResultBannerSeverity.Error);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        StopCopiedFeedbackTimer();
        base.OnClosed(e);
    }

    private Task CopyToClipboardAsync(string text)
    {
        var clipboard = GetTopLevel(this)?.Clipboard
            ?? throw new InvalidOperationException("Clipboard is unavailable.");
        return clipboard.SetTextAsync(text);
    }

    private void ShowCopiedFeedback(int generation)
    {
        StopCopiedFeedbackTimer();
        ApplyCopyButtonLabel(copied: true);
        _copiedFeedbackTimer = ScheduleOnce(CopiedFeedbackDuration, () =>
        {
            if (_isClosed || generation != _copyGeneration)
            {
                return;
            }

            StopCopiedFeedbackTimer();
            ApplyCopyButtonLabel(copied: false);
        });
    }

    private void StopCopiedFeedbackTimer()
    {
        _copiedFeedbackTimer?.Dispose();
        _copiedFeedbackTimer = null;
    }

    private void ApplyCopyButtonLabel(bool copied)
    {
        if (_copyEmailButton is null)
        {
            return;
        }

        var key = copied ? _info.EmailCopiedLabelKey : _info.CopyEmailLabelKey;
        var fallback = copied ? _info.EmailCopiedLabel : _info.CopyEmailLabel;
        if (!string.IsNullOrWhiteSpace(key))
        {
            Localized.SetContent(_copyEmailButton, key);
        }
        else
        {
            if (Localized.GetContent(_copyEmailButton) is not null)
            {
                Localized.SetContent(_copyEmailButton, null);
            }

            _copyEmailButton.Content = fallback;
        }
    }

    private Button CreateLinkButton(string name, string rawLabel, string? labelKey, string url)
    {
        var labelRun = new Run();
        if (!string.IsNullOrWhiteSpace(labelKey))
        {
            Localized.SetText(labelRun, labelKey);
        }
        else
        {
            labelRun.Text = rawLabel;
        }

        var icon = new global::Avalonia.Controls.Shapes.Path
        {
            Width = 11,
            Height = 11,
            Margin = new Thickness(5, 0, 0, 0),
            StrokeThickness = 1.3,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            UseLayoutRounding = true,
            Data = Geometry.Parse(ExternalLinkGeometryData),
        };

        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Inlines =
            [
                labelRun,
                new InlineUIContainer(icon)
                {
                    BaselineAlignment = BaselineAlignment.Baseline,
                },
            ],
        };

        var button = new Button
        {
            Name = name,
            Content = label,
        };

        icon[!Shape.StrokeProperty] = new Binding(nameof(Button.Foreground)) { Source = button };
        button.Click += async (_, _) => await OpenLinkAsync(url);
        return button;
    }
}
