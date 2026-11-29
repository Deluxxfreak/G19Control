using System.Diagnostics;
using G19Control.App.Localization;
using G19Control.App.Rendering;
using G19Control.Core.Capture;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;

namespace G19Control.App.Capture;

/// <summary>How the mirror grabs its pictures.</summary>
internal enum MirrorMethod
{
    /// <summary>GDI first; Desktop Duplication as soon as GDI only delivers black frames.</summary>
    Auto,

    /// <summary>Only GDI (<c>BitBlt</c>/<c>PrintWindow</c>).</summary>
    Gdi,

    /// <summary>Only the Desktop Duplication API - needed for GPU windows and exclusive fullscreen.</summary>
    Duplication,
}

/// <summary>
/// Copies the primary screen or one window onto the LCD in the background.
/// </summary>
/// <remarks>
/// <para>
/// All capturing happens on a worker thread, including the very first frame - the caller waits
/// for it, so a broken target is reported before the user wonders why the LCD stays black. The
/// LCD pump drops frames it cannot send anyway; the preview buffer is copied under a lock because
/// the WPF dispatcher reads it asynchronously.
/// </para>
/// <para>
/// The Desktop Duplication path keeps the previous picture when the screen does not change, so a
/// static desktop costs neither GPU time nor USB bandwidth.
/// </para>
/// </remarks>
internal sealed class ScreenMirror : IDisposable
{
    private const int BufferSize = DesktopCapture.LcdWidth * DesktopCapture.LcdHeight * 4;

    private enum GrabOutcome
    {
        New,
        Unchanged,
        Failed,
    }

    private readonly DesktopCapture _capture = new();
    private readonly LcdFrame _frame = new();
    private readonly byte[] _latest = new byte[BufferSize];
    private readonly byte[] _rawLatest = new byte[BufferSize];
    private readonly byte[] _composited = new byte[BufferSize];
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _firstFrame = new(false);

    private Thread? _thread;
    private volatile bool _running;
    private CaptureKind _kind;
    private MirrorMethod _method;
    private IntPtr _window;
    private MonitorTarget? _monitor;
    private int _intervalMs;
    private ILcdOutput? _display;
    private Action? _frameArrived;
    private Func<byte[]?>? _overlayProvider;
    private Action<byte[], BackgroundSourceInfo>? _globalLayerComposer;
    private BackgroundSourceInfo _sourceInfo = BackgroundSourceInfo.ForCapture(CaptureKind.Screen);
    private volatile bool _overlayRefreshRequested;
    private DesktopDuplicator? _duplicator;
    private bool _preferDuplication;
    private bool _haveEmitted;
    private long _frames;
    private string? _error;
    private volatile string _active = "";
    private volatile bool _resetRequested;
    private volatile bool _suspendRequested;
    private bool _suspended;
    private readonly ManualResetEventSlim _wake = new(false);
    private long _duplicationFailureStart;
    private int _duplicationFailures;
    private long _duplicationBlockedUntil;

    public bool IsRunning => _running;

    /// <summary>True while the worker deliberately leaves the GPU alone (lock screen/sleep).</summary>
    public bool IsSuspended => _suspended;

    public long Frames => Interlocked.Read(ref _frames);

    public string? LastError => _error;

    /// <summary>Which path delivered the last frame ("GDI" or "Desktop Duplication").</summary>
    public string ActiveMethod => _active;

    public (int Width, int Height) SourceSize =>
        _duplicator is { HasFrame: true } duplicator
            ? duplicator.Size
            : _capture.SourceSize;

    /// <summary>Supplies premultiplied BGRA32 OSD pixels rendered on the UI thread.</summary>
    public void SetOverlayProvider(Func<byte[]?>? provider) => _overlayProvider = provider;

    /// <summary>Supplies the final global-layer blend applied after the OSD on the capture thread.</summary>
    public void SetGlobalLayerComposer(Action<byte[], BackgroundSourceInfo>? composer) =>
        Volatile.Write(ref _globalLayerComposer, composer);

