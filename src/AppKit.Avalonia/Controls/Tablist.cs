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
            if (e.Index == strip.SelectedIndex || KeyboardNavigation.GetTabOnceActiveElement(strip) is null)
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
        bool wrap = false) =>
        TryResolveNavigation(key, currentIndex, count, orientation, wrap, static _ => true, out var target)
            ? target
            : null;

    private static void KeepTabStop(TabStrip strip)
    {
        var count = strip.ItemCount;
        int? targetIndex = null;
        if (strip.SelectedIndex >= 0 && strip.SelectedIndex < count && IsSelectable(strip, strip.SelectedIndex))
        {
            targetIndex = strip.SelectedIndex;
        }
        else if (count > 0)
        {
            targetIndex = FindFirstSelectable(0, 1, count, index => IsSelectable(strip, index));
        }

        var element = targetIndex is { } index
            ? strip.ContainerFromIndex(index)
            : null;
        KeyboardNavigation.SetTabOnceActiveElement(strip, element);
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e, Orientation orientation, bool wrap)
    {
        if (e.Handled || sender is not TabStrip strip || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (!TryResolveNavigation(
                e.Key,
                strip.SelectedIndex,
                strip.ItemCount,
                orientation,
                wrap,
                index => IsSelectable(strip, index),
                out var target))
        {
            return;
        }

        e.Handled = true;
        SelectAndFocus(strip, target);
    }

    private static bool TryResolveNavigation(
        Key key,
        int currentIndex,
        int count,
        Orientation orientation,
        bool wrap,
        Func<int, bool> isSelectable,
        out int? target)
    {
        target = null;
        if (count <= 0)
        {
            return false;
        }

        if (key == Key.Home)
        {
            target = FindFirstSelectable(0, 1, count, isSelectable);
            return true;
        }

        if (key == Key.End)
        {
            target = FindFirstSelectable(count - 1, -1, count, isSelectable);
            return true;
        }

        var step = StepForKey(key, orientation);
        if (step == 0)
        {
            return false;
        }

        target = FindNextSelectable(currentIndex, step, count, wrap, isSelectable);
        return true;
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

    private static int? FindFirstSelectable(int start, int step, int count, Func<int, bool> isSelectable)
    {
        for (var i = start; i >= 0 && i < count; i += step)
        {
            if (isSelectable(i))
            {
                return i;
            }
        }

        return null;
    }

    private static int? FindNextSelectable(int current, int step, int count, bool wrap, Func<int, bool> isSelectable)
    {
        if (current < 0 || current >= count)
        {
            return FindFirstSelectable(step > 0 ? 0 : count - 1, step, count, isSelectable);
        }

        if (wrap)
        {
            for (var offset = 1; offset <= count; offset++)
            {
                var candidate = (current + offset * step + count) % count;
                if (isSelectable(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        for (var candidate = current + step; candidate >= 0 && candidate < count; candidate += step)
        {
            if (isSelectable(candidate))
            {
                return candidate;
            }
        }

        return isSelectable(current) ? current : null;
    }

    private static bool IsSelectable(TabStrip strip, int index) =>
        strip.ContainerFromIndex(index) is not Control container ||
        (container.IsVisible && container.IsEffectivelyEnabled);
}
