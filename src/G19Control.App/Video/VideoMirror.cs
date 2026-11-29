using System.Diagnostics;
using G19Control.App.Localization;
using G19Control.App.Rendering;
using G19Control.Core.Capture;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;
using G19Control.Core.Video;

namespace G19Control.App.Video;

/// <summary>
/// Plays a video file on the LCD in the background.
/// </summary>
/// <remarks>
/// <para>
/// Decoding runs on its own thread; the LCD pump only ever sees the newest frame and drops the
/// ones it cannot send. Sound is not played - the keyboard has no useful speaker and the file is
/// only used as a moving picture.
/// </para>
/// <para>
/// The first frame is awaited before <see cref="Start"/> returns, so an unreadable file is
/// reported instead of leaving the LCD black.
/// </para>
/// </remarks>
internal sealed class VideoMirror : IDisposable
{
    private const int BufferSize = DesktopCapture.LcdWidth * DesktopCapture.LcdHeight * 4;

    private readonly LcdFrame _frame = new();
    private readonly byte[] _latest = new byte[BufferSize];
    private readonly byte[] _composited = new byte[BufferSize];
    private readonly object _gate = new();

    /// <summary>Keeps a held seek key from flushing the decoder before it delivered pictures.</summary>
    private readonly SeekGate _seekGate = new();

    /// <summary>Suppresses the dark keyframe pictures a flushed H.264 decoder can emit after a jump.</summary>
    private readonly DarkFrameGuard _darkGuard = new();

    private readonly ManualResetEventSlim _started = new(false);

    private Thread? _thread;
    private volatile bool _running;
    private ILcdOutput? _display;
    private Action? _frameArrived;
    private Func<byte[]?>? _overlayProvider;
    private Action<byte[], BackgroundSourceInfo>? _globalLayerComposer;
    private long _frames;
    private string? _error;
    private string _path = "";
    private bool _loop;
    private int _fps = 30;
    private (int Width, int Height) _size;
    private volatile bool _paused;
    private bool _skipFrameAfterSeek;
    private bool _audioSeekPending;

    /// <summary>
    /// Raised on the decode thread when the picture lands at a seek target. The owner uses it to
    /// keep the optional host-audio output at the same position as the picture.
    /// </summary>
    public event Action<TimeSpan>? SeekLanded;

    public bool IsRunning => _running;

    public bool IsPaused => _paused;

    public TimeSpan Position => TimeSpan.FromTicks(Volatile.Read(ref _positionTicks));

    public TimeSpan Duration => TimeSpan.FromTicks(Volatile.Read(ref _durationTicks));

    private long _positionTicks;
    private long _durationTicks;

    public long Frames => Interlocked.Read(ref _frames);

    public string? LastError => _error;

    public (int Width, int Height) SourceSize => _size;

    public string FilePath => _path;

    /// <summary>
    /// Supplies premultiplied BGRA32 overlay pixels from the UI thread. The video thread only reads
    /// the returned buffer, so the OSD can follow volume and media keys during direct playback.
    /// </summary>
    public void SetOverlayProvider(Func<byte[]?>? provider) => _overlayProvider = provider;

    /// <summary>Supplies the final global-layer blend applied after the OSD on the decode thread.</summary>
    public void SetGlobalLayerComposer(Action<byte[], BackgroundSourceInfo>? composer) =>
        Volatile.Write(ref _globalLayerComposer, composer);

    public bool Start(
        string path, bool loop, int fps, ILcdOutput? display, Action frameArrived,
        out string? error)
    {
        Stop();

        _path = path;
        _loop = loop;
        _fps = Math.Clamp(fps, 1, 60);
        _display = display;
        _frameArrived = frameArrived;
        _error = null;
        _frames = 0;
        _size = (0, 0);
        _seekGate.Reset();
        _paused = false;
        _skipFrameAfterSeek = false;
        _audioSeekPending = false;
        _darkGuard.Reset();
        Interlocked.Exchange(ref _positionTicks, 0);
        Interlocked.Exchange(ref _durationTicks, 0);
        _running = true;
        _started.Reset();

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "g19-video",
            Priority = ThreadPriority.Normal,
        };
        _thread.Start();

        // Opening a file from a network share can take a while, so this waits longer than the
        // screen mirror.
        if (!_started.Wait(TimeSpan.FromSeconds(20)))
        {
            error = _error ?? UiLanguage.T("Video liefert kein Bild.");
            Stop();
            return false;
        }

        if (_error is not null)
        {
            error = _error;
            Stop();
            return false;
        }

