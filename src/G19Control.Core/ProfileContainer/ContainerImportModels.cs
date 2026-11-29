using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;

namespace G19Control.Core.ProfileContainer;

/// <summary>Input for one host-side import. The container must already be loaded and validated.</summary>
public sealed class ContainerImportRequest
{
    public required LoadedContainer Container { get; init; }

    /// <summary>Directory for extracted media; defaults to %APPDATA%\G19Control\resources.</summary>
    public string? ResourceDirectory { get; init; }

    /// <summary>Existing host settings, used only to avoid profile-id collisions.</summary>
    public ProfileSettings? ExistingProfiles { get; init; }
}

/// <summary>One imported profile with its own macro and layout snapshot.</summary>
public sealed class ImportedProfile
{
    public required Profile Profile { get; init; }
    public required MacroLibrary Macros { get; init; }
    public required IReadOnlyDictionary<string, LcdLayout> Layouts { get; init; }
    public byte[] ProfileId { get; init; } = [];
    public bool Active { get; init; }
}

/// <summary>
/// Import result. Nothing is written to profiles.json or macros.json; the caller decides how to
/// merge and persist the returned models. Only extracted media files are written to disk.
/// </summary>
public sealed class ContainerImportResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public ProfileSettings? Profiles { get; init; }
    public MacroLibrary? Macros { get; init; }
    public IReadOnlyList<ImportedProfile> ImportedProfiles { get; init; } = [];

    /// <summary>Canonical resource UUID to extracted host file path.</summary>
    public IReadOnlyDictionary<string, string> ExtractedResources { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public IReadOnlyList<string> Warnings { get; init; } = [];
}
