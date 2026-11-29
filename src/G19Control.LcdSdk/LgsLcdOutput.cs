using G19Control.Localization;
using System.Diagnostics;
using System.Runtime.InteropServices;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;
using Microsoft.Win32;

namespace G19Control.LcdSdk;

/// <summary>
/// LGS SDK client that writes the LCD through LCore and reports the seven navigation keys.
/// </summary>
/// <remarks>
/// <para>
/// <c>LogitechLcd.dll</c> creates a hidden window on the thread that calls <c>LogiLcdInit</c>.
/// This class therefore owns a dedicated STA thread with a Win32 message pump. The pipe client
/// (<c>LgLcdApi.dll</c>) pushes the button mask into a global which <c>LogiLcdIsButtonPressed</c>
/// reads, so polling is enough once messages are pumped.
/// </para>
/// <para>
/// The SDK expects a 320 x 240, 32-bpp top-down bitmap with a stride of 1280 bytes, which is
/// exactly the BGRA layout produced by <see cref="LcdFrame.CopyToBgra32"/>. Sending frames
/// through the SDK makes LCore the only writer of the display; the direct HID writer is not
/// used in this mode.
/// </para>
/// </remarks>
public sealed class LgsLcdOutput : ILcdOutput
{
    private const int LcdTypeColor = 2;
    private const int BgraStride = LcdFrame.Width * 4;
    private const uint LoadWithAlteredSearchPath = 0x00000008;
    private const uint PmRemove = 0x0001;
    private const uint WmAppExit = 0x8001;

    // Masks measured with g19hid lcdkeys (docs/TESTING.md 4.2). "Settings" has no mask.
    private static readonly (int Mask, G19Key Key)[] Buttons =
    [
        (0x001000, G19Key.LcdUp),
        (0x002000, G19Key.LcdDown),
        (0x000100, G19Key.LcdLeft),
        (0x000200, G19Key.LcdRight),
        (0x004000, G19Key.LcdMenu),
        (0x000800, G19Key.LcdBack),
        (0x000400, G19Key.LcdOk),
    ];

    private readonly InitDelegate _init;
    private readonly BoolIntDelegate _connected;
    private readonly IsButtonPressedDelegate _isButtonPressed;
    private readonly SetBackgroundDelegate _setBackground;
    private readonly UpdateDelegate _update;
    private readonly ShutdownDelegate _shutdown;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _gate = new();
    private readonly LcdFrame _scratch = new();
    private readonly byte[] _bitmap = new byte[LcdFrame.Width * LcdFrame.Height * 4];
    private readonly GCHandle _bitmapHandle;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private byte[]? _pending;
    private bool _initialized;
    private volatile bool _stop;
    private bool _disposed;
    private long _lastUpdateMs = -1000;
    private long _framesSent;
    private long _framesSkipped;
    private double _lastFrameMs;
    private double _averageFrameMs;
    private string? _lastError;
    private bool _lost;

    private LgsLcdOutput(
        string dllPath,
        IntPtr library,
        InitDelegate init,
        BoolIntDelegate connected,
        IsButtonPressedDelegate isButtonPressed,
        SetBackgroundDelegate setBackground,
        UpdateDelegate update,
        ShutdownDelegate shutdown)
    {
        DllPath = dllPath;
        _library = library;
        _init = init;
        _connected = connected;
        _isButtonPressed = isButtonPressed;
        _setBackground = setBackground;
        _update = update;
        _shutdown = shutdown;
        _bitmapHandle = GCHandle.Alloc(_bitmap, GCHandleType.Pinned);

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "g19-lgs-sdk",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        _ready.Wait(TimeSpan.FromSeconds(10));
    }

    private readonly IntPtr _library;

    /// <summary>Resolved SDK DLL path, for diagnostics.</summary>
    public string DllPath { get; }

    /// <summary>True after a successful <c>LogiLcdInit</c> and colour-LCD connection check.</summary>
    public bool IsInitialized => Volatile.Read(ref _initialized);

    /// <summary>Raised for every LCD-button transition on the SDK thread.</summary>
    public event Action<G19KeyEvent>? LcdKeyChanged;

    /// <inheritdoc />
    public event Action<ILcdOutput>? Lost;

    /// <inheritdoc />
    public string? LastError
    {
        get { lock (_gate) return _lastError; }
    }

    /// <inheritdoc />
    public bool IsLost
    {
        get { lock (_gate) return _lost; }
    }

