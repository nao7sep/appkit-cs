using Avalonia;
using Avalonia.Controls;

namespace AppKit.Avalonia.Windowing;

/// <summary>
/// Pure, headless-testable geometry calculations for desktop window restoration and modal dialog
/// bounds (<c>min(cap, 85% display)</c> x <c>min(680 px, 85% display - chrome)</c>).
/// </summary>
public static class WindowMetrics
{
    public const double MaximizedSizeTolerance = 8.0;
    public const double TitleBandHeight = 32.0;
    public const double MinimumGrabWidth = 120.0;

    public const double DialogWidthFraction = 0.85;
    public const double DialogHeightFraction = 0.85;
    public const double DialogHeightCap = 680.0;
    public const double DefaultDialogChromeHeight = 32.0;
    public const double MinimumDialogHeight = 120.0;

    /// <summary>Restores maximized state only on Windows (macOS leaves zoomed state to the OS).</summary>
    public static WindowState RestoredWindowState(bool maximized, bool isWindows) =>
        maximized && isWindows ? WindowState.Maximized : WindowState.Normal;

    /// <summary>Returns true when a closing window should persist its maximized state.</summary>
    public static bool SavesMaximized(WindowState state, bool isWindows) =>
        isWindows && state == WindowState.Maximized;

    /// <summary>
    /// Detects a full-work-area frame (e.g. macOS green-button zoom, which Avalonia reports as
    /// <see cref="WindowState.Normal"/>) so zoomed dimensions do not overwrite normal geometry.
    /// </summary>
    public static bool IsMaximizedGeometry(Size frameSize, PixelRect workingArea, double scale)
    {
        if (scale <= 0 || !double.IsFinite(scale) || workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return false;
        }

        var workWidth = workingArea.Width / scale;
        var workHeight = workingArea.Height / scale;
        return frameSize.Width >= workWidth - MaximizedSizeTolerance &&
               frameSize.Height >= workHeight - MaximizedSizeTolerance;
    }

    /// <summary>
    /// Validates saved window geometry against a single display's working area: the title bar must
    /// lie vertically inside the working area and at least <see cref="MinimumGrabWidth"/> DIPs (or the
    /// full width for narrower windows) must be horizontally reachable.
    /// </summary>
    public static bool CanRestoreWindowGeometry(
        int? x,
        int? y,
        double? width,
        double? height,
        PixelRect workingArea,
        double scale)
    {
        if (x is null || y is null || width is null || height is null)
        {
            return false;
        }

        if (scale <= 0 || !double.IsFinite(scale) ||
            workingArea.Width <= 0 || workingArea.Height <= 0 ||
            !double.IsFinite(width.Value) || !double.IsFinite(height.Value) ||
            width.Value <= 0 || height.Value <= 0)
        {
            return false;
        }

        var windowWidthPx = width.Value * scale;
        var titleBandPx = TitleBandHeight * scale;
        var areaLeft = (double)workingArea.X;
        var areaRight = (double)workingArea.X + workingArea.Width;
        var areaTop = (double)workingArea.Y;
        var areaBottom = (double)workingArea.Y + workingArea.Height;

        var titleTop = (double)y.Value;
        var titleBottom = titleTop + titleBandPx;
        if (titleTop < areaTop || titleBottom > areaBottom)
        {
            return false;
        }

        var visibleLeft = Math.Max((double)x.Value, areaLeft);
        var visibleRight = Math.Min((double)x.Value + windowWidthPx, areaRight);
        var visibleWidth = visibleRight - visibleLeft;
        var requiredWidth = Math.Min(windowWidthPx, MinimumGrabWidth * scale);
        return visibleWidth >= requiredWidth;
    }

    /// <summary>Validates saved window geometry against any display in <paramref name="screens"/>.</summary>
    public static bool CanRestoreWindowGeometry(
        int? x,
        int? y,
        double? width,
        double? height,
        IEnumerable<(PixelRect Area, double Scale)> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        foreach (var (area, scale) in screens)
        {
            if (CanRestoreWindowGeometry(x, y, width, height, area, scale))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Caps a window's minimum size so it can never exceed the display working area minus frame chrome.</summary>
    public static Size CapMinimumToWorkArea(Size contentFloor, PixelRect workingArea, double scale, Size chrome)
    {
        if (scale <= 0 || !double.IsFinite(scale) || workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return contentFloor;
        }

        var maxWidth = Math.Max(1.0, workingArea.Width / scale - Math.Max(0, chrome.Width));
        var maxHeight = Math.Max(1.0, workingArea.Height / scale - Math.Max(0, chrome.Height));
        return new Size(Math.Min(contentFloor.Width, maxWidth), Math.Min(contentFloor.Height, maxHeight));
    }

    /// <summary>
    /// Computes standalone OS dialog width: <c>min(cap, 85% of target display working area)</c>.
    /// Falls back to <paramref name="cap"/> when display dimensions are unavailable.
    /// </summary>
    public static double DialogWidth(double cap, double workingAreaWidthPx, double scale)
    {
        if (workingAreaWidthPx <= 0 || scale <= 0 || !double.IsFinite(scale))
        {
            return cap;
        }

        var displayBound = workingAreaWidthPx / scale * DialogWidthFraction;
        return Math.Max(120.0, Math.Min(cap, displayBound));
    }

    /// <summary>
    /// Computes standalone OS dialog maximum height:
    /// <c>min(680 px, 85% of target display working area - OS title-bar chrome)</c>.
    /// Falls back to <see cref="DialogHeightCap"/> when display dimensions are unavailable.
    /// </summary>
    public static double DialogMaxHeight(
        double workingAreaHeightPx,
        double scale,
        double chromeHeight = DefaultDialogChromeHeight,
        double cap = DialogHeightCap)
    {
        if (workingAreaHeightPx <= 0 || scale <= 0 || !double.IsFinite(scale))
        {
            return cap;
        }

        var displayBound = workingAreaHeightPx / scale * DialogHeightFraction - Math.Max(0.0, chromeHeight);
        return Math.Max(MinimumDialogHeight, Math.Min(cap, displayBound));
    }
}
