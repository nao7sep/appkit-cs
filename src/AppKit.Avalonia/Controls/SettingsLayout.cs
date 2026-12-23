using AppKit.Avalonia.I18n;
using Avalonia.Controls;

namespace AppKit.Avalonia.Controls;

/// <summary>
/// Shared spacing and typography primitives for Settings dialogs so every Avalonia product uses
/// one consistent section cadence, 13px SemiBold heading scale, and AA-contrast secondary hints.
/// Spacing for body, section, and checkbox-group stacks lives in <c>AppKitStyles.axaml</c>.
/// </summary>
public static class SettingsLayout
{
    public const double FieldHintSpacing = 4;

    /// <summary>Top-level vertical container for Settings sections.</summary>
    public static StackPanel Body(params Control[] sections)
    {
        var panel = new StackPanel();
        panel.Classes.Add("appkit-settings-body");
        panel.Children.AddRange(sections);
        return panel;
    }

    /// <summary>Named Settings section with a localized 13px SemiBold heading.</summary>
    public static StackPanel Section(string headingKey, params Control[] children)
    {
        var section = new StackPanel();
        section.Classes.Add("appkit-settings-section");
        section.Children.Add(Heading(headingKey));
        section.Children.AddRange(children);
        return section;
    }

    /// <summary>Section stack for groups that supply a custom header row.</summary>
    public static StackPanel Group(params Control[] children)
    {
        var group = new StackPanel();
        group.Classes.Add("appkit-settings-section");
        group.Children.AddRange(children);
        return group;
    }

    /// <summary>Tighter vertical stack for consecutive checkboxes within one section.</summary>
    public static StackPanel CheckboxGroup(params Control[] items)
    {
        var group = new StackPanel();
        group.Classes.Add("appkit-checkbox-group");
        group.Children.AddRange(items);
        return group;
    }

    /// <summary>
    /// Tight pair binding a control closely to its own hint (<c>Spacing = 0</c> for <see cref="CheckBox"/>
    /// because FluentTheme's 32px template already carries ~6px bottom padding; <c>4</c> otherwise).
    /// </summary>
    public static StackPanel ControlWithHint(Control control, Control hint)
    {
        var pair = new StackPanel { Spacing = control is CheckBox ? 0 : FieldHintSpacing };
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
