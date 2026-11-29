using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Capture;

/// <summary>What to mirror onto the LCD.</summary>
public enum CaptureKind
{
    Screen,
    Window,
}

/// <summary>A capturable top-level window.</summary>
public readonly record struct WindowTarget(IntPtr Handle, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// Grabs the desktop or a single window with plain GDI and scales it to the LCD's 320×240.
/// </summary>
/// <remarks>
/// <para>
/// GDI works for ordinary windows, including those of other processes. DirectX/windowed games and
/// browsers with GPU compositing usually come out black or empty, and exclusive fullscreen cannot be
/// grabbed at all; a Desktop-Duplication fallback is the next step.
/// </para>
/// <para>
/// Frames are returned as top-down BGRA, exactly what <c>LcdFrame.BlitFromBgra32</c> expects.
/// </para>
/// </remarks>
public sealed class DesktopCapture : IDisposable
{
    public const int LcdWidth = 320;
    public const int LcdHeight = 240;

    private const int SrcCopy = 0x00CC0020;
    private const int CaptureBlt = 0x40000000;
    private const uint DibRgbColors = 0;
    private const int BiRgb = 0;
    private const int PwRenderFullContent = 0x00000002;

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoOwnerZOrder = 0x0200;

    private IntPtr _memoryDc;
    private IntPtr _bitmap;
    private IntPtr _previous;
    private IntPtr _pixels;
    private int _width;
    private int _height;

    private readonly byte[] _lcd = new byte[LcdWidth * LcdHeight * 4];

    /// <summary>Size of the last capture in physical pixels.</summary>
    public (int Width, int Height) SourceSize => (_width, _height);

    /// <summary>Mirrors the primary screen.</summary>
    public bool TryGrabScreen(out byte[] bgra)
    {
        if (DisplayMonitors.Primary() is { } primary)
            return TryGrabRegion(primary.X, primary.Y, primary.Width, primary.Height, out bgra);

        var width = GetSystemMetrics(0);
        var height = GetSystemMetrics(1);

        return TryGrabRegion(0, 0, width, height, out bgra);
    }

    /// <summary>Mirrors one monitor, including a secondary screen.</summary>
    public bool TryGrabMonitor(MonitorTarget monitor, out byte[] bgra) =>
        TryGrabRegion(monitor.X, monitor.Y, monitor.Width, monitor.Height, out bgra);

    /// <summary>
    /// Mirrors a rectangle of the virtual desktop (top-down BGRA). Coordinates are the ones
    /// <c>GetMonitorInfo</c>/<c>GetWindowRect</c> report, so negative values are valid for
    /// monitors left of or above the primary one.
    /// </summary>
    public bool TryGrabRegion(int x, int y, int width, int height, out byte[] bgra)
    {
        bgra = _lcd;

        if (width <= 0 || height <= 0)
            return false;

        var screen = GetDC(IntPtr.Zero);

        if (screen == IntPtr.Zero)
            return false;

        try
        {
            if (!EnsureSurface(width, height))
                return false;

            if (!BitBlt(_memoryDc, 0, 0, width, height, screen, x, y, SrcCopy | CaptureBlt))
                return false;

            bgra = ScaleToLcd();
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Mirrors one window via <c>PrintWindow</c> (falls back to the screen surface).</summary>
    /// <remarks>
    /// A minimized window is captured with <c>PrintWindow</c> only: it still renders itself into
    /// the given DC for most applications, while screen pixels at its (offscreen) position are
    /// meaningless. GPU windows that stop rendering when minimized cannot be captured at all -
    /// the caller keeps the last good frame in that case.
    /// </remarks>
    public bool TryGrabWindow(IntPtr window, out byte[] bgra)
    {
        bgra = _lcd;

        if (window == IntPtr.Zero || !IsWindow(window))
            return false;

        if (!TryGetWindowBounds(window, out var left, out var top, out var width, out var height))
            return false;

        if (!EnsureSurface(width, height))
            return false;

        var minimized = IsIconic(window);
        var printed = PrintWindow(window, _memoryDc, PwRenderFullContent);

        // Some older applications only paint with the plain flag.
        if (!printed)
            printed = PrintWindow(window, _memoryDc, 0);

        if (!printed && !minimized)
        {
            // Some windows refuse PrintWindow; grabbing the on-screen pixels still shows something
            // as long as the window is not covered.
            var screen = GetDC(IntPtr.Zero);

            if (screen == IntPtr.Zero)
                return false;

            try
            {
                if (!BitBlt(_memoryDc, 0, 0, width, height, screen, left, top, SrcCopy | CaptureBlt))
                    return false;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
        }
        else if (!printed)
        {
            return false;
        }

        bgra = ScaleToLcd();
        return true;
    }

    /// <summary>True when the window is minimized; the caller then avoids screen-based fallbacks.</summary>
    public static bool IsMinimized(IntPtr window) => window != IntPtr.Zero && IsIconic(window);

    /// <summary>Top-level windows with a title, for the picker. Sorted by title.</summary>
    public static IReadOnlyList<WindowTarget> EnumerateWindows()
    {
        var found = new List<WindowTarget>();

        EnumWindows((handle, _) =>
        {
            // Minimized windows stay in the list on purpose: showing one while it is not on any
            // monitor (AFK farming) is a supported case.
            if (!IsWindowVisible(handle))
                return true;

            var length = GetWindowTextLength(handle);

            if (length <= 0)
                return true;

            var title = new System.Text.StringBuilder(length + 1);
            GetWindowText(handle, title, title.Capacity);

            var text = title.ToString().Trim();

            if (text.Length > 0 && text != "G19 Control" && text != Translator.T("Makro-Editor"))
                found.Add(new WindowTarget(handle, text));

            return true;
        }, IntPtr.Zero);

        found.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
        return found;
    }

    /// <summary>Creates or resizes the off-screen surface used for the raw capture.</summary>
    private bool EnsureSurface(int width, int height)
    {
        if (_memoryDc != IntPtr.Zero && width == _width && height == _height)
            return true;

        ReleaseSurface();

        var screen = GetDC(IntPtr.Zero);

        if (screen == IntPtr.Zero)
            return false;

        try
        {
            _memoryDc = CreateCompatibleDC(screen);

            if (_memoryDc == IntPtr.Zero)
                return false;

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height, // top-down, so the pixel rows start at the top
                    Planes = 1,
                    BitCount = 32,
                    Compression = BiRgb,
                },
            };

            _bitmap = CreateDIBSection(screen, ref info, DibRgbColors, out _pixels, IntPtr.Zero, 0);

            if (_bitmap == IntPtr.Zero || _pixels == IntPtr.Zero)
            {
                ReleaseSurface();
                return false;
            }

            _previous = SelectObject(_memoryDc, _bitmap);
            _width = width;
            _height = height;
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private void ReleaseSurface()
    {
        if (_memoryDc != IntPtr.Zero)
        {
            if (_previous != IntPtr.Zero)
                SelectObject(_memoryDc, _previous);

            DeleteDC(_memoryDc);
            _memoryDc = IntPtr.Zero;
            _previous = IntPtr.Zero;
        }

        if (_bitmap != IntPtr.Zero)
        {
            DeleteObject(_bitmap);
            _bitmap = IntPtr.Zero;
        }

        _pixels = IntPtr.Zero;
        _width = _height = 0;
    }

    /// <summary>Bilinear downscale into 320×240, letterboxed so nothing is distorted.</summary>
    private unsafe byte[] ScaleToLcd()
    {
        ScaleRegionCore(_pixels, _width * 4, 0, 0, _width, _height);
        return _lcd;
    }

    /// <summary>
    /// Scales a rectangular part of an already captured frame (top-down BGRA) into the LCD
    /// buffer. Used when the frame comes from the Desktop Duplication API instead of GDI.
    /// </summary>
    public bool ScaleRegion(
        byte[] source, int sourceWidth, int sourceHeight,
        int x, int y, int width, int height, out byte[] bgra)
    {
        bgra = _lcd;

        if (sourceWidth <= 0 || sourceHeight <= 0 || source.Length < sourceWidth * sourceHeight * 4)
            return false;

        // Windows that stick out of the screen are clamped instead of failing.
        var left = Math.Clamp(x, 0, sourceWidth - 1);
        var top = Math.Clamp(y, 0, sourceHeight - 1);
        var right = Math.Clamp(x + width, left + 1, sourceWidth);
        var bottom = Math.Clamp(y + height, top + 1, sourceHeight);

        unsafe
        {
            fixed (byte* pointer = source)
            {
                ScaleRegionCore(
                    (IntPtr)pointer, sourceWidth * 4, left, top, right - left, bottom - top);
            }
        }

        return true;
    }

    private unsafe void ScaleRegionCore(
        IntPtr basePointer, int pitchBytes, int originX, int originY, int regionWidth, int regionHeight)
    {
        if (basePointer == IntPtr.Zero || regionWidth <= 0 || regionHeight <= 0)
            return;

        fixed (byte* destination = _lcd)
        {
            var target = (uint*)destination;
            Array.Fill(_lcd, (byte)0);

            var scale = Math.Min((double)LcdWidth / regionWidth, (double)LcdHeight / regionHeight);
            var drawWidth = Math.Max(1, (int)Math.Round(regionWidth * scale));
            var drawHeight = Math.Max(1, (int)Math.Round(regionHeight * scale));
            var offsetX = (LcdWidth - drawWidth) / 2;
            var offsetY = (LcdHeight - drawHeight) / 2;

            for (var y = 0; y < drawHeight; y++)
            {
                var sourceY = (y + 0.5) * regionHeight / drawHeight - 0.5;
                var y0 = (int)Math.Clamp(Math.Floor(sourceY), 0, regionHeight - 1);
                var y1 = Math.Min(y0 + 1, regionHeight - 1);
                var fy = sourceY - Math.Floor(sourceY);

                var row0 = (uint*)((byte*)basePointer + (originY + y0) * pitchBytes + originX * 4);
                var row1 = (uint*)((byte*)basePointer + (originY + y1) * pitchBytes + originX * 4);
                var output = target + (y + offsetY) * LcdWidth + offsetX;

                for (var x = 0; x < drawWidth; x++)
                {
                    var sourceX = (x + 0.5) * regionWidth / drawWidth - 0.5;
                    var x0 = (int)Math.Clamp(Math.Floor(sourceX), 0, regionWidth - 1);
                    var x1 = Math.Min(x0 + 1, regionWidth - 1);
                    var fx = sourceX - Math.Floor(sourceX);

                    var top = Blend(row0[x0], row0[x1], fx);
                    var bottom = Blend(row1[x0], row1[x1], fx);
                    output[x] = Blend(top, bottom, fy);
                }
            }
        }
    }

    /// <summary>
    /// True when a frame carries no visible content, i.e. GDI gave us a black hole (typical for
    /// GPU-composited or protected windows). A few dark pixels are tolerated so a real window
    /// with a dark theme is not mistaken for a failure.
    /// </summary>
    public static bool IsMostlyBlank(byte[] bgra)
    {
        var bright = 0;
        var total = 0;

        for (var i = 0; i + 3 < bgra.Length; i += 4 * 7)
        {
            total++;

            if (bgra[i] + bgra[i + 1] + bgra[i + 2] > 48)
                bright++;
        }

        return total == 0 || bright * 200 < total; // under 0.5 % any light at all
    }

    /// <summary>Screen rectangle of a window, in virtual-screen coordinates.</summary>
    /// <remarks>
    /// A minimized window reports its restore rectangle (its "normal" placement), because
    /// <c>GetWindowRect</c> moves it far off screen while it is iconic.
    /// </remarks>
    public static bool TryGetWindowBounds(IntPtr window, out int x, out int y, out int width, out int height)
    {
        x = y = width = height = 0;

        if (window == IntPtr.Zero || !IsWindow(window))
            return false;

        if (IsIconic(window))
        {
            var placement = WindowPlacement.Create();

            if (!GetWindowPlacement(window, ref placement))
                return false;

            x = placement.Normal.Left;
            y = placement.Normal.Top;
            width = placement.Normal.Right - placement.Normal.Left;
            height = placement.Normal.Bottom - placement.Normal.Top;
            return width > 0 && height > 0;
        }

        if (!GetWindowRect(window, out var rect))
            return false;

        x = rect.Left;
        y = rect.Top;
        width = rect.Right - rect.Left;
        height = rect.Bottom - rect.Top;
        return width > 0 && height > 0;
    }

    private static uint Blend(uint a, uint b, double factor)
    {
        // 0x00RRGGBB in memory as B,G,R,A on little endian; blending bytes separately works for
        // the three colour channels and leaves alpha untouched (opaque after BitBlt/PrintWindow).
        var fb = (uint)(factor * 256);
        var inv = 256u - fb;

        var br = ((((a >> 16) & 0xFF) * inv + ((b >> 16) & 0xFF) * fb) >> 8) & 0xFF;
        var bg = ((((a >> 8) & 0xFF) * inv + ((b >> 8) & 0xFF) * fb) >> 8) & 0xFF;
        var bb = (((a & 0xFF) * inv + (b & 0xFF) * fb) >> 8) & 0xFF;

        return 0xFF000000 | (br << 16) | (bg << 8) | bb;
    }

    /// <summary>Saved window position, used to undo <see cref="TryParkOffscreen"/>.</summary>
    public readonly record struct WindowPosition(int X, int Y, int Width, int Height);

    /// <summary>
    /// Moves a visible window just outside the virtual desktop and returns its old position. The
    /// window keeps painting (GDI/PrintWindow stay usable) while the user no longer sees it - the
    /// closest thing to "mirror a hidden window" without a virtual display driver.
    /// </summary>
    public static bool TryParkOffscreen(IntPtr window, out WindowPosition saved)
    {
        saved = default;

        if (window == IntPtr.Zero || !IsWindow(window) || IsIconic(window))
            return false;

        if (!TryGetWindowBounds(window, out var x, out var y, out var width, out var height))
            return false;

        var right = GetSystemMetrics(SmXVirtualScreen) + GetSystemMetrics(SmCxVirtualScreen);
        saved = new WindowPosition(x, y, width, height);

        return SetWindowPos(window, IntPtr.Zero, right + 16, y, width, height,
            SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
    }

    /// <summary>Puts a parked window back where it was, if it still exists.</summary>
    public static bool TryRestorePosition(IntPtr window, WindowPosition position)
    {
        if (window == IntPtr.Zero || !IsWindow(window))
            return false;

        return SetWindowPos(window, IntPtr.Zero, position.X, position.Y, position.Width, position.Height,
            SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
    }

    public void Dispose() => ReleaseSurface();

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    /// <summary>WINDOWPLACEMENT - the restore rectangle is what matters for minimized windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public Point MinPosition;
        public Point MaxPosition;
        public Rect Normal;

        public static WindowPlacement Create() => new()
        {
            Length = Marshal.SizeOf<WindowPlacement>(),
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(
        IntPtr destination, int x, int y, int width, int height,
        IntPtr source, int sourceX, int sourceY, int raster);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, int flags);

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(
        IntPtr window, ref WindowPlacement placement);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr window);
}
