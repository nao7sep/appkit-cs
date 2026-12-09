using System.Runtime.CompilerServices;
using AppKit.Core.I18n;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AppKit.Avalonia.I18n;

/// <summary>
/// Attached properties for declarative, live-updating localization on Avalonia controls.
/// Controls are tracked weakly via <see cref="ConditionalWeakTable{TKey, TValue}"/> so closed
/// views are never rooted, and detached visuals catch up automatically on <see cref="Visual.AttachedToVisualTree"/>.
/// </summary>
public static class Localized
{
    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("Text", typeof(Localized));

    public static readonly AttachedProperty<string?> ContentProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("Content", typeof(Localized));

    public static readonly AttachedProperty<string?> HeaderProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("Header", typeof(Localized));

    public static readonly AttachedProperty<string?> TitleProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("Title", typeof(Localized));

    public static readonly AttachedProperty<string?> PlaceholderTextProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("PlaceholderText", typeof(Localized));

    public static readonly AttachedProperty<string?> ToolTipProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("ToolTip", typeof(Localized));

    public static readonly AttachedProperty<string?> AutomationNameProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("AutomationName", typeof(Localized));

    public static readonly AttachedProperty<string?> AutomationHelpTextProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaObject, string?>("AutomationHelpText", typeof(Localized));

    private readonly record struct TargetBinding(
        AttachedProperty<string?> KeyProperty,
        AvaloniaProperty? DirectTarget,
        string? PropertyName);

    private static readonly TargetBinding[] s_bindings =
    [
        new(TextProperty, null, "Text"),
        new(ContentProperty, null, "Content"),
        new(HeaderProperty, null, "Header"),
        new(TitleProperty, null, "Title"),
        new(PlaceholderTextProperty, null, "PlaceholderText"),
        new(ToolTipProperty, ToolTip.TipProperty, null),
        new(AutomationNameProperty, AutomationProperties.NameProperty, null),
        new(AutomationHelpTextProperty, AutomationProperties.HelpTextProperty, null),
    ];

    private static readonly ConditionalWeakTable<AvaloniaObject, object> s_holders = new();
    private static readonly object s_sentinel = new();

    static Localized()
    {
        foreach (var binding in s_bindings)
        {
            binding.KeyProperty.Changed.AddClassHandler<AvaloniaObject, string?>((target, _) => Apply(target));
        }

        Localizer.Changed += RetranslateAll;
    }

    public static string? GetText(AvaloniaObject element) => element.GetValue(TextProperty);
    public static void SetText(AvaloniaObject element, string? value) => element.SetValue(TextProperty, value);

    public static string? GetContent(AvaloniaObject element) => element.GetValue(ContentProperty);
    public static void SetContent(AvaloniaObject element, string? value) => element.SetValue(ContentProperty, value);

    public static string? GetHeader(AvaloniaObject element) => element.GetValue(HeaderProperty);
    public static void SetHeader(AvaloniaObject element, string? value) => element.SetValue(HeaderProperty, value);

    public static string? GetTitle(AvaloniaObject element) => element.GetValue(TitleProperty);
    public static void SetTitle(AvaloniaObject element, string? value) => element.SetValue(TitleProperty, value);

    public static string? GetPlaceholderText(AvaloniaObject element) => element.GetValue(PlaceholderTextProperty);
    public static void SetPlaceholderText(AvaloniaObject element, string? value) => element.SetValue(PlaceholderTextProperty, value);

    public static string? GetToolTip(AvaloniaObject element) => element.GetValue(ToolTipProperty);
    public static void SetToolTip(AvaloniaObject element, string? value) => element.SetValue(ToolTipProperty, value);

    public static string? GetAutomationName(AvaloniaObject element) => element.GetValue(AutomationNameProperty);
    public static void SetAutomationName(AvaloniaObject element, string? value) => element.SetValue(AutomationNameProperty, value);

    public static string? GetAutomationHelpText(AvaloniaObject element) => element.GetValue(AutomationHelpTextProperty);
    public static void SetAutomationHelpText(AvaloniaObject element, string? value) => element.SetValue(AutomationHelpTextProperty, value);

    private static void Apply(AvaloniaObject target)
    {
        var hasAnyKey = false;
        foreach (var binding in s_bindings)
        {
            var key = target.GetValue(binding.KeyProperty);
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            hasAnyKey = true;
            var destination = binding.DirectTarget
                ?? AvaloniaPropertyRegistry.Instance.FindRegistered(target, binding.PropertyName!);
            if (destination is not null)
            {
                target.SetValue(destination, Localizer.T(key));
            }
        }

        if (hasAnyKey && !s_holders.TryGetValue(target, out _))
        {
            s_holders.AddOrUpdate(target, s_sentinel);
            if (target is Visual visual)
            {
                visual.AttachedToVisualTree += OnAttachedToVisualTree;
            }
        }
    }

    private static void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is AvaloniaObject holder)
        {
            Apply(holder);
        }
    }

    private static void RetranslateAll()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RetranslateAll);
            return;
        }

        var targets = new List<AvaloniaObject>();
        foreach (var entry in s_holders)
        {
            targets.Add(entry.Key);
        }

        foreach (var target in targets)
        {
            if (target is Visual visual && !visual.IsAttachedToVisualTree())
            {
                continue;
            }

            Apply(target);
        }
    }
}
