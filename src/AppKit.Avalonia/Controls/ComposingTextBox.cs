using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;

namespace AppKit.Avalonia.Controls;

/// <summary>
/// <see cref="TextBox"/> subclass that applies the macOS IME candidate-window coordinate fix
/// (<see cref="MacOsTextInputMethodClient"/>), exposes <see cref="IsComposing"/> for shortcut
/// guards, and supports IME-safe <see cref="SubmitOnEnter"/> without breaking ordinary dialog
/// default buttons when <see cref="SubmitOnEnter"/> is <c>false</c>.
/// </summary>
public class ComposingTextBox : TextBox
{
    public static readonly StyledProperty<bool> SubmitOnEnterProperty =
        AvaloniaProperty.Register<ComposingTextBox, bool>(nameof(SubmitOnEnter));

    public static readonly RoutedEvent<RoutedEventArgs> SubmittedEvent =
        RoutedEvent.Register<ComposingTextBox, RoutedEventArgs>(
            nameof(Submitted),
            RoutingStrategies.Bubble);

    private MacOsTextInputMethodClient? _macOsInputClient;
    private ScrollViewer? _scrollViewer;
    private TextPresenter? _presenter;

    public ComposingTextBox()
    {
        if (OperatingSystem.IsMacOS())
        {
            TextInputMethodClientRequested += OnTextInputMethodClientRequested;
        }
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    /// <summary>When <c>true</c> on a single-line box, a non-IME Enter raises <see cref="Submitted"/> and handles the key.</summary>
    public bool SubmitOnEnter
    {
        get => GetValue(SubmitOnEnterProperty);
        set => SetValue(SubmitOnEnterProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? Submitted
    {
        add => AddHandler(SubmittedEvent, value);
        remove => RemoveHandler(SubmittedEvent, value);
    }

    /// <summary>True while an IME preedit composition string is active in this field.</summary>
    public bool IsComposing => !string.IsNullOrEmpty(_presenter?.PreeditText);

    /// <summary>Returns true when the currently focused element in <paramref name="topLevel"/> is actively composing IME text.</summary>
    public static bool IsFocusedElementComposing(TopLevel? topLevel) =>
        topLevel?.FocusManager?.GetFocusedElement() is ComposingTextBox { IsComposing: true };

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_scrollViewer is not null)
        {
            _scrollViewer.ScrollChanged -= OnScrollChanged;
        }

        base.OnApplyTemplate(e);

        _presenter = e.NameScope.Find<TextPresenter>("PART_TextPresenter");
        _scrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        if (OperatingSystem.IsMacOS() && _scrollViewer is not null)
        {
            _scrollViewer.ScrollChanged += OnScrollChanged;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Never treat a candidate-confirming IME Enter as a form submission.
        if (e.Key == Key.ImeProcessed || IsComposing)
        {
            base.OnKeyDown(e);
            return;
        }

        if (e.Key == Key.Enter && !AcceptsReturn && SubmitOnEnter)
        {
            RaiseEvent(new RoutedEventArgs(SubmittedEvent, this));
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnTextInputMethodClientRequested(object? sender, TextInputMethodClientRequestedEventArgs e)
    {
        if (e.Client is null || ReferenceEquals(e.Client, _macOsInputClient))
        {
            return;
        }

        if (_macOsInputClient is not null && _macOsInputClient.Wraps(e.Client))
        {
            e.Client = _macOsInputClient;
            return;
        }

        _macOsInputClient = new MacOsTextInputMethodClient(e.Client, this);
        e.Client = _macOsInputClient;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) =>
        _macOsInputClient?.NotifyCursorRectangleChanged();
}
