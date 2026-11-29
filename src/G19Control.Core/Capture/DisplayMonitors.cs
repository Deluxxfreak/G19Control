using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Capture;

/// <summary>One monitor of the virtual desktop, usable as a mirror source.</summary>
public readonly record struct MonitorTarget(
    IntPtr Handle,
    string DeviceName,
    string Label,
    int X,
    int Y,
    int Width,
    int Height,
    bool IsPrimary)
{
    public int CenterX => X + Width / 2;

    public int CenterY => Y + Height / 2;

    public override string ToString() => Label;
}

/// <summary>Enumerates the attached monitors through Win32 (no WPF dependency).</summary>
public static class DisplayMonitors
{
    private const uint MonitorInfoPrimary = 0x1;

    /// <summary>
    /// All monitors ordered left-to-right, top-to-bottom. The labels contain resolution and the
    /// device name so two identical screens can still be told apart.
    /// </summary>
    public static IReadOnlyList<MonitorTarget> Enumerate()
    {
        var found = new List<(MonitorTarget Target, int Index)>();

        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref Rect rectangle, IntPtr data) =>
            {
                var info = MonitorInfoEx.Create();

                if (!GetMonitorInfo(monitor, ref info))
                    return true;

                var flags = (uint)info.Flags;
                var label = $"Monitor {info.DeviceName.Replace(@"\\.\", "")} · "
                    + $"{info.Monitor.Right - info.Monitor.Left}×{info.Monitor.Bottom - info.Monitor.Top}"
                    + ((flags & MonitorInfoPrimary) != 0 ? Translator.T(" (primär)") : "");

                found.Add((new MonitorTarget(
                    monitor,
                    info.DeviceName,
                    label,
                    info.Monitor.Left,
                    info.Monitor.Top,
                    info.Monitor.Right - info.Monitor.Left,
                    info.Monitor.Bottom - info.Monitor.Top,
                    (flags & MonitorInfoPrimary) != 0), found.Count));

                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is InvalidOperationException or EntryPointNotFoundException)
        {
            // Without monitor enumeration the caller falls back to the primary screen.
        }

        if (found.Count == 0)
            return [];

        return found
            .OrderBy(item => item.Target.X)
            .ThenBy(item => item.Target.Y)
            .Select(item => item.Target)
            .ToList();
    }

    /// <summary>The primary monitor, or the first one when Windows reports no primary flag.</summary>
    public static MonitorTarget? Primary()
    {
        var monitors = Enumerate();
        return monitors.FirstOrDefault(m => m.IsPrimary) is { Width: > 0 } primary
            ? primary
            : monitors.FirstOrDefault() is { Width: > 0 } first
                ? first
                : null;
    }

    private delegate bool MonitorEnumProc(
        IntPtr monitor, IntPtr deviceContext, ref Rect rectangle, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public int Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        public static MonitorInfoEx Create() => new()
        {
            Size = Marshal.SizeOf<MonitorInfoEx>(),
            DeviceName = "",
        };
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(
        IntPtr deviceContext, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);
}
