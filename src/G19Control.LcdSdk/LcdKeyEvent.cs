namespace G19Control.LcdSdk;

/// <summary>
/// One normalized input notification. The host converts every timestamp to UTC before publishing,
/// so plugins never have to deal with mixed local/UTC offsets from different device transports.
/// </summary>
/// <param name="Key">The physical key.</param>
/// <param name="Kind">Press, release or the host-level longpress notification.</param>
/// <param name="Timestamp">UTC time at which this notification was produced.</param>
/// <param name="PressTimestamp">UTC time of the matching press, or <paramref name="Timestamp"/> for a press.</param>
/// <param name="HeldDuration">
/// Time between press and this notification. <see cref="TimeSpan.Zero"/> for a press.
/// </param>
/// <param name="HardwareMask">
/// Raw device mask of the report that caused the edge. It is transport-specific; use
/// <paramref name="Key"/> for plugin logic.
/// </param>
public readonly record struct LcdKeyEvent(
    LcdKey Key,
    LcdKeyEventKind Kind,
    DateTimeOffset Timestamp,
    DateTimeOffset PressTimestamp,
    TimeSpan HeldDuration,
    ushort HardwareMask)
{
    public bool IsPress => Kind == LcdKeyEventKind.Press;

    public bool IsRelease => Kind == LcdKeyEventKind.Release;

    public bool IsLongPress => Kind == LcdKeyEventKind.LongPress;

    /// <summary>True for the eight LCD navigation keys, including Settings.</summary>
    public bool IsLcdNavigationKey => Key is >= LcdKey.LcdUp and <= LcdKey.LcdSettings;

    public override string ToString() =>
        $"{Key} {Kind} {Timestamp:O} held={HeldDuration.TotalMilliseconds:0}ms";
}

/// <summary>Current state of one key; useful for state-based input handling.</summary>
/// <param name="Key">The physical key.</param>
/// <param name="IsDown">Whether the key is currently held.</param>
/// <param name="PressTimestamp">UTC time of the current press.</param>
/// <param name="HeldDuration">How long the key has been held at snapshot time.</param>
/// <param name="IsLongPress">Whether the host threshold has been reached.</param>
/// <param name="HardwareMask">Raw mask of the press report.</param>
public readonly record struct LcdKeyState(
    LcdKey Key,
    bool IsDown,
    DateTimeOffset PressTimestamp,
    TimeSpan HeldDuration,
    bool IsLongPress,
    ushort HardwareMask);
