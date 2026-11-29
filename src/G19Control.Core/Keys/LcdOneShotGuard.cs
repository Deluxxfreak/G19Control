namespace G19Control.Core.Keys;

/// <summary>
/// Debounces the one-shot LCD commands (play/pause, stop, menu, settings) against the mechanical
/// rocker in the G19's navigation cluster. When the down side is released the switch springs back
/// through the centre position and can briefly report LcdOk, which the app would otherwise read as
/// a play/pause press. Repeated volume and seek keys are deliberately not affected.
/// </summary>
public sealed class LcdOneShotGuard
{
    /// <summary>Two different LCD keys within this window count as one physical gesture.</summary>
    public static readonly TimeSpan QuietWindow = TimeSpan.FromMilliseconds(180);

    // Stored as an int because Volatile has no enum overload; the guard is called from the UI
    // thread but keeps the reads atomic in case a device callback observes it.
    private int _lastKey = (int)G19Key.None;
    private long _lastAtMs;

    /// <summary>
    /// Returns true when a fresh one-shot action from <paramref name="key"/> should be ignored because
    /// a different LCD key was just pressed or released. The current key always becomes the new
    /// reference, so a long hold of the same key keeps working.
    /// </summary>
    public bool ShouldIgnore(G19Key key, DateTimeOffset now)
    {
        var at = now.ToUnixTimeMilliseconds();
        var last = Volatile.Read(ref _lastAtMs);
        var previous = (G19Key)Volatile.Read(ref _lastKey);
        var recent = previous != G19Key.None
            && previous != key
            && at >= last
            && at - last < QuietWindow.TotalMilliseconds;

        Volatile.Write(ref _lastKey, (int)key);
        Volatile.Write(ref _lastAtMs, at);
        return recent;
    }

    /// <summary>Forgets the last key, e.g. when the device disconnects.</summary>
    public void Reset()
    {
        Volatile.Write(ref _lastKey, (int)G19Key.None);
        Volatile.Write(ref _lastAtMs, 0);
    }
}
