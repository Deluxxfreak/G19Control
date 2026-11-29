using G19Control.Localization;
using System.Text.Json;
using System.Text.Json.Nodes;
using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Maps a validated container onto the models the app already uses. This is a pure host layer:
/// no device access and no write to profiles.json or macros.json. Missing media is reported as a
/// warning, as documented in format draft section 12; a failed file write is a hard error.
/// </summary>
public static class ProfileContainerImporter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static string DefaultResourceDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control",
        "resources");

    public static ContainerImportResult Import(ContainerImportRequest request)
    {
        if (request is null)
            throw new ArgumentNullException(nameof(request));

        return new Run(request).Execute();
    }

    private sealed class Run
    {
        private readonly ContainerImportRequest _request;
        private readonly Dictionary<string, string> _extracted = new(StringComparer.Ordinal);
        private readonly Dictionary<string, LoadedResource> _resources = new(StringComparer.Ordinal);
        private readonly List<string> _warnings = [];
        private readonly List<ImportedProfile> _imported = [];
        private readonly MacroLibrary _mergedMacros = new();
        private readonly HashSet<string> _usedProfileIds = new(StringComparer.OrdinalIgnoreCase);

        public Run(ContainerImportRequest request)
        {
            _request = request;
        }

        public ContainerImportResult Execute()
        {
            var container = _request.Container;
            if (container.Profiles.Count == 0)
                return Fail(Translator.T("Der Container enthält keine Profile."));

            var directory = Path.GetFullPath(_request.ResourceDirectory ?? DefaultResourceDirectory);

            foreach (var resource in container.Resources)
                _resources[UuidUtil.ToCanonical(resource.Entry.ResourceId)] = resource;

            // Keys are host-side widget names and may repeat in different profiles, so they are
            // resolved per document while extracted files remain shared by resource UUID.
            var keyMaps = new List<Dictionary<string, string>>();
            try
            {
                foreach (var profile in container.Profiles)
                    keyMaps.Add(CollectReferences(profile.Document, directory));
            }
            catch (InvalidOperationException ex)
            {
                return Fail(ex.Message);
            }

            ImportedProfile? activeProfile = null;
            var activeCount = 0;

            for (var index = 0; index < container.Profiles.Count; index++)
            {
                var loaded = container.Profiles[index];
                var document = loaded.Document;
                var profileId = UuidUtil.ToCanonical(loaded.Entry.ProfileId);
                var hostId = FindHostId(profileId);
                _usedProfileIds.Add(hostId);

                var profile = BuildProfile(document, hostId);
                var macroMap = new Dictionary<string, string>(StringComparer.Ordinal);
                var macros = ImportMacros(document.Macros, macroMap);
                profile.Actions = RemapActions(profile.Actions, macroMap);

                var imported = new ImportedProfile
                {
                    Profile = profile,
                    Macros = macros,
                    Layouts = ImportLayouts(document.Lcd, keyMaps[index]),
                    ProfileId = loaded.Entry.ProfileId,
                    Active = loaded.Entry.IsActive,
                };

                _imported.Add(imported);
                if (loaded.Entry.IsActive)
                {
                    activeCount++;
                    activeProfile = imported;
                }
            }

            if (activeCount != 1)
                _warnings.Add(Translator.TFormat($"Der Container markiert {activeCount} Profile als ACTIVE; erwartet genau eins."));

            var settings = new ProfileSettings
            {
                Version = ProfileSettings.CurrentVersion,
                Profiles = _imported.Select(item => item.Profile).ToList(),
            };
            settings.Normalize();

            // Normalize may have repaired a duplicate id; use the repaired object here.
            if (activeProfile is not null)
                settings.ActiveId = activeProfile.Profile.Id;

            _mergedMacros.Normalize();

            return new ContainerImportResult
            {
                Success = true,
                Profiles = settings,
                Macros = _mergedMacros,
                ImportedProfiles = _imported.ToArray(),
                ExtractedResources = new Dictionary<string, string>(_extracted, StringComparer.Ordinal),
                Warnings = _warnings.ToArray(),
            };
        }

        private Dictionary<string, string> CollectReferences(ProfileSuperJson document, string directory)
        {
            var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
            AddGroup(document.Resources.Images, directory, byKey);
            AddGroup(document.Resources.Animations, directory, byKey);
            AddGroup(document.Resources.Videos, directory, byKey);

            foreach (var pair in byKey)
            {
                if (!_extracted.ContainsKey(pair.Value))
                    _warnings.Add(Translator.TFormat($"Ressource {pair.Value} (Referenz „{pair.Key}“) ist nicht im Container enthalten."));
            }

            return byKey;
        }

        private void AddGroup(
            Dictionary<string, string>? references, string directory, Dictionary<string, string> byKey)
        {
            foreach (var pair in references ?? [])
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
                    continue;

                byKey[pair.Key] = pair.Value;
                if (_extracted.ContainsKey(pair.Value))
                    continue;

                if (!UuidUtil.TryParseCanonical(pair.Value, out var id, out _))
                {
                    _warnings.Add(Translator.TFormat($"Ungültige Ressourcen-UUID „{pair.Value}“ bei Referenz „{pair.Key}“."));
                    continue;
                }

                var uuid = UuidUtil.ToCanonical(id);
                if (!_resources.TryGetValue(uuid, out var resource))
                    continue;

                if (!TryPersist(resource, directory, out var path, out var error))
                    throw new InvalidOperationException(error);

                _extracted[uuid] = path;
            }
        }

        private static bool TryPersist(LoadedResource resource, string directory, out string path, out string error)
        {
            path = "";
            try
            {
                Directory.CreateDirectory(directory);
                var uuid = UuidUtil.ToCanonical(resource.Entry.ResourceId);
                path = Path.Combine(directory, uuid + DetectExtension(resource));
                if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(resource.Data))
                {
                    error = "";
                    return true;
                }

                File.WriteAllBytes(path, resource.Data);
                error = "";
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                error = Translator.TFormat($"Ressource {UuidUtil.ToCanonical(resource.Entry.ResourceId)} konnte nicht extrahiert werden: {ex.Message}");
                return false;
            }
        }

        private static string DetectExtension(LoadedResource resource)
        {
            var data = resource.Data;
            if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
                return ".png";
            if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
                return ".jpg";
            if (data.Length >= 4 && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'8')
                return ".gif";
            if (data.Length >= 12 && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
                && data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
                return ".webp";
            if (data.Length >= 8 && data[4] == (byte)'f' && data[5] == (byte)'t' && data[6] == (byte)'y' && data[7] == (byte)'p')
                return ".mp4";

            return resource.Entry.Type switch
            {
                ContainerConstants.ResourceTypeImage => ".img",
                ContainerConstants.ResourceTypeAnimation => ".gif",
                ContainerConstants.ResourceTypeVideo => ".vid",
                _ => ".bin",
            };
        }

        private string FindHostId(string canonicalUuid)
        {
            for (var i = 1; i <= 12; i++)
            {
                var id = "M" + i;
                if (Matches(id, canonicalUuid))
                    return id;
            }

            for (var i = 1; i <= 999; i++)
            {
                var id = "P" + i;
                if (Matches(id, canonicalUuid))
                    return id;
            }

            var used = new HashSet<string>(_usedProfileIds, StringComparer.OrdinalIgnoreCase);
            if (_request.ExistingProfiles is not null)
            {
                foreach (var profile in _request.ExistingProfiles.Profiles)
                    used.Add(profile.Id);
            }

            var number = 1;
            while (used.Contains("P" + number))
                number++;

            _warnings.Add(Translator.TFormat($"Profil-UUID {canonicalUuid} hat keine bekannte Host-ID; „P{number}“ wird vergeben."));
            return "P" + number;
        }

        private static bool Matches(string hostId, string canonicalUuid) =>
            UuidUtil.ToCanonical(UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, hostId))
                == canonicalUuid;

        private Profile BuildProfile(ProfileSuperJson document, string hostId)
        {
            var settings = document.Settings ?? new JsonObject();

            var version = Get<int>(settings, "profileSettingsVersion", out var hasVersion);
            if (hasVersion && version > ProfileSettings.CurrentVersion)
                _warnings.Add(Translator.TFormat($"Super-JSON stammt aus Profilsettings-Version {version}; diese App kennt {ProfileSettings.CurrentVersion}."));

            var bindings = Deserialize<Dictionary<string, MacroBindingOptions>>(document.KeyAssignments?["bindings"])
                ?? [];
            foreach (var binding in bindings.Values)
                binding?.Normalize();

            var profile = new Profile
            {
                Id = hostId,
                Name = string.IsNullOrWhiteSpace(document.Name) ? hostId : document.Name.Trim(),
                Actions = Deserialize<Dictionary<string, string>>(document.KeyAssignments?["actions"]) ?? [],
                MacroBindings = bindings,
            };

            var backlight = Get<string>(settings, "backlight", out var hasBacklight);
            if (hasBacklight && backlight is not null)
                profile.Backlight = ProfileSettings.NormalizeHex(backlight);

            var brightness = Get<int>(settings, "brightness", out var hasBrightness);
            if (hasBrightness)
                profile.Brightness = Math.Clamp(brightness, 0, 100);

            var keyBrightness = Get<int>(settings, "keyBrightness", out var hasKeyBrightness);
            if (hasKeyBrightness)
                profile.KeyBrightness = Math.Clamp(keyBrightness, 0, 100);

            return profile;
        }

        private MacroLibrary ImportMacros(JsonObject? node, Dictionary<string, string> idMap)
        {
            var library = Deserialize<MacroLibrary>(node) ?? new MacroLibrary();
            library.Normalize();

            foreach (var macro in library.Macros)
            {
                var original = macro.Id;
                if (_mergedMacros.Find(macro.Id) is not null)
                    macro.Id = _mergedMacros.NextId();

                idMap[original] = macro.Id;
                _mergedMacros.Macros.Add(macro.Clone());
            }

            foreach (var macro in library.Macros)
            {
                if (macro.NextMacroId is not null && idMap.TryGetValue(macro.NextMacroId, out var mapped))
                    macro.NextMacroId = mapped;
            }

            return library;
        }

        private static Dictionary<string, string> RemapActions(
            Dictionary<string, string>? actions, Dictionary<string, string> macroMap)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in actions ?? [])
            {
                var value = pair.Value ?? "";
                if (value.StartsWith("macro:", StringComparison.OrdinalIgnoreCase))
                {
                    var id = value[6..];
                    if (macroMap.TryGetValue(id, out var mapped))
                        value = "macro:" + mapped;
                }

                result[pair.Key] = value;
            }

            return result;
        }

        private IReadOnlyDictionary<string, LcdLayout> ImportLayouts(
            JsonObject? node, Dictionary<string, string> byKey)
        {
            var source = Deserialize<Dictionary<string, LcdLayout>>(node?["layouts"])
                ?? new Dictionary<string, LcdLayout>(StringComparer.OrdinalIgnoreCase);

            var result = new Dictionary<string, LcdLayout>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in source)
            {
                if (pair.Value is null)
                    continue;

                var layout = pair.Value;
                foreach (var widget in layout.Widgets ?? [])
                {
                    if (widget is not null)
                        widget.ImagePath = ResolvePath(widget.ImagePath, byKey);
                }

                foreach (var layer in layout.Layers ?? [])
                {
                    if (layer is null)
                        continue;

                    layer.BackgroundImage = ResolvePath(layer.BackgroundImage, byKey);
                    layer.BackgroundVideo = ResolvePath(layer.BackgroundVideo, byKey);
                }

                result[pair.Key] = layout;
            }

            return result;
        }

        private string ResolvePath(string? value, Dictionary<string, string> byKeyMap)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "";

            var trimmed = value.Trim();
            if (byKeyMap.TryGetValue(trimmed, out var uuid) && _extracted.TryGetValue(uuid, out var byKey))
                return byKey;

            if (TryCanonical(trimmed, out var canonical) && _extracted.TryGetValue(canonical, out var byUuid))
                return byUuid;

            // A layout may carry "<uuid>.png" or a path ending in the UUID.
            var slash = trimmed.Replace('\\', '/').LastIndexOf('/');
            var file = slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
            if (TryCanonical(file, out canonical) && _extracted.TryGetValue(canonical, out byUuid))
                return byUuid;

            return trimmed;
        }

        private static bool TryCanonical(string value, out string canonical)
        {
            if (UuidUtil.TryParseCanonical(value, out var bytes, out _))
            {
                canonical = UuidUtil.ToCanonical(bytes);
                return true;
            }

            var dot = value.LastIndexOf('.');
            if (dot > 0 && UuidUtil.TryParseCanonical(value[..dot], out bytes, out _))
            {
                canonical = UuidUtil.ToCanonical(bytes);
                return true;
            }

            canonical = "";
            return false;
        }

        private static T Get<T>(JsonObject node, string name, out bool hasValue)
        {
            // The factory writes anonymous-object names ("Backlight"), older files may use
            // lower-case names. JsonObject lookups are case-sensitive, so check both.
            if (!node.TryGetPropertyValue(name, out var value) || value is null)
            {
                foreach (var pair in node)
                {
                    if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)
                        && pair.Value is not null)
                    {
                        value = pair.Value;
                        break;
                    }
                }
            }

            hasValue = value is not null;
            if (!hasValue)
                return default!;

            try
            {
                return value!.GetValue<T>();
            }
            catch (InvalidOperationException)
            {
                hasValue = false;
                return default!;
            }
        }

        private static T? Deserialize<T>(JsonNode? node)
        {
            if (node is null)
                return default;

            try
            {
                return JsonSerializer.Deserialize<T>(node.ToJsonString(), Options);
            }
            catch (JsonException)
            {
                return default;
            }
        }

        private ContainerImportResult Fail(string message) => new()
        {
            Success = false,
            Error = message,
            Warnings = _warnings.ToArray(),
        };
    }
}
