using G19Control.Core.Keys;
using G19Control.Core.Lcd;

namespace G19Control.Core.Video;

/// <summary>
/// Central owner of all video-widget playback sessions and of the one active LCD control target.
/// It routes LCD key events, keeps the seek mode and the single media overlay, and guarantees that
/// at most one session has host audio attached. Contains no UI types, so it is headless-testable.
/// </summary>
public sealed class VideoPlaybackCoordinator : IDisposable
{
    public const int VolumeStep = 5;

    private readonly Dictionary<string, VideoTargetDescriptor> _targets =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, VideoSession> _sessions =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly LcdMediaOverlay _overlay = new();

    private string? _activePage;
    private VideoTargetDescriptor? _activeTarget;
    private bool _seekMode;

    /// <summary>Raised when an LCD key changed a widget's volume (layout path plus index).</summary>
    public event Action<VideoTargetDescriptor, int>? VolumeChanged;

    /// <summary>
    /// Raised before a widget opens host audio. The direct file playback in the main window uses
    /// this to give up its own output, so never two audio paths play at the same time.
    /// </summary>
    public event Action? AudioStarting;

    public LcdMediaOverlay Overlay => _overlay;

    public bool SeekMode => _seekMode;

    public VideoTargetDescriptor? ActiveTarget => _activeTarget;

    public IReadOnlyCollection<VideoTargetDescriptor> Targets => _targets.Values;

    /// <summary>Replaces all targets (layout rebuild or editor save). Sessions are recreated so no
    /// session can keep a stale widget reference; seek mode and overlay are reset.</summary>
    public void SetTargets(IReadOnlyList<VideoTargetDescriptor> targets)
    {
        foreach (var session in _sessions.Values)
            session.Dispose();

        _sessions.Clear();
        _targets.Clear();

        foreach (var target in targets)
        {
            if (_targets.TryAdd(target.Key, target))
                _sessions[target.Key] = new VideoSession(target);
        }

        Retarget(preserveMode: false);
    }

    /// <summary>Selects the page whose widgets may be controlled by the LCD keys.</summary>
    public void SetActivePage(string? pageKey)
    {
        if (string.Equals(pageKey, _activePage, StringComparison.OrdinalIgnoreCase))
            return;

        _activePage = pageKey;
        Retarget(preserveMode: false);
    }

