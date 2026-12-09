using Avalonia;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace AppKit.Avalonia.Styles;

/// <summary>Fluent helper for binding dynamic theme resource keys from C# view code.</summary>
public static class ThemeResources
{
    public static T Themed<T>(this T control, AvaloniaProperty property, string resourceKey)
        where T : AvaloniaObject
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceKey);
        control[!property] = new DynamicResourceExtension(resourceKey);
        return control;
    }
}
