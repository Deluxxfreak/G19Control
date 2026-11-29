namespace G19Control.LcdSdk;

/// <summary>
/// Host-owned input state machine. It turns raw press/release edges into normalized
/// <see cref="LcdKeyEvent"/> notifications, owns the single longpress threshold and produces
/// consistent snapshots. Plugins receive its output through <see cref="LcdInputDispatcher"/>; they
/// do not need to create or share a tracker themselves.
/// </summary>
public sealed class LcdKeyStateTracker
{
    /// <summary>Default threshold for the host-level longpress notification.</summary>
    public static readonly TimeSpan DefaultLongPressThreshold = TimeSpan.FromMilliseconds(600);

    private sealed class PressState(DateTimeOffset timestamp, ushort mask)
    {
        public DateTimeOffset Timestamp { get; } = timestamp;

        public ushort Mask { get; } = mask;

        public bool LongPressEmitted { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<LcdKey, PressState> _pressed = [];

    public LcdKeyStateTracker(TimeSpan? longPressThreshold = null)
    {
        if (longPressThreshold is { } threshold && threshold <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(longPressThreshold), "Threshold must be positive.");

        LongPressThreshold = longPressThreshold ?? DefaultLongPressThreshold;
    }

    /// <summary>The one threshold shared by every plugin in this host.</summary>
    public TimeSpan LongPressThreshold { get; }

    /// <summary>
    /// Applies one physical edge. Duplicate downs and releases without a matching press are ignored
    /// so a bouncing or repeated report cannot create phantom notifications.
    /// </summary>
    public IReadOnlyList<LcdKeyEvent> Process(
        LcdKey key, bool isDown, DateTimeOffset timestamp, ushort hardwareMask = 0)
    {
        if (key == LcdKey.None)
            return [];

        var time = Normalize(timestamp);

        lock (_gate)
        {
            if (isDown)
            {
                if (_pressed.ContainsKey(key))
                    return [];

                _pressed[key] = new PressState(time, hardwareMask);
                return [new LcdKeyEvent(
                    key, LcdKeyEventKind.Press, time, time, TimeSpan.Zero, hardwareMask)];
            }

            if (!_pressed.Remove(key, out var press))
                return [];

            return [new LcdKeyEvent(
                key,
                LcdKeyEventKind.Release,
                time,
                press.Timestamp,
                time - press.Timestamp,
                hardwareMask == 0 ? press.Mask : hardwareMask)];
        }
    }

    /// <summary>
    /// Emits pending longpress notifications. The host calls this from a short timer; a plugin never
    /// has to run its own timing loop to detect a long press.
    /// </summary>
    public IReadOnlyList<LcdKeyEvent> Tick(DateTimeOffset now)
    {
        var time = Normalize(now);
        List<LcdKeyEvent>? events = null;

        lock (_gate)
        {
            foreach (var (key, press) in _pressed)
            {
                if (press.LongPressEmitted || time - press.Timestamp < LongPressThreshold)
                    continue;

                press.LongPressEmitted = true;
                (events ??= []).Add(new LcdKeyEvent(
                    key,
                    LcdKeyEventKind.LongPress,
                    press.Timestamp + LongPressThreshold,
                    press.Timestamp,
                    LongPressThreshold,
                    press.Mask));
            }
        }

        return events ?? [];
    }

    /// <summary>Builds an immutable snapshot from the current held-key state.</summary>
    public LcdInputSnapshot CreateSnapshot(
        LcdInputContext? context = null,
        IReadOnlyList<LcdKeyEvent>? events = null,
        bool isActivePage = true)
    {
        var at = DateTimeOffset.UtcNow;
        var states = new Dictionary<LcdKey, LcdKeyState>();
        List<LcdKey>? pressed = null;

        lock (_gate)
        {
            foreach (var (key, press) in _pressed)
            {
                var duration = at - press.Timestamp;
                states[key] = new LcdKeyState(
                    key,
                    true,
                    press.Timestamp,
                    duration,
                    duration >= LongPressThreshold,
                    press.Mask);
                (pressed ??= []).Add(key);
            }
        }

        return new LcdInputSnapshot
        {
            Events = events ?? [],
            HeldKeys = states,
            PressedKeys = pressed ?? [],
            LongPressThreshold = LongPressThreshold,
            Context = context ?? LcdInputContext.Empty,
            IsActivePage = isActivePage,
        };
    }

    /// <summary>Drops all held state, e.g. when the device disconnects.</summary>
    public void Reset()
    {
        lock (_gate)
            _pressed.Clear();
    }

    private static DateTimeOffset Normalize(DateTimeOffset value) =>
        value.Offset == TimeSpan.Zero ? value : value.ToUniversalTime();
}
