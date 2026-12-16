using Avalonia;
using Avalonia.Input.TextInput;

namespace AppKit.Avalonia.Controls;

/// <summary>
/// Wraps Avalonia's stock <see cref="TextInputMethodClient"/> on macOS so <see cref="TextViewVisual"/>
/// reports the outer <c>TextBox</c> rather than its inner <c>TextPresenter</c>, preventing
/// <c>Avalonia.Native</c> from double-applying padding and scroll offset to the native IME
/// candidate window position.
/// </summary>
internal sealed class MacOsTextInputMethodClient : TextInputMethodClient
{
    private readonly TextInputMethodClient _inner;
    private readonly Visual _coordinateVisual;

    public MacOsTextInputMethodClient(TextInputMethodClient inner, Visual coordinateVisual)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _coordinateVisual = coordinateVisual ?? throw new ArgumentNullException(nameof(coordinateVisual));

        _inner.TextViewVisualChanged += (_, _) => RaiseTextViewVisualChanged();
        _inner.CursorRectangleChanged += (_, _) => RaiseCursorRectangleChanged();
        _inner.SurroundingTextChanged += (_, _) => RaiseSurroundingTextChanged();
        _inner.SelectionChanged += (_, _) => RaiseSelectionChanged();
        _inner.ResetRequested += (_, _) => RequestReset();
        _inner.InputPaneActivationRequested += (_, _) => RaiseInputPaneActivationRequested();
    }

    public bool Wraps(TextInputMethodClient client) => ReferenceEquals(_inner, client);

    public void NotifyCursorRectangleChanged() => RaiseCursorRectangleChanged();

    public override Visual TextViewVisual => _coordinateVisual;

    public override bool SupportsPreedit => _inner.SupportsPreedit;

    public override bool SupportsSurroundingText => _inner.SupportsSurroundingText;

    public override string SurroundingText => _inner.SurroundingText;

    public override Rect CursorRectangle => _inner.CursorRectangle;

    public override TextSelection Selection
    {
        get => _inner.Selection;
        set => _inner.Selection = value;
    }

    public override void SetPreeditText(string? preeditText) =>
        _inner.SetPreeditText(preeditText);

    public override void SetPreeditText(string? preeditText, int? cursorPos) =>
        _inner.SetPreeditText(preeditText, cursorPos);

    public override void ExecuteContextMenuAction(ContextMenuAction action) =>
        _inner.ExecuteContextMenuAction(action);
}
