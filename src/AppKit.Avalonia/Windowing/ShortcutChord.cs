using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Input;

namespace AppKit.Avalonia.Windowing;

/// <summary>
/// Cross-platform, keyboard-layout-aware shortcut chord matching for Avalonia windows.
/// Letters and named keys match by <see cref="Avalonia.Input.Key"/> with exact modifiers (falling
/// back to <see cref="KeyEventArgs.PhysicalKey"/> for letter chords only when <see cref="KeyEventArgs.Key"/>
/// is outside <c>Key.A</c>–<c>Key.Z</c> and <see cref="KeyEventArgs.KeySymbol"/> is not printable ASCII);
/// symbols and digits match the character typed on the active keyboard layout (with <c>Shift</c>
/// tolerated and Win32 <c>ToUnicodeEx</c> layout fallback when <c>Ctrl</c> suppresses
/// <see cref="KeyEventArgs.KeySymbol"/>).
/// </summary>
public sealed class ShortcutChord : IEquatable<ShortcutChord>
{
    private enum ChordKind
    {
        Letter,
        Typed,
        Exact,
    }

    private readonly ChordKind _kind;
    private readonly string[] _characters;
    private readonly IReadOnlyList<string> _readOnlyCharacters;

    private ShortcutChord(ChordKind kind, Key key, KeyModifiers modifiers, string[] characters)
    {
        _kind = kind;
        Key = key;
        Modifiers = modifiers;
        _characters = characters;
        _readOnlyCharacters = Array.AsReadOnly(characters);
    }

    /// <summary>The matched virtual key for letter or named-key chords, or <see cref="Key.None"/> for typed symbol/digit chords.</summary>
    public Key Key { get; }

    /// <summary>
    /// Required modifiers. Letter and exact chords require these modifiers verbatim; typed symbol/digit
    /// chords require these modifiers while tolerating <see cref="KeyModifiers.Shift"/>.
    /// </summary>
    public KeyModifiers Modifiers { get; }

    /// <summary>Characters matched by a typed symbol/digit chord (empty for letter and exact chords).</summary>
    public IReadOnlyList<string> Characters => _readOnlyCharacters;

    /// <summary>Creates a command-letter chord (<c>Key.A</c>–<c>Key.Z</c>), keeping <c>Shift</c> distinct.</summary>
    public static ShortcutChord Letter(KeyModifiers command, Key letter, bool shift = false)
    {
        if (letter is < Key.A or > Key.Z)
        {
            throw new ArgumentOutOfRangeException(nameof(letter), letter, "Letter chord key must be between Key.A and Key.Z.");
        }

        var modifiers = command | (shift ? KeyModifiers.Shift : KeyModifiers.None);
        return new ShortcutChord(ChordKind.Letter, letter, modifiers, []);
    }

    /// <summary>
    /// Creates a typed symbol or digit chord matched against the character the active layout
    /// produces with <paramref name="command"/> held and <see cref="KeyModifiers.Shift"/> tolerated.
    /// </summary>
    public static ShortcutChord Typed(KeyModifiers command, params string[] characters)
    {
        ArgumentNullException.ThrowIfNull(characters);
        if (characters.Length == 0)
        {
            throw new ArgumentException("At least one typed character must be specified.", nameof(characters));
        }

        var copy = new string[characters.Length];
        for (var i = 0; i < characters.Length; i++)
        {
            var ch = characters[i];
            ArgumentException.ThrowIfNullOrWhiteSpace(ch, nameof(characters));
            copy[i] = ch;
        }

        Array.Sort(copy, StringComparer.Ordinal);
        var uniqueCount = 1;
        for (var i = 1; i < copy.Length; i++)
        {
            if (!string.Equals(copy[i], copy[uniqueCount - 1], StringComparison.Ordinal))
            {
                copy[uniqueCount++] = copy[i];
            }
        }

        var normalized = uniqueCount == copy.Length ? copy : copy[..uniqueCount];
        return new ShortcutChord(ChordKind.Typed, Key.None, command & ~KeyModifiers.Shift, normalized);
    }

    /// <summary>Creates an unmodified named-key chord such as <see cref="Key.Escape"/> or <see cref="Key.F1"/>.</summary>
    public static ShortcutChord Plain(Key key) => Exact(key, KeyModifiers.None);

