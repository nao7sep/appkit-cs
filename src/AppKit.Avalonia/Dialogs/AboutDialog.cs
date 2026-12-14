using AppKit.Avalonia.Controls;
using AppKit.Avalonia.I18n;
using AppKit.Core.Logging;
using AppKit.Core.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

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

    public string CloseLabel { get; init; } = "Close";
    public string? CloseLabelKey { get; init; }

    public string? Copyright { get; init; }
    public string? License { get; init; }
    public string? LicenseKey { get; init; }

    public double Width { get; init; } = 420.0;

    /// <summary>Formats a user-facing inline error message when launching an external link fails.</summary>
    public Func<string, Exception, string>? FormatLaunchError { get; init; }

    /// <summary>Optional URI launcher override for unit testing (defaults to <c>TopLevel.Launcher.LaunchUriAsync</c>).</summary>
    public Func<Uri, Task<bool>>? LaunchUriAsync { get; init; }

    public IAppLogger? Logger { get; init; }
}

/// <summary>
/// Standardized localized About dialog displaying product name, version, description,
/// uniform external-link buttons (GitHub, X, and optional <c>mailto:</c> public email) using Avalonia's built-in
/// <c>TopLevel.Launcher</c>, an inline <see cref="ResultBanner"/> for launch failures, and copyright/MIT notice.
/// </summary>
public class AboutDialog : DialogBase
{
    public const string CloseTag = "close";
    private const string ExternalLinkGeometryData =
        "M7.8,6.1 V10.35 H0.65 V3.2 H5.0 M6.3,0.65 H10.35 V4.7 M10.35,0.65 L5.2,5.8";

    private readonly AboutInfo _info;
    private readonly ResultBanner _errorBanner;

    /// <summary>Inline launch-error banner exposed for testing and inspection.</summary>
    public ResultBanner ErrorBanner => _errorBanner;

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

        // Uniform wrapping external-link buttons (project-specific left, developer identity right)
        var links = new WrapPanel
        {
            Name = "LinksRow",
            Orientation = Orientation.Horizontal,
            ItemSpacing = 8,
            LineSpacing = 8,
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

        if (!string.IsNullOrWhiteSpace(info.Email))
        {
            var email = info.Email.Trim();
            links.Children.Add(CreateLinkButton("EmailLinkButton", email, null, $"mailto:{email}"));
        }

        if (links.Children.Count > 0)
        {
            root.Children.Add(links);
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
