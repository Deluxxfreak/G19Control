using G19Control.Localization;
using System.Security.Cryptography;
using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Builds a complete container image from the host models. Media are read only: the original files,
/// layouts, profiles.json and macros.json are never changed. Derived PNGs are added as embedded
/// resources while videos stay external in v1 (format draft sections 8.1 and 8.2).
/// </summary>
public static class ProfileContainerExporter
{
    public static ContainerExportResult Export(ContainerExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var full = new Run(request, embedMedia: true).Execute();
        if (full.Success || !full.TooLarge)
            return full;

        // The 64 KiB capacity wins over optional media. Profiles and macros always stay in the
        // container; embedded images/animations are retried as external references and reported.
        var withoutMedia = new Run(request, embedMedia: false).Execute();
        if (!withoutMedia.Success)
            return full;

        var warnings = full.Warnings
            .Concat(withoutMedia.Warnings)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        warnings.Insert(0, Translator.T("Das vollständige Abbild überschritt 64 KiB. Eingebettete Medien bleiben ")
                           + Translator.T("deshalb extern; Profile, Makros und Layouts sind vollständig enthalten."));

        return new ContainerExportResult
        {
            Success = true,
            Image = withoutMedia.Image,
            Mode = withoutMedia.Mode,
            Resources = withoutMedia.Resources,
            Warnings = warnings,
        };
    }

    private sealed class Run
    {
        private static readonly IReadOnlyDictionary<string, LcdLayout> EmptyLayouts =
            new Dictionary<string, LcdLayout>(StringComparer.OrdinalIgnoreCase);

        private readonly ContainerExportRequest _request;
        private readonly bool _embedMedia;
        private readonly List<string> _warnings = [];
        private readonly List<ExportedResource> _entries = [];
        private readonly Dictionary<string, ExportedResource> _embedded = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _dedup = new(StringComparer.Ordinal);
        private readonly HashSet<string> _externalKeys = new(StringComparer.Ordinal);

        public Run(ContainerExportRequest request, bool embedMedia)
        {
            _request = request;
            _embedMedia = embedMedia;
        }

        public ContainerExportResult Execute()
        {
            if (_request.ContainerUuid.Length != 16)
                return Fail(Translator.T("Die Container-UUID muss genau 16 Bytes haben."));
            if (_request.DeviceId.Length != 16)
                return Fail(Translator.T("Die Geräte-ID muss genau 16 Bytes haben."));
            if (_request.Generation == 0)
                return Fail(Translator.T("Die Generation muss größer als null sein."));

            var profiles = new List<ProfileSource>();
            foreach (var profile in _request.Profiles.Profiles)
            {
                if (string.IsNullOrWhiteSpace(profile.Id))
                {
                    _warnings.Add(Translator.T("Ein Profil ohne ID wird übersprungen."));
                    continue;
                }

                var profileId = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, profile.Id);
                _request.Layouts.TryGetValue(profile.Id, out var found);
                var layouts = found ?? EmptyLayouts;
                if (layouts.Count == 0)
                    _warnings.Add(Translator.TFormat($"Für Profil „{profile.Id}“ sind keine Layouts vorhanden; Medien bleiben extern."));

                var references = CollectMedia(profile.Id, layouts);
                var document = ProfileSuperJsonFactory.Create(
                    profile,
                    MacrosFor(profile),
                    layouts,
                    profileId,
                    references: references);
                var name = string.IsNullOrWhiteSpace(profile.Name) ? profile.Id : profile.Name.Trim();

                profiles.Add(ProfileSource.FromDocument(
                    profileId, name, document, profile.Id == _request.Profiles.ActiveId));
            }

            if (profiles.Count == 0)
                return Fail(Translator.T("Es sind keine Profile für den Export vorhanden."));

            if (profiles.All(item => !item.Active))
            {
                profiles[0] = profiles[0] with { Active = true };
                _warnings.Add(Translator.T("Kein aktives Profil gefunden; das erste Profil wird als ACTIVE markiert."));
            }

