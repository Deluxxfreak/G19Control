namespace G19Control.Core.Keys;

/// <summary>
/// Generates repeat pulses for a held LCD navigation key. The G19 firmware sends one down report
/// and no further reports until the key is released, so the App drives this tracker from a timer.
/// Pure state without UI or device types, which keeps the timing checkable in a headless test.
/// </summary>
public sealed class LcdKeyRepeat
{
    /// <summary>Wait this long after the initial press before the first repeat.</summary>
    public static readonly TimeSpan InitialDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>Space between repeats once the initial delay has elapsed.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(120);

    private G19Key _key = G19Key.None;
    private LcdMediaAction _action = LcdMediaAction.None;
    private long _elapsedTicks;
    private long _nextAtTicks;

    /// <summary>Currently held key, or <see cref="G19Key.None"/> when idle.</summary>
    public G19Key Key => _key;

    /// <summary>Command captured on the initial press; the same command is repeated.</summary>
    public LcdMediaAction Action => _action;

    /// <summary>True while a key is being tracked.</summary>
    public bool IsHeld => _key != G19Key.None;

    /// <summary>
    /// Starts (or restarts) tracking on a fresh key-down. The initial delay begins again, so a
    /// second press while another key is held cannot inherit the old key's repeat cadence.
    /// </summary>
    public void Press(G19Key key, LcdMediaAction action)
    {
        _key = key;
        _action = action;
        _elapsedTicks = 0;
        _nextAtTicks = InitialDelay.Ticks;
    }

    /// <summary>Stops tracking when the physical key is released.</summary>
    public void Release() => Clear();

    /// <summary>Forgets the held key, e.g. when the device disconnects or the window closes.</summary>
    public void Clear()
    {
        _key = G19Key.None;
        _action = LcdMediaAction.None;
        _elapsedTicks = 0;
        _nextAtTicks = 0;
    }

    /// <summary>
    /// Advances the clock by <paramref name="elapsed"/> and returns true when exactly one repeat
    /// is due. Late dispatcher ticks consume their scheduled slots instead of firing a burst.
    /// </summary>
    public bool Tick(TimeSpan elapsed, bool seekActive)
    {
        if (!IsHeld || !IsRepeatable(_action, seekActive) || elapsed <= TimeSpan.Zero)
            return false;

        _elapsedTicks += elapsed.Ticks;
        if (_elapsedTicks < _nextAtTicks)
            return false;

        do
        {
            _nextAtTicks += Interval.Ticks;
        }
        while (_nextAtTicks <= _elapsedTicks);

        return true;
    }

    /// <summary>
    /// Volume changes and seeking repeat while held. Play/pause, stop, seek-mode and settings
    /// switches are one-shot actions; navigation only repeats when the arrows currently seek.
    /// </summary>
    public static bool IsRepeatable(LcdMediaAction action, bool seekActive) => action switch
    {
        LcdMediaAction.VolumeUp or LcdMediaAction.VolumeDown => true,
        LcdMediaAction.Previous or LcdMediaAction.Next => seekActive,
        _ => false,
    };
}
