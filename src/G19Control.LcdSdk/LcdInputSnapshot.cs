namespace G19Control.LcdSdk;

/// <summary>Context in which an input batch was produced.</summary>
/// <param name="ProfileName">Name of the active profile; empty when no profile is active.</param>
/// <param name="PageTitle">Title of the active LCD page.</param>
/// <param name="PageIndex">1-based index of the active page.</param>
/// <param name="PageCount">Total number of LCD pages.</param>
/// <param name="LcdConnected">Whether an LCD output is currently attached.</param>
public sealed record LcdInputContext(
    string ProfileName,
    string PageTitle,
    int PageIndex,
    int PageCount,
    bool LcdConnected)
{
    public static LcdInputContext Empty { get; } = new("", "", 0, 0, false);
}

/// <summary>
/// One event batch plus a consistent state snapshot. A receiver gets both so it can choose
/// event-based handling (<see cref="Events"/>) or state-based polling (<see cref="IsDown"/>).
/// </summary>
public sealed record LcdInputSnapshot
{
    private static readonly IReadOnlyDictionary<LcdKey, LcdKeyState> NoKeys =
        new Dictionary<LcdKey, LcdKeyState>();

    /// <summary>Edge and longpress notifications in this batch, in chronological order.</summary>
    public IReadOnlyList<LcdKeyEvent> Events { get; init; } = [];

    /// <summary>All keys that are held at snapshot time, including their hold duration.</summary>
    public IReadOnlyDictionary<LcdKey, LcdKeyState> HeldKeys { get; init; } = NoKeys;

    /// <summary>Convenience view over <see cref="HeldKeys"/>.</summary>
    public IReadOnlyList<LcdKey> PressedKeys { get; init; } = [];

    /// <summary>The single host-wide threshold used for <see cref="LcdKeyEventKind.LongPress"/>.</summary>
    public TimeSpan LongPressThreshold { get; init; } = LcdKeyStateTracker.DefaultLongPressThreshold;

    public LcdInputContext Context { get; init; } = LcdInputContext.Empty;

    /// <summary>True when the receiving plugin owns the visible page.</summary>
    public bool IsActivePage { get; init; } = true;

    public bool IsDown(LcdKey key) => HeldKeys.ContainsKey(key);

    public bool TryGetState(LcdKey key, out LcdKeyState state)
    {
        if (HeldKeys.TryGetValue(key, out var found))
        {
            state = found;
            return true;
        }

        state = default;
        return false;
    }
}
