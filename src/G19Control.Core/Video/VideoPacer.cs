namespace G19Control.Core.Video;

/// <summary>
/// Decides which decoded pictures are shown and when, based on the timestamps the decoder
/// delivers instead of a fixed sleep per frame.
/// </summary>
/// <remarks>
/// <para>
/// The source reader reports a presentation time for every picture. Using that time keeps the
/// real duration of a clip: a 60 fps file played at 30 fps is thinned out, a 24 fps file stays
/// 24 fps, and a stall does not make the rest of the video play too fast.
/// </para>
/// <para>
/// The shown pictures are placed on a grid of <c>1 / fps</c> seconds. A source frame that is
/// closer to the next grid slot than to the current one is shown early enough to keep a steady
/// cadence, which is what makes "15 fps" really mean 15 fps on a 24 or 25 fps file. A source that
/// is slower than the target keeps its own timestamps, because no player can invent pictures.
/// </para>
/// <para>
/// One instance belongs to one playback run. <see cref="Reset"/> is called when a looping file is
/// rewound, so the timestamps start at zero again.
/// </para>
/// </remarks>
public sealed class VideoPacer
{
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(1);

    private readonly TimeSpan _interval;
    private readonly TimeSpan _half;

    private bool _started;
    private long _origin;
    private int _shown;

    public VideoPacer(int fps)
    {
        _interval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / Math.Clamp(fps, 1, 120));
        _half = TimeSpan.FromTicks(_interval.Ticks / 2);
    }

    /// <summary>Target distance between two shown pictures.</summary>
    public TimeSpan Interval => _interval;

    /// <summary>Forgets the timestamp origin, for example after a loop restart.</summary>
    public void Reset()
    {
        _started = false;
        _origin = 0;
        _shown = 0;
    }

    /// <summary>
    /// Returns the moment the picture is due on the playback clock, or <c>null</c> when the
    /// picture must be dropped because it would not fit the target rate.
    /// </summary>
    /// <param name="timestamp">Presentation time of the picture in 100 ns units.</param>
    public TimeSpan? Accept(long timestamp)
    {
        if (!_started)
        {
            _started = true;
            _origin = timestamp;
            _shown = 0;
        }

        var media = TimeSpan.FromTicks(Math.Max(0, timestamp - _origin));
        var grid = TimeSpan.FromTicks(_interval.Ticks * _shown);

        // A long stall (window dragged, machine busy) must not turn into a burst of pictures.
        // Continue from the media position instead of working through the backlog.
        if (media - grid > _interval + _interval)
        {
            _shown = (int)(media.Ticks / _interval.Ticks);
            grid = TimeSpan.FromTicks(_interval.Ticks * _shown);
        }

        // The picture belongs to the next slot when it is closer to it than to the current one.
        if (media + _half + Slack < grid)
            return null;

        _shown++;

        // Never run ahead of the media clock: a 24 fps file stays 24 fps even at a 30 fps target.
        return media > grid ? media : grid;
    }
}
