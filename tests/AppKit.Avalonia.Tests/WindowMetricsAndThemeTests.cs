using AppKit.Avalonia.Controls;
using AppKit.Avalonia.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace AppKit.Avalonia.Tests;

public sealed class WindowMetricsAndThemeTests
{
    [Fact]
    public void WindowMetrics_ClampsModalDialogWidthAndHeight()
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

    [AvaloniaFact]
    public void WindowPlacement_RememberUsesFrameSizeToDetectMacOsZoomedWindowWithoutOverwritingNormalGeometry()
    {
        var workArea = new PixelRect(0, 50, 2880, 1750); // 1440x875 DIP at 2x Retina
        Size? reportedFrameSize = new Size(900, 648);    // 900x620 client + 28 DIP title bar

        var window = new Window
        {
            Width = 900,
            Height = 620,
            Position = new PixelPoint(120, 140),
        };
        var placement = new WindowPlacement(
            window,
            name: "main",
            logger: null,
            getFrameSize: () => reportedFrameSize,
            getScreenWorkArea: () => (workArea, 2.0));

        window.Show();
        try
        {
            placement.Remember();
            var initial = placement.ForClose();
            Assert.NotNull(initial);
            // Normal geometry stores client dimensions, not frame dimensions.
            Assert.Equal(900, initial!.Value.Width);
            Assert.Equal(620, initial.Value.Height);

            // Simulate macOS green-button zoom: WindowState stays Normal, client bounds are
            // 28 DIP shorter than the working area (exceeding MaximizedSizeTolerance = 8),
            // while FrameSize fills the working area.
            reportedFrameSize = new Size(1440, 875);
            window.Width = 1440;
            window.Height = 847;
            window.Position = new PixelPoint(0, 50);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Assert.Equal(1440, window.Bounds.Width);
            Assert.Equal(847, window.Bounds.Height);

            placement.Remember();
            var afterZoom = placement.ForClose();
            Assert.NotNull(afterZoom);
            Assert.Equal(900, afterZoom!.Value.Width);
            Assert.Equal(620, afterZoom.Value.Height);

            // Without FrameSize, the 28-DIP-shorter client bounds are not considered maximized,
            // proving FrameSize is what prevented the zoomed window from overwriting _normal.
            reportedFrameSize = null;
            placement.Remember();
            var afterClientOnly = placement.ForClose();
            Assert.NotNull(afterClientOnly);
            Assert.Equal(1440, afterClientOnly!.Value.Width);
            Assert.Equal(847, afterClientOnly.Value.Height);

            // When FrameSize is unavailable and client bounds fill the working area, fallback detects it.
            window.Width = 1440;
            window.Height = 875;
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Assert.Equal(1440, window.Bounds.Width);
            Assert.Equal(875, window.Bounds.Height);
            placement.Remember();
            var afterFallbackMaximized = placement.ForClose();
            Assert.NotNull(afterFallbackMaximized);
            Assert.Equal(1440, afterFallbackMaximized!.Value.Width);
            Assert.Equal(847, afterFallbackMaximized.Value.Height);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void AppTheme_MapsThemePreferences()
    {
        Assert.Equal(ThemeVariant.Light, AppTheme.VariantFor(ThemePreference.Light));
        Assert.Equal(ThemeVariant.Dark, AppTheme.VariantFor(ThemePreference.Dark));
        Assert.Equal(ThemeVariant.Default, AppTheme.VariantFor(ThemePreference.System));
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

    [AvaloniaFact]
    public void AppKitStyles_AppliesRoundedControlCornerRadiiAndCrispCheckBoxRadius()
    {
        var app = Application.Current!;
        Assert.True(app.TryFindResource("ControlCornerRadius", ThemeVariant.Light, out var controlRadius));
        Assert.Equal(new CornerRadius(6), controlRadius);
        Assert.True(app.TryFindResource("OverlayCornerRadius", ThemeVariant.Light, out var overlayRadius));
        Assert.Equal(new CornerRadius(8), overlayRadius);

        var button = new Button { Content = "Save" };
        var textBox = new TextBox { Text = "hello" };
        var comboBox = new ComboBox { ItemsSource = new[] { "A", "B" }, SelectedIndex = 0 };
        var numeric = new NumericUpDown { Value = 1 };
        var toggle = new ToggleButton { Content = "Toggle" };
        var checkBox = new CheckBox { Content = "Enabled" };

        var window = new Window
        {
            Width = 400,
            Height = 400,
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { button, textBox, comboBox, numeric, toggle, checkBox },
            },
        };

        window.Show();
        try
        {
            window.UpdateLayout();

            Assert.Equal(new CornerRadius(6), button.CornerRadius);
            Assert.Equal(new CornerRadius(6), textBox.CornerRadius);
            Assert.Equal(new CornerRadius(6), comboBox.CornerRadius);
            Assert.Equal(new CornerRadius(6), numeric.CornerRadius);
            Assert.Equal(new CornerRadius(6), toggle.CornerRadius);

            var checkBorder = checkBox.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(b => b.Name == "NormalRectangle");
            Assert.NotNull(checkBorder);
            Assert.Equal(new CornerRadius(4), checkBorder!.CornerRadius);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SettingsLayout_AppliesSharedTightRhythmAndZeroSpacingForCheckBoxHints()
    {
        var checkBox = new CheckBox { Content = "Back up" };
        var textBox = new TextBox();
        var checkPair = SettingsLayout.ControlWithHint(checkBox, SettingsLayout.Hint("hint.a"));
        var textPair = SettingsLayout.ControlWithHint(textBox, SettingsLayout.Hint("hint.b"));
        var group = SettingsLayout.CheckboxGroup(checkPair);
        var section = SettingsLayout.Section("section.title", group);
        var body = SettingsLayout.Body(section);

        var window = new Window { Width = 400, Height = 300, Content = body };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.Equal(16, body.Spacing);
            Assert.Equal(4, section.Spacing);
            Assert.Equal(2, group.Spacing);
            Assert.Equal(0, checkPair.Spacing);
            Assert.Equal(SettingsLayout.FieldHintSpacing, textPair.Spacing);
        }
        finally
        {
            window.Close();
        }
    }
}
