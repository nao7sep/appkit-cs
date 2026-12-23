using AppKit.Avalonia.I18n;
using AppKit.Avalonia.Styles;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AppKit.Avalonia.Dialogs;

/// <summary>One keyboard shortcut row displayed inside <see cref="ShortcutsDialog"/>.</summary>
public sealed record ShortcutEntry(
    string Shortcut,
    string DescriptionKey,
    bool ShowAsKeycap = true);

/// <summary>Logical group of keyboard shortcuts displayed under a section heading.</summary>
public sealed record ShortcutSection(
    string HeadingKey,
    IReadOnlyList<ShortcutEntry> Entries);

/// <summary>Platform command-modifier resolution helpers for shortcut labels and chord matching.</summary>
public static class ShortcutModifiers
{
    public static KeyModifiers CommandModifier(TopLevel? topLevel) =>
        topLevel?.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers
        ?? (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);

    public static string CommandLabel(TopLevel? topLevel) =>
        CommandModifier(topLevel).HasFlag(KeyModifiers.Meta) ? "Cmd" : "Ctrl";
}

/// <summary>
/// Standardized keyboard-shortcuts reference dialog supporting both 1-column and balanced
/// 2-column layouts with clean standard <see cref="Grid"/> and <see cref="StackPanel"/> layout.
/// </summary>
public class ShortcutsDialog : DialogBase
{
    public const string CloseTag = "close";
    internal const double HeadingRowWeight = 1.25;

    public ShortcutsDialog(
        string titleKey,
        IReadOnlyList<ShortcutSection> sections,
        bool twoColumns = false,
        string closeLabelKey = "common.close",
        double? width = null)
    {
        ArgumentNullException.ThrowIfNull(sections);

        DesignedWidth = width ?? (twoColumns ? 780.0 : 540.0);
        Localized.SetTitle(this, titleKey);

        SetBody(twoColumns && sections.Count > 1
            ? BuildTwoColumnLayout(sections)
            : BuildSingleColumnLayout(sections));

        SetButtons(new DialogButton(
            closeLabelKey,
            CloseTag,
            DialogButtonKind.Primary,
            IsDefault: true));
    }

    /// <summary>
    /// Splits <paramref name="sections"/> into two balanced columns preserving section order,
    /// weighting each section as <c>Entries.Count + HeadingRowWeight</c>.
    /// </summary>
    internal static (IReadOnlyList<ShortcutSection> Left, IReadOnlyList<ShortcutSection> Right) BalancedSplit(
        IReadOnlyList<ShortcutSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (sections.Count <= 1)
        {
            return (sections.ToArray(), []);
        }

        double total = 0;
        var weights = new double[sections.Count];
        for (var i = 0; i < sections.Count; i++)
        {
            weights[i] = sections[i].Entries.Count + HeadingRowWeight;
            total += weights[i];
        }

        var bestSplit = 1;
        var bestDiff = double.MaxValue;
        double leftSum = 0;
        for (var i = 0; i < sections.Count - 1; i++)
        {
            leftSum += weights[i];
            var diff = Math.Abs(leftSum - (total - leftSum));
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestSplit = i + 1;
            }
        }

        var left = new ShortcutSection[bestSplit];
        var right = new ShortcutSection[sections.Count - bestSplit];
        for (var i = 0; i < bestSplit; i++)
        {
            left[i] = sections[i];
        }

        for (var i = bestSplit; i < sections.Count; i++)
        {
            right[i - bestSplit] = sections[i];
        }

        return (left, right);
    }

    private static Control BuildSingleColumnLayout(IReadOnlyList<ShortcutSection> sections)
    {
        var panel = new StackPanel { Spacing = 18 };
        foreach (var section in sections)
        {
            panel.Children.Add(BuildSection(section));
        }

        return panel;
    }

    private static Control BuildTwoColumnLayout(IReadOnlyList<ShortcutSection> sections)
    {
        var (leftSections, rightSections) = BalancedSplit(sections);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 32,
        };

        var leftPanel = BuildSingleColumnLayout(leftSections);
        var rightPanel = BuildSingleColumnLayout(rightSections);
        Grid.SetColumn(leftPanel, 0);
        Grid.SetColumn(rightPanel, 1);

        grid.Children.Add(leftPanel);
        grid.Children.Add(rightPanel);
        return grid;
    }

    private static Control BuildSection(ShortcutSection section)
    {
        var container = new StackPanel { Spacing = 8 };

        var heading = new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            FontSize = 14,
        };
        Localized.SetText(heading, section.HeadingKey);

        container.Children.Add(heading);

        var rows = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 16,
            RowSpacing = 8,
        };

        for (var i = 0; i < section.Entries.Count; i++)
        {
            rows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var entry = section.Entries[i];

            var description = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Localized.SetText(description, entry.DescriptionKey);
            Grid.SetRow(description, i);
            Grid.SetColumn(description, 0);
            rows.Children.Add(description);

            var shortcutVisual = CreateShortcutVisual(entry);
            Grid.SetRow(shortcutVisual, i);
            Grid.SetColumn(shortcutVisual, 1);
            rows.Children.Add(shortcutVisual);
        }

        container.Children.Add(rows);
        return container;
    }

    private static Control CreateShortcutVisual(ShortcutEntry entry)
    {
        if (!entry.ShowAsKeycap)
        {
            return new TextBlock
            {
                Text = entry.Shortcut,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right,
            }.Themed(TextBlock.ForegroundProperty, "AppKitSecondaryTextBrush");
        }

        // Split only independent alternative chords joined by a spaced " / " so shared-modifier
        // forms like "Cmd+Plus/Minus" or "Up/Down" stay inside one keycap.
        var chords = entry.Shortcut.Split(
            " / ",
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (chords.Length <= 1)
        {
            return CreateKeycap(chords.Length == 1 ? chords[0] : entry.Shortcut);
        }

        var group = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        for (var i = 0; i < chords.Length; i++)
        {
            if (i > 0)
            {
                group.Children.Add(new TextBlock
                {
                    Text = "/",
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                }.Themed(TextBlock.ForegroundProperty, "AppKitSecondaryTextBrush"));
            }

            group.Children.Add(CreateKeycap(chords[i]));
        }

        return group;
    }

    private static Border CreateKeycap(string shortcut)
    {
        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 3),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = shortcut,
                FontSize = 12,
                FontWeight = FontWeight.Medium,
            },
        };

        border.Themed(Border.BorderBrushProperty, "AppKitKeycapBorderBrush");
        border.Themed(Border.BackgroundProperty, "AppKitKeycapBackgroundBrush");
        return border;
    }
}