        error = null;
        return true;
    }

    public void Stop()
    {
        if (!_running)
            return;

        _running = false;
        _thread?.Join(3000);
        _thread = null;

        _display = null;
        _frameArrived = null;
    }

    /// <summary>Pauses the decode loop while keeping the device and the current frame.</summary>
    public void Pause() => _paused = true;

    public void Resume() => _paused = false;

    /// <summary>
    /// Requests a relative position change. Repeated requests accumulate from the last requested
    /// target so an early keyframe landing cannot stall a held seek key.
    /// </summary>
    public void Seek(TimeSpan delta)
    {
        var current = _seekGate.Pending ?? _seekGate.Anchor ?? Position;
        var target = TimeSpan.FromTicks(
            Math.Clamp((current + delta).Ticks, 0, Math.Max(0, Duration.Ticks)));
        Volatile.Write(ref _positionTicks, target.Ticks);
        _seekGate.Request(target);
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
        var player = new VideoPlayer(_path);

        try
        {
            if (!player.Open())
            {
                _error = player.LastError ?? UiLanguage.T("Video nicht lesbar.");
                return;
            }

            _size = player.Size;
            Interlocked.Exchange(ref _durationTicks, player.Duration.Ticks);

            var clock = Stopwatch.StartNew();
            var pacer = new VideoPacer(_fps);

            while (_running)
            {
                if (_paused)
                {
                    Thread.Sleep(20);
                    clock.Restart();
                    continue;
                }

                if (_seekGate.Take() is { } target)
                {
                    // Both jump modes can emit dark pictures while the decoder settles. Re-arm the
                    // guard on every pulse so a held key never lets one of those reach the LCD.
                    _darkGuard.Arm();

                    // A held forward key skips samples instead of flushing the reader, so the
                    // decoder keeps producing pictures even when the file's seek index is coarse.
                    var continuous = _seekGate.Continuous
                        && target > TimeSpan.FromTicks(player.LastTimestamp);
                    if (continuous)
                    {
                        player.SkipTo(target, _seekGate.FrameProduced);
                        _skipFrameAfterSeek = false;

                        // Sync the host audio once when the held key stops and the picture lands.
                        _audioSeekPending = true;
                    }
                    else if (player.Seek(target))
                    {
                        _skipFrameAfterSeek = true;
                        SeekLanded?.Invoke(target);
                    }

                    pacer.Reset();
                    clock.Restart();
                }

                if (!player.TryReadFrame(out var bgra))
                {
                    if (player.EndOfStream)
                    {
                        if (!_loop)
                            break;

                        if (!player.Rewind())
                        {
                            _error = player.LastError ?? UiLanguage.T("Video nicht erneut lesbar.");
                            break;
                        }

                        pacer.Reset();
                        clock.Restart();
                        continue;
                    }

                    if (player.LastError is { } problem)
                    {
                        _error = problem;
                        break;
                    }

                    // A decoder tick without a picture is normal (stream change); do not spin.
                    Thread.Sleep(5);
                    continue;
                }

                if (bgra is null)
                {
                    Thread.Sleep(5);
                    continue;
                }

                // The decoder delivered a picture for the active jump. Count it even when the
                // pacer drops it, so the next queued jump waits for frames, not wall-clock time.
                _seekGate.FrameProduced();
                _seekGate.ReportPosition(player.LastTimestamp);

                if (_audioSeekPending && (_seekGate.Anchor is null || player.EndOfStream))
                {
                    _audioSeekPending = false;
                    SeekLanded?.Invoke(TimeSpan.FromTicks(player.LastTimestamp));
                }

                // The first frame after a flush can be a dark keyframe artefact; keep the last
                // good picture on the LCD instead of showing a black flash.
                if (_skipFrameAfterSeek)
                {
                    _skipFrameAfterSeek = false;
                    Interlocked.Exchange(ref _positionTicks, player.LastTimestamp);
                    continue;
                }

                // Keep the last good picture while any further dark keyframe artefacts pass by.
                if (_darkGuard.ShouldSuppress(bgra))
                {
                    Interlocked.Exchange(ref _positionTicks, player.LastTimestamp);
                    continue;
                }

                // Drop pictures that cannot fit the requested rate; the decoder still advances so
                // the clip keeps its real duration.
                if (pacer.Accept(player.LastTimestamp) is not { } due)
                    continue;

                Interlocked.Exchange(ref _positionTicks, player.LastTimestamp);
                Interlocked.Exchange(ref _durationTicks, player.Duration.Ticks);

                if (!WaitUntil(clock, due))
                    break;

                Emit(bgra);

                try
                {
                    _display?.Submit(_frame);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                Interlocked.Increment(ref _frames);
                _frameArrived?.Invoke();
                _started.Set();
            }
        }
        finally
        {
            player.Dispose();
            _running = false;
            _started.Set();
        }
    }

    /// <summary>Waits for the next presentation time in small slices so Stop() stays responsive.</summary>
    private bool WaitUntil(Stopwatch clock, TimeSpan due)
    {
        while (_running)
        {
            var wait = due - clock.Elapsed;

            if (wait <= TimeSpan.Zero)
                return true;

            Thread.Sleep(wait > TimeSpan.FromMilliseconds(40) ? 40 : (int)Math.Ceiling(wait.TotalMilliseconds));
        }

        return false;
    }

    private void Emit(byte[] bgra)
    {
        Buffer.BlockCopy(bgra, 0, _composited, 0, BufferSize);
        LcdOverlayCompositor.Apply(_composited, _overlayProvider?.Invoke());
        Volatile.Read(ref _globalLayerComposer)?.Invoke(_composited, BackgroundSourceInfo.ForVideo());

        lock (_gate)
            Buffer.BlockCopy(_composited, 0, _latest, 0, BufferSize);

        _frame.BlitFromBgra32(_composited, DesktopCapture.LcdWidth * 4);
    }

    public void Dispose()
    {
        Stop();
        _started.Dispose();
    }
}