    /// <summary>
    /// Re-composites the last captured picture on the worker thread. Needed because a static
    /// desktop produces no new frames, but the volume OSD must still follow Windows changes.
    /// </summary>
    public void RequestOverlayRefresh() => _overlayRefreshRequested = true;

    public bool Start(
        CaptureKind kind,
        IntPtr window,
        MonitorTarget? monitor,
        int fps,
        MirrorMethod method,
        ILcdOutput? display,
        Action frameArrived,
        out string? error)
    {
        Stop();

        _kind = kind;
        _sourceInfo = BackgroundSourceInfo.ForCapture(kind);
        _window = window;
        _monitor = monitor;
        _method = method;
        _intervalMs = Math.Max(50, 1000 / Math.Clamp(fps, 1, 30));
        _display = display;
        _frameArrived = frameArrived;
        _error = null;
        _frames = 0;
        _preferDuplication = false;
        _haveEmitted = false;
        _active = "";
        _resetRequested = false;
        _suspendRequested = false;
        _suspended = false;
        _wake.Reset();
        _duplicationFailures = 0;
        _duplicationFailureStart = 0;
        _duplicationBlockedUntil = 0;
        _duplicator?.Dispose();
        _duplicator = null;
        _firstFrame.Reset();

        _running = true;
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "g19-screen-mirror",
            Priority = ThreadPriority.Normal,
        };
        _thread.Start();

        // The worker reports its first successful grab (or its failure) - everything that talks
        // to the GPU has to happen on the same thread.
        //
        // A window gets a shorter grace period and is started even without a first frame: a
        // minimized window that does not repaint itself is a normal state (the LCD then keeps
        // whatever it showed), not a reason to let the clock screen take over.
        var wait = _kind == CaptureKind.Window
            ? TimeSpan.FromSeconds(1.5)
            : TimeSpan.FromSeconds(4);

        if (!_firstFrame.Wait(wait))
        {
            if (_kind == CaptureKind.Screen)
            {
                error = _error ?? UiLanguage.T("Aufnahme liefert kein Bild.");
                Stop();
                return false;
            }

            _error = _error ?? UiLanguage.T("Fenster zeichnet sich gerade nicht neu.");
        }

