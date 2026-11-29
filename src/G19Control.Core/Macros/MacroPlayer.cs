using G19Control.Localization;
using System.Diagnostics;

namespace G19Control.Core.Macros;

/// <summary>Raised when a step cannot be executed, e.g. a colour never appeared.</summary>
public sealed class MacroPlaybackException(string message) : Exception(message);

/// <summary>
/// Runs a macro step by step on a background thread. Timeouts, colours and branches are
/// evaluated live; every step is reported so the editor can highlight it.
/// One trigger can run several repeats and a chain of follow-up macros.
/// </summary>
public sealed class MacroPlayer : IDisposable
{
    private const int RestartWaitMs = 5000;

    private readonly object _gate = new();
    private CancellationTokenSource? _cancellation;
    private Task? _runner;
    private Macro? _activeMacro;

    // Inputs pressed by this player. They are released in the finally block so a stopped macro
    // can never leave a key or mouse button stuck in the target application.
    private readonly List<ushort> _heldKeys = [];
    private readonly List<MouseButtonKind> _heldButtons = [];

    /// <summary>Raised (on the playback thread) for every step before it runs.</summary>
    public event Action<MacroStep>? StepStarted;

    /// <summary>Raised (on the playback thread) when a run ends; the exception is null on success.</summary>
    public event Action<Exception?>? Finished;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
                return _cancellation is not null;
        }
    }

    /// <summary>
    /// Starts a self-contained macro with a one-entry library. Kept for the probe and simple
    /// callers; the app uses <see cref="Trigger"/> so G-key options and chains are honoured.
    /// </summary>
    public bool Start(Macro macro)
    {
        var library = new MacroLibrary();
        library.Macros.Add(macro);
        return Trigger(macro, library, out _, new MacroTriggerOptions());
    }

    /// <summary>
    /// Handles a trigger from a G-key, hotkey or editor. A second trigger of the same macro stops it
    /// when <see cref="Macro.Toggle"/> is set; otherwise the run is restarted from the beginning.
    /// </summary>
    /// <param name="message">Short German status text for the caller.</param>
    /// <returns>False when the macro was rejected (e.g. an unignored chain cycle).</returns>
    public bool Trigger(
        Macro macro,
        MacroLibrary library,
        out string? message,
        MacroTriggerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(macro);
        ArgumentNullException.ThrowIfNull(library);

        message = null;

        // Snapshot the configuration so saving in the editor cannot change a running macro.
        var runMacro = macro.Clone();
        var runLibrary = library.Clone();
        if (runLibrary.Find(runMacro.Id) is null)
            runLibrary.Macros.Add(runMacro);

        if (runLibrary.TryFindCycle(runMacro, out var cycle)
            && !cycle.Any(step => step.IgnoreCycleWarning))
        {
            message = Translator.T("Kreis in der Makrokette: ") + DescribeCycle(cycle)
                + Translator.T(". Kreiswarnung im Makro-Editor ignorieren, um die Kette zu erlauben.");
            return false;
        }

        var trigger = options ?? new MacroTriggerOptions();
        trigger.Normalize();

        while (true)
        {
            Task? previous;

            lock (_gate)
            {
                if (_cancellation is null)
                {
                    StartLocked(runMacro, runLibrary, trigger);
                    message = Translator.TFormat($"Makro „{runMacro.Name}“ läuft …");
                    return true;
                }

                var sameMacro = string.Equals(_activeMacro?.Id, runMacro.Id, StringComparison.OrdinalIgnoreCase);

                if (sameMacro && runMacro.Toggle)
                {
                    CancelLocked();
                    message = Translator.TFormat($"Makro „{runMacro.Name}“ gestoppt.");
                    return true;
                }

                // Toggle off, or a different macro: wait until the old run released its inputs.
                previous = _runner;
                CancelLocked();
            }

            try
            {
                if (previous is not null && !previous.Wait(TimeSpan.FromMilliseconds(RestartWaitMs)))
                {
                    message = Translator.T("Das alte Makro stoppt noch – bitte erneut auslösen.");
                    return false;
                }
            }
            catch (AggregateException)
            {
                // The old run already reported its failure through Finished; start the new one.
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
            CancelLocked();
    }

    private void StartLocked(Macro macro, MacroLibrary library, MacroTriggerOptions options)
    {
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _activeMacro = macro;
        var token = cancellation.Token;

        _runner = Task.Run(() => RunTriggered(macro, library, options, cancellation, token));
    }

    private void CancelLocked()
    {
        try
        {
            _cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // finished in the meantime
        }
    }

    private void RunTriggered(
        Macro macro,
        MacroLibrary library,
        MacroTriggerOptions options,
        CancellationTokenSource cancellation,
        CancellationToken token)
    {
        Exception? error = null;

        try
        {
            RunChain(macro, library, options, token);
        }
        catch (OperationCanceledException)
        {
            // stopped by the user, not an error
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            ReleaseHeldInputs();

            lock (_gate)
            {
                // A restart never overlaps, but never clear a newer run if it somehow does.
                if (ReferenceEquals(_cancellation, cancellation))
                {
                    _cancellation = null;
                    _runner = null;
                    _activeMacro = null;
                }

                cancellation.Dispose();
            }

            Finished?.Invoke(error);
        }
    }

    private void RunChain(Macro first, MacroLibrary library, MacroTriggerOptions options, CancellationToken token)
    {
        var current = first;
        var links = 0;

        while (current is not null)
        {
            token.ThrowIfCancellationRequested();

            var mode = options.RepeatMode == MacroRepeatOverride.UseMacro
                ? current.RepeatMode
                : MacroPlaybackRules.Mode(options.RepeatMode);
            var count = options.RepeatMode == MacroRepeatOverride.Times
                ? options.RepeatCount
                : current.RepeatCount;

            RunRepeats(current, mode, count, token);

            if (string.IsNullOrWhiteSpace(current.NextMacroId))
                break;

            // Cycles are allowed only when explicitly ignored. The cap keeps such a chain from
            // spinning forever without a way to stop it.
            if (links + 1 >= MacroPlaybackRules.MaxChainLinks)
                throw new MacroPlaybackException(
                    Translator.TFormat($"Makrokette nach {MacroPlaybackRules.MaxChainLinks} Gliedern gestoppt (Kreis?)."));

            links++;
            current = library.Find(current.NextMacroId)
                ?? throw new MacroPlaybackException(Translator.TFormat($"Folgemakro „{current.NextMacroId}“ existiert nicht mehr."));
        }
    }

    private void RunRepeats(Macro macro, MacroRepeatMode mode, int count, CancellationToken token)
    {
        if (mode == MacroRepeatMode.Unlimited)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                RunSteps(macro.Steps, token, depth: 0);
            }
        }

        var iterations = mode == MacroRepeatMode.Once
            ? 1
            : MacroPlaybackRules.NormalizeRepeatCount(count);

        for (var i = 0; i < iterations; i++)
        {
            token.ThrowIfCancellationRequested();
            RunSteps(macro.Steps, token, depth: 0);
        }
    }

    private static string DescribeCycle(IReadOnlyList<Macro> cycle)
    {
        if (cycle.Count == 0)
            return "–";

        return string.Join(" → ", cycle.Select(m => m.Name)) + " → " + cycle[0].Name;
    }

    private void RunSteps(List<MacroStep> steps, CancellationToken token, int depth)
    {
        if (depth > 16)
            throw new MacroPlaybackException(Translator.T("Zu viele verschachtelte Bedingungen."));

        foreach (var step in steps)
        {
            token.ThrowIfCancellationRequested();
            StepStarted?.Invoke(step);
            RunStep(step, token, depth);
        }
    }

    private void RunStep(MacroStep step, CancellationToken token, int depth)
    {
        switch (step.Type)
        {
            case MacroStepType.Delay:
                Wait(Math.Max(0, step.DelayMs), token);
                break;

            case MacroStepType.Key:
                {
                    var chord = ParseChord(step);
                    PressChord(chord);
                    Wait(Math.Max(0, step.HoldMs), token);
                    ReleaseChord(chord);
                    Wait(10, token);
                    break;
                }

            case MacroStepType.KeyDown:
                PressChord(ParseChord(step));
                Wait(5, token);
                break;

            case MacroStepType.KeyUp:
                ReleaseChord(ParseChord(step));
                Wait(5, token);
                break;

            case MacroStepType.MouseMove:
                InputSender.MoveTo(step.X, step.Y);
                Wait(8, token);
                break;

            case MacroStepType.MouseButton:
                PressButton(step.Button);
                Wait(25, token);
                ReleaseButton(step.Button);
                Wait(10, token);
                break;

            case MacroStepType.MouseButtonDown:
                PressButton(step.Button);
                Wait(5, token);
                break;

            case MacroStepType.MouseButtonUp:
                ReleaseButton(step.Button);
                Wait(5, token);
                break;

            case MacroStepType.MouseWheel:
                InputSender.Wheel(step.WheelDelta);
                Wait(15, token);
                break;

            case MacroStepType.Launch:
                Launch(step);
                break;

            case MacroStepType.WaitWindow:
                WaitForWindow(step, token);
                break;

            case MacroStepType.WaitColor:
                WaitForColor(step, token);
                break;

            case MacroStepType.IfColor:
                if (CheckColor(step))
                    RunSteps(step.Then, token, depth + 1);
                else
                    RunSteps(step.Else, token, depth + 1);
                break;

            case MacroStepType.Comment:
                break;

            default:
                throw new MacroPlaybackException(Translator.TFormat($"unbekannter Schritt {step.Type}"));
        }
    }

    private static KeyChord ParseChord(MacroStep step) =>
        VirtualKeys.TryParse(step.Keys, out var chord, out var error)
            ? chord
            : throw new MacroPlaybackException(error ?? Translator.T("ungültige Taste"));

    private static List<ushort> ModifierKeys(KeyChord chord)
    {
        var keys = new List<ushort>(4);

        if (chord.Ctrl) keys.Add(0x11);
        if (chord.Shift) keys.Add(0x10);
        if (chord.Alt) keys.Add(0x12);
        if (chord.Win) keys.Add(0x5B);

        return keys;
    }

    private void PressChord(KeyChord chord)
    {
        foreach (var modifier in ModifierKeys(chord))
        {
            InputSender.Key(modifier, down: true);
            RememberKey(modifier);
        }

        InputSender.Key(chord.VirtualKey, down: true);
        RememberKey(chord.VirtualKey);
    }

    private void ReleaseChord(KeyChord chord)
    {
        InputSender.Key(chord.VirtualKey, down: false);
        ForgetKey(chord.VirtualKey);

        var modifiers = ModifierKeys(chord);
        for (var i = modifiers.Count - 1; i >= 0; i--)
        {
            InputSender.Key(modifiers[i], down: false);
            ForgetKey(modifiers[i]);
        }
    }

    private void PressButton(MouseButtonKind button)
    {
        InputSender.Button(button, down: true);
        if (!_heldButtons.Contains(button))
            _heldButtons.Add(button);
    }

    private void ReleaseButton(MouseButtonKind button)
    {
        InputSender.Button(button, down: false);
        _heldButtons.Remove(button);
    }

    private void RememberKey(ushort virtualKey)
    {
        if (!_heldKeys.Contains(virtualKey))
            _heldKeys.Add(virtualKey);
    }

    private void ForgetKey(ushort virtualKey) => _heldKeys.Remove(virtualKey);

    /// <summary>Releases everything still held, also when the run was cancelled early.</summary>
    private void ReleaseHeldInputs()
    {
        for (var i = _heldButtons.Count - 1; i >= 0; i--)
            InputSender.Button(_heldButtons[i], down: false);
        _heldButtons.Clear();

        for (var i = _heldKeys.Count - 1; i >= 0; i--)
            InputSender.Key(_heldKeys[i], down: false);
        _heldKeys.Clear();
    }

    private static void Launch(MacroStep step)
    {
        if (!LaunchTarget.TryValidate(step.Target, out var program, out var targetError))
            throw new MacroPlaybackException(Translator.TFormat($"Start fehlgeschlagen: {targetError}"));

        var info = new ProcessStartInfo
        {
            FileName = program,
            UseShellExecute = true,
        };

        if (!string.IsNullOrWhiteSpace(step.Arguments))
            info.Arguments = step.Arguments;

        try
        {
            Process.Start(info)?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            throw new MacroPlaybackException(Translator.TFormat($"Start fehlgeschlagen: {ex.Message}"));
        }
    }

    private static void WaitForWindow(MacroStep step, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();

        while (!ScreenSampler.WindowExists(step.Match))
        {
            if (step.TimeoutMs > 0 && clock.ElapsedMilliseconds > step.TimeoutMs)
                throw new MacroPlaybackException(Translator.TFormat($"Fenster „{step.Match}“ nicht erschienen."));

            token.ThrowIfCancellationRequested();
            Wait(100, token);
        }
    }

    private static void WaitForColor(MacroStep step, CancellationToken token)
    {
        if (!Rgb8.TryParseHex(step.Color, out var target))
            throw new MacroPlaybackException(Translator.T("Farbe fehlt oder ist ungültig (RRGGBB)."));

        var clock = Stopwatch.StartNew();

        while (true)
        {
            var hit = ScreenSampler.MatchesColor(
                step.X, step.Y, step.Width, step.Height, target, step.Tolerance, out _);

            if (hit != step.Inverted)
                return;

            if (step.TimeoutMs > 0 && clock.ElapsedMilliseconds > step.TimeoutMs)
            {
                throw new MacroPlaybackException(
                    step.Inverted
                        ? Translator.TFormat($"Farbe {target} blieb sichtbar.")
                        : Translator.TFormat($"Farbe {target} nicht gefunden."));
            }

            token.ThrowIfCancellationRequested();
            Wait(60, token);
        }
    }

    private static bool CheckColor(MacroStep step)
    {
        if (!Rgb8.TryParseHex(step.Color, out var target))
            throw new MacroPlaybackException(Translator.T("Farbe fehlt oder ist ungültig (RRGGBB)."));

        var hit = ScreenSampler.MatchesColor(
            step.X, step.Y, step.Width, step.Height, target, step.Tolerance, out _);

        return hit != step.Inverted;
    }

    /// <summary>Sleeps with cancellation support and millisecond accuracy.</summary>
    private static void Wait(int milliseconds, CancellationToken token)
    {
        if (milliseconds <= 0)
        {
            token.ThrowIfCancellationRequested();
            return;
        }

        var clock = Stopwatch.StartNew();

        while (true)
        {
            token.ThrowIfCancellationRequested();

            var remaining = milliseconds - (int)clock.ElapsedMilliseconds;
            if (remaining <= 0)
                return;

            if (remaining > 20)
                token.WaitHandle.WaitOne(remaining - 10);
            else
                Thread.SpinWait(400);
        }
    }

    public void Dispose()
    {
        Stop();

        lock (_gate)
        {
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }
}
