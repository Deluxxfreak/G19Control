using System.Runtime.InteropServices;

namespace G19Control.App.Input;

/// <summary>One key event from the system-wide low-level keyboard hook.</summary>
internal readonly record struct KeyboardHookKeyEvent(
    int VirtualKey,
    int ScanCode,
    uint Flags,
    bool IsDown,
    bool IsInjected);

/// <summary>
/// System-wide low-level keyboard hook. The app keeps it installed for its whole lifetime:
/// it captures the number typed for a profile jump and suppresses the F-key that the G19
/// keyboard collection sends in parallel with a macro-bound G-key. The callback returns
/// <c>true</c> to swallow the key, so it never reaches the focused application.
/// </summary>
/// <remarks>
/// The hook is installed on the UI thread, which runs the message loop the hook needs, so the
/// callback is already on the UI thread and may touch window state directly.
/// </remarks>
internal sealed class KeyboardHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const uint LlkhfInjected = 0x10;
    private const uint LlkhfLowerIlInjected = 0x02;

    private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);

    private readonly Func<KeyboardHookKeyEvent, bool> _handler;
    private readonly LowLevelKeyboardProc _callback;
    private IntPtr _hook;

    public KeyboardHook(Func<KeyboardHookKeyEvent, bool> handler)
    {
        _handler = handler;

        // The delegate must stay referenced, otherwise the GC can collect it while Windows
        // still calls into it.
        _callback = OnKey;
    }

    public bool IsInstalled => _hook != IntPtr.Zero;

    public void Install()
    {
        if (_hook != IntPtr.Zero)
            return;

        _hook = SetWindowsHookEx(WhKeyboardLl, _callback, GetModuleHandle(null), 0);
    }

    public void Uninstall()
    {
        if (_hook == IntPtr.Zero)
            return;

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var message = wParam.ToInt32();
            var isDown = message is WmKeyDown or WmSysKeyDown;
            var isUp = message is WmKeyUp or WmSysKeyUp;

            if (isDown || isUp)
            {
                var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                var injected = (info.Flags & (LlkhfInjected | LlkhfLowerIlInjected)) != 0;
                var keyEvent = new KeyboardHookKeyEvent(
                    (int)info.VirtualKey,
                    (int)info.ScanCode,
                    info.Flags,
                    isDown,
                    injected);

                if (_handler(keyEvent))
                    return 1;
            }
        }

        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose() => Uninstall();

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int hookId, LowLevelKeyboardProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
