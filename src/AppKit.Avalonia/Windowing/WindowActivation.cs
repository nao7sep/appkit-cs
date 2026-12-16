using AppKit.Avalonia.Controls;
using AppKit.Avalonia.Dialogs;
using Avalonia.Controls;
using Avalonia.Input;

namespace AppKit.Avalonia.Windowing;

/// <summary>Restores and activates an existing window (e.g. on Dock reopen or second-instance handoff).</summary>
public static class WindowActivation
{
    public static void BringBack(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        if (!window.IsVisible)
        {
            window.Show();
        }

        window.Activate();
    }
}

/// <summary>Attaches the standard <c>Cmd/Ctrl+W</c> close-window chord to a window, respecting active IME composition.</summary>
public static class CloseWindowShortcut
{
    public static void Attach(Window window, Func<bool>? canClose = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Handled || ComposingTextBox.IsFocusedElementComposing(window))
            {
                return;
            }

            var command = ShortcutModifiers.CommandModifier(window);
            if (ShortcutChord.Letter(command, Key.W).Matches(e))
            {
                e.Handled = true;
                if (canClose?.Invoke() ?? true)
                {
                    window.Close();
                }
            }
        });
    }
}
