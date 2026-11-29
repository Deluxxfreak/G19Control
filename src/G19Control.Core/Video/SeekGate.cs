namespace G19Control.Core.Video;

/// <summary>
/// Serialises repeated seeks with frame production. A Media Foundation jump costs a keyframe
/// decode; issuing the next jump before the decoder delivered a picture discards that decode and
/// the image appears to freeze during continuous seeking. The gate keeps the newest requested
/// target until several frames have been produced for the current one.
/// </summary>
/// <remarks>
/// Requests coalesce: while a jump is in flight, newer relative targets replace the old one, so a
/// held seek key advances steadily without building a queue of decoder jumps. The logical target
/// is kept separately from the decoder timestamp because a seek can legally land on an earlier
/// keyframe; restarting the next request from that timestamp would stall a held key.
/// </remarks>
public sealed class SeekGate
{
    private const long NoSeek = long.MinValue;

    /// <summary>Requests closer together than this belong to one held key.</summary>
    private static readonly TimeSpan ContinuousWindow = TimeSpan.FromMilliseconds(600);

    private readonly object _gate = new();
    private long _pendingTicks = NoSeek;
    private long _anchorTicks = NoSeek;
    private int _framesSinceSeek;
    private long _appliedAt;
    private long _lastRequestAt;
    private bool _continuous;

    /// <summary>Starts with a full frame budget so the very first jump is applied immediately.</summary>
    public SeekGate() => _framesSinceSeek = FramesPerJump;

    /// <summary>Pictures the decoder delivers for one jump before the next queued jump is applied.</summary>
    public int FramesPerJump { get; set; } = 4;

    /// <summary>Fallback when a jump produces no frames at all (e.g. a damaged stream).</summary>
    public TimeSpan FrameTimeout { get; set; } = TimeSpan.FromMilliseconds(600);

    /// <summary>Newest queued target, or null when nothing is pending.</summary>
    public TimeSpan? Pending
    {
        get
        {
            lock (_gate)
                return _pendingTicks == NoSeek ? null : TimeSpan.FromTicks(_pendingTicks);
        }
    }

    /// <summary>
    /// Last requested logical target. Relative seeks accumulate from here so an early keyframe
    /// landing cannot make the next pulse target the same position again.
    /// </summary>
    public TimeSpan? Anchor
    {
        get
        {
            lock (_gate)
                return _anchorTicks == NoSeek ? null : TimeSpan.FromTicks(_anchorTicks);
        }
    }

    /// <summary>True while a requested target has not been applied by the decoder yet.</summary>
    public bool HasPending
    {
        get
        {
            lock (_gate)
                return _pendingTicks != NoSeek;
        }
    }

    /// <summary>True when the current request arrived fast enough after the previous one to be one held key.</summary>
    public bool Continuous
    {
        get
        {
            lock (_gate)
                return _continuous;
        }
    }

    /// <summary>Queues an absolute target; a newer request replaces the previous one.</summary>
    public void Request(TimeSpan target)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow.Ticks;
            _continuous = _lastRequestAt != 0
                && now - _lastRequestAt <= ContinuousWindow.Ticks;
            _lastRequestAt = now;
            _anchorTicks = target.Ticks;
            _pendingTicks = target.Ticks;
        }
    }

    /// <summary>
    /// Returns the queued target once the decoder delivered <see cref="FramesPerJump"/> pictures
    /// for the previous jump, or after <see cref="FrameTimeout"/> if the stream stalls.
    /// Otherwise the target stays queued for a later tick.
    /// </summary>
    public TimeSpan? Take()
    {
        lock (_gate)
        {
            if (_pendingTicks == NoSeek)
                return null;

            if (_framesSinceSeek < Math.Max(1, FramesPerJump)
                && DateTimeOffset.UtcNow.Ticks - _appliedAt < FrameTimeout.Ticks)
                return null;

            var target = TimeSpan.FromTicks(_pendingTicks);
            _pendingTicks = NoSeek;
            _framesSinceSeek = 0;
            _appliedAt = DateTimeOffset.UtcNow.Ticks;
            return target;
        }
    }

    /// <summary>Counts a decoded picture towards the current jump's frame budget.</summary>
    public void FrameProduced()
    {
        lock (_gate)
            _framesSinceSeek++;
    }

    /// <summary>
    /// Tells the gate where playback actually is. Once the decoder caught up with the requested
    /// target, normal playback owns the position again and the anchor is released.
    /// </summary>
    public void ReportPosition(long timestampTicks)
    {
        lock (_gate)
        {
            if (_pendingTicks == NoSeek && _anchorTicks != NoSeek
                && timestampTicks >= _anchorTicks)
                _anchorTicks = NoSeek;
        }
    }

    /// <summary>Clears any queued target, e.g. on stop or when a new file is opened.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _pendingTicks = NoSeek;
            _anchorTicks = NoSeek;
            _framesSinceSeek = Math.Max(1, FramesPerJump);
            _appliedAt = 0;
            _lastRequestAt = 0;
            _continuous = false;
        }
    }
}