    /// <summary>Creates a named-key chord requiring exact <paramref name="key"/> and <paramref name="modifiers"/>.</summary>
    internal static ShortcutChord Exact(Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (key == Key.None)
        {
            throw new ArgumentOutOfRangeException(nameof(key), key, "Key cannot be Key.None.");
        }

        return new ShortcutChord(ChordKind.Exact, key, modifiers, []);
    }

    /// <summary>Returns <c>true</c> when <paramref name="e"/> matches this chord.</summary>
    public bool Matches(KeyEventArgs e) => Matches(e, resolveLayoutSymbol: null);

    /// <summary>
    /// Returns <c>true</c> when <paramref name="e"/> matches this chord, optionally overriding
    /// platform layout symbol resolution (for deterministic testing across keyboard layouts).
    /// </summary>
    public bool Matches(KeyEventArgs e, Func<Key, KeyModifiers, string?>? resolveLayoutSymbol)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (_kind == ChordKind.Typed)
        {
            if ((e.KeyModifiers & ~KeyModifiers.Shift) != Modifiers)
            {
                return false;
            }

            var typed = ResolveTypedSymbol(e, resolveLayoutSymbol);
            return typed is not null && Array.IndexOf(_characters, typed) >= 0;
        }

        if (e.KeyModifiers != Modifiers)
        {
            return false;
        }

        if (_kind == ChordKind.Exact)
        {
            return e.Key == Key;
        }

        if (e.Key == Key)
        {
            // A key whose layout types a printable ASCII punctuation mark (e.g. ',' on French AZERTY's
            // physical M position) belongs to that symbol chord rather than the letter chord.
            return !IsAsciiNonLetterSymbol(e.KeySymbol);
        }

        // On non-Latin layouts (e.g. X11 Cyrillic or Hangul IME backends), Key can arrive outside
        // Key.A..Key.Z (such as Key.None). Fall back to PhysicalKey only when neither KeySymbol
        // nor the active layout's resolved symbol (needed on Windows where Ctrl clears KeySymbol)
        // is printable ASCII or a Latin letter (so Dvorak/AZERTY Ctrl+, and BÉPO Ctrl+é never misfire).
        if (e.Key is >= Key.A and <= Key.Z || e.PhysicalKey != PhysicalKey.A + (Key - Key.A))
        {
            return false;
        }