            var resources = _embedded.Values.Select(ToResourceSource).ToList();
            var timestamp = (ulong)Math.Max(0, _request.TimestampUtc.ToUnixTimeSeconds());
            var plan = new SlotBuildPlan
            {
                Mode = ContainerMode.Single,
                PhysicalSlotIndex = 0,
                LogicalSlotIndex = 0,
                Generation = _request.Generation,
                Role = SlotRole.None,
                ContainerUuid = _request.ContainerUuid,
                DeviceId = _request.DeviceId,
                CreatedTimestamp = timestamp,
                ModifiedTimestamp = timestamp,
                Profiles = profiles,
                Resources = resources,
            };

            if (!ProfileContainerBuilder.TryMeasureSlot(plan, out var size, out var measureError))
                return Fail(measureError ?? Translator.T("Die Containergröße konnte nicht bestimmt werden."));

            byte[] image;
            ContainerMode mode;
            if (size > ContainerConstants.TotalSize)
            {
                return Fail(
                    Translator.TFormat($"Der Export benötigt {size} Bytes und überschreitet die 64 KiB des Onboard-Speichers. ") +
                    Translator.T("Medien sollten extern bleiben oder verkleinert werden."),
                    tooLarge: true);
            }

            if (size <= ContainerConstants.SlotSize)
            {
                mode = ContainerMode.AB;
                var active = ClonePlan(plan, ContainerMode.AB, 0, 0, SlotRole.Active, _request.Generation);
                var backup = ClonePlan(
                    plan, ContainerMode.AB, 1, 1, SlotRole.Backup, Math.Max(1, _request.Generation - 1));
                if (!ProfileContainerBuilder.TryBuildAB(active, backup, out var built, out var buildError))
                    return Fail(buildError ?? Translator.T("Der A/B-Container konnte nicht gebaut werden."));

                image = built!;
            }
            else
            {
                mode = ContainerMode.Single;
                if (!ProfileContainerBuilder.TryBuildSingle(plan, out var built, out var buildError))
                    return Fail(buildError ?? Translator.T("Der Single-Container konnte nicht gebaut werden."));

                image = built!;
            }

            return new ContainerExportResult
            {
                Success = true,
                Image = image,
                Mode = mode,
                Resources = _entries.ToArray(),
                Warnings = _warnings.ToArray(),
            };
        }

