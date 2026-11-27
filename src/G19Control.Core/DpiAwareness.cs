using System.Runtime.InteropServices;

namespace G19Control.Core;

/// <summary>
/// Makes the process per-monitor DPI aware. This is required for the macro engine: recorded mouse
/// positions, screen sampling and <c>SendInput</c> absolute moves all have to use the same physical
/// pixels, and the default WPF awareness would virtualise them on scaled monitors.
/// Must be called before the first window is created.
/// </summary>
public static class DpiAwareness
{
    // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2, available since Windows 10 1703.
    private static readonly IntPtr PerMonitorV2 = new(-4);

    /// <summary>Applies Per-Monitor-V2 awareness; safe to call more than once.</summary>
    public static void Enable()
    {
        try
        {
            if (SetProcessDpiAwarenessContext(PerMonitorV2))
                return;
        }
        catch (EntryPointNotFoundException)
        {
            // older Windows: fall back to the shcore API below
        }

        try
        {
            _ = SetProcessDpiAwareness(2); // PROCESS_PER_MONITOR_DPI_AWARE
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Windows 7/8: stay system aware, coordinates are still consistent on a single scale
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    [DllImport("shcore.dll")]
    private static extern int SetProcessDpiAwareness(int awareness);
}