        var resolved = ResolveTypedSymbol(e, resolveLayoutSymbol);
        return !IsAsciiOrLatinSymbol(e.KeySymbol) && !IsAsciiOrLatinSymbol(resolved);
    }

    public bool Equals(ShortcutChord? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return _kind == other._kind
            && Key == other.Key
            && Modifiers == other.Modifiers
            && _characters.AsSpan().SequenceEqual(other._characters);
    }

    public override bool Equals(object? obj) => Equals(obj as ShortcutChord);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(_kind);
        hash.Add(Key);
        hash.Add(Modifiers);
        foreach (var ch in _characters)
        {
            hash.Add(ch, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    public static bool operator ==(ShortcutChord? left, ShortcutChord? right) => Equals(left, right);
    public static bool operator !=(ShortcutChord? left, ShortcutChord? right) => !Equals(left, right);

    private static string? ResolveTypedSymbol(
        KeyEventArgs e,
        Func<Key, KeyModifiers, string?>? resolveLayoutSymbol)
    {
        if (IsPrintableSymbol(e.KeySymbol))
        {
            return e.KeySymbol;
        }

        var resolver = resolveLayoutSymbol ?? (OperatingSystem.IsWindows() ? ResolveWindowsLayoutSymbol : null);
        if (resolver is not null)
        {
            var resolved = resolver(e.Key, e.KeyModifiers & KeyModifiers.Shift);
            if (IsPrintableSymbol(resolved))
            {
                return resolved;
            }
        }

        return InvariantKeypadSymbol(e.Key);
    }

    private static bool IsPrintableSymbol(string? symbol) =>
        !string.IsNullOrEmpty(symbol) &&
        !char.IsControl(symbol[0]) &&
        !char.IsWhiteSpace(symbol[0]);

    private static bool IsPrintableAscii(string? symbol) =>
        symbol is [var ch] &&
        ch is > ' ' and < '\u007f';

    private static bool IsAsciiOrLatinSymbol(string? symbol) =>
        symbol is [var ch] &&
        ((ch is > ' ' and < '\u007f') ||
         (ch is >= '\u00c0' and <= '\u024f' && ch != '\u00d7' && ch != '\u00f7') ||
         (ch is >= '\u1e00' and <= '\u1eff'));

    private static bool IsAsciiNonLetterSymbol(string? symbol) =>
        IsPrintableAscii(symbol) &&
        !char.IsAsciiLetter(symbol![0]);

    private static string? InvariantKeypadSymbol(Key key) => key switch
    {
        Key.Divide => "/",
        Key.Add => "+",
        Key.Subtract => "-",
        Key.Multiply => "*",
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
        _ => null,
    };

    /// <summary>
    /// On Windows, Avalonia's Win32 backend passes <c>VK_CONTROL</c> in the keyboard state when
    /// translating <c>WM_KEYDOWN</c>, so Ctrl symbol chords arrive with empty <see cref="KeyEventArgs.KeySymbol"/>.
    /// Queries the active keyboard layout with <c>VK_CONTROL</c> cleared and <c>0x04</c>
    /// (<c>TOUNICODE_DO_NOT_CHANGE_STATE</c>) so dead-key state remains untouched.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static string? ResolveWindowsLayoutSymbol(Key key, KeyModifiers shiftOnly)
    {
        var vk = VirtualKeyFromAvaloniaKey(key);
        if (vk == 0)
        {
            return null;
        }

        try
        {
            var layout = GetKeyboardLayout(0);
            var scanCode = MapVirtualKeyExW(vk, 0, layout);
            var state = new byte[256];
            if (shiftOnly.HasFlag(KeyModifiers.Shift))
            {
                state[0x10] = 0x80; // VK_SHIFT
            }

            var buffer = new char[4];
            var written = ToUnicodeEx(vk, scanCode, state, buffer, buffer.Length, 0x04, layout);
            return written == 1 && !char.IsControl(buffer[0]) && !char.IsWhiteSpace(buffer[0])
                ? buffer[0].ToString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    internal static uint VirtualKeyFromAvaloniaKey(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => (uint)('0' + (key - Key.D0)),
        >= Key.A and <= Key.Z => (uint)('A' + (key - Key.A)),
        >= Key.NumPad0 and <= Key.NumPad9 => (uint)(0x60 + (key - Key.NumPad0)),
        Key.Multiply => 0x6A,    // VK_MULTIPLY
        Key.Add => 0x6B,         // VK_ADD
        Key.Subtract => 0x6D,    // VK_SUBTRACT
        Key.Decimal => 0x6E,     // VK_DECIMAL
        Key.Divide => 0x6F,      // VK_DIVIDE
        Key.Oem1 => 0xBA,        // VK_OEM_1 (;: on US)
        Key.OemPlus => 0xBB,     // VK_OEM_PLUS
        Key.OemComma => 0xBC,    // VK_OEM_COMMA
        Key.OemMinus => 0xBD,    // VK_OEM_MINUS
        Key.OemPeriod => 0xBE,   // VK_OEM_PERIOD
        Key.Oem2 => 0xBF,        // VK_OEM_2 (/? on US, Key.OemQuestion)
        Key.Oem3 => 0xC0,        // VK_OEM_3 (`~ on US, Key.OemTilde)
        Key.Oem4 => 0xDB,        // VK_OEM_4 ([{ on US)
        Key.Oem5 => 0xDC,        // VK_OEM_5 (\| on US)
        Key.Oem6 => 0xDD,        // VK_OEM_6 (]} on US)
        Key.Oem7 => 0xDE,        // VK_OEM_7 ('" on US)
        Key.Oem8 => 0xDF,        // VK_OEM_8
        Key.Oem102 => 0xE2,      // VK_OEM_102 (<> on ISO)
        _ => 0,
    };

    [DllImport("user32.dll")]
    private static extern nint GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyExW(uint uCode, uint uMapType, nint dwhkl);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(
        uint wVirtKey,
        uint wScanCode,
        byte[] lpKeyState,
        [Out] char[] pwszBuff,
        int cchBuff,
        uint wFlags,
        nint dwhkl);
}
