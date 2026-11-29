using System.Diagnostics;

namespace G19Control.Core.Lcd;

/// <summary>
/// Counters of the LCD sender thread.
/// </summary>
/// <remarks>
/// The milliseconds values are the frame write round trip only, not a frame rate. A full
/// frame takes about 13 ms on the overlapped bulk path (docs/protocol-notes.md); the achieved
/// rate is measured by sampling <see cref="FramesSent"/> over time instead.
/// </remarks>
public readonly record struct LcdDisplayStats(
    long FramesSent,
    long FramesSkipped,
    double LastSubmitMilliseconds,
    double AverageSubmitMilliseconds);

/// <summary>
/// Asynchronous frame pump for the G19 LCD.
/// </summary>
/// <remarks>
/// <para>
/// Producers call <see cref="Submit"/> as often as they like; the pump only ever transfers the
/// newest pending frame and drops everything in between. A frame that is byte-identical to the
/// previous one is not transmitted at all, which keeps the USB link free for static screens.
/// </para>
/// <para>
/// Transfers run on a dedicated below-normal thread, so a 13 ms bulk write never blocks the UI.
/// </para>
/// </remarks>
public sealed class LcdDisplay : ILcdOutput
{
    private readonly ILcdDevice _device;
    private readonly Thread _worker;
    private readonly AutoResetEvent _signal = new(false);
    private readonly object _gate = new();

    private byte[]? _pending;
    private byte[]? _spare;
    private bool _hasPending;
    private bool _disposed;
    private string? _lastError;

    /// <summary>Raised once after several consecutive failed frame transfers.</summary>
    public event Action<ILcdOutput>? Lost;

    private const int LostAfterFailures = 3;

    private int _consecutiveFailures;
    private bool _lostRaised;

    private long _framesSent;
    private long _framesSkipped;
    private double _lastFrameMs;
    private double _averageFrameMs;
    private ulong _lastHash;

    public LcdDisplay(ILcdDevice device)
    {
        _device = device;
        _worker = new Thread(Run)
        {
            IsBackground = true,
            Name = "g19-lcd-sender",
            Priority = ThreadPriority.BelowNormal,
        };
        _worker.Start();
    }

    /// <summary>Last transmit error, or null after a successful frame.</summary>
    public string? LastError
    {
        get { lock (_gate) return _lastError; }
    }

    /// <summary>True once <see cref="Lost"/> has been raised and no frame got through since.</summary>
    public bool IsLost
    {
        get { lock (_gate) return _lostRaised; }
    }

    public LcdDisplayStats Stats
    {
        get
        {
            lock (_gate)
                return new LcdDisplayStats(_framesSent, _framesSkipped, _lastFrameMs, _averageFrameMs);
        }
    }

    /// <summary>Queues a frame. Returns false when an identical frame is already pending.</summary>
    public bool Submit(LcdFrame frame) => Submit(frame.Buffer);

    /// <summary>Queues a frame. Returns false when an identical frame is already pending.</summary>
    public bool Submit(ReadOnlySpan<byte> frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (frame.Length != LcdFrame.FrameByteCount)
        {
            throw new ArgumentException(
                $"LCD frames must be {LcdFrame.FrameByteCount} bytes, got {frame.Length}.",
                nameof(frame));
        }

        lock (_gate)
        {
            if (_hasPending && _pending is { } current && current.AsSpan().SequenceEqual(frame))
                return false;

            byte[] target;
            if (_hasPending && _pending is { } old)
            {
                // the pending frame was never handed to the worker, so its buffer can be reused
                target = old;
                _pending = null;
                _hasPending = false;
            }
            else
            {
                target = _spare ?? new byte[LcdFrame.FrameByteCount];
                _spare = null;
            }

            frame.CopyTo(target);
            _pending = target;
            _hasPending = true;
        }

        _signal.Set();
        return true;
    }

    private void Run()
    {
        var stopwatch = new Stopwatch();

        while (true)
        {
            _signal.WaitOne();

            byte[] frame;
            lock (_gate)
            {
                if (_disposed)
                    return;

                if (!_hasPending || _pending is null)
                    continue;

                frame = _pending;
                _pending = null;
                _hasPending = false;
            }

            var hash = Hash(frame);

            if (hash != _lastHash)
            {
                stopwatch.Restart();
                try
                {
                    _device.SendFrame(frame);
                    stopwatch.Stop();

                    lock (_gate)
                    {
                        _lastHash = hash;
                        _framesSent++;
                        _lastFrameMs = stopwatch.Elapsed.TotalMilliseconds;
                        _averageFrameMs = _averageFrameMs == 0
                            ? _lastFrameMs
                            : _averageFrameMs * 0.8 + _lastFrameMs * 0.2;
                        _lastError = null;
                        _consecutiveFailures = 0;
                        _lostRaised = false;
                    }
                }
                catch (Exception ex)
                {
                    var notify = false;

                    lock (_gate)
                    {
                        _lastError = ex.Message;
                        _consecutiveFailures++;

                        // The handle often survives a standby without an error until the next
                        // write, so the failures are what tell us the link is gone.
                        if (_consecutiveFailures >= LostAfterFailures && !_lostRaised)
                        {
                            _lostRaised = true;
                            notify = true;
                        }
                    }

                    if (notify)
                        Lost?.Invoke(this);
                }
            }
            else
            {
                lock (_gate)
                    _framesSkipped++;
            }

            lock (_gate)
            {
                if (_spare is null)
                    _spare = frame;
            }
        }
    }

    private static ulong Hash(ReadOnlySpan<byte> data)
    {
        // FNV-1a 64: fast enough at LCD frame rates and good enough to detect duplicate frames.
        const ulong offset = 14695981039346656037;
        const ulong prime = 1099511628211;

        var hash = offset;
        foreach (var value in data)
        {
            hash ^= value;
            hash *= prime;
        }

        return hash;
    }

    /// <summary>Stops the pump thread. The device itself stays open and is not disposed.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _signal.Set();
        _worker.Join(1500);
        _signal.Dispose();
    }
}
