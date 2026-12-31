using System.Reflection;
using AppKit.Avalonia.Dialogs;
using AppKit.Avalonia.Windowing;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Xunit;

namespace AppKit.Avalonia.Tests;

public sealed class ShortcutChordTests
{
    private static KeyEventArgs KeyDown(
        Key key,
        KeyModifiers modifiers,
        string? symbol,
        PhysicalKey physicalKey = PhysicalKey.None) =>
        new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = modifiers,
            KeySymbol = symbol,
            PhysicalKey = physicalKey,
        };

    [Theory]
    [InlineData(Key.OemQuestion, KeyModifiers.Meta, "/")]
    [InlineData(Key.OemQuestion, KeyModifiers.Meta | KeyModifiers.Shift, "?")]
    [InlineData(Key.D7, KeyModifiers.Meta | KeyModifiers.Shift, "/")]
    [InlineData(Key.OemPeriod, KeyModifiers.Meta | KeyModifiers.Shift, "/")]
    [InlineData(Key.Divide, KeyModifiers.Meta, "/")]
    public void Typed_SlashChordMatchesByTypedCharacterAcrossLayouts(Key key, KeyModifiers modifiers, string symbol)
    {
        var slash = ShortcutChord.Typed(KeyModifiers.Meta, "/", "?");
        Assert.True(slash.Matches(KeyDown(key, modifiers, symbol)));
    }

    [Theory]
    [InlineData(Key.OemQuestion, KeyModifiers.Meta, "-")]
    [InlineData(Key.D7, KeyModifiers.Meta, "7")]
    [InlineData(Key.D7, KeyModifiers.Shift, "/")]
    [InlineData(Key.D7, KeyModifiers.Meta | KeyModifiers.Alt, "/")]
    [InlineData(Key.OemQuestion, KeyModifiers.Meta | KeyModifiers.Control, "/")]
    [InlineData(Key.OemQuestion, KeyModifiers.Meta, null)]
    public void Typed_SlashChordRejectsWrongSymbolsMissingCommandOrAltGr(Key key, KeyModifiers modifiers, string? symbol)
    {
        var slash = ShortcutChord.Typed(KeyModifiers.Meta, "/", "?");
        Assert.False(slash.Matches(KeyDown(key, modifiers, symbol)));
    }

    [Theory]
    [InlineData(Key.OemComma, KeyModifiers.Meta)]
    [InlineData(Key.OemQuestion, KeyModifiers.Meta | KeyModifiers.Shift)]
    [InlineData(Key.M, KeyModifiers.Meta)]
    public void Typed_CommaMatchesAcrossFrenchAndCyrillicKeyPositions(Key key, KeyModifiers modifiers)
    {
        Assert.True(ShortcutChord.Typed(KeyModifiers.Meta, ",").Matches(KeyDown(key, modifiers, ",")));
    }

    [Theory]
    [InlineData(KeyModifiers.Meta)]
    [InlineData(KeyModifiers.Meta | KeyModifiers.Shift)]
    public void Typed_DigitMatchesWithOrWithoutShift(KeyModifiers modifiers)
    {
        Assert.True(ShortcutChord.Typed(KeyModifiers.Meta, "7").Matches(KeyDown(Key.D7, modifiers, "7")));
    }

    [Fact]
    public void Typed_UsesLayoutSymbolResolverWhenWindowsControlStripsKeySymbol()
    {
        static string? GermanLayout(Key key, KeyModifiers shift) => (key, shift) switch
        {
            (Key.D7, KeyModifiers.None) => "7",
            (Key.D7, KeyModifiers.Shift) => "/",
            (Key.OemComma, KeyModifiers.None) => ",",
            (Key.OemComma, KeyModifiers.Shift) => ";",
            (Key.OemPlus, KeyModifiers.None) => "+",
            (Key.OemMinus, KeyModifiers.None) => "-",
            _ => null,
        };

        static string? UsLayout(Key key, KeyModifiers shift) => (key, shift) switch
        {
            (Key.D7, KeyModifiers.Shift) => "&",
            (Key.OemQuestion, KeyModifiers.None) => "/",
            (Key.OemQuestion, KeyModifiers.Shift) => "?",
            (Key.OemComma, KeyModifiers.None) => ",",
            (Key.OemComma, KeyModifiers.Shift) => "<",
            (Key.OemPlus, KeyModifiers.Shift) => "+",
            _ => null,
        };

        var slash = ShortcutChord.Typed(KeyModifiers.Control, "/", "?");
        var comma = ShortcutChord.Typed(KeyModifiers.Control, ",");
        var plus = ShortcutChord.Typed(KeyModifiers.Control, "+");

        // Windows German Ctrl+Shift+7 resolves to '/', while unshifted Ctrl+7 is '7'.
        Assert.True(slash.Matches(KeyDown(Key.D7, KeyModifiers.Control | KeyModifiers.Shift, null), GermanLayout));
        Assert.False(slash.Matches(KeyDown(Key.D7, KeyModifiers.Control, null), GermanLayout));

        // Windows US Ctrl+Shift+7 resolves to '&' and must NOT match Slash; Ctrl+Shift+/ resolves to '?'.
        Assert.False(slash.Matches(KeyDown(Key.D7, KeyModifiers.Control | KeyModifiers.Shift, null), UsLayout));
        Assert.True(slash.Matches(KeyDown(Key.OemQuestion, KeyModifiers.Control | KeyModifiers.Shift, null), UsLayout));

        // Control characters in KeySymbol (e.g. Win32 Ctrl+symbol artifacts) fall back to layout lookup.
        Assert.True(comma.Matches(KeyDown(Key.OemComma, KeyModifiers.Control, "\u001c"), GermanLayout));
        Assert.False(comma.Matches(KeyDown(Key.OemComma, KeyModifiers.Control | KeyModifiers.Shift, null), GermanLayout));
        Assert.True(plus.Matches(KeyDown(Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift, null), UsLayout));
        Assert.True(plus.Matches(KeyDown(Key.OemPlus, KeyModifiers.Control, null), GermanLayout));

        // Invariant numpad keys resolve even without KeySymbol or layout resolver.
        Assert.True(slash.Matches(KeyDown(Key.Divide, KeyModifiers.Control, null)));
        Assert.True(plus.Matches(KeyDown(Key.Add, KeyModifiers.Control, null)));
        Assert.True(ShortcutChord.Typed(KeyModifiers.Control, "-").Matches(KeyDown(Key.Subtract, KeyModifiers.Control, null)));
    }

    [Fact]
    public void Letter_KeepsShiftDistinctSupportsCyrillicAndControlCharsAndRejectsAzertyComma()
    {
        var open = ShortcutChord.Letter(KeyModifiers.Meta, Key.O);
        var openShift = ShortcutChord.Letter(KeyModifiers.Meta, Key.O, shift: true);

        Assert.True(open.Matches(KeyDown(Key.O, KeyModifiers.Meta, "o")));
        Assert.False(open.Matches(KeyDown(Key.O, KeyModifiers.Meta | KeyModifiers.Shift, "O")));
        Assert.True(openShift.Matches(KeyDown(Key.O, KeyModifiers.Meta | KeyModifiers.Shift, "O")));
        Assert.False(openShift.Matches(KeyDown(Key.O, KeyModifiers.Meta, "o")));

        // Cyrillic layout: Key.O types Cyrillic letter, which is non-ASCII and still matches Letter(Key.O).
        Assert.True(open.Matches(KeyDown(Key.O, KeyModifiers.Meta, "\u0449")));

        // Windows Ctrl+O with null or ASCII control KeySymbol still matches Letter(Control, Key.O).
        var winOpen = ShortcutChord.Letter(KeyModifiers.Control, Key.O);
        Assert.True(winOpen.Matches(KeyDown(Key.O, KeyModifiers.Control, null)));
        Assert.True(winOpen.Matches(KeyDown(Key.O, KeyModifiers.Control, "\u000f")));

        // French AZERTY M-position types ',' -> must not match Letter(Key.M).
        Assert.False(ShortcutChord.Letter(KeyModifiers.Meta, Key.M).Matches(KeyDown(Key.M, KeyModifiers.Meta, ",")));

        // Bare key or Alt does not match.
        Assert.False(open.Matches(KeyDown(Key.O, KeyModifiers.None, "o")));
        Assert.False(open.Matches(KeyDown(Key.O, KeyModifiers.Meta | KeyModifiers.Alt, "o")));
    }

    [Fact]
    public void Letter_FallsBackToPhysicalKeyOnlyForNonLatinKeysOutsideAtoZ()
    {
        var newItem = ShortcutChord.Letter(KeyModifiers.Control, Key.N);
        var newItemShift = ShortcutChord.Letter(KeyModifiers.Control, Key.N, shift: true);

        // Non-Latin backends (e.g. X11 Cyrillic / Hangul) reporting Key.None fall back to PhysicalKey.
        Assert.True(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control, "т", PhysicalKey.N)));
        Assert.True(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control, "ㄴ", PhysicalKey.N)));
        Assert.True(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control, null, PhysicalKey.N)));
        Assert.True(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control, "\u000e", PhysicalKey.N)));
        Assert.False(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control, "т", PhysicalKey.M)));
        Assert.False(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control, "т", PhysicalKey.None)));

        // Shift stays distinct on the PhysicalKey fallback path.
        Assert.False(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control | KeyModifiers.Shift, "Т", PhysicalKey.N)));
        Assert.True(newItemShift.Matches(KeyDown(Key.None, KeyModifiers.Control | KeyModifiers.Shift, "Т", PhysicalKey.N)));

        // AZERTY punctuation on physical M position must NOT match Letter(Key.M).
        var mChord = ShortcutChord.Letter(KeyModifiers.Meta, Key.M);
        Assert.False(mChord.Matches(KeyDown(Key.None, KeyModifiers.Meta, ",", PhysicalKey.M)));
        Assert.False(mChord.Matches(KeyDown(Key.OemComma, KeyModifiers.Meta, ",", PhysicalKey.M)));

        // Windows Ctrl clears KeySymbol: Dvorak Ctrl+, (Key.OemComma on PhysicalKey.W) and
        // AZERTY Ctrl+, (Key.OemComma on PhysicalKey.M) must NOT trigger Letter(Ctrl, W/M).
        var wChord = ShortcutChord.Letter(KeyModifiers.Control, Key.W);
        var ctrlMChord = ShortcutChord.Letter(KeyModifiers.Control, Key.M);
        Func<Key, KeyModifiers, string?> commaResolver = (k, _) => k == Key.OemComma ? "," : null;
        Assert.False(wChord.Matches(KeyDown(Key.OemComma, KeyModifiers.Control, null, PhysicalKey.W), commaResolver));
        Assert.False(ctrlMChord.Matches(KeyDown(Key.OemComma, KeyModifiers.Control, null, PhysicalKey.M), commaResolver));

        // Accented Latin letters (e.g. French BÉPO 'é' on PhysicalKey.W) must NOT fall back.
        Assert.False(wChord.Matches(KeyDown(Key.None, KeyModifiers.Control, "é", PhysicalKey.W)));
        Assert.False(wChord.Matches(KeyDown(Key.None, KeyModifiers.Control, null, PhysicalKey.W), (_, _) => "é"));

        // Non-Latin layout resolver result (e.g. Cyrillic 'т') still falls back cleanly.
        Assert.True(newItem.Matches(KeyDown(Key.None, KeyModifiers.Control, null, PhysicalKey.N), (_, _) => "т"));

        // An ASCII letter KeySymbol suppresses PhysicalKey fallback even when Key is Key.None.
        var qChord = ShortcutChord.Letter(KeyModifiers.Meta, Key.Q);
        Assert.False(qChord.Matches(KeyDown(Key.None, KeyModifiers.Meta, "a", PhysicalKey.Q)));

        // Swapped Latin layout (e.g. AZERTY Key.A on PhysicalKey.Q) follows Key.A, not PhysicalKey.Q.
        var aChord = ShortcutChord.Letter(KeyModifiers.Meta, Key.A);
        Assert.True(aChord.Matches(KeyDown(Key.A, KeyModifiers.Meta, "a", PhysicalKey.Q)));
        Assert.False(qChord.Matches(KeyDown(Key.A, KeyModifiers.Meta, "a", PhysicalKey.Q)));
    }

    [Fact]
    public void PlainAndExact_MatchExactKeyAndModifiers()
    {
        var escape = ShortcutChord.Plain(Key.Escape);
        Assert.True(escape.Matches(KeyDown(Key.Escape, KeyModifiers.None, null)));
        Assert.False(escape.Matches(KeyDown(Key.Escape, KeyModifiers.Shift, null)));

        var permanentDelete = ShortcutChord.Exact(Key.Delete, KeyModifiers.Shift);
        Assert.True(permanentDelete.Matches(KeyDown(Key.Delete, KeyModifiers.Shift, null)));
        Assert.False(permanentDelete.Matches(KeyDown(Key.Delete, KeyModifiers.None, null)));
    }

    [Fact]
    public void ValueEqualityAndValidationBehaveCleanly()
    {
        var a = ShortcutChord.Typed(KeyModifiers.Control, "/", "?");
        var b = ShortcutChord.Typed(KeyModifiers.Control | KeyModifiers.Shift, "/", "?");
        var reordered = ShortcutChord.Typed(KeyModifiers.Control, "?", "/");
        var duplicated = ShortcutChord.Typed(KeyModifiers.Control, "?", "/", "?");
        var c = ShortcutChord.Typed(KeyModifiers.Control, ",");
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(a, reordered);
        Assert.Equal(a.GetHashCode(), reordered.GetHashCode());
        Assert.Equal(a, duplicated);
        Assert.Equal(a.GetHashCode(), duplicated.GetHashCode());
        Assert.Equal(["/", "?"], duplicated.Characters);
        Assert.False(a.Characters is string[]);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)a.Characters)[0] = "x");
        Assert.NotEqual(a, c);

        Assert.Equal(
            ShortcutChord.Letter(KeyModifiers.Meta | KeyModifiers.Shift, Key.H),
            ShortcutChord.Letter(KeyModifiers.Meta, Key.H, shift: true));
        Assert.Equal(
            ShortcutChord.Plain(Key.F1),
            ShortcutChord.Exact(Key.F1, KeyModifiers.None));

        Assert.Throws<ArgumentOutOfRangeException>(() => ShortcutChord.Letter(KeyModifiers.Meta, Key.OemComma));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShortcutChord.Exact(Key.None));
        Assert.Throws<ArgumentException>(() => ShortcutChord.Typed(KeyModifiers.Meta));
        Assert.Throws<ArgumentException>(() => ShortcutChord.Typed(KeyModifiers.Meta, " "));
    }

    [Fact]
    public void ToUnicodeEx_PInvokeUsesMarshableOutCharArrayAndVirtualKeyMappingCoversOemKeys()
    {
        var method = typeof(ShortcutChord).GetMethod(
            "ToUnicodeEx",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        var bufferParam = method!.GetParameters()[3];
        Assert.Equal(typeof(char[]), bufferParam.ParameterType);
        Assert.True(bufferParam.IsOut);

        Assert.Equal(0xBCu, ShortcutChord.VirtualKeyFromAvaloniaKey(Key.OemComma));
        Assert.Equal(0xBFu, ShortcutChord.VirtualKeyFromAvaloniaKey(Key.OemQuestion));
        Assert.Equal(0xBBu, ShortcutChord.VirtualKeyFromAvaloniaKey(Key.OemPlus));
        Assert.Equal(0xBDu, ShortcutChord.VirtualKeyFromAvaloniaKey(Key.OemMinus));
        Assert.Equal(0x6Fu, ShortcutChord.VirtualKeyFromAvaloniaKey(Key.Divide));
        Assert.Equal((uint)'7', ShortcutChord.VirtualKeyFromAvaloniaKey(Key.D7));
    }

    [AvaloniaFact]
    public void CloseWindowShortcut_ClosesWindowOnCommandWAndIgnoresBareW()
    {
        var window = new Window();
        CloseWindowShortcut.Attach(window);
        window.Show();
        try
        {
            var cmd = ShortcutModifiers.CommandModifier(window).HasFlag(KeyModifiers.Meta)
                ? RawInputModifiers.Meta
                : RawInputModifiers.Control;

            window.KeyPress(Key.W, RawInputModifiers.None, PhysicalKey.W, "w");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsVisible);

            window.KeyPress(Key.W, cmd, PhysicalKey.W, "w");
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }
}