    /// <inheritdoc />
    public LcdDisplayStats Stats
    {
        get
        {
            lock (_gate)
                return new LcdDisplayStats(_framesSent, _framesSkipped, _lastFrameMs, _averageFrameMs);
        }
    }

    /// <summary>
    /// Creates the SDK client when LGS is installed and a colour LCD is connected through LCore.
    /// Returns null with an error message when the SDK is unavailable; never throws.
    /// </summary>
    public static LgsLcdOutput? TryCreate(out string? error)
    {
        error = null;
        string? path;
        try
        {
            path = FindSdkPath();
        }
        catch (Exception ex)
        {
            error = Translator.TFormat($"SDK-Pfad nicht lesbar: {ex.Message}");
            return null;
        }

        if (path is null)
        {
            error = Translator.T("LogitechLcd.dll nicht gefunden (LGS SDK fehlt).");
            return null;
        }

        var library = NativeMethods.LoadLibraryEx(path, IntPtr.Zero, LoadWithAlteredSearchPath);
        if (library == IntPtr.Zero)
        {
            error = Translator.TFormat($"LoadLibrary fehlgeschlagen (win32={Marshal.GetLastWin32Error()}).");
            return null;
        }

        try
        {
            var client = new LgsLcdOutput(
                path,
                library,
                GetProc<InitDelegate>(library, "LogiLcdInit"),
                GetProc<BoolIntDelegate>(library, "LogiLcdIsConnected"),
                GetProc<IsButtonPressedDelegate>(library, "LogiLcdIsButtonPressed"),
                GetProc<SetBackgroundDelegate>(library, "LogiLcdColorSetBackground"),
                GetProc<UpdateDelegate>(library, "LogiLcdUpdate"),
                GetProc<ShutdownDelegate>(library, "LogiLcdShutdown"));

            if (!client.IsInitialized)
            {
                error = client.LastError ?? Translator.T("LGS-SDK-Initialisierung fehlgeschlagen.");
                client.Dispose();
                return null;
            }

            return client;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            NativeMethods.FreeLibrary(library);
            return null;
        }
    }

    /// <inheritdoc />
    public bool Submit(LcdFrame frame) => Submit(frame.Buffer);

    /// <inheritdoc />
    public bool Submit(ReadOnlySpan<byte> frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (frame.Length != LcdFrame.FrameByteCount)
            throw new ArgumentException($"frame must be {LcdFrame.FrameByteCount} bytes", nameof(frame));

        lock (_gate)
        {
            if (_pending is { } current && current.AsSpan().SequenceEqual(frame))
                return false;

            var target = _pending ??= new byte[LcdFrame.FrameByteCount];
            frame.CopyTo(target);
        }

        return true;
    }

    private void Run()
    {
        var comInitialized = false;
        try
        {
            // LgLcdApi.dll is a COM server client; the SDK expects an initialized apartment.
            comInitialized = NativeMethods.CoInitializeEx(IntPtr.Zero, 0x00000002) >= 0; // COINIT_APARTMENTTHREADED

            if (!_init("G19Control", LcdTypeColor))
            {
                Fail(Translator.T("LogiLcdInit fehlgeschlagen (LCore läuft nicht?)."));
                return;
            }

            if (!_connected(LcdTypeColor))
            {
                _shutdown();
                Fail(Translator.T("Kein Farb-LCD über die Logitech LCD API verbunden."));
                return;
            }

            Volatile.Write(ref _initialized, true);
            _ready.Set();
            Poll();
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
        }
        finally
        {
            try
            {
                if (_initialized)
                    _shutdown();
            }
            catch
            {
                // Shutdown is best effort; the pipe may already be gone.
            }

            if (comInitialized)
                NativeMethods.CoUninitialize();

            NativeMethods.FreeLibrary(_library);
            _ready.Set();
        }
    }

    private void Poll()
    {
        var previous = 0;

        while (!_stop)
        {
            PumpMessages();

            var now = _clock.ElapsedMilliseconds;

            // The SDK refreshes button notifications during the update round trip. 30 Hz is
            // enough for navigation and keeps the pipe traffic at roughly 7 MB/s.
            if (now - _lastUpdateMs >= 33)
            {
                UpdateFrame(now);
                _lastUpdateMs = now;
            }

            var mask = 0;
            foreach (var (bit, _) in Buttons)
            {
                if (_isButtonPressed(bit))
                    mask |= bit;
            }

            if (mask == previous)
                continue;

            var changed = mask ^ previous;
            foreach (var (bit, key) in Buttons)
            {
                if ((changed & bit) == 0)
                    continue;

                LcdKeyChanged?.Invoke(new G19KeyEvent(
                    key, (mask & bit) != 0, DateTimeOffset.UtcNow, (ushort)mask));
            }

            previous = mask;
        }
    }

