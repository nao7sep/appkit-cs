using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AppKit.Avalonia.Windowing;

/// <summary>
/// Accessible keyboard resizing for <see cref="GridSplitter"/> (Arrow keys in 16 DIP steps,
/// Home/End to min/max bounds, debounced persistence on key-up and immediate commit on blur).
/// </summary>
public static class SplitterKeyboard
{
    public const double Step = 16.0;
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Computes the next pane size for <paramref name="key"/>, or <c>null</c> when the key is not
    /// a resize key for <paramref name="axis"/>.
    /// </summary>
    public static double? Resize(Key key, Orientation axis, double size, double min, double max, bool paneBefore)
    {
        var effectiveMax = Math.Max(min, max);
        switch (key)
        {
            case Key.Home:
                return paneBefore ? min : effectiveMax;
            case Key.End:
                return paneBefore ? effectiveMax : min;
        }

        int direction = axis switch
        {
            Orientation.Horizontal when key == Key.Right => 1,
            Orientation.Horizontal when key == Key.Left => -1,
            Orientation.Vertical when key == Key.Down => 1,
            Orientation.Vertical when key == Key.Up => -1,
            _ => 0,
        };

        if (direction == 0)
        {
            return null;
        }

        var delta = (paneBefore ? direction : -direction) * Step;
        return Math.Clamp(size + delta, min, effectiveMax);
    }

    /// <summary>
    /// Wires keyboard resize handling onto <paramref name="splitter"/> and returns a <c>Commit</c>
    /// callback the owner window can invoke before closing so pending resizes flush immediately.
    /// </summary>
    public static Action Attach(
        GridSplitter splitter,
        Orientation axis,
        bool paneBefore,
        Func<(double Size, double Min, double Max)> measure,
        Action<double> apply,
        Action? commit = null,
        Func<TimeSpan, Action, IDisposable>? schedule = null)
    {
        ArgumentNullException.ThrowIfNull(splitter);
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentNullException.ThrowIfNull(apply);

        var scheduleOnce = schedule ?? ((delay, callback) => DispatcherTimer.RunOnce(callback, delay));
        IDisposable? timer = null;
        var pending = false;

        void CancelTimer()
        {
            timer?.Dispose();
            timer = null;
        }

        void CommitNow()
        {
            CancelTimer();
            if (!pending)
            {
                return;
            }

            pending = false;
            commit?.Invoke();
        }

        splitter.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None)
            {
                return;
            }

            var (size, min, max) = measure();
            var next = Resize(e.Key, axis, size, min, max, paneBefore);
            if (next is null)
            {
                return;
            }

            e.Handled = true;
            if (Math.Abs(next.Value - size) < 0.001)
            {
                return;
            }

            apply(next.Value);
            if (commit is not null)
            {
                CancelTimer();
                pending = true;
            }
        }, RoutingStrategies.Tunnel);

        splitter.AddHandler(InputElement.KeyUpEvent, (_, _) =>
        {
            if (pending && commit is not null)
            {
                CancelTimer();
                timer = scheduleOnce(SaveDelay, CommitNow);
            }
        }, RoutingStrategies.Tunnel);

        splitter.LostFocus += (_, _) => CommitNow();

        return CommitNow;
    }
}
