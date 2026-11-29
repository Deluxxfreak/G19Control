using System.Windows.Interop;
using G19Control.App.Localization;
using G19Control.Core.Macros;

namespace G19Control.App.Input;

/// <summary>
/// System-wide hotkeys via <c>RegisterHotKey</c>. The manager owns a message-only window that
/// receives <c>WM_HOTKEY</c>; callbacks therefore run on the UI thread and may touch window state.
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    private const int HwndMessage = -3;

    private readonly HwndSource _source;
    private readonly Dictionary<int, (string Chord, Action Callback)> _bindings = [];
    private int _nextId = 1;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("G19ControlHotkeys")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(HwndMessage),
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    /// <summary>Registers a chord such as "Ctrl+Alt+1"; returns false with a German reason.</summary>
    public bool Register(string chord, Action callback, out string? error)
    {
        error = null;

        if (!VirtualKeys.TryParse(chord, out var keys, out var parseError))
        {
            error = parseError ?? UiLanguage.T("ungültige Kombination");
            return false;
        }

        if (!keys.HasModifiers)
        {
            error = UiLanguage.T("mindestens Ctrl, Alt, Shift oder Win nötig");
            return false;
        }

        var modifiers = 0u;
        if (keys.Ctrl) modifiers |= ModControl;
        if (keys.Shift) modifiers |= ModShift;
        if (keys.Alt) modifiers |= ModAlt;
        if (keys.Win) modifiers |= ModWin;

        var id = _nextId++;

        if (!RegisterHotKey(_source.Handle, id, modifiers | ModNoRepeat, keys.VirtualKey))
        {
            error = UiLanguage.T("bereits von einem anderen Programm belegt");
            return false;
        }

        _bindings[id] = (VirtualKeys.Describe(keys), callback);
        return true;
    }

    /// <summary>Removes every hotkey; called before re-registering after macro changes.</summary>
    public void Clear()
    {
        foreach (var id in _bindings.Keys)
            UnregisterHotKey(_source.Handle, id);

        _bindings.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey)
            return IntPtr.Zero;

        if (_bindings.TryGetValue(wParam.ToInt32(), out var binding))
        {
            handled = true;
            binding.Callback();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
