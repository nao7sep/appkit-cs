using AppKit.Avalonia.I18n;
using Avalonia.Controls;

namespace AppKit.Avalonia.Controls;

/// <summary>
/// Shared spacing and typography primitives for Settings dialogs so every Avalonia product uses
/// one consistent section cadence, 13px SemiBold heading scale, and AA-contrast secondary hints.
/// </summary>
public static class SettingsLayout
{
    public const double BodySpacing = 20;
    public const double SectionSpacing = 8;
    public const double CheckboxGroupSpacing = 10;
    public const double FieldHintSpacing = 4;

    /// <summary>Top-level vertical container for Settings sections (<c>Spacing = 20</c>).</summary>
    public static StackPanel Body(params Control[] sections)
    {
        var panel = new StackPanel { Spacing = BodySpacing };
        panel.Classes.Add("appkit-settings-body");
        panel.Children.AddRange(sections);
        return panel;
    }

    /// <summary>Named Settings section with a localized 13px SemiBold heading and <c>Spacing = 8</c>.</summary>
    public static StackPanel Section(string headingKey, params Control[] children)
    {
        var section = new StackPanel { Spacing = SectionSpacing };
        section.Classes.Add("appkit-settings-section");
        section.Children.Add(Heading(headingKey));
        section.Children.AddRange(children);
        return section;
    }

    /// <summary>Section stack (<c>Spacing = 8</c>) for groups that supply a custom header row.</summary>
    public static StackPanel Group(params Control[] children)
    {
        var group = new StackPanel { Spacing = SectionSpacing };
        group.Classes.Add("appkit-settings-section");
        group.Children.AddRange(children);
        return group;
    }

    /// <summary>Tighter vertical stack (<c>Spacing = 10</c>) for consecutive checkboxes within one section.</summary>
    public static StackPanel CheckboxGroup(params Control[] items)
    {
        var group = new StackPanel { Spacing = CheckboxGroupSpacing };
        group.Classes.Add("appkit-checkbox-group");
        group.Children.AddRange(items);
        return group;
    }

    /// <summary>Tight pair (<c>Spacing = 4</c>) binding a checkbox or control closely to its own hint.</summary>
    public static StackPanel ControlWithHint(Control control, Control hint)
    {
        var pair = new StackPanel { Spacing = FieldHintSpacing };
        pair.Children.Add(control);
        pair.Children.Add(hint);
        return pair;
    }

    /// <summary>Localized 13px SemiBold wrapping heading.</summary>
    public static TextBlock Heading(string key)
    {
        var heading = new TextBlock();
        heading.Classes.Add("appkit-section-heading");
        Localized.SetText(heading, key);
        return heading;
    }

    /// <summary>Localized 12px wrapping secondary hint using <c>AppKitSecondaryTextBrush</c>.</summary>
    public static TextBlock Hint(string key)
    {
        var hint = new TextBlock();
        hint.Classes.Add("appkit-hint");
        Localized.SetText(hint, key);
        return hint;
    }
}
