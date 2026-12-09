using AppKit.Avalonia.Controls;
using AppKit.Avalonia.I18n;
using AppKit.Core.I18n;
using Avalonia.Controls;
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
        Assert.False(banner.IsVisible);

        banner.Show("Could not open folder", ResultBannerSeverity.Error);
        Assert.True(banner.IsVisible);
        Assert.Equal("Could not open folder", banner.Message);

        var dismissed = false;
        banner.Dismissed += (_, _) => dismissed = true;

        var closeButton = banner.FindControl<Button>("CloseButton");
        Assert.NotNull(closeButton);
        closeButton!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        Assert.True(dismissed);
        Assert.False(banner.IsVisible);
        Assert.Null(banner.Message);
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
        Assert.True(app.TryGetResource("IconMenu", null, out var menu) && menu is global::Avalonia.Media.StreamGeometry);
        Assert.True(app.TryGetResource("IconClose", null, out var close) && close is global::Avalonia.Media.StreamGeometry);
        Assert.True(app.TryGetResource("IconExternalLink", null, out var ext) && ext is global::Avalonia.Media.StreamGeometry);
    }
}
