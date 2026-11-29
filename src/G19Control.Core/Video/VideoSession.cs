using G19Control.Localization;
using System.Diagnostics;
using G19Control.Core.Capture;

namespace G19Control.Core.Video;

/// <summary>
/// Playback state of one video widget. Mirrors the proven <c>MediaCache</c> worker (own decode
/// thread, only the newest LCD frame published) and adds the controls the LCD keys need: pause,
/// stop, seek and an optional host-audio output. No UI types are used here.
/// </summary>
public sealed class VideoSession : IDisposable
{
    private const int BufferSize = DesktopCapture.LcdWidth * DesktopCapture.LcdHeight * 4;

    private readonly VideoTargetDescriptor _target;
    private readonly VideoPacer _pacer;
    private readonly object _gate = new();

    /// <summary>
    /// Keeps repeated jumps from outrunning the decoder. The jump itself runs on the decode thread
    /// so the reader is never used from two threads at once.
    /// </summary>
    private readonly SeekGate _seekGate = new();

    /// <summary>Suppresses the dark keyframe pictures a flushed H.264 decoder can emit after a jump.</summary>
    private readonly DarkFrameGuard _darkGuard = new();

    private VideoPlayer? _player;
    private Thread? _thread;
    private HostAudioOutput? _audio;
    private volatile bool _running;
    private volatile bool _paused;

    /// <summary>
    /// The decoder's scaler reuses one array. Publishing that array directly lets the renderer copy
    /// pixels while the next frame is written into them, which shows up as black/torn pictures on the
    /// LCD. Three owned buffers keep the published frame stable for the whole renderer pass.
    /// </summary>
    private readonly byte[][] _frameBuffers =
    [
        new byte[BufferSize], new byte[BufferSize], new byte[BufferSize]
    ];
    private int _nextBuffer;
    private byte[]? _frame;
    private long _frameVersion;
    private long _positionTicks;
    private bool _skipFrameAfterSeek;
    private bool _audioSyncPending;

    public VideoSession(VideoTargetDescriptor target)
    {
        _target = target;
        _pacer = new VideoPacer(target.Widget.Fps);
    }

    public string Key => _target.Key;

    public string Path => _target.ResolvedPath;

    public string Title => _target.Title;

    public bool Loop => _target.Widget.Loop;

    public bool IsRunning => _running;

    public bool IsPaused => _paused;

    public byte[]? Frame => Volatile.Read(ref _frame);

    /// <summary>
    /// Increments whenever a new picture is published. Callers still need the version because the
    /// published array is one of a small rotating set and the pixels change without a new reference.
    /// </summary>
    public long FrameVersion => Interlocked.Read(ref _frameVersion);

    public TimeSpan Position => TimeSpan.FromTicks(Interlocked.Read(ref _positionTicks));

    public TimeSpan Duration => Volatile.Read(ref _player)?.Duration ?? TimeSpan.Zero;

    public string? LastError { get; private set; }

    /// <summary>Changes the widget's volume first, then forwards it to a live audio output.</summary>
    public int SetVolume(int volume)
    {
        var clamped = Math.Clamp(volume, 0, 100);
        _target.Widget.Volume = clamped;
        _audio?.SetVolume(clamped);
        return clamped;
    }

    /// <summary>Starts the decode thread. Invalid paths set <see cref="LastError"/>.</summary>
    public bool Start()
    {
        if (_running || !File.Exists(_target.ResolvedPath))
            return false;

        LastError = null;
        _running = true;
        _paused = false;
        _skipFrameAfterSeek = false;
        _audioSyncPending = false;
        _darkGuard.Reset();
        _thread = new Thread(Run) { IsBackground = true, Name = "g19-video-widget" };
        _thread.Start();
        return true;
    }

    public void Pause()
    {
        if (!_running || _paused)
            return;

        _paused = true;
        _audio?.Pause();
    }

    public void Resume()
    {
        if (!_running || !_paused)
            return;

        _paused = false;
        _audio?.Resume();
    }

    /// <summary>Stop clears the frame and the position; start from the beginning again.</summary>
    public void Stop()
    {
        if (!_running)
            return;

        _running = false;
        _paused = false;
        _bufferDone.Set();

        if (_thread is not null && Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(2));
            _thread = null;
        }

