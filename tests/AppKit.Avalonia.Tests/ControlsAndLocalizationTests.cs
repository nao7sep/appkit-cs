using System.ComponentModel;
using AppKit.Avalonia.Controls;
using AppKit.Avalonia.I18n;
using AppKit.Core.I18n;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Xunit;

namespace AppKit.Avalonia.Tests;

public sealed class ControlsAndLocalizationTests
{
    [AvaloniaFact]
    public void ResultBanner_ShowsClearsAndRaisesDismissed()
    {
        var banner = new ResultBanner();
        var border = banner.FindControl<Border>("BannerBorder");
        Assert.NotNull(border);
        Assert.False(banner.IsVisible);
        Assert.Equal(string.Empty, AutomationProperties.GetName(border!));

        banner.Show("Could not open folder", ResultBannerSeverity.Error);
        Assert.True(banner.IsVisible);
        Assert.Equal("Could not open folder", banner.Message);
        Assert.Equal("Could not open folder", AutomationProperties.GetName(border));
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(border));

        var dismissed = false;
        banner.Dismissed += (_, _) => dismissed = true;

        var closeButton = banner.FindControl<Button>("CloseButton");
        Assert.NotNull(closeButton);
        closeButton!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        Assert.True(dismissed);
        Assert.False(banner.IsVisible);
        Assert.Null(banner.Message);
        Assert.Equal(string.Empty, AutomationProperties.GetName(border));

