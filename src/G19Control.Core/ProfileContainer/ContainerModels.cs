namespace G19Control.Core.ProfileContainer;

/// <summary>Input profile for one container generation.</summary>
public sealed record ProfileSource(
    byte[] ProfileId,
    string Name,
    byte[] SuperJson,
    bool Active,
    byte CompressionId = ContainerConstants.CompressionBrotli)
{
    public static ProfileSource FromDocument(
        byte[] profileId, string name, ProfileSuperJson document, bool active,
        byte compressionId = ContainerConstants.CompressionBrotli) =>
        new(profileId, name, document.ToUtf8(), active, compressionId);
}

/// <summary>Input resource; <see cref="Bytes"/> are the uncompressed source bytes.</summary>
public sealed record ResourceSource(
    byte[] ResourceId,
    byte[] Bytes,
    byte Type = ContainerConstants.ResourceTypeOther,
    byte CompressionId = ContainerConstants.CompressionNone);

/// <summary>Everything that belongs into one physical 32 KiB slot.</summary>
public sealed class SlotBuildPlan
{
    public ContainerMode Mode { get; set; } = ContainerMode.Single;
    public byte PhysicalSlotIndex { get; set; }
    public byte LogicalSlotIndex { get; set; }
    public uint Generation { get; set; } = 1;
    public SlotRole Role { get; set; }
    public byte[] ContainerUuid { get; set; } = UuidUtil.ParseCanonical("00000000-0000-0000-0000-000000000001");
    public byte[] DeviceId { get; set; } = new byte[16];
    public ulong CreatedTimestamp { get; set; }
    public ulong ModifiedTimestamp { get; set; }
    public IReadOnlyList<ProfileSource> Profiles { get; set; } = [];
    public IReadOnlyList<ResourceSource> Resources { get; set; } = [];
}

public sealed class LoadedProfile
{
    public required ProfileDirectoryEntry Entry { get; init; }
    public required byte[] StoredBytes { get; init; }
    public required byte[] SuperJson { get; init; }
    public required ProfileSuperJson Document { get; init; }
}

public sealed class LoadedResource
{
    public required ResourceDirectoryEntry Entry { get; init; }
    public required byte[] StoredBytes { get; init; }
    public required byte[] Data { get; init; }
}

public sealed class LoadedContainer
{
    public required ContainerHeader Header { get; init; }
    public required int PhysicalStartPage { get; init; }
    public required IReadOnlyList<LoadedProfile> Profiles { get; init; }
    public required IReadOnlyList<LoadedResource> Resources { get; init; }

    public LoadedProfile? ActiveProfile => Profiles.FirstOrDefault(profile => profile.Entry.IsActive);
}

public sealed class ContainerSlotReport
{
    public required int PhysicalStartPage { get; init; }
    public required bool IsValid { get; init; }
    public ContainerHeader? Header { get; init; }
    public LoadedContainer? Container { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
}

public sealed record SlotRelocationEvent(
    string ContainerUuid,
    uint Generation,
    byte SlotIndex,
    int PhysicalStartPage,
    DateTimeOffset DetectedAt);

public sealed class ContainerLoadResult
{
    public LoadedContainer? Selected { get; init; }
    public IReadOnlyList<ContainerSlotReport> Slots { get; init; } = [];
    public IReadOnlyList<SlotRelocationEvent> Diagnostics { get; init; } = [];
}
