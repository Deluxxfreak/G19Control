using G19Control.Localization;
namespace G19Control.Core.ProfileContainer;

/// <summary>Kinds of host-side diagnostics. No new field is written to the onboard container.</summary>
public enum ContainerDiagnosticKind
{
    SlotRelocationDetected,
    SyncStarted,
    SyncSucceeded,
    SyncFailed,
    RollbackFailed,
}

/// <summary>
/// Structured diagnostic event. Values for a relocation come from the loader; operation-level
/// fields are filled by the host recorder when the event is persisted.
/// </summary>
public sealed record ContainerDiagnosticEvent(
    ContainerDiagnosticKind Kind,
    DateTimeOffset DetectedAt,
    string ContainerUuid,
    uint Generation,
    byte SlotIndex,
    int PhysicalStartPage,
    string Message)
{
    public static ContainerDiagnosticEvent FromRelocation(
        SlotRelocationEvent item, string? message = null) => new(
        ContainerDiagnosticKind.SlotRelocationDetected,
        item.DetectedAt,
        item.ContainerUuid,
        item.Generation,
        item.SlotIndex,
        item.PhysicalStartPage,
        message ?? Translator.TFormat($"SlotRelocationDetected: logischer Slot {item.SlotIndex} auf physischer Startseite ")
            + Translator.TFormat($"{item.PhysicalStartPage} (Generation {item.Generation})."));
}

/// <summary>One read/write operation (one load or one sync) and the diagnostics it produced.</summary>
public sealed class ContainerDiagnosticOperation
{
    public long Number { get; set; }
    public DateTimeOffset PerformedAt { get; set; }
    public string Source { get; set; } = "";
    public List<ContainerDiagnosticEvent> Events { get; set; } = [];
}

/// <summary>
/// Warning rule for repeated slot relocations. Defaults implement the documented 3-in-10 rule;
/// both values can be overridden by the host.
/// </summary>
public sealed class ContainerDiagnosticThresholds
{
    /// <summary>Minimum number of relocations inside the window that triggers a warning.</summary>
    public int RelocationWarningCount { get; set; } = 3;

    /// <summary>Number of recent read/write operations forming the sliding window.</summary>
    public int WindowOperations { get; set; } = 10;

    public void Normalize()
    {
        RelocationWarningCount = Math.Clamp(RelocationWarningCount, 1, 1000);
        WindowOperations = Math.Clamp(WindowOperations, 1, 10000);
    }
}

/// <summary>Persisted diagnostic state. Counters survive restarts; details are kept for inspection.</summary>
public sealed class ContainerDiagnosticHistory
{
    public int Version { get; set; } = 1;
    public ContainerDiagnosticThresholds Thresholds { get; set; } = new();
    public long TotalOperations { get; set; }
    public long TotalRelocations { get; set; }
    public List<ContainerDiagnosticOperation> Operations { get; set; } = [];

    public void Normalize()
    {
        Thresholds ??= new ContainerDiagnosticThresholds();
        Thresholds.Normalize();
        Operations ??= [];
        foreach (var operation in Operations)
            operation.Events ??= [];
        if (TotalOperations < 0)
            TotalOperations = 0;
        if (TotalRelocations < 0)
            TotalRelocations = 0;
    }
}

/// <summary>Result of one evaluation; never feeds back into validation or slot selection.</summary>
public sealed record ContainerDiagnosticSummary(
    bool Warning,
    int RecentRelocations,
    int WindowOperations,
    int Threshold,
    long TotalOperations,
    long TotalRelocations,
    string? Message);
