using AppKit.Core.Logging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AppKit.Avalonia.Windowing;

/// <summary>Persisted normal window geometry snapshot.</summary>
public readonly record struct SavedWindowGeometry(int X, int Y, double Width, double Height, bool Maximized);

/// <summary>
/// Tracks a top-level <see cref="Window"/>'s normal (non-minimized, non-zoomed) placement across
/// native move/resize events, safely restores saved bounds when reachable on a live display, and
/// guards against late posted callbacks after <see cref="Window.Closed"/>.
/// </summary>
public sealed class WindowPlacement
{
    private readonly Window _window;
    private readonly string _name;
    private readonly IAppLogger? _logger;
    private readonly Func<Size?> _getFrameSize;
    private readonly Func<(PixelRect WorkingArea, double Scaling)?> _getScreenWorkArea;
    private (int X, int Y, double Width, double Height)? _normal;
    private bool _closed;

    public WindowPlacement(Window window, string name = "main", IAppLogger? logger = null)
        : this(window, name, logger, getFrameSize: null, getScreenWorkArea: null)
    {
    }

    internal WindowPlacement(
        Window window,
        string name,
        IAppLogger? logger,
        Func<Size?>? getFrameSize,
        Func<(PixelRect WorkingArea, double Scaling)?>? getScreenWorkArea)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _name = name;
        _logger = logger;
        _getFrameSize = getFrameSize ?? (() => _window.FrameSize);
        _getScreenWorkArea = getScreenWorkArea ?? (() =>
        {
            var screen = _window.Screens?.ScreenFromWindow(_window);
            return screen is null ? null : (screen.WorkingArea, screen.Scaling);
        });

        _window.PositionChanged += OnPositionChanged;
        _window.Resized += OnResized;
        _window.Opened += OnOpened;
        _window.Closed += OnClosed;
    }

    /// <summary>
    /// Restores saved geometry onto the window if its title bar is reachable on any connected display.
    /// Runs optional <paramref name="prepareForScreen"/> (e.g. applying native minimums) before sizing,
    /// and clamps restored dimensions against <see cref="Layoutable.MinWidth"/> / <see cref="Layoutable.MinHeight"/>.
    /// </summary>
    public bool Restore(
        int? x,
        int? y,
        double? width,
        double? height,
        bool maximized,
        Action<Screen>? prepareForScreen = null)
    {
        try
        {
            var screens = _window.Screens?.All;
            if (screens is null || screens.Count == 0)
            {
                return false;
            }

            Screen? target = null;
            foreach (var screen in screens)
            {
                if (WindowMetrics.CanRestoreWindowGeometry(x, y, width, height, screen.WorkingArea, screen.Scaling))
                {
                    target = screen;
                    break;
                }
            }

            if (target is null)
            {
                return false;
            }

            prepareForScreen?.Invoke(target);

            var clampedWidth = Math.Max(width!.Value, double.IsFinite(_window.MinWidth) ? _window.MinWidth : 0);
            var clampedHeight = Math.Max(height!.Value, double.IsFinite(_window.MinHeight) ? _window.MinHeight : 0);

            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            _window.Position = new PixelPoint(x!.Value, y!.Value);
            _window.Width = clampedWidth;
            _window.Height = clampedHeight;
            _normal = (x.Value, y.Value, clampedWidth, clampedHeight);
            _window.WindowState = WindowMetrics.RestoredWindowState(maximized, OperatingSystem.IsWindows());
            return true;
        }
        catch (Exception ex)
        {
            _logger?.Warn("window.restore_failed", $"Could not restore placement for '{_name}' window.", error: ex);
            return false;
        }
    }

    /// <summary>Captures the final geometry to persist when closing, or <c>null</c> if minimized or never shown.</summary>
    public SavedWindowGeometry? ForClose()
    {
        Remember();
        if (_window.WindowState is not (WindowState.Normal or WindowState.Maximized) || _normal is not { } normal)
        {
            return null;
        }

        return new SavedWindowGeometry(
            normal.X,
            normal.Y,
            normal.Width,
            normal.Height,
            WindowMetrics.SavesMaximized(_window.WindowState, OperatingSystem.IsWindows()));
    }

    public void Remember()
    {
        if (_closed || _window.WindowState != WindowState.Normal)
        {
            return;
        }

        var width = _window.Bounds.Width > 0 ? _window.Bounds.Width : _window.Width;
        var height = _window.Bounds.Height > 0 ? _window.Bounds.Height : _window.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return;
        }

        try
        {
            var screen = _getScreenWorkArea();
            if (screen is { } target)
            {
                // On macOS, a zoomed window's client Bounds is shorter than the working area by
                // the title-bar height (~28 DIP), so check the full window frame when available
                // while still saving the client width/height below.
                var frameSize = _getFrameSize() is { Width: > 0, Height: > 0 } frame &&
                                double.IsFinite(frame.Width) &&
                                double.IsFinite(frame.Height)
                    ? frame
                    : new Size(width, height);
                if (WindowMetrics.IsMaximizedGeometry(frameSize, target.WorkingArea, target.Scaling))
                {
                    return;
                }
            }
        }
        catch
        {
            // Ignore platform screen probe errors while window is closing or headless.
        }

        _normal = (_window.Position.X, _window.Position.Y, width, height);
    }

    private void RememberAfterNativeEvents()
    {
        if (_closed)
        {
            return;
        }

        Dispatcher.UIThread.Post(Remember, DispatcherPriority.Background);
    }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e) => RememberAfterNativeEvents();
    private void OnResized(object? sender, WindowResizedEventArgs e) => RememberAfterNativeEvents();
    private void OnOpened(object? sender, EventArgs e) => Remember();

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _window.PositionChanged -= OnPositionChanged;
        _window.Resized -= OnResized;
        _window.Opened -= OnOpened;
        _window.Closed -= OnClosed;
    }
}
