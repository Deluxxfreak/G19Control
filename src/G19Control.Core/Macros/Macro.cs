using G19Control.Localization;
namespace G19Control.Core.Macros;

/// <summary>What a single macro step does.</summary>
public enum MacroStepType
{
    /// <summary>Press and release a key combination, e.g. "Ctrl+Alt+F5".</summary>
    Key,

    /// <summary>Move the mouse pointer to absolute screen coordinates.</summary>
    MouseMove,

    /// <summary>Click (press and release) a mouse button at the current position.</summary>
    MouseButton,

    /// <summary>Turn the mouse wheel; positive values scroll up.</summary>
    MouseWheel,

    /// <summary>Do nothing for a while.</summary>
    Delay,

    /// <summary>Start a program or open a document.</summary>
    Launch,

    /// <summary>Wait until a window title (or process name) appears.</summary>
    WaitWindow,

    /// <summary>Wait until a screen region shows a colour (or no longer shows it).</summary>
    WaitColor,

    /// <summary>Branch: check a colour once and run either the Then or the Else steps.</summary>
    IfColor,

    /// <summary>No effect, only a note for the human reader.</summary>
    Comment,

    /// <summary>Press and hold a key combination; the release is a separate step.</summary>
    KeyDown,

    /// <summary>Release a key combination; normally paired with a preceding <see cref="KeyDown"/>.</summary>
    KeyUp,

    /// <summary>Press and hold a mouse button; the release is a separate step.</summary>
    MouseButtonDown,

    /// <summary>Release a mouse button; normally paired with a preceding <see cref="MouseButtonDown"/>.</summary>
    MouseButtonUp,
}

/// <summary>Mouse buttons a step can click.</summary>
public enum MouseButtonKind
{
    Left,
    Right,
    Middle,
}

/// <summary>How often the steps of one macro run before a follow-up macro (if any) starts.</summary>
public enum MacroRepeatMode
{
    /// <summary>Run the steps exactly once.</summary>
    Once = 0,

    /// <summary>Run the steps <see cref="Macro.RepeatCount"/> times.</summary>
    Times = 1,

    /// <summary>Run the steps until the user stops the macro.</summary>
    Unlimited = 2,
}

/// <summary>Repeat setting of one G-key binding. "UseMacro" keeps the macro's own setting.</summary>
public enum MacroRepeatOverride
{
    UseMacro = 0,
    Once = 1,
    Times = 2,
    Unlimited = 3,
}

/// <summary>Limits shared by the editor and the playback engine.</summary>
public static class MacroPlaybackRules
{
    public const int MinRepeatCount = 1;
    public const int MaxRepeatCount = 1000;
    public const int MaxChainLinks = 128;

    public static int NormalizeRepeatCount(int count) =>
        Math.Clamp(count, MinRepeatCount, MaxRepeatCount);

    public static MacroRepeatMode Mode(MacroRepeatOverride repeat) => repeat switch
    {
        MacroRepeatOverride.Once => MacroRepeatMode.Once,
        MacroRepeatOverride.Times => MacroRepeatMode.Times,
        MacroRepeatOverride.Unlimited => MacroRepeatMode.Unlimited,
        _ => MacroRepeatMode.Once,
    };
}

/// <summary>Trigger-time settings, e.g. the repeat override of a G-key binding.</summary>
public sealed class MacroTriggerOptions
{
    public MacroRepeatOverride RepeatMode { get; set; } = MacroRepeatOverride.UseMacro;

    public int RepeatCount { get; set; } = MacroPlaybackRules.MinRepeatCount;

    public void Normalize()
    {
        if (!Enum.IsDefined(RepeatMode))
            RepeatMode = MacroRepeatOverride.UseMacro;

        RepeatCount = MacroPlaybackRules.NormalizeRepeatCount(RepeatCount);
    }
}

/// <summary>
/// One step of a macro. All types share this class so the JSON stays readable and an unknown
/// field never breaks loading; only the fields that belong to <see cref="Type"/> are used.
/// </summary>
public sealed class MacroStep
{
    public MacroStepType Type { get; set; } = MacroStepType.Delay;

    /// <summary>Key combination such as "Ctrl+Alt+F5", "A" or "Enter".</summary>
    public string? Keys { get; set; }

    /// <summary>
    /// How long a combined <see cref="MacroStepType.Key"/> step is held (0 = as short as possible).
    /// For split events, insert a <see cref="MacroStepType.Delay"/> between Down and Up instead.
    /// </summary>
    public int HoldMs { get; set; }

    /// <summary>Screen position for mouse moves; upper left corner for colour regions.</summary>
    public int X { get; set; }

    public int Y { get; set; }

    /// <summary>Size of the colour region; 0 means a single pixel.</summary>
    public int Width { get; set; }

    public int Height { get; set; }

    /// <summary>Colour to look for, "RRGGBB".</summary>
    public string? Color { get; set; }

    /// <summary>Allowed difference per colour channel (0-255).</summary>
    public int Tolerance { get; set; } = 10;

