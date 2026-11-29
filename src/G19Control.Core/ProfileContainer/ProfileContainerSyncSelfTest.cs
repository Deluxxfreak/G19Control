using G19Control.Localization;
using G19Control.Core.Devices;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Headless checks for the sync state machine. The fake transport never opens a device, so all
/// mode switches and failure paths can be exercised safely.
/// </summary>
public static class ProfileContainerSyncSelfTest
{
    private const int PageSize = ContainerConstants.PageSize;

    private static readonly byte[] ContainerUuid =
        UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

    private static readonly byte[] DeviceId =
        UuidUtil.ParseCanonical("22223333-4444-5555-6666-777788889999");

    private static readonly byte[] ProfileA =
        UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "M1");

    private static readonly byte[] ProfileB =
        UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "P4");

    private static readonly byte[] ResourceA =
        UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "image:a");

    private static readonly byte[] ResourceB =
        UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "image:b");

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
            Path.GetTempPath(), "g19-sync-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var recovery = Path.Combine(root, "onboard.bin");

            // Single -> Single: header last, byte-exact backup, verified read-back.
            try
            {
                var initial = Single(4);
                var fake = new FakeMemory(initial);
                var result = Sync(fake, LargeProfiles(), LargeResources(), 5, recovery);

                Check(Translator.T("Single sync succeeds"), result.Success, result.Error);
                Check(Translator.T("Single sync mode/generation"), result.Mode == ContainerMode.Single && result.Generation == 5);
                Check(Translator.T("Single sync writes match built image"), fake.Image.AsSpan().SequenceEqual(result.WrittenImage));
                Check(Translator.T("Single sync keeps header page last"), fake.LastWriteOfPage(0) == fake.Writes - 1);
                Check(Translator.T("Single sync erases both halves"), fake.Erases.Contains(0) && fake.Erases.Contains(1));
                Check(Translator.T("Single sync backup is byte-exact"), File.ReadAllBytes(recovery).AsSpan().SequenceEqual(initial));
                Check(Translator.T("Single sync reloads new generation"), Loaded(fake.Image)?.Header.Generation == 5);
                Check(Translator.T("Single sync did not roll back"), !result.Restored);
            }
            catch (Exception ex)
            {
                Check(Translator.T("Single -> Single sync"), false, ex.ToString());
            }

            // A/B -> A/B: the free half gets the new generation, old role is corrected.
            try
            {
                var initial = Ab(10, 11);
                var fake = new FakeMemory(initial);
                var result = Sync(fake, SmallProfiles(), SmallResources(), 12, recovery);

                Check(Translator.T("A/B sync succeeds"), result.Success, result.Error);
                Check(Translator.T("A/B sync mode/generation"), result.Mode == ContainerMode.AB && result.Generation == 12);
                Check(
                    Translator.T("A/B sync writes into the free lower half"),
                    fake.Image.AsSpan(0, ContainerConstants.SlotSize)
                        .SequenceEqual(result.WrittenImage.AsSpan(0, ContainerConstants.SlotSize)));
                Check(Translator.T("A/B sync keeps upper payload"), fake.Image.AsSpan(ContainerConstants.SlotSize + 256, ContainerConstants.SlotSize - 256)
                    .SequenceEqual(initial.AsSpan(ContainerConstants.SlotSize + 256, ContainerConstants.SlotSize - 256)));
                Check(
                    Translator.T("A/B sync roles after correction"),
                    Header(fake.Image, 0)?.Generation == 12 && Header(fake.Image, 0)?.Role == SlotRole.Active
                    && Header(fake.Image, 1)?.Generation == 11 && Header(fake.Image, 1)?.Role == SlotRole.Backup);
                Check(Translator.T("A/B sync selects new generation"), Loaded(fake.Image)?.PhysicalStartPage == 0);
                Check(Translator.T("A/B sync header pages written last"), fake.LastWriteInHalf(0) == fake.LastWriteOfPage(0)
                    && fake.LastWriteInHalf(1) == fake.LastWriteOfPage(128));
                Check(Translator.T("A/B sync backup is byte-exact"), File.ReadAllBytes(recovery).AsSpan().SequenceEqual(initial));
            }
            catch (Exception ex)
            {
                Check(Translator.T("A/B -> A/B sync"), false, ex.ToString());
            }

            // Single -> A/B: slot B first, page 0 invalidated, then slot A.
            try
            {
                var initial = Single(4);
                var fake = new FakeMemory(initial);
                var result = Sync(fake, SmallProfiles(), SmallResources(), 5, recovery);

                Check(Translator.T("Single -> A/B succeeds"), result.Success, result.Error);
                Check(Translator.T("Single -> A/B mode"), result.Mode == ContainerMode.AB && result.Generation == 5);
                Check(Translator.T("Single -> A/B builds both slots"), Valid(fake.Image, 0) && Valid(fake.Image, 1));
                Check(
                    Translator.T("Single -> A/B publishes roles"),
                    Header(fake.Image, 0)?.Role == SlotRole.Backup
                    && Header(fake.Image, 1)?.Role == SlotRole.Active);
                Check(Translator.T("Single -> A/B selects slot B"), Loaded(fake.Image)?.PhysicalStartPage == ContainerConstants.SlotPages);
                Check(
                    Translator.T("Single -> A/B invalidates page 0 first"),
                    fake.PageZeroWrites.Any(page => page.All(b => b == 0xFF)));
                Check(Translator.T("Single -> A/B backup is byte-exact"), File.ReadAllBytes(recovery).AsSpan().SequenceEqual(initial));
            }
            catch (Exception ex)
            {
                Check(Translator.T("Single -> A/B sync"), false, ex.ToString());
            }

            // A/B -> Single with consent: the full 64 KiB is written and verified.
            try
            {
                var initial = Ab(10, 11);
                var fake = new FakeMemory(initial);
                var result = Sync(fake, LargeProfiles(), LargeResources(), 12, recovery);

                Check(Translator.T("A/B -> Single with consent succeeds"), result.Success, result.Error);
                Check(Translator.T("A/B -> Single mode/generation"), result.Mode == ContainerMode.Single && result.Generation == 12);
                Check(Translator.T("A/B -> Single writes match built image"), fake.Image.AsSpan().SequenceEqual(result.WrittenImage));
                Check(Translator.T("A/B -> Single keeps header page last"), fake.LastWriteOfPage(0) == fake.Writes - 1);
                Check(
                    Translator.T("A/B -> Single reloads new container"),
                    Loaded(fake.Image)?.Header.Generation == 12
                    && Loaded(fake.Image)?.Header.Mode == ContainerConstants.ModeSingle);
                Check(Translator.T("A/B -> Single backup is byte-exact"), File.ReadAllBytes(recovery).AsSpan().SequenceEqual(initial));
            }
            catch (Exception ex)
            {
                Check(Translator.T("A/B -> Single sync"), false, ex.ToString());
            }

            // Redundancy loss needs explicit consent and must not touch the device.
            try
            {
                var consentRecovery = Path.Combine(root, "consent.bin");
                var initial = Ab(10, 11);
                var fake = new FakeMemory(initial);
                var request = Request(LargeProfiles(), LargeResources(), 12, consentRecovery, allowRedundancyLoss: false);
                var result = new ProfileContainerSyncService(fake).Sync(request);

                Check(Translator.T("A/B -> Single without consent is rejected"),
                    !result.Success && result.Error!.Contains(
                        Translator.T("Wechsel von A/B nach Single entfernt die Redundanz; ausdrückliche Zustimmung fehlt.")));
                Check(Translator.T("Rejected mode switch performs no writes"), fake.Writes == 0 && fake.Erases.Count == 0);
                Check(Translator.T("Rejected mode switch creates no backup"), !File.Exists(consentRecovery));
            }
            catch (Exception ex)
            {
                Check(Translator.T("A/B -> Single consent"), false, ex.ToString());
            }

            // A failed write must be rolled back to the byte-exact previous image.
            try
            {
                var initial = Single(4);
                var fake = new FakeMemory(initial) { ShouldFailWrite = number => number == 5 };
                var result = Sync(fake, LargeProfiles(), LargeResources(), 5, recovery);

                Check(Translator.T("Write failure is reported"), !result.Success && result.Error is not null);
                Check(Translator.T("Write failure is rolled back"), result.Restored && result.RollbackError is null);
                Check(Translator.T("Rollback restores byte-exact image"), fake.Image.AsSpan().SequenceEqual(initial));
                Check(Translator.T("Rollback backup is byte-exact"), File.ReadAllBytes(recovery).AsSpan().SequenceEqual(initial));
            }
            catch (Exception ex)
            {
                Check(Translator.T("Write failure rollback"), false, ex.ToString());
            }

            // A failed rollback must be reported explicitly, never as success.
            try
            {
                var initial = Single(4);
                var fake = new FakeMemory(initial) { ShouldFailWrite = number => number >= 5 };
                var result = Sync(fake, LargeProfiles(), LargeResources(), 5, recovery);

                Check(Translator.T("Rollback failure stays a failure"), !result.Success && !result.Restored);
                Check(Translator.T("Rollback failure is explicit"), result.RollbackError?.Contains(Translator.T("Rollback fehlgeschlagen")) == true);
                Check(Translator.T("Rollback failure message contains the reason"), result.Error?.Contains(Translator.T("Rollback fehlgeschlagen")) == true);
            }
            catch (Exception ex)
            {
                Check(Translator.T("Rollback failure reporting"), false, ex.ToString());
            }

            // Oversized containers and invalid current state abort before any write.
            try
            {
                var initial = Ab(10, 11);
                var fake = new FakeMemory(initial);
                var huge = new[] { new ResourceSource(ResourceB, new byte[70000], ContainerConstants.ResourceTypeImage) };
                var result = new ProfileContainerSyncService(fake)
                    .Sync(Request(SmallProfiles(), huge, 12, recovery, true));

                Check(Translator.T("Oversized container is rejected"), !result.Success && result.Error is not null);
                Check(Translator.T("Oversized container performs no writes"), fake.Writes == 0 && fake.Erases.Count == 0);
            }
            catch (Exception ex)
            {
                Check(Translator.T("Oversized container"), false, ex.ToString());
            }

            try
            {
                var fake = new FakeMemory(new byte[ContainerConstants.TotalSize]);
                var result = Sync(fake, SmallProfiles(), SmallResources(), 1, recovery);

                Check(Translator.T("Invalid current state is rejected"), !result.Success);
                Check(Translator.T("Invalid current state performs no writes"), fake.Writes == 0 && fake.Erases.Count == 0);
            }
            catch (Exception ex)
            {
                Check(Translator.T("Invalid current state"), false, ex.ToString());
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

    private static ContainerSyncResult Sync(
        FakeMemory fake, IReadOnlyList<ProfileSource> profiles,
        IReadOnlyList<ResourceSource> resources, uint generation, string recovery) =>
        new ProfileContainerSyncService(fake).Sync(Request(profiles, resources, generation, recovery, true));

    private static ContainerSyncRequest Request(
        IReadOnlyList<ProfileSource> profiles, IReadOnlyList<ResourceSource> resources,
        uint generation, string recovery, bool allowRedundancyLoss) =>
        new()
        {
            Profiles = profiles,
            Resources = resources,
            Generation = generation,
            ContainerUuid = ContainerUuid,
            DeviceId = DeviceId,
            AllowRedundancyLoss = allowRedundancyLoss,
            RecoveryPath = recovery,
            TimestampUtc = new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero),
        };

    private static byte[] Single(uint generation) =>
        ProfileContainerBuilder.BuildSingle(new SlotBuildPlan
        {
            Mode = ContainerMode.Single,
            Generation = generation,
            ContainerUuid = ContainerUuid,
            DeviceId = DeviceId,
            Profiles = LargeProfiles(),
            Resources = LargeResources(),
        });

    private static byte[] Ab(uint lowerGeneration, uint upperGeneration) =>
        ProfileContainerBuilder.BuildAB(
            new SlotBuildPlan
            {
                Mode = ContainerMode.AB,
                PhysicalSlotIndex = 0,
                LogicalSlotIndex = 0,
                Generation = lowerGeneration,
                Role = SlotRole.Backup,
                ContainerUuid = ContainerUuid,
                DeviceId = DeviceId,
                Profiles = SmallProfiles("Alt", ResourceA),
                Resources = SmallResources(ResourceA),
            },
            new SlotBuildPlan
            {
                Mode = ContainerMode.AB,
                PhysicalSlotIndex = 1,
                LogicalSlotIndex = 1,
                Generation = upperGeneration,
                Role = SlotRole.Active,
                ContainerUuid = ContainerUuid,
                DeviceId = DeviceId,
                Profiles = SmallProfiles("Neu", ResourceB),
                Resources = SmallResources(ResourceB),
            });

    private static IReadOnlyList<ProfileSource> SmallProfiles(string name = "Ziel", byte[]? resourceId = null)
    {
        name = Translator.T(name);
        var id = resourceId ?? ResourceB;
        var document = new ProfileSuperJson { Id = UuidUtil.ToCanonical(ProfileB), Name = name };
        document.Resources.Images["background"] = UuidUtil.ToCanonical(id);
        return [ProfileSource.FromDocument(ProfileB, name, document, true)];
    }

    private static IReadOnlyList<ResourceSource> SmallResources(byte[]? resourceId = null) =>
        [new ResourceSource(resourceId ?? ResourceB, [7, 6, 5], ContainerConstants.ResourceTypeImage)];

    private static IReadOnlyList<ProfileSource> LargeProfiles()
    {
        var document = new ProfileSuperJson { Id = UuidUtil.ToCanonical(ProfileA), Name = "Gross" };
        document.Resources.Images["background"] = UuidUtil.ToCanonical(ResourceA);
        return [ProfileSource.FromDocument(ProfileA, "Gross", document, true)];
    }

    private static IReadOnlyList<ResourceSource> LargeResources() =>
        [new ResourceSource(ResourceA, new byte[40000], ContainerConstants.ResourceTypeImage)];

    private static LoadedContainer? Loaded(byte[] image) =>
        ProfileContainerLoader.TryLoad(image, out var result, out _) ? result?.Selected : null;

    private static ContainerHeader? Header(byte[] image, int slot) =>
        ProfileContainerValidator.IsHeaderValid(image, slot, out var header, out _) ? header : null;

    private static bool Valid(byte[] image, int slot) =>
        ProfileContainerValidator.TryValidateSlot(image, slot, out _, out _);

    private sealed class FakeMemory : IOnboardMemoryAccess
    {
        private readonly List<int> _writes = [];
        private int _writeCount;

        public FakeMemory(byte[] initial)
        {
            Image = initial.ToArray();
        }

        public byte[] Image { get; private set; }

        public int Writes => _writeCount;

        public List<int> Erases { get; } = [];

        public List<byte[]> PageZeroWrites { get; } = [];

        public Func<int, bool>? ShouldFailWrite { get; init; }

        public bool TryReadImage(out byte[] image, out string error)
        {
            image = Image.ToArray();
            error = "";
            return true;
        }

        public bool TryWritePage(int page, ReadOnlySpan<byte> data, out string error)
        {
            var number = ++_writeCount;
            _writes.Add(page);
            if (page == 0)
                PageZeroWrites.Add(data.ToArray());

            if (ShouldFailWrite?.Invoke(number) == true)
            {
                error = Translator.TFormat($"simulierter Schreibfehler bei Schreibvorgang {number}");
                return false;
            }

            data.CopyTo(Image.AsSpan(page * PageSize, PageSize));
            error = "";
            return true;
        }

        public bool TryEraseHalf(int half, out string error)
        {
            Erases.Add(half);
            Array.Fill(Image, (byte)0xFF, half * ContainerConstants.SlotSize, ContainerConstants.SlotSize);
            error = "";
            return true;
        }

        public bool TryCommit(out string error)
        {
            error = "";
            return true;
        }

        public int LastWriteOfPage(int page) => Array.FindLastIndex(_writes.ToArray(), item => item == page);

        public int LastWriteInHalf(int half)
        {
            var minimum = half * ContainerConstants.SlotPages;
            var maximum = minimum + ContainerConstants.SlotPages;
            return Array.FindLastIndex(_writes.ToArray(), item => item >= minimum && item < maximum);
        }
    }
}
