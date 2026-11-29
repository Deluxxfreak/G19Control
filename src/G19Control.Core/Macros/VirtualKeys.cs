using G19Control.Localization;
using System.Globalization;

namespace G19Control.Core.Macros;

/// <summary>A key with the modifiers that are held while it is pressed.</summary>
public readonly record struct KeyChord(
    ushort VirtualKey,
    bool Ctrl,
    bool Shift,
    bool Alt,
    bool Win)
{
    public bool HasModifiers => Ctrl || Shift || Alt || Win;
}

/// <summary>
/// Parses and describes key combinations such as <c>Ctrl+Alt+F5</c>. Virtual-key codes are
/// layout independent; character keys refer to the key position (so "Y" is the key labelled Y
/// on a German keyboard, which produces a "z").
/// </summary>
public static class VirtualKeys
{
    private static readonly Dictionary<string, ushort> Names = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<ushort, string> Canonical = [];

    static VirtualKeys()
    {
        for (var c = 'A'; c <= 'Z'; c++)
            Register(c.ToString(), (ushort)c);

        for (var c = '0'; c <= '9'; c++)
            Register(c.ToString(), (ushort)c);

        for (var i = 1; i <= 24; i++)
            Register($"F{i}", (ushort)(0x70 + i - 1));

        for (var i = 0; i <= 9; i++)
            Register($"Num{i}", (ushort)(0x60 + i));

        // Aliases in German and English, because the UI is German.
        Add("Backspace", 0x08, Translator.T("Rücktaste"), "Back");
        Add("Tab", 0x09);
        Add("Enter", 0x0D, "Return", "Eingabe");
        Add("Shift", 0x10, "Umschalt");
        Add("Ctrl", 0x11, "Control", "Strg", "Steuerung");
        Add("Alt", 0x12);
        Add("Pause", 0x13);
        Add("CapsLock", 0x14, "Feststell");
        Add("Esc", 0x1B, "Escape");
        Add("Space", 0x20, Translator.T("Leertaste"), Translator.T("Leer"));
        Add("PageUp", 0x21, "BildAuf", "PgUp");
        Add("PageDown", 0x22, "BildAb", "PgDn");
        Add("End", 0x23, "Ende");
        Add("Home", 0x24, "Pos1");
        Add("Left", 0x25, "Links");
        Add("Up", 0x26, "Oben", "Hoch");
        Add("Right", 0x27, "Rechts");
        Add("Down", 0x28, "Unten", "Runter");
        Add("Print", 0x2C, "PrintScreen", "Druck");
        Add("Insert", 0x2D, "Einfg");
        Add("Delete", 0x2E, "Entf", "Del");
        Add("LWin", 0x5B, "Win", "Windows", "Super", "Meta");
        Add("RWin", 0x5C);
        Add("Menu", 0x5D, "Apps", "Kontext");
        Add("NumMultiply", 0x6A, "Num*");
        Add("NumAdd", 0x6B, "Num+");
        Add("NumSubtract", 0x6D, "Num-");
        Add("NumDecimal", 0x6E, "Num,");
        Add("NumDivide", 0x6F, "Num/");
        Add("NumLock", 0x90);
        Add("ScrollLock", 0x91, "Rollen");
        Add("Semicolon", 0xBA, ";");
        Add("Plus", 0xBB, "=");
        Add("Comma", 0xBC, ",");
        Add("Minus", 0xBD, "-");
        Add("Period", 0xBE, ".");
        Add("Slash", 0xBF, "/");
        Add("Grave", 0xC0, "`");
        Add("BracketLeft", 0xDB, "[");
        Add("Backslash", 0xDC, "\\");
        Add("BracketRight", 0xDD, "]");
        Add("Quote", 0xDE, "'");
        Add("MediaNext", 0xB0, "NextTrack");
        Add("MediaPrev", 0xB1, "PrevTrack");
        Add("MediaStop", 0xB2);
        Add("MediaPlay", 0xB3, "PlayPause", "MediaPlayPause");
        Add("VolumeMute", 0xAD, "Mute", "Stumm");
        Add("VolumeDown", 0xAE, "Leiser");
        Add("VolumeUp", 0xAF, "Lauter");
        Add("BrowserBack", 0xA6);
        Add("BrowserForward", 0xA7);
        Add("BrowserRefresh", 0xA8);
    }

