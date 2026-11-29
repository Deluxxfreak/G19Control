using G19Control.Localization;
using G19Control.Core.Keys;

namespace G19Control.Core.Lcd;

/// <summary>Which volume a volume feedback shows when it is triggered.</summary>
public enum LcdVolumeSource
{
    /// <summary>Active video (widget or direct file) when one exists, otherwise Windows.</summary>
    Video,

    /// <summary>Always the Windows playback volume, independent of video playback.</summary>
    Windows,

    /// <summary>Both values on two lines: active video first, Windows second.</summary>
    Both,
}

/// <summary>
/// The one LCD status overlay. A media action or volume change shows matching feedback for the
/// fixed lifetime and then disappears completely; a new action replaces the old one instead of
/// stacking overlays. The volume source is permanently Video (Windows fallback), so the feedback
/// always follows the active video. Pure state, no UI and no timers, so the behaviour is testable
/// headlessly.
/// </summary>
public sealed class LcdMediaOverlay
{
    /// <summary>Fixed source: active video when one exists, otherwise Windows.</summary>
    public const LcdVolumeSource DefaultSource = LcdVolumeSource.Video;

    /// <summary>How long an action feedback stays visible before it disappears completely.</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(3);

    /// <summary>Shortest and longest selectable feedback lifetime.</summary>
    public static readonly TimeSpan MinDuration = TimeSpan.FromMilliseconds(600);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private LcdMediaFeedback? _action;
    private DateTimeOffset _expires;
    private int _systemVolume;
    private bool _systemMuted;
    private int _videoVolume;
    private bool _videoMuted;
    private bool _videoActive;
    private string? _videoTitle;
    private LcdVolumeSource _source = DefaultSource;
    private TimeSpan _duration = DefaultDuration;

    /// <summary>Whether a temporary action feedback is stored right now (before expiry).</summary>
    public bool HasValue
    {
        get { lock (_gate) return _action is not null; }
    }

    /// <summary>Last known Windows playback volume (0–100).</summary>
    public int SystemVolume
    {
        get { lock (_gate) return _systemVolume; }
    }

    /// <summary>Last known Windows playback mute state.</summary>
    public bool SystemMuted
    {
        get { lock (_gate) return _systemMuted; }
    }

    /// <summary>Volume source. Release seeds <see cref="DefaultSource"/> once; Debug may override it from the UI. Changing it drops the current action.</summary>
    public LcdVolumeSource Source
    {
        get { lock (_gate) return _source; }
        set
        {
            lock (_gate)
            {
                _source = value;
                _action = null;
            }
        }
    }

    /// <summary>Lifetime of a temporary feedback, clamped to the supported range.</summary>
    public TimeSpan Duration
    {
        get { lock (_gate) return _duration; }
        set
        {
            lock (_gate)
                _duration = value < MinDuration ? MinDuration
                    : value > MaxDuration ? MaxDuration : value;
        }
    }

    /// <summary>True while a video owns the primary volume line (or both lines).</summary>
    public bool HasVideoVolume
    {
        get { lock (_gate) return _videoActive; }
    }

    /// <summary>Builds the configured volume feedback used for volume actions and as a fallback.</summary>
    public static LcdMediaFeedback SystemFeedback(int volume, bool muted) => new(
        LcdMediaFeedbackKind.Volume, G19Key.None, "WIN", Translator.T("Windows-Lautstärke"),
        Volume: Math.Clamp(volume, 0, 100), Muted: muted);

    /// <summary>
    /// Updates the video half of the OSD. With <paramref name="show"/> the new value becomes the
    /// active feedback immediately, which is what an LCD volume key or slider change does.
    /// </summary>
    public void SetVideoVolume(
        int volume, bool muted, bool active, string? title, DateTimeOffset now, bool show = false)
    {
        LcdMediaFeedback feedback;
        lock (_gate)
        {
            _videoVolume = Math.Clamp(volume, 0, 100);
            _videoMuted = muted;
            _videoActive = active;
            _videoTitle = active ? title : null;
            feedback = PermanentLocked();
        }

        if (show)
            Show(feedback, now);
    }

    /// <summary>Replaces the temporary feedback and restarts its lifetime.</summary>
    public void Show(
        LcdMediaFeedback feedback, DateTimeOffset now, TimeSpan? duration = null)
    {
        lock (_gate)
        {
            _action = feedback;
            _expires = now + (duration ?? _duration);
        }
    }

    /// <summary>
    /// Stores the Windows volume state. With <paramref name="show"/> the volume feedback becomes
    /// the active overlay, which is what a volume change or a media key does.
    /// </summary>
    public void SetSystemVolume(
        int volume, bool muted, DateTimeOffset now, bool show = true)
    {
        lock (_gate)
        {
            _systemVolume = Math.Clamp(volume, 0, 100);
            _systemMuted = muted;
        }

        if (show)
            ShowSystemVolume(now);
    }

    /// <summary>Shows the stored Windows volume state as the current overlay.</summary>
    public void ShowSystemVolume(DateTimeOffset now, TimeSpan? duration = null)
    {
        int volume;
        bool muted;
        lock (_gate)
        {
            volume = _systemVolume;
            muted = _systemMuted;
        }

        Show(SystemFeedback(volume, muted), now, duration);
    }

    /// <summary>
    /// Returns feedback only while an action is active. Reading an expired action clears it, so the
    /// caller can stop drawing the overlay instead of leaving a permanent bar on the LCD.
    /// </summary>
    public LcdMediaFeedback? VisibleFeedback(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_action is not null && now < _expires)
                return _action;

            _action = null;
            _expires = default;
            return null;
        }
    }

    /// <summary>
    /// Always returns a feedback: the active action while it lasts, otherwise the configured volume
    /// view. Kept for callers that explicitly want a fallback view; screens use
    /// <see cref="VisibleFeedback"/> for auto-hide.
    /// </summary>
    public LcdMediaFeedback Current(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_action is not null && now < _expires)
                return _action;

            _action = null;
            return PermanentLocked();
        }
    }

    /// <summary>
    /// Builds the configured volume view. In <see cref="LcdVolumeSource.Both"/> the primary
    /// feedback carries the video value and <see cref="LcdMediaFeedback.SecondaryVolume"/> the
    /// Windows value, so the painter can draw both lines.
    /// </summary>
    private LcdMediaFeedback PermanentLocked()
    {
        var useVideo = _source == LcdVolumeSource.Video
            || (_source == LcdVolumeSource.Both && _videoActive);
        var useWindows = _source == LcdVolumeSource.Windows
            || (_source == LcdVolumeSource.Both && !_videoActive);

        if (useWindows)
            return SystemFeedback(_systemVolume, _systemMuted);

        return new LcdMediaFeedback(
            LcdMediaFeedbackKind.Volume, G19Key.None, "VIDEO", _videoTitle ?? "Video",
            Volume: _videoVolume, Muted: _videoMuted,
            SecondaryVolume: _source == LcdVolumeSource.Both ? _systemVolume : null,
            SecondaryMuted: _systemMuted);
    }

    /// <summary>Clears only the temporary action; the permanent volume view stays.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _action = null;
            _expires = default;
        }
    }
}
