using System.Diagnostics;
using System.Runtime.InteropServices;

namespace G19Control.Core.Macros;

/// <summary>Colour with 8 bit per channel.</summary>
public readonly record struct Rgb8(byte R, byte G, byte B)
{
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Largest difference of any channel, the same measure the tolerance uses.</summary>
    public int DistanceTo(Rgb8 other) => Math.Max(
        Math.Max(Math.Abs(R - other.R), Math.Abs(G - other.G)),
        Math.Abs(B - other.B));

    public static bool TryParseHex(string? text, out Rgb8 color)
    {
        color = default;

        if (string.IsNullOrWhiteSpace(text))
            return false;

        var hex = text.Trim().TrimStart('#');
        if (hex.Length != 6)
            return false;

        if (!byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out var r)
            || !byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g)
            || !byte.TryParse(hex[4..], System.Globalization.NumberStyles.HexNumber, null, out var b))
            return false;

        color = new Rgb8(r, g, b);
        return true;
    }
}

/// <summary>
/// Reads pixels from the desktop with GDI (no driver, no admin) and checks whether windows are
/// open. Used by the colour steps of the macro engine.
/// </summary>
public static class ScreenSampler
{
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private const uint Srccopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const uint DibRgbColors = 0;

    /// <summary>Average colour of a screen region; a width or height of 0 means one pixel.</summary>
    public static bool TryGetAverageColor(int x, int y, int width, int height, out Rgb8 color)
    {
        color = default;

        if (!TryCapture(x, y, width, height, out var pixels, out var stride))
            return false;

        long r = 0, g = 0, b = 0;
        var count = 0;

        for (var row = 0; row < Math.Max(1, height); row++)
        {
            for (var column = 0; column < Math.Max(1, width); column++)
            {
                var offset = row * stride + column * 4;
                b += pixels[offset];
                g += pixels[offset + 1];
                r += pixels[offset + 2];
                count++;
            }
        }

        if (count == 0)
            return false;

        color = new Rgb8((byte)(r / count), (byte)(g / count), (byte)(b / count));
        return true;
    }

    /// <summary>True when the region's average colour is within <paramref name="tolerance"/>.</summary>
    public static bool MatchesColor(int x, int y, int width, int height, Rgb8 target, int tolerance, out Rgb8 actual)
    {
        if (!TryGetAverageColor(x, y, width, height, out actual))
            return false;

        return actual.DistanceTo(target) <= tolerance;
    }

    /// <summary>Captures a region as top-down 32-bit BGRA.</summary>
    public static bool TryCapture(int x, int y, int width, int height, out byte[] pixels, out int stride)
    {
        pixels = [];
        stride = 0;

        width = Math.Max(1, width);
        height = Math.Max(1, height);

        var left = GetSystemMetrics(SmXVirtualScreen);
        var top = GetSystemMetrics(SmYVirtualScreen);
        var right = left + GetSystemMetrics(SmCxVirtualScreen);
        var bottom = top + GetSystemMetrics(SmCyVirtualScreen);

        // Clip to the desktop, otherwise BitBlt happily returns black for off-screen areas.
        var x0 = Math.Clamp(x, left, right - 1);
        var y0 = Math.Clamp(y, top, bottom - 1);
        var x1 = Math.Clamp(x + width, left, right);
        var y1 = Math.Clamp(y + height, top, bottom);

        width = Math.Max(1, x1 - x0);
        height = Math.Max(1, y1 - y0);

        stride = width * 4;
        var buffer = new byte[stride * height];

        var screen = IntPtr.Zero;
        var memory = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var previous = IntPtr.Zero;

        try
        {
            screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero)
                return false;

            memory = CreateCompatibleDC(screen);
            if (memory == IntPtr.Zero)
                return false;

            bitmap = CreateCompatibleBitmap(screen, width, height);
            if (bitmap == IntPtr.Zero)
                return false;

            previous = SelectObject(memory, bitmap);

            if (!BitBlt(memory, 0, 0, width, height, screen, x0, y0, Srccopy | CaptureBlt))
                return false;

            var info = new BITMAPINFO
            {
                Header = new BITMAPINFOHEADER
                {
                    Size = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    Width = width,
                    Height = -height, // negative = top-down
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0,
                    SizeImage = (uint)buffer.Length,
                },
            };

            var lines = GetDIBits(memory, bitmap, 0, (uint)height, buffer, ref info, DibRgbColors);
            if (lines == 0)
                return false;

            pixels = buffer;
            return true;
        }
        catch (Exception ex) when (ex is ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            if (previous != IntPtr.Zero)
                SelectObject(memory, previous);

            if (bitmap != IntPtr.Zero)
                DeleteObject(bitmap);

            if (memory != IntPtr.Zero)
                DeleteDC(memory);

            if (screen != IntPtr.Zero)
                ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>
    /// True when a visible window title or a running process name contains the text. The match is
    /// case-insensitive and ignores empty patterns.
    /// </summary>
    public static bool WindowExists(string? match)
    {
        if (string.IsNullOrWhiteSpace(match))
            return true;

        var pattern = match.Trim();
        var found = false;

        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle))
                return true;

            var length = GetWindowTextLength(handle);
            if (length <= 0)
                return true;

            var title = new char[length + 1];
            var copied = GetWindowText(handle, title, title.Length);
            if (copied <= 0)
                return true;

            if (new string(title, 0, copied).Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                found = true;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        if (found)
            return true;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.ProcessName.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch (InvalidOperationException)
            {
                // process ended while we looked at it
            }
            finally
            {
                process.Dispose();
            }
        }

        return false;
    }

    /// <summary>Full size of the virtual desktop in pixels.</summary>
    public static (int Width, int Height) DesktopSize =>
        (GetSystemMetrics(SmCxVirtualScreen), GetSystemMetrics(SmCyVirtualScreen));

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER Header;
        public uint Colors;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(
        IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint rop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFO info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, char[] text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr window);
}