        Volatile.Write(ref _frame, null);
        Interlocked.Increment(ref _frameVersion);
        Interlocked.Exchange(ref _positionTicks, 0);
        _seekGate.Reset();
        _skipFrameAfterSeek = false;
        _audioSyncPending = false;
        DetachAudio();
    }

    /// <summary>
    /// Requests a position change. The decoder applies it on its own thread once the previous jump
    /// has produced a frame; repeated requests accumulate from the last requested target instead of
    /// restarting from an earlier keyframe the decoder happened to land on.
    /// </summary>
    public void Seek(TimeSpan delta, bool absolute = false)
    {
        var maximum = Duration;
        var current = _seekGate.Pending ?? _seekGate.Anchor ?? Position;
        var target = absolute ? delta : current + delta;
        target = TimeSpan.FromTicks(Math.Clamp(target.Ticks, 0, Math.Max(0, maximum.Ticks)));

        // Publish the requested position immediately so the OSD follows a held key; the decode
        // thread corrects it to the real frame timestamp once the jump lands.
        Interlocked.Exchange(ref _positionTicks, target.Ticks);
        _seekGate.Request(target);
    }

    /// <summary>Attaches host audio only for an opted-in widget; safe to call repeatedly.</summary>
    public void AttachAudio()
    {
        if (_audio is not null || !_target.Widget.HostAudioEnabled)
            return;

        if (!_running)
            Start();

        var output = new HostAudioOutput(_target.ResolvedPath, _target.Widget.Volume, Loop);
        if (!output.Start())
        {
            LastError = output.LastError ?? Translator.T("Audioausgabe nicht verfügbar.");
            output.Dispose();
            return;
        }

        _audio = output;
        if (_paused)
            _audio.Pause();
    }

    /// <summary>Removes the audio output; there is never more than one per session.</summary>
    public void DetachAudio()
    {
        var output = Interlocked.Exchange(ref _audio, null);
        output?.Dispose();
    }

    private readonly ManualResetEventSlim _bufferDone = new(false);

    private void Run()
    {
        var clock = Stopwatch.StartNew();

        try
        {
            while (_running)
            {
                if (_paused)
                {
                    Thread.Sleep(20);
                    clock.Restart();
                    continue;
                }

                if (Volatile.Read(ref _player) is null)
                {
                    var fresh = new VideoPlayer(_target.ResolvedPath);
                    if (!fresh.Open())
                    {
                        LastError = fresh.LastError ?? Translator.T("Video nicht lesbar.");
                        fresh.Dispose();
                        break;
                    }

                    Volatile.Write(ref _player, fresh);
                    _pacer.Reset();
                }

                var player = Volatile.Read(ref _player)!;

                // A jump is a keyframe decode, so it belongs on this thread and must wait until
                // the previous jump produced a picture. A held forward key skips samples instead of
                // flushing: the decoder keeps delivering pictures and even files with a broken seek
                // index keep moving. Backward and single jumps still use the precise reader seek.
                if (_seekGate.Take() is { } target)
                {
                    var continuous = _seekGate.Continuous
                        && target > TimeSpan.FromTicks(player.LastTimestamp);
                    // Both jump modes can emit dark pictures while the decoder settles. Re-arm the
                    // guard on every pulse so a held key never lets one of those reach the LCD.
                    _darkGuard.Arm();

                    if (continuous)
                    {
                        player.SkipTo(target, _seekGate.FrameProduced);
                        _skipFrameAfterSeek = false;

                        // A held key does not seek the audio on every pulse; sync once when the
                        // decoder actually lands on the final target (see below).
                        _audioSyncPending = true;
                    }
                    else
                    {
                        player.Seek(target);
                        // The first frame after a flush can be a decoder artefact (black on H.264).
                        _skipFrameAfterSeek = true;
                    }

                    _pacer.Reset();
                    Interlocked.Exchange(ref _positionTicks, target.Ticks);
                    if (!continuous)
                        _audio?.Seek(target);
                }

                if (!player.TryReadFrame(out var frame))
                {
                    if (player.EndOfStream)
                    {
                        if (Loop)
                        {
                            player.Rewind();
                            _pacer.Reset();
                            Interlocked.Exchange(ref _positionTicks, 0);
                            clock.Restart();
                            continue;
                        }

                        // The last picture stays visible, as with the dedicated video player.
                        break;
                    }

                    Thread.Sleep(5);
                    continue;
                }

                // The decoder delivered a picture for the current target; the next queued jump
                // may now be applied even if the pacer drops this particular frame.
                _seekGate.FrameProduced();
                _seekGate.ReportPosition(player.LastTimestamp);

                if (_audioSyncPending && (_seekGate.Anchor is null || player.EndOfStream))
                {
                    _audioSyncPending = false;
                    _audio?.Seek(TimeSpan.FromTicks(player.LastTimestamp));
                }

                // A single jump flushes the reader; its first frame can be a dark keyframe artefact.
                // Drop only that one picture and keep the last good frame on the LCD.
                if (_skipFrameAfterSeek)
                {
                    _skipFrameAfterSeek = false;
                    Interlocked.Exchange(ref _positionTicks, player.LastTimestamp);
                    continue;
                }

                // A single flushed picture is not always the whole story: keep the last good frame
                // on the LCD while any further dark keyframe artefacts pass by.
                if (_darkGuard.ShouldSuppress(frame))
                {
                    Interlocked.Exchange(ref _positionTicks, player.LastTimestamp);
                    continue;
                }

                var due = _pacer.Accept(player.LastTimestamp);
                if (due is null)
                    continue;

                Interlocked.Exchange(ref _positionTicks, player.LastTimestamp);
                if (frame is not null)
                {
                    var published = _frameBuffers[_nextBuffer];
                    _nextBuffer = (_nextBuffer + 1) % _frameBuffers.Length;
                    Buffer.BlockCopy(frame, 0, published, 0, BufferSize);
                    Volatile.Write(ref _frame, published);
                    Interlocked.Increment(ref _frameVersion);
                }

                WaitUntil(clock, due.Value);
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            _running = false;
            DetachAudio();
            Volatile.Read(ref _player)?.Dispose();
            Volatile.Write(ref _player, null);
        }
    }

    /// <summary>Waits until the media clock reaches the frame's due time, in short slices.</summary>
    private void WaitUntil(Stopwatch clock, TimeSpan due)
    {
        while (_running && !_paused)
        {
            var remaining = due - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
                return;

            var delay = remaining > TimeSpan.FromMilliseconds(40)
                ? TimeSpan.FromMilliseconds(40)
                : remaining;
            Thread.Sleep(delay);
        }
    }

    public void Dispose()
    {
        Stop();
        Volatile.Read(ref _player)?.Dispose();
        Volatile.Write(ref _player, null);
        _bufferDone.Dispose();
    }
}
