using System.ComponentModel;
using AppKit.Avalonia.Controls;
using AppKit.Avalonia.I18n;
using AppKit.Core.I18n;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    public void BackgroundTextInput_StaysInertWhenWindowIsActiveOrEventHandled()
    {
        BackgroundTextInput.InstallForTests();
        var previousCheck = BackgroundTextInput.IsInFront;

        var box = new TextBox { Text = "Hi" };
        var window = new Window { Content = box };
        window.Show();
        try
        {
            box.Focus();

            BackgroundTextInput.IsInFront = _ => true;
            var activeArgs = new TextInputEventArgs
            {
                RoutedEvent = InputElement.TextInputEvent,
                Source = window,
                Text = "!",
            };
            window.RaiseEvent(activeArgs);
            Assert.False(activeArgs.Handled);
            Assert.Equal("Hi", box.Text);

            BackgroundTextInput.IsInFront = _ => false;
            var handledArgs = new TextInputEventArgs
            {
                RoutedEvent = InputElement.TextInputEvent,
                Source = window,
                Text = "!",
                Handled = true,
            };
            window.RaiseEvent(handledArgs);
            Assert.Equal("Hi", box.Text);
        }
        finally
        {
            BackgroundTextInput.IsInFront = previousCheck;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MacOsTextInputMethodClient_ReportsOuterVisualAndForwardsCursorScrollNotification()
    {
        var outer = new TextBox();
        var innerVisual = new TextBlock();
        var inner = new StubTextInputMethodClient(innerVisual);
        var wrapper = new MacOsTextInputMethodClient(inner, outer);

        Assert.Same(outer, wrapper.TextViewVisual);
        Assert.NotSame(innerVisual, wrapper.TextViewVisual);
        Assert.True(wrapper.Wraps(inner));

        var cursorNotifications = 0;
        wrapper.CursorRectangleChanged += (_, _) => cursorNotifications++;
        wrapper.NotifyCursorRectangleChanged();
        Assert.Equal(1, cursorNotifications);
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
    public void ListBoxItem_FocusRingAppliesInLightAndDarkAndSupportsConsumerOverride()
    {
        var list = new ListBox
        {
            ItemsSource = new[] { "First", "Second" },
        };
        var window = new Window { Content = list };
        window.Show();
        try
        {
            window.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();

            var item = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            Assert.Null(item.FocusAdorner);
            Assert.Equal(new CornerRadius(6), item.CornerRadius);

            item.Focus();
            Dispatcher.UIThread.RunJobs();
            var presenter = item.GetVisualDescendants().OfType<ContentPresenter>()
                .FirstOrDefault(p => p.Name == "PART_ContentPresenter");
            Assert.NotNull(presenter);
            Assert.Equal(BoxShadows.Parse("inset 0 0 0 2 #1D4ED8"), presenter!.BoxShadow);

            window.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(BoxShadows.Parse("inset 0 0 0 2 #60A5FA"), presenter.BoxShadow);

            // Consumer apps override AppKitListBoxFocusRingShadow with their brand accent.
            var brandShadow = BoxShadows.Parse("inset 0 0 0 2 #22D3EE");
            list.Resources["AppKitListBoxFocusRingShadow"] = brandShadow;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(brandShadow, presenter.BoxShadow);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class StubTextInputMethodClient(Visual visual) : TextInputMethodClient
    {
        public override Visual TextViewVisual => visual;
        public override bool SupportsPreedit => true;
        public override bool SupportsSurroundingText => false;
        public override string SurroundingText => string.Empty;
        public override Rect CursorRectangle => default;
        public override TextSelection Selection { get; set; }
        public override void SetPreeditText(string? preeditText) { }
        public override void ExecuteContextMenuAction(ContextMenuAction action) { }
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
