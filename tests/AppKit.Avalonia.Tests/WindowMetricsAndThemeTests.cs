using AppKit.Avalonia.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Xunit;

namespace AppKit.Avalonia.Tests;

public sealed class WindowMetricsAndThemeTests
{
    [Fact]
    public void WindowMetrics_EnforcesModalDialogWidthAndHeightConventions()
    {
        // Tall 1440p Retina display: width stays at cap, height capped at 680 DIPs.
        Assert.Equal(440.0, WindowMetrics.DialogWidth(440.0, workingAreaWidthPx: 2560, scale: 2.0));
        Assert.Equal(680.0, WindowMetrics.DialogMaxHeight(workingAreaHeightPx: 2880, scale: 2.0));

        // Compact 800x600 display at 1x: width clamps to 85% (680), height clamps to 85% - 32 chrome (478).
        Assert.Equal(680.0, WindowMetrics.DialogWidth(780.0, workingAreaWidthPx: 800, scale: 1.0));
        Assert.Equal(478.0, WindowMetrics.DialogMaxHeight(workingAreaHeightPx: 600, scale: 1.0));

        // Missing/invalid screen metrics fall back safely to cap.
        Assert.Equal(440.0, WindowMetrics.DialogWidth(440.0, 0, 1.0));
        Assert.Equal(680.0, WindowMetrics.DialogMaxHeight(0, double.NaN));
    }

    [Fact]
    public void WindowMetrics_ValidatesWindowGeometryAndRejectsNonFiniteScale()
    {
        var work = new PixelRect(0, 0, 1920, 1080);

        Assert.True(WindowMetrics.CanRestoreWindowGeometry(100, 100, 800, 600, work, 1.0));
        // Title bar above working area -> refused.
        Assert.False(WindowMetrics.CanRestoreWindowGeometry(100, -10, 800, 600, work, 1.0));
        // Less than 120 DIP horizontal grab area -> refused.
        Assert.False(WindowMetrics.CanRestoreWindowGeometry(1850, 100, 800, 600, work, 1.0));
        // Non-finite scale -> refused cleanly.
        Assert.False(WindowMetrics.CanRestoreWindowGeometry(100, 100, 800, 600, work, double.NaN));
        Assert.False(WindowMetrics.CanRestoreWindowGeometry(100, 100, 800, 600, work, double.PositiveInfinity));

        Assert.Equal(WindowState.Maximized, WindowMetrics.RestoredWindowState(maximized: true, isWindows: true));
        Assert.Equal(WindowState.Normal, WindowMetrics.RestoredWindowState(maximized: true, isWindows: false));
        Assert.True(WindowMetrics.IsMaximizedGeometry(new Size(1916, 1076), work, 1.0));
        Assert.False(WindowMetrics.IsMaximizedGeometry(new Size(1200, 800), work, 1.0));
    }

    [Fact]
    public void AppTheme_MapsAndParsesThemePreferences()
    {
        Assert.Equal(ThemeVariant.Light, AppTheme.VariantFor(ThemePreference.Light));
        Assert.Equal(ThemeVariant.Dark, AppTheme.VariantFor(ThemePreference.Dark));
        Assert.Equal(ThemeVariant.Default, AppTheme.VariantFor(ThemePreference.System));
        Assert.Equal(ThemePreference.Dark, AppTheme.Parse("DARK"));
        Assert.Equal(ThemePreference.System, AppTheme.Parse("other"));
    }

    [AvaloniaFact]
    public void UiFont_ParsesListsAndRoutesInterToBundledCollection()
    {
        Assert.Equal(["Helvetica Neue", "Inter", "Menlo"], UiFont.ParseFamilies(" 'Helvetica Neue' , \"Inter\", , Menlo ").ToArray());

        var inter = UiFont.Resolve("Inter");
        Assert.Equal(UiFont.BundledUiFontUri, inter.ToString());

        var unknown = UiFont.Resolve("AppKit Definitely Nonexistent Font 12345");
        Assert.Equal(UiFont.BundledUiFontUri, unknown.ToString());
        Assert.True(UiFont.FallsBack("AppKit Definitely Nonexistent Font 12345"));
    }
}
