namespace G19Control.Core.Layers;

/// <summary>
/// Temporal filter for automatic background detection. New colours need several confirming frames;
/// an accepted key survives short misses and is dropped when detection stays uncertain.
/// </summary>
public sealed class BackgroundDetectionStabilizer
{
    /// <summary>Number of matching candidate frames before a new key is accepted.</summary>
    public const int ConfirmFrames = 3;

    /// <summary>Number of consecutive misses an accepted key may survive.</summary>
    public const int HoldFrames = 6;

    /// <summary>
    /// Per-channel tolerance for treating two detected colours as the same background. Live applet
    /// frames shift their representative average by a few levels even when the background is stable;
    /// an exact comparison prevented three confirmations and left Automatic permanently inactive.
    /// </summary>
    public const int ColorTolerance = 6;

    /// <summary>Shortest allowed gap between two confirming frames, used at high frame rates.</summary>
    public static readonly TimeSpan MinFrameGap = TimeSpan.FromMilliseconds(500);

    /// <summary>Longest observed frame gap used for confirmation and hold decisions.</summary>
    public static readonly TimeSpan MaxFrameGap = TimeSpan.FromSeconds(5);

    /// <summary>Minimum time an accepted key is held without a fresh detection.</summary>
    public static readonly TimeSpan HoldWindow = TimeSpan.FromMilliseconds(1200);

    private static readonly TimeSpan StateLifetime = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private readonly Dictionary<string, DetectionState> _states = new(StringComparer.Ordinal);

    /// <summary>
    /// Feeds one detection result into the state identified by <paramref name="key"/>. The returned
    /// result is the key that should be applied to the current frame, which may be a held one.
    /// </summary>
    public BackgroundDetectionResult Update(
        string key, BackgroundDetectionResult candidate, long nowMs)
    {
        if (string.IsNullOrEmpty(key))
            return BackgroundDetectionResult.None;

        lock (_gate)
        {
            Trim(nowMs);
            if (!_states.TryGetValue(key, out var state))
                state = new DetectionState();

            if (candidate.Found)
                return UpdateFound(key, state, candidate, nowMs);

            if (state.Accepted.Found)
            {
                state.Misses++;

                // A one-second card tick must not drop the key after two misses. The learned gap of
                // the accepted source scales the hold time; fast sources keep the original 1.2 s.
                var holdMs = Math.Max(
                    HoldWindow.TotalMilliseconds,
                    Math.Min(MaxFrameGap.TotalMilliseconds, state.AcceptedGapMs * 3));
                if (state.Misses <= HoldFrames && nowMs - state.LastSeenMs <= holdMs)
                {
                    _states[key] = state;
                    return state.Accepted;
                }

                _states.Remove(key);
                return BackgroundDetectionResult.None;
            }

            state.Candidate = default;
            state.CandidateHits = 0;
            state.AcceptedGapMs = 0;
            _states.Remove(key);
            return BackgroundDetectionResult.None;
        }
    }

    /// <summary>Drops the stored state of one source or detection setting.</summary>
    public void Reset(string key)
    {
        if (string.IsNullOrEmpty(key))
            return;

        lock (_gate)
            _states.Remove(key);
    }

    /// <summary>Drops every stored state. Useful when the layer catalog is rebuilt.</summary>
    public void Reset()
    {
        lock (_gate)
            _states.Clear();
    }

    private BackgroundDetectionResult UpdateFound(
        string key, DetectionState state, BackgroundDetectionResult candidate, long nowMs)
    {
        var minGapMs = MinFrameGap.TotalMilliseconds;
        var maxGapMs = MaxFrameGap.TotalMilliseconds;

        if (SameColor(state.Accepted, candidate))
        {
            var acceptedGap = nowMs - state.LastSeenMs;
            if (acceptedGap > 0)
                state.AcceptedGapMs = state.AcceptedGapMs > 0
                    ? (state.AcceptedGapMs + acceptedGap) / 2
                    : acceptedGap;

            // Keep the established key stable. Only the fresh coverage is copied; following the
            // frame-to-frame average would make the transparent area itself flicker.
            state.Accepted = state.Accepted with { CoveragePercent = candidate.CoveragePercent };
            state.Candidate = default;
            state.CandidateHits = 0;
            state.Misses = 0;
            state.LastSeenMs = nowMs;
            _states[key] = state;
            return state.Accepted;
        }

        var startNew = !SameColor(state.Candidate, candidate);
        var candidateGap = nowMs - state.CandidateLastMs;

        if (!startNew)
        {
            if (state.CandidateHits == 1)
            {
                // The first repetition teaches the real cadence. A static card repeats after about
                // one second; a WPF animation repeats after a few milliseconds. No fixed assumption.
                if (candidateGap > maxGapMs)
                    startNew = true;
                else
                    state.CandidateAllowedGapMs =
                        (long)Math.Clamp(candidateGap * 2, minGapMs, maxGapMs);
            }
            else if (candidateGap > state.CandidateAllowedGapMs)
            {
                startNew = true;
            }
        }

        if (startNew)
        {
            state.Candidate = candidate;
            state.CandidateHits = 1;
            state.CandidateLastMs = nowMs;
            state.CandidateAllowedGapMs = (long)minGapMs;
            state.SumR = candidate.R;
            state.SumG = candidate.G;
            state.SumB = candidate.B;
            candidateGap = (long)minGapMs;
        }
        else
        {
            state.CandidateHits++;
            state.CandidateLastMs = nowMs;
            state.SumR += candidate.R;
            state.SumG += candidate.G;
            state.SumB += candidate.B;
        }

        state.LastSeenMs = nowMs;
        if (state.CandidateHits >= ConfirmFrames)
        {
            // The average of the confirming frames avoids locking onto one noisy sample.
            var count = Math.Max(1, state.CandidateHits);
            state.Accepted = new BackgroundDetectionResult(
                true,
                (byte)(state.SumR / count),
                (byte)(state.SumG / count),
                (byte)(state.SumB / count),
                candidate.CoveragePercent);
            state.AcceptedGapMs = candidateGap > 0 ? candidateGap : (long)minGapMs;
            state.Candidate = default;
            state.CandidateHits = 0;
            state.Misses = 0;
            _states[key] = state;
            return state.Accepted;
        }

        _states[key] = state;
        return state.Accepted;
    }

    private void Trim(long nowMs)
    {
        var expired = _states
            .Where(item => nowMs - item.Value.LastSeenMs > StateLifetime.TotalMilliseconds)
            .Select(item => item.Key)
            .ToList();

        foreach (var key in expired)
            _states.Remove(key);
    }

    private static bool SameColor(BackgroundDetectionResult left, BackgroundDetectionResult right) =>
        left.Found && right.Found
        && Math.Abs(left.R - right.R) <= ColorTolerance
        && Math.Abs(left.G - right.G) <= ColorTolerance
        && Math.Abs(left.B - right.B) <= ColorTolerance;

    private sealed class DetectionState
    {
        public BackgroundDetectionResult Accepted;
        public BackgroundDetectionResult Candidate;
        public int CandidateHits;
        public int Misses;
        public long CandidateLastMs;
        public long CandidateAllowedGapMs;
        public long AcceptedGapMs;
        public long LastSeenMs;
        public long SumR;
        public long SumG;
        public long SumB;
    }
}
