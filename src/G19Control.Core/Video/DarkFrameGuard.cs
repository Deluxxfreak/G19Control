namespace G19Control.Core.Video;

/// <summary>
/// Cheap sampled brightness check for decoded BGRA pictures. Used to spot the dark keyframe
/// artefacts Media Foundation can emit right after a flush, and shared by the player, the widget
/// session and the headless diagnostics so all three agree on what "dark" means.
/// </summary>
public static class FrameQuality
{
    // Sampling every 97th pixel is enough for a whole-frame decision and keeps the check cheap
    // even for native-size frames from a high-resolution source.
    private const int Step = 4 * 97;
    private const int LitThreshold = 24;

    /// <summary>True when at most one tenth of the sampled pixels carry visible light.</summary>
    public static bool IsMostlyDark(byte[]? bgra)
    {
        if (bgra is null || bgra.Length < 4)
            return false;

        var samples = 0;
        var lit = 0;

        for (var i = 0; i + 2 < bgra.Length; i += Step)
        {
            samples++;
            if (bgra[i] > LitThreshold || bgra[i + 1] > LitThreshold || bgra[i + 2] > LitThreshold)
                lit++;
        }

        return samples > 0 && lit * 10 < samples;
    }
}

/// <summary>
/// Keeps dark decoder artefacts away from the LCD for a short time after a seek. One picture is
/// not enough: an H.264 flush can produce several dark frames while the keyframe decoder settles.
/// The guard is armed on every jump, and the last good picture stays visible while it is active.
/// </summary>
/// <remarks>
/// The window is deliberately short. A genuinely dark scene is held only briefly and then shown;
/// delaying it forever would be worse than the artefact we are trying to hide. Every new seek
/// arms the window again, so a held seek key stays protected for as long as it produces jumps.
/// </remarks>
public sealed class DarkFrameGuard
{
    /// <summary>How long a freshly armed guard suppresses dark pictures.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(250);

    private long _untilMs;

    /// <summary>True while dark pictures would currently be suppressed.</summary>
    public bool IsActive => Volatile.Read(ref _untilMs) > Environment.TickCount64;

    /// <summary>Starts (or restarts) the suppression window.</summary>
    public void Arm() =>
        Volatile.Write(ref _untilMs, Environment.TickCount64 + (long)Window.TotalMilliseconds);

    /// <summary>Forgets the window, for example when playback stops.</summary>
    public void Reset() => Volatile.Write(ref _untilMs, 0);

    /// <summary>
    /// True when <paramref name="frame"/> is a dark picture inside an active window and must not be
    /// published. Bright pictures always pass through, even while the guard is active.
    /// </summary>
    public bool ShouldSuppress(byte[]? frame) =>
        IsActive && FrameQuality.IsMostlyDark(frame);
}