        /// <summary>
        /// One profile only needs the macros it can actually trigger. Copying the whole library into
        /// every profile would multiply large recordings and quickly exceed the 64 KiB image. The
        /// follow-up chain (<see cref="Macro.NextMacroId"/>) is included so chained macros stay intact.
        /// </summary>
        private MacroLibrary MacrosFor(Profile profile)
        {
            var scoped = new MacroLibrary { Version = _request.Macros.Version };
            var pending = new Queue<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var action in profile.Actions.Values)
            {
                if (string.IsNullOrWhiteSpace(action))
                    continue;

                var value = action.Trim();
                if (!value.StartsWith("macro:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var id = value[6..].Trim();
                if (id.Length > 0 && seen.Add(id))
                    pending.Enqueue(id);
            }

            while (pending.Count > 0)
            {
                var id = pending.Dequeue();
                var macro = _request.Macros.Macros.FirstOrDefault(
                    item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
                if (macro is null)
                {
                    _warnings.Add(Translator.TFormat($"Profil „{profile.Id}“ verweist auf das fehlende Makro „{id}“."));
                    continue;
                }

                scoped.Macros.Add(macro.Clone());
                if (!string.IsNullOrWhiteSpace(macro.NextMacroId)
                    && seen.Add(macro.NextMacroId.Trim()))
                {
                    pending.Enqueue(macro.NextMacroId.Trim());
                }
            }

            return scoped;
        }

        /// <summary>
        /// Collects all media referenced by the layouts. Reference keys are the original path
        /// strings, exactly what the importer looks up when it rewrites layout paths.
        /// </summary>
        private ResourceReferences CollectMedia(string profileId, IReadOnlyDictionary<string, LcdLayout> layouts)
        {
            var references = new ResourceReferences();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var pair in layouts.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                var layout = pair.Value;
                if (layout is null)
                    continue;

                foreach (var widget in layout.Widgets ?? [])
                {
                    if (widget is null || string.IsNullOrWhiteSpace(widget.ImagePath))
                        continue;

                    byte type = widget.Kind switch
                    {
                        LcdWidgetKind.Image => ContainerConstants.ResourceTypeImage,
                        LcdWidgetKind.Gif => ContainerConstants.ResourceTypeAnimation,
                        LcdWidgetKind.Video => ContainerConstants.ResourceTypeVideo,
                        _ => 0,
                    };
                    if (type == 0)
                        continue;

                    HandlePath(
                        references, seenKeys, widget.ImagePath.Trim(), layout, type,
                        Translator.TFormat($"Profil „{profileId}“, Layout „{pair.Key}“, Widget"));
                }

                foreach (var layer in layout.Layers ?? [])
                {
                    if (layer is null)
                        continue;

                    if (!string.IsNullOrWhiteSpace(layer.BackgroundImage))
                    {
                        HandlePath(
                            references, seenKeys, layer.BackgroundImage.Trim(), layout,
                            ContainerConstants.ResourceTypeImage,
                            Translator.TFormat($"Profil „{profileId}“, Layout „{pair.Key}“, Ebene „{layer.Name}“"));
                    }

                    if (!string.IsNullOrWhiteSpace(layer.BackgroundVideo))
                    {
                        HandlePath(
                            references, seenKeys, layer.BackgroundVideo.Trim(), layout,
                            ContainerConstants.ResourceTypeVideo,
                            Translator.TFormat($"Profil „{profileId}“, Layout „{pair.Key}“, Ebene „{layer.Name}“"));
                    }
                }
            }

            return references;
        }

        private void HandlePath(
            ResourceReferences references,
            HashSet<string> seenKeys,
            string path,
            LcdLayout layout,
            byte type,
            string location)
        {
            if (!seenKeys.Add(path))
                return;

            var resolved = Resolve(path, layout);
            if (!File.Exists(resolved))
            {
                _warnings.Add(Translator.TFormat($"{location}: Mediendatei „{path}“ wurde nicht gefunden; der Pfad bleibt extern."));
                return;
            }

            if (!_embedMedia)
            {
                _warnings.Add(Translator.TFormat($"{location}: „{path}“ bleibt extern, damit das Abbild in 64 KiB passt."));
                AddExternal(path, resolved, type);
                return;
            }

            if (type == ContainerConstants.ResourceTypeVideo && !_request.EmbedVideos)
            {
                AddExternal(path, resolved, type);
                return;
            }

            byte[] source;
            try
            {
                source = File.ReadAllBytes(resolved);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _warnings.Add(Translator.TFormat($"{location}: Mediendatei „{path}“ konnte nicht gelesen werden: {ex.Message}"));
                return;
            }

            if (type == ContainerConstants.ResourceTypeImage)
            {
                if (IsPng(source, resolved))
                {
                    if (PngMediaDeriver.TryDerive(source, out var derived, out var error))
                    {
                        var id = Register(derived, type, path, resolved, derivedFromFile: true);
                        references.Images[path] = id;
                        return;
                    }

                    _warnings.Add(Translator.TFormat($"{location}: „{path}“ konnte nicht abgeleitet werden: {error}"));
                    AddExternal(path, resolved, type);
                    return;
                }

                _warnings.Add(
                    Translator.TFormat($"{location}: Bildformat von „{path}“ wird ohne Bildbibliothek nicht abgeleitet; die Datei bleibt extern."));
                AddExternal(path, resolved, type);
                return;
            }

            if (type == ContainerConstants.ResourceTypeAnimation && !IsGif(source, resolved))
            {
                _warnings.Add(Translator.TFormat($"{location}: „{path}“ ist keine GIF-Animation; die Datei bleibt extern."));
                AddExternal(path, resolved, type);
                return;
            }

            var resourceId = Register(source, type, path, resolved, derivedFromFile: false);
            if (type == ContainerConstants.ResourceTypeAnimation)
                references.Animations[path] = resourceId;
            else
                references.Videos[path] = resourceId;
        }

        private string Register(
            byte[] bytes, byte type, string referenceKey, string sourcePath, bool derivedFromFile)
        {
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (_dedup.TryGetValue(hash, out var existing))
                return existing;

            var id = UuidUtil.DeriveFromString(
                ContainerConstants.ResourceIdNamespace, "resource:" + hash);
            var canonical = UuidUtil.ToCanonical(id);
            _dedup[hash] = canonical;
            var resource = new ExportedResource
            {
                ResourceId = id,
                Bytes = bytes,
                Type = type,
                SourcePath = sourcePath,
                ReferenceKey = referenceKey,
                Derived = derivedFromFile,
                Embedded = true,
            };
            _embedded[canonical] = resource;
            _entries.Add(resource);
            return canonical;
        }

        private void AddExternal(string referenceKey, string sourcePath, byte type)
        {
            if (!_externalKeys.Add(sourcePath))
                return;

            _entries.Add(new ExportedResource
            {
                ResourceId = [],
                Bytes = [],
                Type = type,
                SourcePath = sourcePath,
                ReferenceKey = referenceKey,
                Derived = false,
                Embedded = false,
            });
        }

        private ResourceSource ToResourceSource(ExportedResource resource)
        {
            var compression = ContainerConstants.CompressionNone;
            if (_request.CompressResources)
            {
                var compressed = CompressionCodec.Compress(resource.Bytes, ContainerConstants.CompressionBrotli);
                if (compressed.Length < resource.Bytes.Length)
                    compression = ContainerConstants.CompressionBrotli;
            }

            return new ResourceSource(resource.ResourceId, resource.Bytes, resource.Type, compression);
        }

        /// <summary>
        /// Resolves a layout media path without writing anything. Relative paths are tried against
        /// the explicit base, the layout folder and the standard image folders.
        /// </summary>
        private string Resolve(string path, LcdLayout layout)
        {
            if (Path.IsPathRooted(path))
                return Path.GetFullPath(path);

            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(_request.MediaBaseDirectory))
                candidates.Add(_request.MediaBaseDirectory);
            if (!string.IsNullOrWhiteSpace(layout.FilePath))
            {
                var folder = Path.GetDirectoryName(Path.GetFullPath(layout.FilePath));
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    candidates.Add(folder);
                    candidates.Add(Path.Combine(folder, "images"));
                }
            }

