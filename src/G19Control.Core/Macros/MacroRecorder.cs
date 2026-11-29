using G19Control.Localization;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace G19Control.Core.Macros;

/// <summary>
/// Records keyboard and mouse input with system-wide low-level hooks. The hooks run on their own
/// thread (they need a message loop); <see cref="Start"/> returns once they are installed.
/// </summary>
public sealed class MacroRecorder : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;
    private const int WmQuit = 0x0012;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyUp = 0x0105;

    private const int LlkhfInjected = 0x0010;
    private const int LlmhfInjected = 0x0001;

    private const int MaxSteps = 6000;

    private readonly List<RecordedEvent> _events = [];
    private readonly Stopwatch _clock = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _gate = new();

    private Thread? _thread;
    private uint _threadId;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private volatile bool _recording;

    private bool _ctrl;
    private bool _shift;
    private bool _alt;
    private bool _win;

    // Hook-thread state: keyboard auto-repeat would otherwise create several Down steps for one
    // physical press. Cleared on Start together with the modifier flags.
    private readonly HashSet<ushort> _heldKeys = [];
    private readonly HashSet<MouseButtonKind> _heldButtons = [];

    /// <summary>Raised when the recorder cannot install its hooks.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Raised on F9 while recording. The key is swallowed, so the focused application never sees
    /// it; the editor uses this to stop without needing a global hotkey of its own.
    /// </summary>
    public event Action? StopRequested;

    public bool IsRecording => _recording;

    /// <summary>
    /// Screen area whose mouse events are ignored, e.g. the macro editor's own window. Without this
    /// a click on the "stop recording" button would end up as the last step of the macro.
    /// </summary>
    public Rectangle? IgnoreMouseArea { get; set; }

    /// <summary>
    /// Also record synthetic (injected) input. Off by default so a macro cannot record itself;
    /// the probe switches it on to test the hook path without a human at the keyboard.
    /// </summary>
    public bool IncludeInjected { get; set; }

    /// <summary>
    /// Optional path for a raw event log (one line per captured event). Used to find out why a
    /// recording stayed empty on a machine where another keyboard tool may swallow keys.
    /// </summary>
    public string? LogPath { get; set; }

    private StreamWriter? _log;

    private void Log(string line)
    {
        if (_log is not { } log)
            return;

        try
        {
            log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Logging must never break recording.
        }
    }

    public int EventCount
    {
        get
        {
            lock (_gate)
                return _events.Count;
        }
    }

    /// <summary>
    /// Every event the hooks saw, including modifiers and moves that later become no step. Shown
    /// live while recording so it is obvious whether the hook works at all.
    /// </summary>
    public long RawEventCount => Interlocked.Read(ref _rawEvents);

    /// <summary>Short description of the newest event, for the live display while recording.</summary>
    public string? LastEvent => _lastEvent;

    private long _rawEvents;
    private volatile string? _lastEvent;

    public bool Start()
    {
        if (_recording)
            return true;

        LastError = null;

        lock (_gate)
            _events.Clear();

        Interlocked.Exchange(ref _rawEvents, 0);
        _lastEvent = null;
        _ctrl = _shift = _alt = _win = false;
        _heldKeys.Clear();
        _heldButtons.Clear();
        _clock.Restart();

        if (!string.IsNullOrWhiteSpace(LogPath))
        {
            try
            {
                _log = new StreamWriter(LogPath, append: false) { AutoFlush = true };
                Log(Translator.TFormat($"--- Aufnahme gestartet (injiziert={(IncludeInjected ? "ja" : "nein")}) ---"));
            }
            catch (IOException)
            {
                _log = null;
            }
        }

        _recording = true;
        _ready.Reset();

        _thread = new Thread(HookThread)
        {
            IsBackground = true,
            Name = "g19-macro-recorder",
            Priority = ThreadPriority.AboveNormal,
        };

        _thread.Start();

        if (!_ready.Wait(1500))
        {
            LastError = Translator.T("Recorder-Thread startet nicht.");
            Stop();
            return false;
        }

        if (LastError is not null)
        {
            Stop();
            return false;
        }

        return true;
    }

    /// <summary>Stops the hooks and turns everything that was recorded into a macro.</summary>
    public Macro Stop(string? name = null)
    {
        if (!_recording)
        {
            _log?.Dispose();
            _log = null;
            return new Macro { Name = name ?? Translator.T("Aufnahme") };
        }

        _recording = false;

        if (_thread is not null)
        {
            if (_threadId != 0)
                PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);

            _thread.Join(2000);
            _thread = null;
        }

        _clock.Stop();

        Macro macro;
        int events;

        lock (_gate)
        {
            events = _events.Count;
            macro = BuildMacro(name ?? Translator.T("Aufnahme"));
        }

        Log(Translator.TFormat($"--- Aufnahme beendet: {events} Ereignisse, {macro.Steps.Count} Schritte ---"));
        _log?.Dispose();
        _log = null;

        return macro;
    }

    private void HookThread()
    {
        _threadId = GetCurrentThreadId();

        var module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, KeyboardProc, module, 0);
        _mouseHook = SetWindowsHookEx(WhMouseLl, MouseProc, module, 0);

        if (_keyboardHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
        {
            LastError = Translator.T("Tastatur-/Maus-Hook konnte nicht installiert werden (Fehler ")
                + Marshal.GetLastWin32Error() + ").";

            if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);

            _ready.Set();
            return;
        }

        _ready.Set();

        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }

        UnhookWindowsHookEx(_keyboardHook);
        UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = IntPtr.Zero;
        _mouseHook = IntPtr.Zero;
        _threadId = 0;
    }

    private IntPtr KeyboardProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _recording)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var message = wParam.ToInt32();
            var down = message is WmKeyDown or WmSysKeyDown;
            var up = message is WmKeyUp or WmSysKeyUp;

            if (down || up)
                Log($"Key vk=0x{info.VirtualKey:X2} {(down ? "down" : "up")}"
                    + $" injected={((info.Flags & LlkhfInjected) != 0 ? "ja" : "nein")}");

            if ((info.Flags & LlkhfInjected) == 0 || IncludeInjected)
            {
                // F9 ends the recording and never reaches the focused application.
                if (info.VirtualKey == 0x78)
                {
                    if (down)
                        StopRequested?.Invoke();

                    return 1;
                }

                if (!down && !up)
                    return CallNextHookEx(_keyboardHook, code, wParam, lParam);

                var virtualKey = (ushort)info.VirtualKey;

                // Windows sends another KeyDown for auto-repeat while the key is still held.
                // One physical press must become exactly one Down/Up pair in the macro.
                if (down && !_heldKeys.Add(virtualKey))
                    return CallNextHookEx(_keyboardHook, code, wParam, lParam);

                if (up)
                    _heldKeys.Remove(virtualKey);

                // Die Windowstaste darf Windows während der Aufnahme nicht erreichen: sonst
                // geht bei jedem Druck das Startmenü auf (und Win+E öffnet den Explorer),
                // statt dass die Kombination im Makro landet. Sie wird trotzdem
                // mitgeschrieben - als Alleindruck wird daraus ein Schritt, als Teil einer
                // Kombination steckt sie im Chord der eigentlichen Taste.
                if (virtualKey is 0x5B or 0x5C)
                {
                    RecordKey(virtualKey, down);
                    return 1;
                }

                RecordKey(virtualKey, down);
            }
        }

        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private IntPtr MouseProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _recording)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

            if ((info.Flags & LlmhfInjected) == 0 || IncludeInjected)
            {
                if (IgnoreMouseArea is { } ignore && ignore.Contains(info.Point.X, info.Point.Y))
                    return CallNextHookEx(_mouseHook, code, wParam, lParam);

                lock (_gate)
                {
                    switch (wParam.ToInt32())
                    {
                        case 0x0200: // mouse move
                            Interlocked.Increment(ref _rawEvents);
                            _events.Add(new RecordedEvent(
                                RecordKind.Move, _clock.ElapsedMilliseconds, 0, info.Point.X, info.Point.Y, 0));
                            break;

                        case 0x0201: // left down
                        case 0x0204: // right down
                        case 0x0207: // middle down
                        case 0x0202: // left up
                        case 0x0205: // right up
                        case 0x0208: // middle up
                            var message = wParam.ToInt32();
                            var button = ButtonFromMouseMessage(message);
                            var isDown = message is 0x0201 or 0x0204 or 0x0207;

                            if (isDown && !_heldButtons.Add(button))
                                break;

                            if (!isDown)
                                _heldButtons.Remove(button);

                            Log(Translator.TFormat($"Maus {message:X4} {(isDown ? "down" : "up")} bei {info.Point.X},{info.Point.Y}"));
                            Interlocked.Increment(ref _rawEvents);
                            _lastEvent = ButtonLabel(button) + (isDown ? " ↓" : " ↑");
                            _events.Add(new RecordedEvent(
                                isDown ? RecordKind.Button : RecordKind.ButtonUp,
                                _clock.ElapsedMilliseconds, 0, info.Point.X, info.Point.Y, (int)button));
                            break;

                        case 0x020A: // wheel
                            Log($"Rad {info.Point.X},{info.Point.Y} delta={(short)(info.MouseData >> 16)}");
                            Interlocked.Increment(ref _rawEvents);
                            _lastEvent = $"Rad {(short)(info.MouseData >> 16):+0;-0}";
                            _events.Add(new RecordedEvent(
                                RecordKind.Wheel, _clock.ElapsedMilliseconds, 0, info.Point.X, info.Point.Y,
                                (short)(info.MouseData >> 16)));
                            break;
                    }
                }
            }
        }

        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private static MouseButtonKind ButtonFromMouseMessage(int message) => message switch
    {
        0x0204 or 0x0205 => MouseButtonKind.Right,
        0x0207 or 0x0208 => MouseButtonKind.Middle,
        _ => MouseButtonKind.Left,
    };

    private static string ButtonLabel(MouseButtonKind button) => button switch
    {
        MouseButtonKind.Right => "Rechtsklick",
        MouseButtonKind.Middle => "Mittelklick",
        _ => "Linksklick",
    };

    private void RecordKey(ushort virtualKey, bool down)
    {
        Interlocked.Increment(ref _rawEvents);
        _lastEvent = $"{VirtualKeys.NameOf(virtualKey)} {(down ? "↓" : "↑")}";

        // Track modifier state separately; the events themselves only remember the combination.
        switch (virtualKey)
        {
            case 0x11 or 0xA2 or 0xA3:
                _ctrl = down;
                break;
            case 0x10 or 0xA0 or 0xA1:
                _shift = down;
                break;
            case 0x12 or 0xA4 or 0xA5:
                _alt = down;
                break;
            case 0x5B or 0x5C:
                _win = down;
                break;
        }

        lock (_gate)
        {
            _events.Add(new RecordedEvent(
                down ? RecordKind.KeyDown : RecordKind.KeyUp,
                _clock.ElapsedMilliseconds,
                virtualKey,
                X: 0,
                Y: 0,
                Value: 0,
                Ctrl: _ctrl,
                Shift: _shift,
                Alt: _alt,
                Win: _win));
        }
    }

    /// <summary>Turns the raw event log into Down/Delay/Up steps with coalesced mouse moves.</summary>
    private Macro BuildMacro(string name)
    {
        var macro = new Macro { Name = name };
        var pending = new Dictionary<ushort, (long Time, KeyChord Chord)>();
        var pressed = new HashSet<MouseButtonKind>();

        // The Windows key is held back until we know whether it is a key of its own or only a
        // modifier of the next real key ("Win+E"). FlushWin() emits it before unrelated events.
        var winPending = new Dictionary<ushort, (long Time, KeyChord Chord)>();

        // Start at the first event, so the wait before the first key press (the user reaching for
        // the keyboard after pressing record) does not become a huge pause at the start.
        var lastEmit = _events.Count > 0 ? _events[0].Time : 0L;
        var lastMove = (X: int.MinValue, Y: int.MinValue);
        var lastMoveTime = 0L;

        void AddDelay(long gap)
        {
            if (gap < 1)
                return;

            macro.Steps.Add(new MacroStep
            {
                Type = MacroStepType.Delay,
                DelayMs = (int)Math.Min(gap, 60_000),
            });
        }

        void AddMove(int x, int y)
        {
            if (lastMove == (x, y))
                return;

            macro.Steps.Add(new MacroStep
            {
                Type = MacroStepType.MouseMove,
                X = x,
                Y = y,
            });
            lastMove = (x, y);
        }

        void AddKeyStep(MacroStepType type, KeyChord chord)
        {
            macro.Steps.Add(new MacroStep
            {
                Type = type,
                Keys = VirtualKeys.Describe(chord),
            });
        }

        void FlushWin()
        {
            foreach (var (virtualKey, win) in winPending)
            {
                AddDelay(win.Time - lastEmit);
                AddKeyStep(MacroStepType.KeyDown, win.Chord);
                pending[virtualKey] = (win.Time, win.Chord);
                lastEmit = win.Time;
            }

            winPending.Clear();
        }

        foreach (var record in _events)
        {
            if (macro.Steps.Count >= MaxSteps)
                break;

            switch (record.Kind)
            {
                case RecordKind.KeyDown:
                    {
                        // Win alone is a key of its own, never a modifier of itself.
                        var isWin = record.VirtualKey is 0x5B or 0x5C;
                        var chord = new KeyChord(
                            record.VirtualKey, record.Ctrl, record.Shift, record.Alt,
                            isWin ? false : record.Win);

                        if (isWin)
                        {
                            winPending[record.VirtualKey] = (record.Time, chord);
                            break;
                        }

                        // Modifiers only shape the chord of the next key; on their own they are
                        // meaningless (and "Shift" alone would do nothing on playback).
                        if (VirtualKeys.IsModifierKey(record.VirtualKey))
                            break;

                        // Wird während gehaltener Windowstaste eine echte Taste gedrückt, ist Win
                        // Teil dieser Kombination und kein eigener Schritt mehr.
                        winPending.Clear();

                        AddDelay(record.Time - lastEmit);
                        AddKeyStep(MacroStepType.KeyDown, chord);
                        pending[record.VirtualKey] = (record.Time, chord);
                        lastEmit = record.Time;
                        break;
                    }

                case RecordKind.KeyUp:
                    {
                        if (winPending.Remove(record.VirtualKey, out var win))
                        {
                            // Win was never used as a modifier: emit the whole pair now so the
                            // measured hold time becomes a Delay between Down and Up.
                            AddDelay(win.Time - lastEmit);
                            AddKeyStep(MacroStepType.KeyDown, win.Chord);
                            AddDelay(record.Time - win.Time);
                            AddKeyStep(MacroStepType.KeyUp, win.Chord);
                            lastEmit = record.Time;
                            break;
                        }

                        if (!pending.Remove(record.VirtualKey, out var key))
                            break;

                        AddDelay(record.Time - lastEmit);
                        AddKeyStep(MacroStepType.KeyUp, key.Chord);
                        lastEmit = record.Time;
                        break;
                    }

                case RecordKind.Move:
                    {
                        var moved = Math.Abs(record.X - lastMove.X) + Math.Abs(record.Y - lastMove.Y);
                        if (record.Time - lastMoveTime < 15 || moved < 4)
                            break;

                        FlushWin();
                        lastMoveTime = record.Time;

                        AddDelay(record.Time - lastEmit);
                        AddMove(record.X, record.Y);
                        lastEmit = record.Time;
                        break;
                    }

                case RecordKind.Button:
                    {
                        var button = (MouseButtonKind)record.Value;
                        FlushWin();
                        AddMove(record.X, record.Y);

                        AddDelay(record.Time - lastEmit);
                        macro.Steps.Add(new MacroStep
                        {
                            Type = MacroStepType.MouseButtonDown,
                            Button = button,
                        });

                        pressed.Add(button);
                        lastEmit = record.Time;
                        break;
                    }

                case RecordKind.ButtonUp:
                    {
                        var button = (MouseButtonKind)record.Value;
                        if (!pressed.Remove(button))
                            break;

                        FlushWin();
                        AddMove(record.X, record.Y);

                        AddDelay(record.Time - lastEmit);
                        macro.Steps.Add(new MacroStep
                        {
                            Type = MacroStepType.MouseButtonUp,
                            Button = button,
                        });

                        lastEmit = record.Time;
                        break;
                    }

                case RecordKind.Wheel:
                    FlushWin();
                    AddDelay(record.Time - lastEmit);
                    macro.Steps.Add(new MacroStep
                    {
                        Type = MacroStepType.MouseWheel,
                        WheelDelta = record.Value == 0 ? 120 : record.Value,
                    });

                    lastEmit = record.Time;
                    break;
            }
        }

        // Keys and buttons still held when recording stopped are closed here, so playback cannot
        // leave a key down. Both pending dictionaries are complete pairs at this point.
        foreach (var (_, key) in pending.Concat(winPending))
        {
            AddKeyStep(MacroStepType.KeyDown, key.Chord);
            AddKeyStep(MacroStepType.KeyUp, key.Chord);
        }

        foreach (var button in pressed)
        {
            macro.Steps.Add(new MacroStep
            {
                Type = MacroStepType.MouseButtonUp,
                Button = button,
            });
        }

        return macro;
    }

    private enum RecordKind
    {
        KeyDown,
        KeyUp,
        Move,
        Button,
        ButtonUp,
        Wheel,
    }

    private readonly record struct RecordedEvent(
        RecordKind Kind,
        long Time,
        ushort VirtualKey,
        int X,
        int Y,
        int Value,
        bool Ctrl = false,
        bool Shift = false,
        bool Alt = false,
        bool Win = false);

    public void Dispose()
    {
        if (_recording)
            Stop();
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint VirtualKey;
        public uint ScanCode;
        public int Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT Point;
        public uint MouseData;
        public int Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr Handle;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public POINT Point;
        public uint Private;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int hookId, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG message, IntPtr window, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG message);
}