    /// <summary>Give up after this many milliseconds (0 = wait forever).</summary>
    public int TimeoutMs { get; set; } = 5000;

    /// <summary>Waiting time for <see cref="MacroStepType.Delay"/> in milliseconds.</summary>
    public int DelayMs { get; set; } = 250;

    /// <summary>Wait until the colour is gone instead of until it appears.</summary>
    public bool Inverted { get; set; }

    /// <summary>Wheel movement in units of 120 (one notch).</summary>
    public int WheelDelta { get; set; } = 120;

    public MouseButtonKind Button { get; set; } = MouseButtonKind.Left;

    /// <summary>Program to start or document to open (<see cref="MacroStepType.Launch"/>).</summary>
    public string? Target { get; set; }

    /// <summary>Command line arguments for <see cref="Target"/>.</summary>
    public string? Arguments { get; set; }

    /// <summary>Window title or process name to wait for.</summary>
    public string? Match { get; set; }

    /// <summary>Steps to run when the colour check succeeds.</summary>
    public List<MacroStep> Then { get; set; } = [];

    /// <summary>Steps to run when the colour check fails.</summary>
    public List<MacroStep> Else { get; set; } = [];

    public MacroStep Clone() => new()
    {
        Type = Type,
        Keys = Keys,
        HoldMs = HoldMs,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        Color = Color,
        Tolerance = Tolerance,
        TimeoutMs = TimeoutMs,
        DelayMs = DelayMs,
        Inverted = Inverted,
        WheelDelta = WheelDelta,
        Button = Button,
        Target = Target,
        Arguments = Arguments,
        Match = Match,
        Then = Then.Select(s => s.Clone()).ToList(),
        Else = Else.Select(s => s.Clone()).ToList(),
    };

    /// <summary>One line of text for the step list in the editor.</summary>
    public string Describe()
    {
        var region = Width <= 1 && Height <= 1
            ? $"{X},{Y}"
            : $"{X},{Y} {Math.Max(1, Width)}×{Math.Max(1, Height)}";

        return Type switch
        {
            MacroStepType.Key => string.IsNullOrWhiteSpace(Keys)
                ? Translator.T("Taste: –")
                : Translator.TFormat($"Taste: {Keys}") + (HoldMs > 0 ? Translator.TFormat($" ({HoldMs} ms halten)") : ""),
            MacroStepType.KeyDown => string.IsNullOrWhiteSpace(Keys) ? Translator.T("Taste ↓: –") : Translator.TFormat($"Taste ↓: {Keys}"),
            MacroStepType.KeyUp => string.IsNullOrWhiteSpace(Keys) ? Translator.T("Taste ↑: –") : Translator.TFormat($"Taste ↑: {Keys}"),
            MacroStepType.MouseMove => Translator.TFormat($"Maus → {X},{Y}"),
            MacroStepType.MouseButton => Translator.TFormat($"Klick {ButtonName(Button)}"),
            MacroStepType.MouseButtonDown => Translator.TFormat($"Maus ↓ {ButtonName(Button)}"),
            MacroStepType.MouseButtonUp => Translator.TFormat($"Maus ↑ {ButtonName(Button)}"),
            MacroStepType.MouseWheel => Translator.TFormat($"Rad {(WheelDelta >= 0 ? "+" : "")}{WheelDelta}"),
            MacroStepType.Delay => Translator.TFormat($"Pause {DelayMs} ms"),
            MacroStepType.Launch => Translator.TFormat($"Start: {Target}") + (string.IsNullOrWhiteSpace(Arguments) ? "" : " " + Arguments),
            MacroStepType.WaitWindow => Translator.TFormat($"Warte Fenster: {Match} (max. {TimeoutText(TimeoutMs)})"),
            MacroStepType.WaitColor =>
                Translator.TFormat($"Warte {(Inverted ? "bis weg" : "auf")} #{Color ?? "------"} ±{Tolerance} in {region}")
                + Translator.TFormat($" (max. {TimeoutText(TimeoutMs)})"),
            MacroStepType.IfColor =>
                Translator.TFormat($"Wenn #{Color ?? "------"} ±{Tolerance} in {region}: {Then.Count} / sonst {Else.Count}"),
            MacroStepType.Comment => Translator.T("Notiz: ") + (Keys ?? ""),
            _ => Type.ToString(),
        };
    }

    private static string ButtonName(MouseButtonKind button) => button switch
    {
        MouseButtonKind.Right => Translator.T("rechts"),
        MouseButtonKind.Middle => Translator.T("Mitte"),
        _ => Translator.T("links"),
    };

    private static string TimeoutText(int timeoutMs) => timeoutMs <= 0 ? "∞" : $"{timeoutMs} ms";
}

/// <summary>One recorded or hand-built macro.</summary>
public sealed class Macro
{
    public string Id { get; set; } = "K1";

    public string Name { get; set; } = Translator.T("Makro");

    /// <summary>Optional global shortcut that starts the macro, e.g. "Ctrl+Alt+1".</summary>
    public string? Hotkey { get; set; }