        error = _error;
        return true;
    }

    public void Stop()
    {
        if (!_running)
            return;

        _running = false;
        _suspendRequested = false;

        // Wake the worker from a reset/failure pause so Stop does not wait for the full backoff.
        _wake.Set();

        var joined = _thread?.Join(2000) ?? true;
        _thread = null;

        // Direct3D objects belong to the thread that created them. If the worker did not finish
        // in time, it disposes the duplicator itself when the loop exits; touching it here would
        // be a cross-thread COM release.
        if (joined)
        {
            _duplicator?.Dispose();
            _duplicator = null;
        }

        _display = null;
        _frameArrived = null;
        _monitor = null;
    }

    /// <summary>
    /// Asks the worker to throw its Desktop-Duplication object away and rebuild it. Called after a
    /// display change, a session switch or a lock screen, where the old DXGI object stays alive but
    /// only delivers stale or black pictures.
    /// </summary>
    public void Reset()
    {
        _resetRequested = true;
        _duplicationBlockedUntil = 0;
        _duplicationFailures = 0;
        _duplicationFailureStart = 0;

        // Cut a running settle or failure pause short instead of waiting it out.
        _wake.Set();
    }

    /// <summary>
    /// Stops touching the GPU without ending the mirror. Used while the machine sleeps or the
    /// session is locked: recreating DXGI outputs on the secure desktop in a loop is what made
    /// Windows unstable, and there is nothing useful to capture there anyway.
    /// </summary>
    public void Suspend() => _suspendRequested = true;

    /// <summary>Lets the worker rebuild the duplication after a lock or resume.</summary>
    public void Resume()
    {
        _suspendRequested = false;
        Reset();
    }

    /// <summary>Copies the newest LCD frame into the caller's buffer.</summary>
    public bool CopyLatest(byte[] destination)
    {
        lock (_gate)
        {
            if (destination.Length < BufferSize)
                return false;

            Buffer.BlockCopy(_latest, 0, destination, 0, BufferSize);
            return true;
        }
    }

    private void Run()
    {
        try
        {
            RunLoop();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A throwing worker would otherwise leave IsRunning true forever and the LCD stuck.
            _error = UiLanguage.T("Aufnahme abgebrochen: ") + ex.Message;
        }
        finally
        {
            // The duplicator belongs to this thread, so it is released here even when Stop gave up
            // waiting for the join.
            _duplicator?.Dispose();
            _duplicator = null;
            _firstFrame.Set();
            _running = false;
        }
    }

    /// <summary>Waits without blocking Stop/Reset: a pending signal ends the pause immediately.</summary>
    private void Pause(int milliseconds)
    {
        if (milliseconds <= 0 || !_running)
            return;

        _wake.Wait(milliseconds);
        _wake.Reset();
    }

    private void RunLoop()
    {
        var interval = TimeSpan.FromMilliseconds(_intervalMs);
        var failures = 0;

        while (_running)
        {
            if (_suspendRequested)
            {
                if (!_suspended)
                {
                    _suspended = true;
                    _duplicator?.Dispose();
                    _duplicator = null;
                    _preferDuplication = false;
                    _active = "";
                }

                // Nothing useful exists on the lock screen or during sleep, and repeatedly
                // creating DXGI outputs there is exactly what destabilised the driver.
                Pause(250);
                continue;
            }

            _suspended = false;

            if (_resetRequested)
            {
                _resetRequested = false;
                _duplicator?.Dispose();
                _duplicator = null;
                _preferDuplication = false;

                // Drop the signal that asked for this reset so the settle delay is not skipped.
                _wake.Reset();

                // Give the desktop a moment to settle after unlock/resume before touching the GPU.
                Pause(1500);
            }

            var started = Stopwatch.GetTimestamp();
            var outcome = Grab();

            switch (outcome)
            {
                case GrabOutcome.New:
                    failures = 0;
                    _error = null;
                    _overlayRefreshRequested = false;

                    try
                    {
                        _display?.Submit(_frame);
                    }
                    catch (ObjectDisposedException)
                    {
                        _running = false;
                    }

                    _frameArrived?.Invoke();
                    Interlocked.Increment(ref _frames);
                    _firstFrame.Set();
                    break;

                case GrabOutcome.Unchanged:
                    failures = 0;
                    _error = null;
                    if (_overlayRefreshRequested && _haveEmitted)
                    {
                        _overlayRefreshRequested = false;
                        ReemitOverlay();
                        try
                        {
                            _display?.Submit(_frame);
                        }
                        catch (ObjectDisposedException)
                        {
                            _running = false;
                        }
                    }
                    _firstFrame.Set();
                    break;

                default:
                    failures++;

                    // A single hiccup (mode change, UAC desktop) is normal; a permanent failure
                    // should be visible instead of silently doing nothing.
                    if (failures == 8 && _error is null)
                        _error = UiLanguage.T("Aufnahme liefert kein Bild mehr.");

                    // A window (minimized, closed, protected) keeps the mirror alive so the LCD
                    // stays on the last picture instead of falling back to the clock screen.
                    // Only a whole-screen capture gives up eventually.
                    if (failures > 40 && _kind == CaptureKind.Screen)
                        _running = false;

                    // Do not hammer the driver with ten capture attempts per second while the
                    // session is not ready. The delay grows with the failure count.
                    if (_running)
                        Pause(Math.Min(5000, 300 * failures));

                    break;
            }

            var elapsed = Stopwatch.GetElapsedTime(started);
            var wait = interval - elapsed;

            if (wait > TimeSpan.Zero)
                Pause((int)wait.TotalMilliseconds);
        }
    }


    private GrabOutcome Grab() => _method switch
    {
        MirrorMethod.Gdi => GrabGdi(),
        MirrorMethod.Duplication => GrabDuplication(),
        _ => GrabAuto(),
    };

    /// <summary>
    /// GDI first because it is cheap for ordinary windows. When it only delivers a black hole
    /// (GPU-composited or protected content) the duplication takes over and normally keeps it,
    /// since it is push-based and costs nothing while the screen is idle.
    /// </summary>
    private GrabOutcome GrabAuto()
    {
        // A minimized window is only reachable through PrintWindow: the duplication would show
        // whatever is on the monitor behind it, which is not the window's content.
        if (_kind == CaptureKind.Window && DesktopCapture.IsMinimized(_window))
        {
            var print = GrabGdi();

            if (print == GrabOutcome.New)
                return print;

            _error = UiLanguage.T("Fenster ist minimiert und zeichnet sich nicht selbst neu.");
            return GrabOutcome.Failed;
        }

        if (_preferDuplication)
        {
            var duplicated = GrabDuplication();

            if (duplicated != GrabOutcome.Failed)
                return duplicated;

            _preferDuplication = false;
        }

        var gdi = GrabGdi();

        if (gdi == GrabOutcome.New && !IsBlank())
            return gdi;

        var fallback = GrabDuplication();

        if (fallback != GrabOutcome.Failed)
        {
            _preferDuplication = true;
            return fallback;
        }

        _active = "GDI";
        return gdi;
    }

    private bool IsBlank()
    {
        lock (_gate)
            return DesktopCapture.IsMostlyBlank(_latest);
    }

    /// <summary>
    /// Counts failed duplication attempts and pauses the path after repeated failures. A lock
    /// screen or a sleeping GPU produces several failures in a row; recreating the DXGI output
    /// forever at 10 Hz is not useful and may destabilise the graphics driver.
    /// </summary>
    private void NoteDuplicationFailure(long now)
    {
        _duplicationFailureStart = _duplicationFailureStart == 0
            ? now
            : _duplicationFailureStart;

        if (now - _duplicationFailureStart > 60_000)
        {
            _duplicationFailureStart = now;
            _duplicationFailures = 0;
        }

        _duplicationFailures++;

        if (_duplicationFailures < 5)
            return;

        _duplicationBlockedUntil = now + 60_000;
        _duplicationFailures = 0;
        _duplicationFailureStart = 0;

        _duplicator?.Dispose();
        _duplicator = null;
        _preferDuplication = false;
    }

    private GrabOutcome GrabGdi()
    {
        var ok = _kind == CaptureKind.Window
            ? _capture.TryGrabWindow(_window, out var bgra)
            : _monitor is { } monitor
                ? _capture.TryGrabMonitor(monitor, out bgra)
                : _capture.TryGrabScreen(out bgra);

        if (!ok)
        {
            _error = _kind == CaptureKind.Window
                ? UiLanguage.T("Fenster nicht lesbar (minimiert, geschlossen oder geschützt).")
                : UiLanguage.T("Bildschirm nicht lesbar.");

            return GrabOutcome.Failed;
        }

        // PrintWindow reports success for a minimized window even when the program paints
        // nothing (ordinary case for GPU-rendered or WinUI apps). Submitting that frame would
        // replace the LCD with black, so the old picture is kept instead.
        if (_kind == CaptureKind.Window
            && DesktopCapture.IsMinimized(_window)
            && DesktopCapture.IsMostlyBlank(bgra))
        {
            _error = UiLanguage.T("Fenster minimiert · Programm zeichnet nicht neu, letztes Bild bleibt");
            return GrabOutcome.Failed;
        }

        Emit(bgra);
        _active = "GDI";
        return GrabOutcome.New;
    }

    private GrabOutcome GrabDuplication()
    {
        // Minimized windows are not part of the composed desktop at all.
        if (_kind == CaptureKind.Window && DesktopCapture.IsMinimized(_window))
        {
            _error = UiLanguage.T("Fenster ist minimiert und zeichnet sich nicht selbst neu.");
            return GrabOutcome.Failed;
        }

        var now = Environment.TickCount64;

        if (_duplicationBlockedUntil > now)
        {
            _error = UiLanguage.T("Desktop Duplication pausiert nach mehreren Fehlern.");
            return GrabOutcome.Failed;
        }

        _duplicationBlockedUntil = 0;

        _duplicator ??= new DesktopDuplicator();

        // Which monitor? The one the window sits on - duplicating the wrong output would cut a
        // picture out of an area that is not on the duplicated screen at all.
        var targetX = int.MinValue;
        var targetY = int.MinValue;
        var windowIsVisible = false;
        int left = 0, top = 0, cropWidth = 0, cropHeight = 0;

        if (_kind == CaptureKind.Window)
        {
            windowIsVisible = DesktopCapture.TryGetWindowBounds(
                _window, out left, out top, out cropWidth, out cropHeight);

            if (windowIsVisible)
            {
                targetX = left + cropWidth / 2;
                targetY = top + cropHeight / 2;
            }
        }
        else if (_monitor is { Width: > 0 } monitor)
        {
            targetX = monitor.CenterX;
            targetY = monitor.CenterY;
        }

        var result = _duplicator.TryCapture(targetX, targetY);

        if (result == DuplicationResult.Failed)
        {
            NoteDuplicationFailure(now);
            _error = _duplicator.LastError ?? UiLanguage.T("Desktop Duplication nicht verfügbar.");
            return GrabOutcome.Failed;
        }

        _duplicationFailures = 0;
        _duplicationFailureStart = 0;
        _duplicationBlockedUntil = 0;

        // Nothing moved: the LCD already shows this frame, so neither the GPU nor the USB link
        // has to do any work. The very first attempt still has to be drawn.
        if (result == DuplicationResult.Unchanged && _haveEmitted)
        {
            _active = "Desktop Duplication";
            return GrabOutcome.Unchanged;
        }

        var frame = _duplicator.Frame;

        if (frame is null)
        {
            _error = UiLanguage.T("Desktop Duplication liefert kein Bild.");
            return GrabOutcome.Failed;
        }

        var (width, height) = _duplicator.Size;
        var x = 0;
        var y = 0;
        var w = width;
        var h = height;

        if (_kind == CaptureKind.Window)
        {
            if (!windowIsVisible)
            {
                _error = UiLanguage.T("Fenster nicht lesbar (minimiert oder geschlossen).");
                return GrabOutcome.Failed;
            }

            // GetWindowRect is in virtual-screen pixels, the frame starts at the output's corner.
            x = left - _duplicator.DesktopX;
            y = top - _duplicator.DesktopY;
            w = cropWidth;
            h = cropHeight;
        }
        else if (_monitor is { Width: > 0 } monitor)
        {
            x = monitor.X - _duplicator.DesktopX;
            y = monitor.Y - _duplicator.DesktopY;
            w = monitor.Width;
            h = monitor.Height;
        }

        if (!_capture.ScaleRegion(frame, width, height, x, y, w, h, out var scaled))
        {
            _error = UiLanguage.T("Bildausschnitt nicht lesbar.");
            return GrabOutcome.Failed;
        }

        Emit(scaled);
        _active = "Desktop Duplication";
        return GrabOutcome.New;
    }

    private void Emit(byte[] bgra)
    {
        Buffer.BlockCopy(bgra, 0, _rawLatest, 0, BufferSize);
        ReemitOverlay();
    }

    /// <summary>Rebuilds the composited frame from the last raw capture and the current OSD.</summary>
    private void ReemitOverlay()
    {
        Buffer.BlockCopy(_rawLatest, 0, _composited, 0, BufferSize);
        LcdOverlayCompositor.Apply(_composited, _overlayProvider?.Invoke());
        Volatile.Read(ref _globalLayerComposer)?.Invoke(_composited, _sourceInfo);

        lock (_gate)
            Buffer.BlockCopy(_composited, 0, _latest, 0, BufferSize);

        _frame.BlitFromBgra32(_composited, DesktopCapture.LcdWidth * 4);
        _haveEmitted = true;
    }

    public void Dispose()
    {
        Stop();
        _capture.Dispose();
        _firstFrame.Dispose();
        _wake.Dispose();
    }
}
