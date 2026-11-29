namespace G19Control.Core.ProfileContainer;

/// <summary>Everything the host needs for one profile sync. No device-specific state is stored here.</summary>
public sealed class ContainerSyncRequest
{
    public required IReadOnlyList<ProfileSource> Profiles { get; init; }

    public IReadOnlyList<ResourceSource> Resources { get; init; } = [];

    public byte[] ContainerUuid { get; init; } =
        UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

    public byte[] DeviceId { get; init; } = new byte[16];

    public uint Generation { get; init; } = 1;

    /// <summary>Required when a container larger than 32 KiB would replace an A/B container.</summary>
    public bool AllowRedundancyLoss { get; init; }

    /// <summary>Optional override for the byte-exact recovery copy; defaults to %APPDATA%.</summary>
    public string? RecoveryPath { get; init; }

    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class ContainerSyncResult
{
    public required bool Success { get; init; }

    public string? Error { get; init; }

    public ContainerMode? Mode { get; init; }

    public byte[]? WrittenImage { get; init; }

    /// <summary>True when a failed sync was rolled back to the byte-exact previous image.</summary>
    public bool Restored { get; init; }

    /// <summary>Explicit reason when the rollback itself failed; never silent.</summary>
    public string? RollbackError { get; init; }

    /// <summary>Path of the byte-exact host copy that was written before the first device write.</summary>
    public string? RecoveryPath { get; init; }

    public uint? Generation { get; init; }

    public IReadOnlyList<string> Steps { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>
    /// Structured diagnostics produced during this sync. The caller may hand them to
    /// <see cref="ContainerDiagnosticLog"/>; the sync itself never writes host state.
    /// </summary>
    public IReadOnlyList<ContainerDiagnosticEvent> Diagnostics { get; init; } = [];
}
