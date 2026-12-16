using AppKit.Avalonia.Controls;
using AppKit.Avalonia.I18n;
using AppKit.Avalonia.Styles;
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

    /// <summary>Optional clipboard writer override for unit testing (defaults to <c>TopLevel.Clipboard.SetTextAsync</c>).</summary>
    public Func<string, Task>? CopyTextAsync { get; init; }

    public IAppLogger? Logger { get; init; }
}

/// <summary>
/// Standardized localized About dialog displaying product name, version, description,
/// Row 1 external-link buttons (GitHub and X) using Avalonia's built-in <c>TopLevel.Launcher</c>,
/// Row 2 public email copy button with a trailing copy icon and brief inline <c>Copied</c> status beside it,
/// an inline <see cref="ResultBanner"/> for launch/copy failures, and copyright/MIT notice.
/// </summary>
public class AboutDialog : DialogBase
{
    public const string CloseTag = "close";
    private const string ExternalLinkGeometryData =
        "M7.8,6.1 V10.35 H0.65 V3.2 H5.0 M6.3,0.65 H10.35 V4.7 M10.35,0.65 L5.2,5.8";
    private const string CopyGeometryData =
        "M3.7,3.7 H10.1 V10.1 H3.7 Z M1.1,7.3 H0.9 V0.9 H7.3 V1.1";
    private const string CheckGeometryData =
        "M1.2,5.8 L4.3,8.9 L9.8,2.2";
    private static readonly TimeSpan CopiedFeedbackDuration = TimeSpan.FromSeconds(2);

    private readonly AboutInfo _info;
    private readonly ResultBanner _errorBanner;
    private readonly global::Avalonia.Controls.Shapes.Path? _emailButtonIcon;
    private readonly TextBlock? _emailCopiedStatus;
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
        }.Themed(TextBlock.ForegroundProperty, "AppKitSecondaryTextBrush"));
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

        // Row 1: GitHub and X external links; Row 2: public email copy button + transient Copied status
        var actionsBlock = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 4, 0, 0),
        };

        var links = new StackPanel
        {
            Name = "LinksRow",
            Orientation = Orientation.Horizontal,
            Spacing = 8,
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
            actionsBlock.Children.Add(links);
        }

        if (!string.IsNullOrWhiteSpace(info.Email))
        {
            var email = info.Email.Trim();
            var (emailButton, icon) = CreateEmailCopyButton(email);
            _emailButtonIcon = icon;

            _emailCopiedStatus = new TextBlock
            {
                Name = "EmailCopiedStatus",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = false,
            }.Themed(TextBlock.ForegroundProperty, "AppKitSecondaryTextBrush");
            if (!string.IsNullOrWhiteSpace(info.EmailCopiedLabelKey))
            {
                Localized.SetText(_emailCopiedStatus, info.EmailCopiedLabelKey);
            }
            else
            {
                _emailCopiedStatus.Text = info.EmailCopiedLabel;
            }

            var emailRow = new StackPanel
            {
                Name = "EmailRow",
                Orientation = Orientation.Horizontal,
                Spacing = 8,
            };
            emailRow.Children.Add(emailButton);
            emailRow.Children.Add(_emailCopiedStatus);
            actionsBlock.Children.Add(emailRow);
        }

        if (actionsBlock.Children.Count > 0)
        {
            root.Children.Add(actionsBlock);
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
                TextWrapping = TextWrapping.Wrap,
            }.Themed(TextBlock.ForegroundProperty, "AppKitSecondaryTextBrush"));
        }

        if (!string.IsNullOrWhiteSpace(info.LicenseKey) || !string.IsNullOrWhiteSpace(info.License))
        {
            var licenseText = new TextBlock
            {
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            }.Themed(TextBlock.ForegroundProperty, "AppKitSecondaryTextBrush");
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

    /// <summary>Copies <see cref="AboutInfo.Email"/> to the clipboard and briefly shows inline <c>Copied</c> feedback beside the button.</summary>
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
            SetCopiedFeedbackVisible(false);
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
        SetCopiedFeedbackVisible(true);
        _copiedFeedbackTimer = ScheduleOnce(CopiedFeedbackDuration, () =>
        {
            if (_isClosed || generation != _copyGeneration)
            {
                return;
            }

            StopCopiedFeedbackTimer();
            SetCopiedFeedbackVisible(false);
        });
    }

    private void StopCopiedFeedbackTimer()
    {
        _copiedFeedbackTimer?.Dispose();
        _copiedFeedbackTimer = null;
    }

    private void SetCopiedFeedbackVisible(bool copied)
    {
        if (_emailCopiedStatus is not null)
        {
            _emailCopiedStatus.IsVisible = copied;
        }

        if (_emailButtonIcon is not null)
        {
            _emailButtonIcon.Data = Geometry.Parse(copied ? CheckGeometryData : CopyGeometryData);
        }
    }

    private (Button Button, global::Avalonia.Controls.Shapes.Path Icon) CreateEmailCopyButton(string email)
    {
        var icon = new global::Avalonia.Controls.Shapes.Path
        {
            Width = 11,
            Height = 11,
            Margin = new Thickness(6, 0, 0, 0),
            StrokeThickness = 1.3,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            UseLayoutRounding = true,
            Data = Geometry.Parse(CopyGeometryData),
        };

        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Inlines =
            [
                new Run(email),
                new InlineUIContainer(icon)
                {
                    BaselineAlignment = BaselineAlignment.Baseline,
                },
            ],
        };

        var button = new Button
        {
            Name = "EmailCopyButton",
            Content = label,
        };

        icon[!Shape.StrokeProperty] = new Binding(nameof(Button.Foreground)) { Source = button };
        button.Click += async (_, _) => await CopyEmailAsync();
        return (button, icon);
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