    /// <summary>
    /// When true, triggering a running macro again stops it. When false, the second trigger
    /// cancels the current run and starts the macro from the beginning.
    /// </summary>
    public bool Toggle { get; set; } = true;

    /// <summary>How often the steps run before the follow-up macro starts.</summary>
    public MacroRepeatMode RepeatMode { get; set; } = MacroRepeatMode.Once;

    /// <summary>Number of runs when <see cref="RepeatMode"/> is <see cref="MacroRepeatMode.Times"/>.</summary>
    public int RepeatCount { get; set; } = MacroPlaybackRules.MinRepeatCount;

    /// <summary>Id of a macro that starts automatically after this one finished.</summary>
    public string? NextMacroId { get; set; }

    /// <summary>Allows a repeating chain even when a cycle was detected.</summary>
    public bool IgnoreCycleWarning { get; set; }

    public List<MacroStep> Steps { get; set; } = [];

    public Macro Clone() => new()
    {
        Id = Id,
        Name = Name,
        Hotkey = Hotkey,
        Toggle = Toggle,
        RepeatMode = RepeatMode,
        RepeatCount = RepeatCount,
        NextMacroId = NextMacroId,
        IgnoreCycleWarning = IgnoreCycleWarning,
        Steps = Steps.Select(s => s.Clone()).ToList(),
    };

    /// <summary>All steps including both branches, in display order.</summary>
    public IEnumerable<MacroStep> AllSteps()
    {
        foreach (var step in Steps)
        {
            yield return step;

            foreach (var nested in step.Then.Concat(step.Else))
                yield return nested;
        }
    }
}

/// <summary>Root of <c>%APPDATA%\G19Control\macros.json</c>.</summary>
public sealed class MacroLibrary
{
    public int Version { get; set; } = 1;

    public List<Macro> Macros { get; set; } = [];

    public Macro? Find(string? id) => id is null ? null : Macros.FirstOrDefault(m => m.Id == id);

    /// <summary>Snapshot for playback so editor changes cannot alter a running macro.</summary>
    public MacroLibrary Clone() => new()
    {
        Version = Version,
        Macros = Macros.Select(m => m.Clone()).ToList(),
    };

    public Macro Add(string? name = null)
    {
        var macro = new Macro
        {
            Id = NextId(),
            Name = string.IsNullOrWhiteSpace(name) ? Translator.TFormat($"Makro {Macros.Count + 1}") : name.Trim(),
        };

        Macros.Add(macro);
        return macro;
    }

    public bool Remove(string? id)
    {
        var macro = Find(id);
        return macro is not null && Macros.Remove(macro);
    }

    /// <summary>Next free id, one number above the highest existing suffix ("K3" → "K4").</summary>
    public string NextId()
    {
        var highest = 0;

        foreach (var macro in Macros)
        {
            if (macro.Id.Length > 1 && int.TryParse(macro.Id[1..], out var number))
                highest = Math.Max(highest, number);
        }

        return "K" + (highest + 1);
    }

    /// <summary>
    /// Follows <see cref="Macro.NextMacroId"/> until a macro repeats. The returned list contains
    /// the cycle without repeating its first entry.
    /// </summary>
    public bool TryFindCycle(Macro start, out List<Macro> cycle)
    {
        cycle = [];
        var order = new List<Macro>();
        var positions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Macro? current = start;

        while (current is not null)
        {
            if (positions.TryGetValue(current.Id, out var first))
            {
                cycle = order.Skip(first).ToList();
                return cycle.Count > 0;
            }

            positions[current.Id] = order.Count;
            order.Add(current);
            current = string.IsNullOrWhiteSpace(current.NextMacroId)
                ? null
                : Find(current.NextMacroId);
        }

        return false;
    }

    /// <summary>Repairs a loaded file: unique ids, names, non-null lists.</summary>
    public void Normalize()
    {
        Macros = (Macros ?? []).Where(m => m is not null).ToList();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var macro in Macros)
        {
            if (string.IsNullOrWhiteSpace(macro.Id) || !seen.Add(macro.Id))
            {
                macro.Id = NextId();
                seen.Add(macro.Id);
            }

            if (string.IsNullOrWhiteSpace(macro.Name))
                macro.Name = macro.Id;

            if (!Enum.IsDefined(macro.RepeatMode))
                macro.RepeatMode = MacroRepeatMode.Once;

            macro.RepeatCount = MacroPlaybackRules.NormalizeRepeatCount(macro.RepeatCount);
            macro.NextMacroId = string.IsNullOrWhiteSpace(macro.NextMacroId)
                ? null
                : macro.NextMacroId.Trim();

            macro.Steps ??= [];
            NormalizeSteps(macro.Steps);
        }
    }

    private static void NormalizeSteps(List<MacroStep> steps)
    {
        steps.RemoveAll(s => s is null);

        foreach (var step in steps)
        {
            step.Then ??= [];
            step.Else ??= [];
            NormalizeSteps(step.Then);
            NormalizeSteps(step.Else);
        }
    }
}
