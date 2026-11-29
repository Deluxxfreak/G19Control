namespace G19Control.LcdSdk;

/// <summary>Snapshot handed to a plugin for one frame.</summary>
public sealed class LcdRenderContext
{
    /// <summary>Local time of this frame.</summary>
    public DateTimeOffset Now { get; init; }

    /// <summary>Short profile line, e.g. <c>Profil 1/3 · Standard</c>.</summary>
    public string ProfileText { get; init; } = "";

    /// <summary>Name of the active profile.</summary>
    public string ProfileName { get; init; } = "";

    public bool LcdConnected { get; init; }

    /// <summary>Last G-/M-key text, empty when nothing happened yet.</summary>
    public string LastKey { get; init; } = "";

    /// <summary>
    /// Current held-key state for state-based input handling. Event-based plugins should implement
    /// <see cref="ILcdInputReceiver"/> instead of polling this value.
    /// </summary>
    public LcdInputSnapshot? Input { get; init; }

    public double CpuPercent { get; init; }

    public double RamPercent { get; init; }

    public ulong TotalMemory { get; init; }

    public ulong AvailableMemory { get; init; }

    public TimeSpan Uptime { get; init; }

    /// <summary>1-based index of this page in the rotation.</summary>
    public int PageIndex { get; init; }

    public int PageCount { get; init; }

    /// <summary>
    /// Live onboard pattern-test state, or <see langword="null"/> when the device does not expose
    /// the feature-report channel. Plugins only see this snapshot; they never get a device handle.
    /// </summary>
    public OnboardTestSnapshot? OnboardTest { get; init; }
}
