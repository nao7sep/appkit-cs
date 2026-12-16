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
        var messageText = banner.FindControl<TextBlock>("MessageText");
        Assert.NotNull(border);
        Assert.NotNull(messageText);
        Assert.False(banner.IsVisible);
        Assert.Equal(string.Empty, AutomationProperties.GetName(border!));

        banner.Show("Could not open folder", ResultBannerSeverity.Error);
        Assert.True(banner.IsVisible);
        Assert.Equal("Could not open folder", banner.Message);
        Assert.Equal("Could not open folder", AutomationProperties.GetName(border));
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(messageText!));
        Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(border));
        Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(banner));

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
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(messageText));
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
    public void ResultBanner_BarVariant_ShowsCountText_AndRespectsDismissCommandCanExecute()
    {
        var commandRuns = 0;
        var dismissedRuns = 0;
        var command = new InlineCommand(() => commandRuns++, canExecute: false);
        var banner = new ResultBanner
        {
            IsBar = true,
            CountText = "+2 more",
            DismissCommand = command,
        };
        banner.Dismissed += (_, _) => dismissedRuns++;
        banner.Show("Disk full", ResultBannerSeverity.Error);

        var window = new Window { Content = banner };
        window.Show();
        try
        {
            var border = banner.FindControl<Border>("BannerBorder")!;
            var messageText = banner.FindControl<TextBlock>("MessageText")!;
            var count = banner.FindControl<TextBlock>("CountLabel")!;
            var close = banner.FindControl<Button>("CloseButton")!;
            Assert.Contains("bar", border.Classes);
            Assert.True(count.IsVisible);
            Assert.Equal("+2 more", count.Text);
            Assert.Equal("Disk full", AutomationProperties.GetName(border));
            Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(messageText));
            Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(banner));
            Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(border));

            // While CanExecute is false, CloseButton is disabled and neither command nor Dismissed runs.
            Assert.False(close.IsEnabled);
            close.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(0, commandRuns);
            Assert.Equal(0, dismissedRuns);

            // When CanExecute flips to true, CloseButton re-enables and clicking executes both.
            command.SetCanExecute(true);
            Assert.True(close.IsEnabled);
            close.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, commandRuns);
            Assert.Equal(1, dismissedRuns);
        }
        finally
        {
            window.Close();
        }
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

    private sealed class InlineCommand(Action run, bool canExecute = true) : System.Windows.Input.ICommand
    {
        private bool _canExecute = canExecute;
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => _canExecute;
        public void Execute(object? parameter) => run();

        public void SetCanExecute(bool value)
        {
            _canExecute = value;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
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