    private void UpdateFrame(long now)
    {
        byte[]? frame = null;
        lock (_gate)
        {
            if (_pending is not null)
            {
                frame = _pending;
                _pending = null;
            }
        }

        if (frame is not null)
        {
            _scratch.Load(frame);
            _scratch.CopyToBgra32(_bitmap, BgraStride);
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            if (frame is not null)
                _setBackground(_bitmapHandle.AddrOfPinnedObject());

            _update();

            lock (_gate)
            {
                if (frame is not null)
                    _framesSent++;
                else
                    _framesSkipped++;

                var elapsed = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
                _lastFrameMs = elapsed;
                _averageFrameMs = _averageFrameMs == 0 ? elapsed : _averageFrameMs * 0.8 + elapsed * 0.2;
                _lastError = null;
                _lost = false;
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _lastError = ex.Message;
                _lost = true;
            }

            Lost?.Invoke(this);
        }

        // The managed frame buffer may be reused after the SDK has copied it into GDI+.
        if (frame is not null)
        {
            lock (_gate)
                _pending ??= frame;
        }
    }

    private void Fail(string message)
    {
        lock (_gate)
        {
            _lastError = message;
            _lost = true;
        }
    }

    private static void PumpMessages()
    {
        while (NativeMethods.PeekMessage(out var message, IntPtr.Zero, 0, 0, PmRemove))
        {
            if (message.MessageId == WmAppExit)
            {
                NativeMethods.PostQuitMessage(0);
                continue;
            }

            NativeMethods.TranslateMessage(in message);
            NativeMethods.DispatchMessage(in message);
        }

        Thread.Sleep(2);
    }

    private static T GetProc<T>(IntPtr library, string name) where T : Delegate
    {
        var address = NativeMethods.GetProcAddress(library, name);
        if (address == IntPtr.Zero)
            throw new InvalidOperationException(Translator.TFormat($"Export {name} fehlt in LogitechLcd.dll."));

        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private static string? FindSdkPath()
    {
        const string clsid = @"SOFTWARE\Classes\CLSID\{D0E790A5-01A7-49AE-AE0B-E986BDD0C21B}\ServerBinary";
        using (var key = Registry.LocalMachine.OpenSubKey(clsid))
        {
            var registered = key?.GetValue(string.Empty) as string;
            if (!string.IsNullOrWhiteSpace(registered) && File.Exists(registered))
                return registered;
        }

        const string relative = @"Logitech Gaming Software\SDK\LCD\x64\LogitechLcd.dll";
        foreach (var root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        })
        {
            var candidate = Path.Combine(root, relative);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _stop = true;

        if (_thread.IsAlive && _thread.ManagedThreadId != Environment.CurrentManagedThreadId)
        {
            NativeMethods.PostThreadMessage(_thread.ManagedThreadId, WmAppExit, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(3000);
        }

        // The worker reads the pinned bitmap through _bitmapHandle in UpdateFrame. If the join
        // timed out (or Dispose was called from the worker itself) the thread can still touch it,
        // so releasing here would be a use-after-free. Leaking the pinned buffer is safer than
        // crashing the host; _ready is left allocated for the same reason.
        if (_thread.IsAlive)
            return;

        if (_bitmapHandle.IsAllocated)
            _bitmapHandle.Free();

        _ready.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Handle;
        public uint MessageId;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public Point Point;
        public uint Private;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool InitDelegate(string friendlyName, int lcdType);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool BoolIntDelegate(int value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool IsButtonPressedDelegate(int button);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool SetBackgroundDelegate(IntPtr bitmap);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void UpdateDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ShutdownDelegate();

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FreeLibrary(IntPtr library);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr library, string name);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PeekMessage(out Message message, IntPtr window, uint filterMin, uint filterMax, uint removeMessage);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TranslateMessage(in Message message);

        [DllImport("user32.dll")]
        public static extern IntPtr DispatchMessage(in Message message);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostThreadMessage(int threadId, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern void PostQuitMessage(int exitCode);

        [DllImport("ole32.dll")]
        public static extern int CoInitializeEx(IntPtr reserved, uint coInit);

        [DllImport("ole32.dll")]
        public static extern void CoUninitialize();
    }
}
