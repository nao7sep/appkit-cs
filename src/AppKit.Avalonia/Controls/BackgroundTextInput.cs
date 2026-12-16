using System.Runtime.CompilerServices;
using AppKit.Core.Logging;
using Avalonia.Controls;
using Avalonia.Input;

namespace AppKit.Avalonia.Controls;

/// <summary>
/// Works around Avalonia macOS dropping characters inserted from the floating Emoji &amp; Symbols
/// panel: opening that panel deactivates the window and clears Avalonia's focused element, so
/// the inserted <see cref="InputElement.TextInputEvent"/> arrives with <c>Source == WindowBase</c>.
/// Remembers the last focused <see cref="TextBox"/> per window and forwards background text input to it.
/// </summary>
public static class BackgroundTextInput
{
    private static readonly ConditionalWeakTable<TopLevel, WeakReference<TextBox>> s_lastField = new();
    private static IAppLogger? s_logger;

    /// <summary>Swappable front-window check for headless unit tests.</summary>
    internal static Func<WindowBase, bool> IsInFront { get; set; } = window => window.IsActive;

    internal static bool Installed { get; private set; }

    /// <summary>Installs the global class handlers once on macOS (or unconditionally when forced by tests).</summary>
    public static void Install(IAppLogger? logger = null)
    {
        s_logger = logger ?? s_logger;
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        InstallHandlers();
    }

    internal static void InstallForTests() => InstallHandlers();

    private static void InstallHandlers()
    {
        if (Installed)
        {
            return;
        }

        Installed = true;
        InputElement.GotFocusEvent.AddClassHandler<TextBox>(Remember);
        InputElement.TextInputEvent.AddClassHandler<WindowBase>(Deliver);
    }

    private static void Remember(TextBox field, FocusChangedEventArgs e)
    {
        if (TopLevel.GetTopLevel(field) is { } topLevel)
        {
            s_lastField.AddOrUpdate(topLevel, new WeakReference<TextBox>(field));
        }
    }

    private static void Deliver(WindowBase window, TextInputEventArgs e)
    {
        if (e.Handled ||
            IsInFront(window) ||
            !ReferenceEquals(e.Source, window) ||
            string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        if (!s_lastField.TryGetValue(window, out var weak) ||
            !weak.TryGetTarget(out var field))
        {
            return;
        }

        if (!ReferenceEquals(TopLevel.GetTopLevel(field), window) ||
            !field.IsEffectivelyVisible ||
            !field.IsEffectivelyEnabled)
        {
            return;
        }

        try
        {
            if (!field.Focus())
            {
                return;
            }

            field.RaiseEvent(new TextInputEventArgs
            {
                RoutedEvent = InputElement.TextInputEvent,
                Text = e.Text,
            });
            e.Handled = true;
        }
        catch (Exception ex)
        {
            // Log only text length, never typed characters.
            s_logger?.Warn(
                "input.background_delivery_failed",
                "Could not forward background text input to focused field.",
                new { length = e.Text.Length },
                ex);
        }
    }
}
