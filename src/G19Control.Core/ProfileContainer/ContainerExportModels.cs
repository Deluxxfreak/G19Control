using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Input for one host-side export. Existing models stay the source of truth; nothing here writes
/// profiles.json, macros.json, a layout file or a device.
/// </summary>
public sealed class ContainerExportRequest
{
    public required ProfileSettings Profiles { get; init; }
    public required MacroLibrary Macros { get; init; }

    /// <summary>Layouts by profile id. Missing entries are allowed and reported as warnings.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, LcdLayout>> Layouts { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, LcdLayout>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Container UUID; defaults to the same value the sync service uses.</summary>
    public byte[] ContainerUuid { get; init; } =
        UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

    public byte[] DeviceId { get; init; } = new byte[16];
    public uint Generation { get; init; } = 1;
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Base for relative media paths; defaults to the layout folder.</summary>
    public string? MediaBaseDirectory { get; init; }

    /// <summary>Emit Brotli for resources when it actually saves bytes.</summary>
    public bool CompressResources { get; init; } = true;

    /// <summary>Externalise videos instead of embedding them (format draft 8.2).</summary>
    public bool EmbedVideos { get; init; }
}

/// <summary>One derived or embedded resource and why it was included.</summary>
public sealed class ExportedResource
{
    public required byte[] ResourceId { get; init; }
    public required byte[] Bytes { get; init; }
    public required byte Type { get; init; }
    public required string SourcePath { get; init; }
    public required string ReferenceKey { get; init; }
    public bool Derived { get; init; }
    public bool Embedded { get; init; } = true;
}

/// <summary>Result of a host-side export. The image is complete and ready for the sync service.</summary>
public sealed class ContainerExportResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }

    /// <summary>True when the image is larger than the 64 KiB onboard capacity.</summary>
    public bool TooLarge { get; init; }

    public byte[]? Image { get; init; }
    public ContainerMode Mode { get; init; }
    public IReadOnlyList<ExportedResource> Resources { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
