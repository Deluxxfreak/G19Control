using System.Runtime.InteropServices;

namespace G19Control.Core.Macros;

/// <summary>
/// Sends keyboard and mouse input through <c>SendInput</c>. This is what the macro player uses;
/// the calls go through the normal Windows input queue, so every application sees them as user
/// input (programs that block injected input, e.g. some anti-cheat protected games, will not).
/// </summary>
public static class InputSender
{
    private const int InputMouse = 0;
    private const int InputKeyboard = 1;

    private const uint MouseMove = 0x0001;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008;
    private const uint MouseRightUp = 0x0010;
    private const uint MouseMiddleDown = 0x0020;
    private const uint MouseMiddleUp = 0x0040;
    private const uint MouseWheel = 0x0800;
    private const uint MouseVirtualDesk = 0x4000;
    private const uint MouseAbsolute = 0x8000;

    private const uint KeyUp = 0x0002;
    private const uint KeyExtended = 0x0001;

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    /// <summary>Moves the pointer to absolute virtual-screen coordinates.</summary>
    public static void MoveTo(int x, int y)
    {
        var left = GetSystemMetrics(SmXVirtualScreen);
        var top = GetSystemMetrics(SmYVirtualScreen);
        var width = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen) - 1);
        var height = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen) - 1);

        var dx = (int)Math.Round((x - left) * 65535.0 / width);
        var dy = (int)Math.Round((y - top) * 65535.0 / height);

        Send(new INPUT
        {
            Type = InputMouse,
            U = new InputUnion
            {
                Mouse = new MOUSEINPUT
                {
                    Dx = dx,
                    Dy = dy,
                    Flags = MouseMove | MouseAbsolute | MouseVirtualDesk,
                },
            },
        });
    }

    public static void Button(MouseButtonKind button, bool down)
    {
        var flags = button switch
        {
            MouseButtonKind.Right => down ? MouseRightDown : MouseRightUp,
            MouseButtonKind.Middle => down ? MouseMiddleDown : MouseMiddleUp,
            _ => down ? MouseLeftDown : MouseLeftUp,
        };

        Send(new INPUT
        {
            Type = InputMouse,
            U = new InputUnion { Mouse = new MOUSEINPUT { Flags = flags } },
        });
    }

    /// <summary>One wheel notch is 120; positive scrolls up.</summary>
    public static void Wheel(int delta)
    {
        Send(new INPUT
        {
            Type = InputMouse,
            U = new InputUnion
            {
                Mouse = new MOUSEINPUT
                {
                    MouseData = (uint)delta,
                    Flags = MouseWheel,
                },
            },
        });
    }

    public static void Key(ushort virtualKey, bool down)
    {
        var flags = down ? 0u : KeyUp;
        if (IsExtendedKey(virtualKey))
            flags |= KeyExtended;

        Send(new INPUT
        {
            Type = InputKeyboard,
            U = new InputUnion
            {
                Keyboard = new KEYBDINPUT
                {
                    VirtualKey = virtualKey,
                    ScanCode = 0,
                    Flags = flags,
                    Time = 0,
                },
            },
        });
    }

    /// <summary>Presses modifiers and key, holds for <paramref name="holdMs"/>, releases again.</summary>
    public static void Chord(KeyChord chord, int holdMs = 0)
    {
        var modifiers = ModifierKeys(chord);

        foreach (var modifier in modifiers)
            Key(modifier, down: true);

        Key(chord.VirtualKey, down: true);

        if (holdMs > 0)
            Thread.Sleep(holdMs);

        Key(chord.VirtualKey, down: false);

        for (var i = modifiers.Count - 1; i >= 0; i--)
            Key(modifiers[i], down: false);
    }

    private static List<ushort> ModifierKeys(KeyChord chord)
    {
        var keys = new List<ushort>(4);

        if (chord.Ctrl) keys.Add(0x11);
        if (chord.Shift) keys.Add(0x10);
        if (chord.Alt) keys.Add(0x12);
        if (chord.Win) keys.Add(0x5B);

        return keys;
    }

    private static bool IsExtendedKey(ushort virtualKey) => virtualKey is
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or // page, end, home, arrows
        0x2D or 0x2E or                                                   // insert, delete
        0x5B or 0x5C or 0x5D or                                           // win, menu
        0x6F or 0x90 or                                                   // num divide, num lock
        0xA3 or 0xA5 or                                                   // right ctrl, right alt
        0xAD or 0xAE or 0xAF or                                           // volume
        0xB0 or 0xB1 or 0xB2 or 0xB3;                                     // media

    private static void Send(INPUT input)
    {
        var buffer = new[] { input };
        _ = SendInput(1, buffer, Marshal.SizeOf<INPUT>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT Mouse;
        [FieldOffset(0)] public KEYBDINPUT Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
