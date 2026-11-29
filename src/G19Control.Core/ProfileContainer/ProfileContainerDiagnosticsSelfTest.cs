using G19Control.Localization;
using System.Text;
using G19Control.Core.Devices;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Headless checks for the host diagnostic history. Only a temporary JSON file is written; no
/// device, container write or host settings file is touched.
/// </summary>
public static class ProfileContainerDiagnosticsSelfTest
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    private static readonly byte[] ContainerUuid =
        UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

    private static readonly byte[] ProfileId =
        UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "M1");

    public static IReadOnlyList<string> Run(out bool allPassed)
    {
        var lines = new List<string>();
        var passed = true;

        void Check(string name, bool condition, string? detail = null)
        {
            if (!condition)
                passed = false;

            lines.Add(Translator.TFormat($"{(condition ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? "" : " – " + detail)}"));
        }

        var root = Path.Combine(
            Path.GetTempPath(), "g19-diagnostics-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var path = Path.Combine(root, "diagnostics.json");

            // Default rule: warning starts at three relocations in ten operations.
            var history = new ContainerDiagnosticHistory();
            Add(history, 0, 0, 7);
            Add(history, 0, 0, 8);
            var two = ContainerDiagnosticLog.Evaluate(history);
            Check(Translator.T("Two relocations stay below the threshold"), !two.Warning && two.RecentRelocations == 2);

            Add(history, 0, 0, 9);
            var three = ContainerDiagnosticLog.Evaluate(history);
            Check(Translator.T("Three relocations trigger the default warning"), three.Warning && three.RecentRelocations == 3);
            Check(Translator.T("Warning keeps validation neutral"),
                three.Message is not null && three.Message.Contains(Translator.T("unverändert"), StringComparison.Ordinal));
            Check(Translator.T("Warning states the configured window"), three.WindowOperations == 10 && three.Threshold == 3);

            // The window slides: after ten further clean operations the old three are gone.
            for (var i = 0; i < 10; i++)
                Add(history, 0, 0, null);

            var expired = ContainerDiagnosticLog.Evaluate(history);
            Check(Translator.T("Old relocations leave the sliding window"), !expired.Warning && expired.RecentRelocations == 0);
            Check(Translator.T("Total counters survive window expiry"),
                expired.TotalOperations == 13 && expired.TotalRelocations == 3);

            // Threshold and window are configurable and survive a save/load round trip.
            var configured = new ContainerDiagnosticHistory
            {
                Thresholds = new ContainerDiagnosticThresholds
                {
                    RelocationWarningCount = 2,
                    WindowOperations = 5,
                },
            };
            Add(configured, 0, 0, 1);
            Add(configured, 0, 0, 2);
            Check(Translator.T("Configured threshold warns earlier"), ContainerDiagnosticLog.Evaluate(configured).Warning);

            var saveOk = ContainerDiagnosticLog.TrySave(configured, out var saveError, path);
            Check(Translator.T("History saves atomically"), saveOk && File.Exists(path), saveError);
            var reloaded = ContainerDiagnosticLog.Load(path, out var loadWarning);
            Check(Translator.T("History reloads with thresholds"),
                loadWarning is null
                && reloaded.Thresholds.RelocationWarningCount == 2
                && reloaded.Thresholds.WindowOperations == 5
                && reloaded.TotalOperations == 2
                && reloaded.TotalRelocations == 2);
            Check(Translator.T("Reloaded history still warns"), ContainerDiagnosticLog.Evaluate(reloaded).Warning);

            // One recorded operation may carry several events; it still counts as one operation.
            var multi = new ContainerDiagnosticHistory();
            ContainerDiagnosticLog.Record(
                multi,
                [
                    Relocation(1, 0, 3),
                    Relocation(1, 0, 4),
                    Relocation(1, 0, 5),
                ],
                "load",
                Now);
            var multiSummary = ContainerDiagnosticLog.Evaluate(multi);
            Check(Translator.T("One operation counts once"), multiSummary.TotalOperations == 1 && multiSummary.TotalRelocations == 3);
            Check(Translator.T("Three events in one operation warn"), multiSummary.Warning);

            // A corrupt file is moved aside and never prevents the app from starting.
            var corrupt = Path.Combine(root, "corrupt.json");
            File.WriteAllText(corrupt, "{ not json", Encoding.UTF8);
            var recovered = ContainerDiagnosticLog.Load(corrupt, out var corruptWarning);
            Check(Translator.T("Corrupt history yields a warning"), corruptWarning is not null);
            Check(Translator.T("Corrupt history is moved aside"), File.Exists(corrupt + ".bak"));
            Check(Translator.T("Corrupt history yields a clean state"), recovered.Operations.Count == 0 && recovered.TotalOperations == 0);

            // RecordAndSave counts one operation and persists counters for the next start.
            var saveSummary = ContainerDiagnosticLog.RecordAndSave(
                [Relocation(1, 0, 11), Relocation(1, 0, 12)],
                "load",
                Now,
                path,
                out _,
                out var recordError);
            Check(Translator.T("RecordAndSave persists without error"), recordError is null && saveSummary.TotalOperations == 3);
            Check(Translator.T("RecordAndSave warns across restarts"), saveSummary.Warning);

            // A real sync carries structured relocation diagnostics and outcome, without a device.
            try
            {
                var relocated = RelocatedImage();
                var fake = new FakeMemory(relocated);
                var sync = new ProfileContainerSyncService(fake).Sync(new ContainerSyncRequest
                {
                    Profiles = [ProfileSource.FromDocument(ProfileId, "Basis", Document(), true)],
                    ContainerUuid = ContainerUuid,
                    Generation = 2,
                    RecoveryPath = Path.Combine(root, "recovery.bin"),
                    TimestampUtc = Now,
                });

                Check(Translator.T("Relocated sync succeeds"), sync.Success, sync.Error);
                var relocations = sync.Diagnostics
                    .Where(item => item.Kind == ContainerDiagnosticKind.SlotRelocationDetected)
                    .ToArray();
                Check(Translator.T("Sync result carries relocation diagnostics"),
                    relocations.Length > 0 && relocations.Any(item => item.PhysicalStartPage == ContainerConstants.SlotPages),
                    string.Join(",", relocations.Select(item => item.PhysicalStartPage)));
                Check(Translator.T("Sync result carries its outcome"),
                    sync.Diagnostics.Any(item => item.Kind == ContainerDiagnosticKind.SyncSucceeded));
                Check(Translator.T("Relocation does not change selection"),
                    Loaded(fake.Image)?.Header.Generation == 2
                    && Loaded(fake.Image)?.PhysicalStartPage == 0);

                var syncPath = Path.Combine(root, "sync-diagnostics.json");
                var syncSummary = ContainerDiagnosticLog.RecordSyncAndSave(
                    sync, Now, syncPath, out _, out var syncError);
                Check(Translator.T("Sync diagnostics persist"), syncError is null && syncSummary.TotalOperations == 1);
            }
            catch (Exception ex)
            {
                Check(Translator.T("Sync diagnostics end to end"), false, ex.ToString());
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

    private static void Add(ContainerDiagnosticHistory history, byte logicalSlot, int physicalPage, uint? generation)
    {
        var items = generation is null
            ? Array.Empty<ContainerDiagnosticEvent>()
            : [Relocation(logicalSlot, physicalPage, generation.Value)];

        ContainerDiagnosticLog.Record(history, items, "load", Now);
    }

    private static ContainerDiagnosticEvent Relocation(byte logicalSlot, int physicalPage, uint generation) =>
        ContainerDiagnosticEvent.FromRelocation(new SlotRelocationEvent(
            UuidUtil.ToCanonical(ContainerUuid), generation, logicalSlot, physicalPage, Now));

    private static byte[] RelocatedImage()
    {
        var plan = new SlotBuildPlan
        {
            Mode = ContainerMode.AB,
            PhysicalSlotIndex = 1,
            LogicalSlotIndex = 0, // relocated on purpose: validation and selection must stay intact
            Generation = 1,
            Role = SlotRole.Active,
            ContainerUuid = ContainerUuid,
            Profiles = [ProfileSource.FromDocument(ProfileId, "Basis", Document(), true)],
            Resources = [new ResourceSource(
                UuidUtil.ParseCanonical("aaaaaaaa-1111-2222-3333-444444444444"),
                [1, 2, 3],
                ContainerConstants.ResourceTypeImage)],
        };

        // BuildSlotImage returns the full 64 KiB image with the slot at its physical position.
        return ProfileContainerBuilder.BuildSlotImage(plan);
    }

    private static ProfileSuperJson Document() => new()
    {
        Id = UuidUtil.ToCanonical(ProfileId),
        Name = "Basis",
    };

    private static LoadedContainer? Loaded(byte[] image) =>
        ProfileContainerLoader.TryLoad(image, out var load, out _) ? load?.Selected : null;

    private sealed class FakeMemory : IOnboardMemoryAccess
    {
        public FakeMemory(byte[] image) => Image = image.ToArray();

        public byte[] Image { get; }

        public bool TryReadImage(out byte[] image, out string error)
        {
            image = Image.ToArray();
            error = "";
            return true;
        }

        public bool TryWritePage(int page, ReadOnlySpan<byte> data, out string error)
        {
            if (page < 0 || page >= ContainerConstants.TotalPages || data.Length != ContainerConstants.PageSize)
            {
                error = Translator.T("Ungültige Seite");
                return false;
            }

            data.CopyTo(Image.AsSpan(page * ContainerConstants.PageSize, ContainerConstants.PageSize));
            error = "";
            return true;
        }

        public bool TryEraseHalf(int half, out string error)
        {
            if (half is < 0 or > 1)
            {
                error = Translator.T("Ungültige Hälfte");
                return false;
            }

            Array.Fill(Image, (byte)0xFF,
                half * ContainerConstants.SlotSize, ContainerConstants.SlotSize);
            error = "";
            return true;
        }

        public bool TryCommit(out string error)
        {
            error = "";
            return true;
        }
    }
}
