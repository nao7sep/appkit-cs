using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace AppKit.Avalonia.Controls;

/// <summary>
/// Configures a <see cref="TabStrip"/> as an accessible composite tablist: a single tab stop
/// anchored on the active tab, arrow navigation (<c>Left</c>/<c>Right</c> or <c>Up</c>/<c>Down</c>)
/// with selection following focus, and <c>Home</c>/<c>End</c> bounds.
/// </summary>
public static class Tablist
{
    /// <summary>
    /// Attaches tablist focus and keyboard navigation to <paramref name="strip"/>.
    /// </summary>
    public static void Attach(
        TabStrip strip,
        Orientation orientation = Orientation.Horizontal,
        bool wrap = false)
    {
        ArgumentNullException.ThrowIfNull(strip);

        KeyboardNavigation.SetTabNavigation(strip, KeyboardNavigationMode.Once);
        strip.AddHandler(
            InputElement.KeyDownEvent,
            (sender, e) => OnKeyDown(sender, e, orientation, wrap),
            RoutingStrategies.Tunnel);
        strip.SelectionChanged += (_, _) => KeepTabStop(strip);
        strip.Loaded += (_, _) => KeepTabStop(strip);
        strip.ContainerPrepared += (_, e) =>
        {
            if (e.Index == strip.SelectedIndex)
            {
                KeepTabStop(strip);
            }
        };
    }

    /// <summary>
    /// Computes the next tab index for <paramref name="key"/> across <paramref name="count"/> tabs,
    /// or <c>null</c> when <paramref name="key"/> is not a navigation key for <paramref name="orientation"/>
    /// or the strip is empty.
    /// </summary>
    public static int? TargetIndex(
        Key key,
        int currentIndex,
        int count,
        Orientation orientation = Orientation.Horizontal,
        bool wrap = false)
    {
        if (count <= 0)
        {
            return null;
        }

        if (key == Key.Home)
        {
            return 0;
        }

        if (key == Key.End)
        {
            return count - 1;
        }

        var step = StepForKey(key, orientation);
        if (step == 0)
        {
            return null;
        }

        if (currentIndex < 0 || currentIndex >= count)
        {
            return step > 0 ? 0 : count - 1;
        }

        var next = currentIndex + step;
        return wrap
            ? (next + count) % count
            : Math.Clamp(next, 0, count - 1);
    }

    private static void KeepTabStop(TabStrip strip)
    {
        var selected = strip.SelectedIndex >= 0
            ? strip.ContainerFromIndex(strip.SelectedIndex)
            : null;
        KeyboardNavigation.SetTabOnceActiveElement(strip, selected);
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e, Orientation orientation, bool wrap)
    {
        if (e.Handled || sender is not TabStrip strip || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var count = strip.ItemCount;
        if (count <= 0)
        {
            return;
        }

        if (e.Key == Key.Home)
        {
            e.Handled = true;
            SelectAndFocus(strip, FindFirstSelectable(strip, 0, 1, count));
            return;
        }

        if (e.Key == Key.End)
        {
            e.Handled = true;
            SelectAndFocus(strip, FindFirstSelectable(strip, count - 1, -1, count));
            return;
        }

        var step = StepForKey(e.Key, orientation);
        if (step == 0)
        {
            return;
        }

        e.Handled = true;
        var next = FindNextSelectable(strip, strip.SelectedIndex, step, count, wrap);
        SelectAndFocus(strip, next);
    }

    private static void SelectAndFocus(TabStrip strip, int? index)
    {
        if (index is not { } target)
        {
            return;
        }

        strip.SelectedIndex = target;
        strip.ContainerFromIndex(target)?.Focus(NavigationMethod.Directional);
    }

    private static int StepForKey(Key key, Orientation orientation) => orientation switch
    {
        Orientation.Horizontal when key == Key.Left => -1,
        Orientation.Horizontal when key == Key.Right => 1,
        Orientation.Vertical when key == Key.Up => -1,
        Orientation.Vertical when key == Key.Down => 1,
        _ => 0,
    };

    private static int? FindFirstSelectable(TabStrip strip, int start, int step, int count)
    {
        for (var i = start; i >= 0 && i < count; i += step)
        {
            if (IsSelectable(strip, i))
            {
                return i;
            }
        }

        return null;
    }

    private static int? FindNextSelectable(TabStrip strip, int current, int step, int count, bool wrap)
    {
        if (current < 0 || current >= count)
        {
            return FindFirstSelectable(strip, step > 0 ? 0 : count - 1, step, count);
        }

        if (wrap)
        {
            for (var offset = 1; offset <= count; offset++)
            {
                var candidate = (current + offset * step + count) % count;
                if (IsSelectable(strip, candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        for (var candidate = current + step; candidate >= 0 && candidate < count; candidate += step)
        {
            if (IsSelectable(strip, candidate))
            {
                return candidate;
            }
        }

        return IsSelectable(strip, current) ? current : null;
    }

    private static bool IsSelectable(TabStrip strip, int index) =>
        strip.ContainerFromIndex(index) is not Control container ||
        (container.IsVisible && container.IsEffectivelyEnabled);
}
