using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace AppKit.Avalonia.Styles;

/// <summary>
/// Minimal AppKit baseline styles layered on top of Avalonia's <c>FluentTheme</c>:
/// semantic button helpers (<c>destructive</c>, <c>ghost</c>, <c>resultClose</c>),
/// <c>ResultBanner</c> surfaces, and shared vector icon geometries (<c>IconMenu</c>,
/// <c>IconClose</c>, <c>IconExternalLink</c>).
/// </summary>
public sealed class AppKitStyles : global::Avalonia.Styling.Styles
{
    public AppKitStyles(IServiceProvider? sp = null)
    {
        AvaloniaXamlLoader.Load(sp, this);
    }
}
