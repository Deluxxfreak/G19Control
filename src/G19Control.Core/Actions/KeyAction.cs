using G19Control.Localization;
using G19Control.Core.Macros;

namespace G19Control.Core.Actions;

public enum KeyActionKind
{
    None,
    Macro,
    Keys,
    Profile,
    Launch,
    Layer,
    Page,
}

/// <summary>
/// What a G-key does. Stored as a short text in <see cref="Profiles.Profile.Actions"/>, so the JSON
/// stays readable and hand-editable:
/// <c>macro:K1</c>, <c>key:Ctrl+Alt+F5</c>, <c>profile:next</c>, <c>profile:3</c>,
/// <c>app:"C:\Tools\tool.exe" arg</c>, empty = nothing.
/// </summary>
public sealed class KeyAction
{
    public KeyActionKind Kind { get; private init; }

    /// <summary>Macro id, key combination, profile number/next/prev or program path.</summary>
    public string Value { get; private init; } = string.Empty;

    /// <summary>Command line arguments, only used by <see cref="KeyActionKind.Launch"/>.</summary>
    public string? Arguments { get; private init; }

    public static KeyAction None => new() { Kind = KeyActionKind.None };

    public static KeyAction Macro(string macroId) => new() { Kind = KeyActionKind.Macro, Value = macroId };

    public static KeyAction Keys(string chord) => new() { Kind = KeyActionKind.Keys, Value = chord };

    public static KeyAction Profile(string target) => new() { Kind = KeyActionKind.Profile, Value = target };

    public static KeyAction Launch(string target, string? arguments = null) => new()
    {
        Kind = KeyActionKind.Launch,
        Value = target,
        Arguments = arguments,
    };

    /// <summary>Shows, hides or toggles a layer of the current LCD layout: <c>toggle:Name</c>.</summary>
    public static KeyAction Layer(string target) => new() { Kind = KeyActionKind.Layer, Value = target };

    /// <summary>Switches the LCD page: <c>next</c>, <c>prev</c> or a 1-based number.</summary>
    public static KeyAction Page(string target) => new() { Kind = KeyActionKind.Page, Value = target };

    /// <summary>Parses the stored text; unknown text becomes <see cref="KeyActionKind.None"/>.</summary>
    public static KeyAction Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return None;

        var trimmed = text.Trim();
        var separator = trimmed.IndexOf(':');
        if (separator <= 0)
            return None;

        var prefix = trimmed[..separator].Trim().ToLowerInvariant();
        var value = trimmed[(separator + 1)..].Trim();

        if (value.Length == 0)
            return None;

        return prefix switch
        {
            "macro" => Macro(value),
            "key" or "keys" => Keys(value),
            "profile" => Profile(value),
            "app" or "launch" => ParseLaunch(value),
            "layer" => Layer(value),
            "page" => Page(value),
            _ => None,
        };
    }

    private static KeyAction ParseLaunch(string value)
    {
        // Optional quotes around the path so arguments can contain spaces as well.
        if (value.StartsWith('"'))
        {
            var end = value.IndexOf('"', 1);
            if (end > 0)
            {
                var path = value[1..end];
                var arguments = value[(end + 1)..].Trim();
                return Launch(path, arguments.Length == 0 ? null : arguments);
            }
        }

        var space = value.IndexOf(' ');
        return space < 0
            ? Launch(value)
            : Launch(value[..space], value[(space + 1)..].Trim());
    }

    /// <summary>Text form for <see cref="Profiles.Profile.Actions"/>.</summary>
    public override string ToString() => Kind switch
    {
        KeyActionKind.Macro => "macro:" + Value,
        KeyActionKind.Keys => "key:" + Value,
        KeyActionKind.Profile => "profile:" + Value,
        KeyActionKind.Launch => string.IsNullOrWhiteSpace(Arguments)
            ? "app:" + Quote(Value)
            : "app:" + Quote(Value) + " " + Arguments,
        KeyActionKind.Layer => "layer:" + Value,
        KeyActionKind.Page => "page:" + Value,
        _ => string.Empty,
    };

    private static string Quote(string path) => path.Contains(' ') ? $"\"{path}\"" : path;

    public string Describe() => Kind switch
    {
        KeyActionKind.Macro => Translator.TFormat($"Makro {Value}"),
        KeyActionKind.Keys => Translator.TFormat($"Tasten {Value}"),
        KeyActionKind.Profile => Value.ToLowerInvariant() switch
        {
            "next" => Translator.T("Profil vor"),
            "prev" or "previous" => Translator.T("Profil zurück"),
            _ => Translator.TFormat($"Profil {Value}"),
        },
        KeyActionKind.Launch => Translator.T("Start ") + Path.GetFileName(Value),
        KeyActionKind.Layer => Value.Split(':', 2) switch
        {
            ["show", var name] => Translator.TFormat($"Ebene zeigen: {name}"),
            ["hide", var name] => Translator.TFormat($"Ebene verstecken: {name}"),
            [_, var name] => Translator.TFormat($"Ebene umschalten: {name}"),
            _ => Translator.TFormat($"Ebene: {Value}"),
        },
        KeyActionKind.Page => Value.ToLowerInvariant() switch
        {
            "next" => Translator.T("Seite vor"),
            "prev" or "previous" => Translator.T("Seite zurück"),
            _ => $"Seite {Value}",
        },
        _ => "–",
    };

    /// <summary>True when the action can be executed; used to grey out the list in the UI.</summary>
    public bool IsValid => Kind switch
    {
        KeyActionKind.Macro => Value.Length > 0,
        KeyActionKind.Keys => VirtualKeys.TryParse(Value, out _, out _),
        KeyActionKind.Profile => Value.Length > 0,
        KeyActionKind.Launch => Value.Length > 0,
        KeyActionKind.Layer => Value.Contains(':') && Value.Length > Value.IndexOf(':') + 1,
        KeyActionKind.Page => Value.Length > 0,
        _ => false,
    };
}
