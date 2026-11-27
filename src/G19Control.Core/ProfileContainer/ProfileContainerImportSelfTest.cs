using System.Text.Json;
using System.Text.Json.Nodes;
using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;

namespace G19Control.Core.ProfileContainer;

/// <summary>Headless import checks. Only a temporary media directory is written, never a device.</summary>
public static class ProfileContainerImportSelfTest
{
    private static readonly byte[] ContainerUuid =
        UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

    private static readonly byte[] ProfileA = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "M1");
    private static readonly byte[] ProfileB = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "P4");
    private static readonly byte[] ResourcePng = UuidUtil.ParseCanonical("aaaaaaaa-1111-2222-3333-444444444444");
    private static readonly byte[] ResourceVideo = UuidUtil.ParseCanonical("bbbbbbbb-1111-2222-3333-444444444444");

    public static IReadOnlyList<string> Run(out bool allPassed)
    {
        var lines = new List<string>();
        var passed = true;

        void Check(string name, bool condition, string? detail = null)
        {
            if (!condition)
                passed = false;

            lines.Add($"{(condition ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? "" : " – " + detail)}");
        }

        var root = Path.Combine(
            Path.GetTempPath(), "g19-import-selftest-" + Guid.NewGuid().ToString("N"));
        var media = Path.Combine(root, "resources");
        Directory.CreateDirectory(media);

        try
        {
            var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5 };
            var video = new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', 9, 8, 7 };

            var image = ProfileContainerBuilder.BuildSingle(new SlotBuildPlan
            {
                Mode = ContainerMode.Single,
                Generation = 1,
                ContainerUuid = ContainerUuid,
                Profiles =
                [
                    ProfileSource.FromDocument(ProfileA, "Basis", Document(ProfileA, "Basis", "7E0015", 80, "K1", ResourcePng, "K2", out _), false),
                    ProfileSource.FromDocument(ProfileB, "Ziel", Document(ProfileB, "Ziel", "0060C0", 60, "K1", ResourceVideo, null, out _), true),
                ],
                Resources =
                [
                    new ResourceSource(ResourcePng, png, ContainerConstants.ResourceTypeImage),
                    new ResourceSource(ResourceVideo, video, ContainerConstants.ResourceTypeVideo),
                ],
            });

            if (!ProfileContainerLoader.TryLoad(image, out var load, out var loadError) || load?.Selected is null)
            {
                Check("Import fixture loads", false, loadError);
            }
            else
            {
                var result = ProfileContainerImporter.Import(new ContainerImportRequest
                {
                    Container = load.Selected,
                    ResourceDirectory = media,
                });

                Check("Import succeeds", result.Success, result.Error);
                Check("Import keeps host profile ids",
                    result.Profiles?.Profiles.Select(p => p.Id).SequenceEqual(["M1", "P4"]) == true,
                    result.Profiles is null ? "no profiles" : string.Join(",", result.Profiles.Profiles.Select(p => p.Id)));
                Check("Import selects the active profile", result.Profiles?.ActiveId == "P4");
                Check("Import restores profile settings",
                    result.Profiles?.Find("P4")?.Backlight == "0060C0"
                    && result.Profiles?.Find("P4")?.Brightness == 60);
                Check("Import remaps duplicate macro ids",
                    result.ImportedProfiles[0].Macros.Find("K1") is not null
                    && result.ImportedProfiles[1].Macros.Macros.Single().Id == "K2");
                Check("Import remaps macro actions",
                    result.ImportedProfiles[1].Profile.Actions.TryGetValue("G1", out var action) && action == "macro:K2");
                Check("Import follows macro chains",
                    result.ImportedProfiles[0].Macros.Find("K1")?.NextMacroId == "K2");
                Check("Import merges macros without id clashes", result.Macros?.Macros.Count == 2);
                Check("Import extracts both resources", result.ExtractedResources.Count == 2);
                Check("Import detects media extensions",
                    result.ExtractedResources.Values.Any(p => p.EndsWith(".png", StringComparison.Ordinal))
                    && result.ExtractedResources.Values.Any(p => p.EndsWith(".mp4", StringComparison.Ordinal)),
                    string.Join(",", result.ExtractedResources.Values));
                Check("Import writes exact resource bytes",
                    result.ExtractedResources.Values.Any(p => File.ReadAllBytes(p).AsSpan().SequenceEqual(png))
                    && result.ExtractedResources.Values.Any(p => File.ReadAllBytes(p).AsSpan().SequenceEqual(video)));
                Check("Import resolves layout references",
                    result.ImportedProfiles[0].Layouts["Basis"].Widgets[0].ImagePath.EndsWith(".png", StringComparison.Ordinal)
                    && result.ImportedProfiles[0].Layouts["Basis"].Layers[0].BackgroundImage.EndsWith(".png", StringComparison.Ordinal)
                    && result.ImportedProfiles[1].Layouts["Ziel"].Widgets[0].ImagePath.EndsWith(".mp4", StringComparison.Ordinal));
                Check("Import leaves unrelated paths alone",
                    result.ImportedProfiles[0].Layouts["Basis"].Layers[0].BackgroundVideo == "lokal.mp4");

                // Re-import must be idempotent with the media already on disk.
                var repeat = ProfileContainerImporter.Import(new ContainerImportRequest
                {
                    Container = load.Selected,
                    ResourceDirectory = media,
                });
                Check("Re-import is idempotent", repeat.Success && repeat.Warnings.Count == result.Warnings.Count);
            }

            // A missing embedded resource is a warning, not a failed import.
            try
            {
                var missingId = UuidUtil.ParseCanonical("cccccccc-1111-2222-3333-444444444444");
                var doc = Document(ProfileA, "Fehlt", "7E0015", 100, "K1", ResourcePng, null, out _);
                var single = ProfileContainerBuilder.BuildSingle(new SlotBuildPlan
                {
                    Mode = ContainerMode.Single,
                    ContainerUuid = ContainerUuid,
                    Profiles = [ProfileSource.FromDocument(ProfileA, "Fehlt", doc, true)],
                    Resources = [new ResourceSource(ResourcePng, [1, 2, 3], ContainerConstants.ResourceTypeImage)],
                });
                ProfileContainerLoader.TryLoad(single, out var loaded, out _);

                // The validator rejects missing references, so add an external one after loading.
                var external = loaded!.Selected!;
                external.Profiles[0].Document.Resources.Images["extern"] = UuidUtil.ToCanonical(missingId);
                var result = ProfileContainerImporter.Import(new ContainerImportRequest
                {
                    Container = external,
                    ResourceDirectory = Path.Combine(root, "missing"),
                });

                Check("Missing resource import succeeds", result.Success);
                Check("Missing resource is reported", result.Warnings.Any(w => w.Contains(UuidUtil.ToCanonical(missingId))));
            }
            catch (Exception ex)
            {
                Check("Missing resource handling", false, ex.ToString());
            }

            // An empty container is rejected without an exception.
            try
            {
                var result = ProfileContainerImporter.Import(new ContainerImportRequest
                {
                    Container = new LoadedContainer
                    {
                        Header = new ContainerHeader(),
                        PhysicalStartPage = 0,
                        Profiles = [],
                        Resources = [],
                    },
                    ResourceDirectory = media,
                });

                Check("Empty container import is rejected", !result.Success && result.Error is not null);
            }
            catch (Exception ex)
            {
                Check("Empty container import", false, ex.ToString());
            }
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A locked temp directory must not mask the actual test result.
            }
        }

        allPassed = passed;
        return lines;
    }

    private static ProfileSuperJson Document(
        byte[] profileId, string name, string backlight, int brightness, string macroId,
        byte[] resourceId, string? nextMacroId, out MacroLibrary macros)
    {
        macros = new MacroLibrary
        {
            Macros =
            [
                new Macro
                {
                    Id = macroId,
                    Name = "Makro " + name,
                    RepeatMode = MacroRepeatMode.Times,
                    RepeatCount = 2,
                    NextMacroId = nextMacroId,
                    Steps = [new MacroStep { Type = MacroStepType.Delay, DelayMs = 25 }],
                },
            ],
        };

        var profile = new Profile
        {
            Id = name,
            Name = name,
            Backlight = backlight,
            Brightness = brightness,
            Actions = new Dictionary<string, string> { ["G1"] = "macro:" + macroId },
            MacroBindings = new Dictionary<string, MacroBindingOptions>
            {
                ["G1"] = new MacroBindingOptions { RepeatMode = MacroRepeatOverride.Times, RepeatCount = 3 },
            },
        };

        var layout = new LcdLayout
        {
            Name = name,
            Widgets =
            [
                new LcdWidget { Kind = LcdWidgetKind.Image, ImagePath = UuidUtil.ToCanonical(resourceId) },
            ],
            Layers =
            [
                new LcdLayer { Name = "Bild", BackgroundImage = "bg", BackgroundVideo = "lokal.mp4" },
            ],
        };

        var layouts = new Dictionary<string, LcdLayout> { [name] = layout };
        var document = new ProfileSuperJson
        {
            Id = UuidUtil.ToCanonical(profileId),
            Name = name,
            Settings = Node(new
            {
                profile.Backlight,
                profile.Brightness,
                profile.KeyBrightness,
                profileSettingsVersion = ProfileSettings.CurrentVersion,
            }),
            Macros = Node(macros),
            KeyAssignments = Node(new { actions = profile.Actions, bindings = profile.MacroBindings }),
            Lcd = Node(new { layouts }),
        };
        document.Resources.Images["bg"] = UuidUtil.ToCanonical(resourceId);
        return document;
    }

    private static JsonObject Node(object value) =>
        JsonSerializer.SerializeToNode(value, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) as JsonObject ?? [];
}