            candidates.Add(LcdLayout.DirectoryForImages);
            candidates.Add(LcdLayout.Folder);

            foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var full = Path.GetFullPath(Path.Combine(candidate, path));
                    if (File.Exists(full))
                        return full;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // A malformed path is reported as missing by the caller.
                }
            }

            return path;
        }

        private static bool IsPng(byte[] bytes, string path) =>
            (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            || Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);

        private static bool IsGif(byte[] bytes, string path) =>
            (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
            || Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);

        private static SlotBuildPlan ClonePlan(
            SlotBuildPlan source,
            ContainerMode mode,
            byte physicalSlot,
            byte logicalSlot,
            SlotRole role,
            uint generation) => new()
            {
                Mode = mode,
                PhysicalSlotIndex = physicalSlot,
                LogicalSlotIndex = logicalSlot,
                Generation = generation,
                Role = role,
                ContainerUuid = source.ContainerUuid,
                DeviceId = source.DeviceId,
                CreatedTimestamp = source.CreatedTimestamp,
                ModifiedTimestamp = source.ModifiedTimestamp,
                Profiles = source.Profiles,
                Resources = source.Resources,
            };

        private ContainerExportResult Fail(string message, bool tooLarge = false) => new()
        {
            Success = false,
            Error = message,
            TooLarge = tooLarge,
            Warnings = _warnings.ToArray(),
        };
    }
}