    private static void Register(string name, ushort vk)
    {
        Names[name] = vk;
        Canonical.TryAdd(vk, name);
    }

    private static void Add(string name, ushort vk, params string[] aliases)
    {
        Names[name] = vk;

        foreach (var alias in aliases)
            Names[alias] = vk;

        Canonical.TryAdd(vk, name);
    }

    /// <summary>Parses "Ctrl+Alt+F5", "A" or "Shift+Left".</summary>
    public static bool TryParse(string? text, out KeyChord chord, out string? error)
    {
        chord = default;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = Translator.T("keine Taste angegeben");
            return false;
        }

        var ctrl = false;
        var shift = false;
        var alt = false;
        var win = false;
        ushort? key = null;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = Translator.T("keine Taste angegeben");
            return false;
        }

        foreach (var part in parts)
        {
            if (TryModifier(part, ref ctrl, ref shift, ref alt, ref win))
                continue;

            if (key is not null)
            {
                error = Translator.TFormat($"mehr als eine Taste („{part}“)");
                return false;
            }

            if (!Names.TryGetValue(part, out var vk))
            {
                error = Translator.TFormat($"unbekannte Taste „{part}“");
                return false;
            }

            key = vk;
        }

        if (key is not { } value)
        {
            error = Translator.T("nur Modifikatoren, keine Taste");
            return false;
        }

        chord = new KeyChord(value, ctrl, shift, alt, win);
        return true;
    }

    private static bool TryModifier(string part, ref bool ctrl, ref bool shift, ref bool alt, ref bool win)
    {
        switch (part.ToLowerInvariant())
        {
            case "ctrl" or "control" or "strg" or "steuerung":
                ctrl = true;
                return true;
            case "shift" or "umschalt":
                shift = true;
                return true;
            case "alt":
                alt = true;
                return true;
            case "win" or "windows" or "super" or "meta":
                win = true;
                return true;
            default:
                return false;
        }
    }

    /// <summary>True when the text is nothing but modifiers ("Ctrl", "Ctrl+Shift").</summary>
    public static bool IsModifier(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var ctrl = false;
        var shift = false;
        var alt = false;
        var win = false;

        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryModifier(part, ref ctrl, ref shift, ref alt, ref win))
                return false;
        }

        return true;
    }

    /// <summary>Canonical name of a virtual-key code, used for the recorder.</summary>
    public static string NameOf(ushort virtualKey) =>
        Canonical.TryGetValue(virtualKey, out var name)
            ? name
            : "VK" + virtualKey.ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>Builds the text form of a chord, e.g. "Ctrl+Shift+F5".</summary>
    public static string Describe(KeyChord chord)
    {
        var parts = new List<string>(5);

        if (chord.Ctrl) parts.Add("Ctrl");
        if (chord.Shift) parts.Add("Shift");
        if (chord.Alt) parts.Add("Alt");
        if (chord.Win) parts.Add("Win");

        parts.Add(NameOf(chord.VirtualKey));
        return string.Join("+", parts);
    }

    /// <summary>True for the modifier keys themselves (left/right Ctrl, Shift, Alt, Win).</summary>
    public static bool IsModifierKey(ushort virtualKey) => virtualKey is
        0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    /// <summary>Virtual-key code of a single character (letters, digits, common punctuation).</summary>
    public static ushort? FromCharacter(char c) => Names.TryGetValue(c.ToString(), out var vk) ? vk : null;
}