        // Imperative re-show with the exact same message still works after SetCurrentValue-based Clear().
        banner.Show("Could not open folder", ResultBannerSeverity.Warning);
        Assert.True(banner.IsVisible);
        Assert.Equal("Could not open folder", banner.Message);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(border));
    }

    [AvaloniaFact]
    public void ResultBanner_DismissDoesNotBreakOneWayBinding()
    {
        var vm = new BannerHostViewModel { ErrorText = "First failure" };
        var banner = new ResultBanner
        {
            DataContext = vm,
        };
        banner.Bind(ResultBanner.MessageProperty, new Binding(nameof(BannerHostViewModel.ErrorText))
        {
            Mode = BindingMode.OneWay,
        });

        var window = new Window { Content = banner };
        window.Show();
        try
        {
            Assert.True(banner.IsVisible);
            Assert.Equal("First failure", banner.Message);

            var closeButton = banner.FindControl<Button>("CloseButton");
            Assert.NotNull(closeButton);

            // Clicking close hides the banner without detaching the OneWay binding.
            closeButton!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(banner.IsVisible);
            Assert.Null(banner.Message);

            // A subsequent ViewModel update re-shows the banner through the intact binding.
            vm.ErrorText = "Second failure";
            Assert.True(banner.IsVisible);
            Assert.Equal("Second failure", banner.Message);

            // Dismissing when the subscriber also resets the VM allows re-showing the same text later.
            banner.Dismissed += (_, _) => vm.ErrorText = null;
            closeButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(banner.IsVisible);

            vm.ErrorText = "Second failure";
            Assert.True(banner.IsVisible);
            Assert.Equal("Second failure", banner.Message);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ComposingTextBox_SubmitsOnGenuineEnterButIgnoresImeProcessedKey()
    {
        var box = new ComposingTextBox { SubmitOnEnter = true };
        var window = new Window { Content = box };
        window.Show();
        try
        {
            var submitCount = 0;
            box.Submitted += (_, _) => submitCount++;

            // IME candidate-accept key must never trigger Submitted.
            var imeArgs = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.ImeProcessed,
                Source = box,
            };
            box.RaiseEvent(imeArgs);
            Assert.Equal(0, submitCount);

            // Genuine Enter triggers Submitted and marks the event handled.
            var enterArgs = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Enter,
                Source = box,
            };
            box.RaiseEvent(enterArgs);
            Assert.Equal(1, submitCount);
            Assert.True(enterArgs.Handled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void BackgroundTextInput_ForwardsEmojiTextToLastFocusedFieldWhenWindowInactive()
    {
        BackgroundTextInput.InstallForTests();
        var previousCheck = BackgroundTextInput.IsInFront;
        BackgroundTextInput.IsInFront = _ => false;

        var box = new TextBox { Text = "Hi " };
        var window = new Window { Content = box };
        window.Show();
        try
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;

            var inputArgs = new TextInputEventArgs
            {
                RoutedEvent = InputElement.TextInputEvent,
                Source = window,
                Text = "\U0001F389",
            };
            window.RaiseEvent(inputArgs);

            Assert.True(inputArgs.Handled);
            Assert.Equal("Hi \U0001F389", box.Text);
        }
        finally
        {
            BackgroundTextInput.IsInFront = previousCheck;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Localized_UpdatesAttachedControlsOnLiveLanguageSwitch()
    {
        var en = Catalogue.Parse("en", """{"btn.save":"Save","tip.save":"Save changes"}""");
        var ja = Catalogue.Parse("ja", """{"btn.save":"保存","tip.save":"変更を保存"}""");
        Localizer.Configure(tag => tag == "ja" ? ja : en);
        Localizer.Use("en", ["en-US"]);

        var button = new Button();
        Localized.SetContent(button, "btn.save");
        Localized.SetToolTip(button, "tip.save");

        var window = new Window { Content = button };
        window.Show();
        try
        {
            Assert.Equal("Save", button.Content);
            Assert.Equal("Save changes", ToolTip.GetTip(button));

            using (Localizer.Speaking("ja"))
            {
                Assert.Equal("保存", button.Content);
                Assert.Equal("変更を保存", ToolTip.GetTip(button));
            }

            Assert.Equal("Save", button.Content);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AppKitStyles_ProvidesSharedVectorIconGeometries()
    {
        var app = global::Avalonia.Application.Current!;
        string[] chromeIcons = ["IconMenu", "IconClose", "IconExternalLink"];
        string[] commandIcons =
        [
            "IconSettings",
            "IconFolder",
            "IconKeyboard",
            "IconInfo",
            "IconPlus",
            "IconTrash",
            "IconCopy",
            "IconRefresh",
            "IconPlay",
            "IconStop",
            "IconEye",
            "IconEyeOff",
            "IconLock",
            "IconUnlock",
            "IconFile",
            "IconSearch",
        ];

        foreach (var key in chromeIcons.Concat(commandIcons))
        {
            Assert.True(
                app.TryGetResource(key, null, out var resource),
                $"Expected AppKitStyles resource '{key}' to resolve.");
            var geometry = Assert.IsType<global::Avalonia.Media.StreamGeometry>(resource);
            var bounds = geometry.Bounds;
            Assert.True(
                bounds.Width > 0 && bounds.Height > 0,
                $"Expected '{key}' to parse with non-empty bounds, got {bounds}.");
        }

        // Standard command icons sit inside a 24x24 viewBox.
        foreach (var key in commandIcons)
        {
            Assert.True(app.TryGetResource(key, null, out var resource));
            var bounds = ((global::Avalonia.Media.StreamGeometry)resource!).Bounds;
            Assert.True(
                bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= 24.5 && bounds.Bottom <= 24.5,
                $"Expected '{key}' to fit within a 24x24 viewBox, got {bounds}.");
        }
    }

    [AvaloniaFact]
    public void ResultBanner_BarVariant_ShowsCountText_AndExecutesDismissCommand()
    {
        var commandRuns = 0;
        var banner = new ResultBanner
        {
            IsBar = true,
            CountText = "+2 more",
            DismissCommand = new InlineCommand(() => commandRuns++),
        };
        banner.Show("Disk full", ResultBannerSeverity.Error);

        var border = banner.FindControl<Border>("BannerBorder")!;
        var count = banner.FindControl<TextBlock>("CountLabel")!;
        var close = banner.FindControl<Button>("CloseButton")!;
        Assert.Contains("bar", border.Classes);
        Assert.True(count.IsVisible);
        Assert.Equal("+2 more", count.Text);
        Assert.Equal("Disk full", AutomationProperties.GetName(banner));
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(banner));

        close.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(1, commandRuns);
    }

    [AvaloniaFact]
    public void SettingsLayout_UsesConsistentSpacingAndReadableSecondaryBrush()
    {
        var body = SettingsLayout.Body(
            SettingsLayout.Section("test.heading",
                SettingsLayout.CheckboxGroup(
                    SettingsLayout.ControlWithHint(new CheckBox(), SettingsLayout.Hint("test.hint")))));

        Assert.Equal(SettingsLayout.BodySpacing, body.Spacing);
        var section = Assert.IsType<StackPanel>(Assert.Single(body.Children));
        Assert.Equal(SettingsLayout.SectionSpacing, section.Spacing);
        var heading = Assert.IsType<TextBlock>(section.Children[0]);
        Assert.Contains("appkit-section-heading", heading.Classes);
        var group = Assert.IsType<StackPanel>(section.Children[1]);
        Assert.Equal(SettingsLayout.CheckboxGroupSpacing, group.Spacing);
        var pair = Assert.IsType<StackPanel>(Assert.Single(group.Children));
        Assert.Equal(SettingsLayout.FieldHintSpacing, pair.Spacing);
        var hint = Assert.IsType<TextBlock>(pair.Children[1]);
        Assert.Contains("appkit-hint", hint.Classes);

        var app = global::Avalonia.Application.Current!;
        Assert.True(app.TryGetResource("AppKitSecondaryTextBrush", global::Avalonia.Styling.ThemeVariant.Light, out var lightObj));
        Assert.True(app.TryGetResource("AppKitSecondaryTextBrush", global::Avalonia.Styling.ThemeVariant.Dark, out var darkObj));
        var lightBrush = Assert.IsAssignableFrom<global::Avalonia.Media.ISolidColorBrush>(lightObj);
        var darkBrush = Assert.IsAssignableFrom<global::Avalonia.Media.ISolidColorBrush>(darkObj);
        Assert.NotEqual(lightBrush.Color, darkBrush.Color);
    }

    private sealed class InlineCommand(Action run) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }

    private sealed class BannerHostViewModel : INotifyPropertyChanged
    {
        private string? _errorText;

        public string? ErrorText
        {
            get => _errorText;
            set
            {
                if (!string.Equals(_errorText, value, StringComparison.Ordinal))
                {
                    _errorText = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ErrorText)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