    /// <summary>True for the widget currently under LCD control (used for the target marker).</summary>
    public bool IsActive(string key) =>
        _activeTarget is not null
        && string.Equals(_activeTarget.Key, key, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns the newest frame of a widget and starts its decoder on first use.</summary>
    public byte[]? FrameFor(string key)
    {
        if (!_sessions.TryGetValue(key, out var session))
            return null;

        if (!session.IsRunning)
            session.Start();

        return session.Frame;
    }

    /// <summary>
    /// Change counter for a widget's newest picture. The decoded buffer is reused, so callers that
    /// cache an image must compare this instead of the byte-array reference.
    /// </summary>
    public long FrameVersionFor(string key) =>
        _sessions.TryGetValue(key, out var session) ? session.FrameVersion : 0;

    /// <summary>Routes a raw LCD key event and returns the feedback to draw, if any.</summary>
    public LcdMediaFeedback? Apply(G19KeyEvent keyEvent, DateTimeOffset now)
    {
        var action = LcdKeyRouter.Route(keyEvent);
        return action == LcdMediaAction.None
            ? null
            : Apply(action, LcdKeyRouter.KeyLabel(keyEvent.Key), keyEvent.Key, now);
    }

    /// <summary>Applies a media action triggered by a physical LCD key.</summary>
    public LcdMediaFeedback? Apply(LcdMediaAction action, G19Key key, DateTimeOffset now) =>
        Apply(action, LcdKeyRouter.KeyLabel(key), key, now);

    /// <summary>Applies a media action from a Windows multimedia key (no physical LCD key).</summary>
    public LcdMediaFeedback? Apply(LcdMediaAction action, DateTimeOffset now) =>
        Apply(action, "MEDIA", G19Key.None, now);

    /// <summary>Applies a media action and stores its feedback as the one current overlay.</summary>
    public LcdMediaFeedback? Apply(
        LcdMediaAction action, string label, G19Key key, DateTimeOffset now)
    {
        var feedback = ApplyCore(action, label, key, now);
        if (feedback is not null)
            _overlay.Show(feedback, now);
        return feedback;
    }

    private LcdMediaFeedback? ApplyCore(
        LcdMediaAction action, string label, G19Key key, DateTimeOffset now)
    {
        var target = _activeTarget;
        if (target is null || !_sessions.TryGetValue(target.Key, out var session))
            return null;

        switch (action)
        {
            case LcdMediaAction.PlayPause:
                if (!session.IsRunning)
                {
                    session.Start();
                    SyncAudio(target, session);
                    return Feedback(LcdMediaFeedbackKind.Play, label, key, target, session, now);
                }

                if (session.IsPaused)
                {
                    session.Resume();
                    return Feedback(LcdMediaFeedbackKind.Play, label, key, target, session, now);
                }

                session.Pause();
                return Feedback(LcdMediaFeedbackKind.Pause, label, key, target, session, now);

            case LcdMediaAction.Stop:
                // Clear first: a stop must not leave an older overlay behind. The fresh stop icon
                // is the only feedback that remains and expires like every other one.
                _overlay.Clear();
                session.Stop();
                _overlay.SetVideoVolume(0, false, false, null, now);
                _seekMode = false;
                return new LcdMediaFeedback(
                    LcdMediaFeedbackKind.Stop, key, label, target.Title,
                    Position: TimeSpan.Zero, Duration: session.Duration, At: now);

            case LcdMediaAction.Previous:
            case LcdMediaAction.Next:
                return _seekMode
                    ? Seek(session, target, action == LcdMediaAction.Next, label, key, now)
                    : Navigate(target, action == LcdMediaAction.Next, label, key, now);

            case LcdMediaAction.VolumeUp:
            case LcdMediaAction.VolumeDown:
                var delta = action == LcdMediaAction.VolumeUp ? VolumeStep : -VolumeStep;
                var volume = session.SetVolume(target.Widget.Volume + delta);
                SyncAudio(target, session);
                _overlay.SetVideoVolume(volume, volume == 0, true, target.Title, now);
                VolumeChanged?.Invoke(target, volume);
                return new LcdMediaFeedback(
                    LcdMediaFeedbackKind.Volume, key, label, target.Title,
                    Volume: volume, SeekMode: _seekMode, At: now);

            case LcdMediaAction.Mute:
                // Windows performs the mute itself. The caller shows the resulting system state;
                // the active video target is deliberately not changed here.
                return null;

            case LcdMediaAction.ToggleSeekMode:
                _seekMode = !_seekMode;
                return new LcdMediaFeedback(
                    _seekMode ? LcdMediaFeedbackKind.SeekModeOn : LcdMediaFeedbackKind.SeekModeOff,
                    key, label, target.Title, SeekMode: _seekMode,
                    Position: session.Position, At: now);

            default:
                return null;
        }
    }

    /// <summary>Stops audio and clears temporary state without dropping the configured targets.</summary>
    public void StopAll()
    {
        foreach (var session in _sessions.Values)
            session.Stop();

        _seekMode = false;
        _overlay.Clear();
        _overlay.SetVideoVolume(0, false, false, null, DateTimeOffset.Now);
    }

    /// <summary>Removes host audio from every session but keeps the video decoders running.</summary>
    public void DetachAllAudio()
    {
        foreach (var session in _sessions.Values)
            session.DetachAudio();
    }

    /// <summary>Always returns the entry to draw: an action or the configured volume view.</summary>
    public LcdMediaFeedback CurrentOverlay(DateTimeOffset now) => _overlay.Current(now);

    /// <summary>
    /// Returns the feedback while an action is active and nothing once its lifetime is over, so a
    /// screen can leave the LCD untouched instead of drawing a permanent OSD.
    /// </summary>
    public LcdMediaFeedback? VisibleOverlay(DateTimeOffset now) => _overlay.VisibleFeedback(now);

    /// <summary>
    /// Restores the overlay's video line from the active widget. Used after direct-file playback
    /// stops, because that mode temporarily owned the same volume line.
    /// </summary>
    public void RestoreOverlayVideo()
    {
        var target = _activeTarget;
        if (target is null)
            _overlay.SetVideoVolume(0, false, false, null, DateTimeOffset.Now);
        else
            _overlay.SetVideoVolume(
                target.Widget.Volume, target.Widget.Volume == 0, true, target.Title,
                DateTimeOffset.Now);
    }

    private LcdMediaFeedback Seek(
        VideoSession session, VideoTargetDescriptor target, bool forward,
        string label, G19Key key, DateTimeOffset now)
    {
        var step = TimeSpan.FromSeconds(Math.Clamp(target.SeekSeconds, 1, 60));
        session.Seek(forward ? step : -step);

        return new LcdMediaFeedback(
            forward ? LcdMediaFeedbackKind.SeekForward : LcdMediaFeedbackKind.SeekBackward,
            key, label, target.Title,
            Position: session.Position, Duration: session.Duration, SeekMode: _seekMode, At: now);
    }

    private LcdMediaFeedback? Navigate(
        VideoTargetDescriptor target, bool forward,
        string label, G19Key key, DateTimeOffset now)
    {
        var candidates = CurrentCandidates();
        var index = candidates.FindIndex(t => string.Equals(t.Key, target.Key, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || candidates.Count < 2)
            return null;

        var next = candidates[(index + (forward ? 1 : -1) + candidates.Count) % candidates.Count];
        SwitchTarget(next);

        _sessions.TryGetValue(next.Key, out var session);
        return new LcdMediaFeedback(
            LcdMediaFeedbackKind.Navigate, key, label, next.Title,
            Position: session?.Position, Duration: session?.Duration,
            SeekMode: _seekMode, At: now);
    }

    private LcdMediaFeedback Feedback(
        LcdMediaFeedbackKind kind, string label, G19Key key, VideoTargetDescriptor target,
        VideoSession session, DateTimeOffset now) =>
        new(kind, key, label, target.Title,
            Position: session.Position, Duration: session.Duration,
            SeekMode: _seekMode, At: now);

    private List<VideoTargetDescriptor> CurrentCandidates() =>
        _targets.Values
            .Where(t => t.Visible
                        && string.Equals(t.PageKey, _activePage, StringComparison.OrdinalIgnoreCase)
                        && File.Exists(t.ResolvedPath))
            .OrderBy(t => t.WidgetIndex)
            .ToList();

    private void Retarget(bool preserveMode)
    {
        var next = CurrentCandidates().FirstOrDefault();
        if (string.Equals(next?.Key, _activeTarget?.Key, StringComparison.OrdinalIgnoreCase))
        {
            // SetTargets() recreates every session after an editor save. The target key can stay
            // the same while HostAudioEnabled or the volume changed, so re-sync the audio here;
            // otherwise the freshly created session would remain silent until the next switch.
            if (next is not null && _sessions.TryGetValue(next.Key, out var same))
            {
                SyncAudio(next, same);
                _overlay.SetVideoVolume(
                    next.Widget.Volume, next.Widget.Volume == 0, true, next.Title, DateTimeOffset.Now);
            }
            return;
        }

        SwitchTarget(next, preserveMode);
    }

    private void SwitchTarget(VideoTargetDescriptor? next, bool preserveMode = true)
    {
        if (_activeTarget is not null
            && _sessions.TryGetValue(_activeTarget.Key, out var previous))
            previous.DetachAudio();

        _activeTarget = next;

        if (!preserveMode)
        {
            _seekMode = false;
            _overlay.Clear();
        }

        if (next is null || !_sessions.TryGetValue(next.Key, out var session))
            return;

        session.Start();
        SyncAudio(next, session);
        _overlay.SetVideoVolume(
            next.Widget.Volume, next.Widget.Volume == 0, true, next.Title, DateTimeOffset.Now);
    }

    private void SyncAudio(VideoTargetDescriptor target, VideoSession session)
    {
        if (target.Widget.HostAudioEnabled)
        {
            AudioStarting?.Invoke();
            session.AttachAudio();
        }
        else
        {
            session.DetachAudio();
        }
    }

    public void Dispose()
    {
        foreach (var session in _sessions.Values)
            session.Dispose();

        _sessions.Clear();
        _targets.Clear();
        _overlay.Clear();
    }
}
