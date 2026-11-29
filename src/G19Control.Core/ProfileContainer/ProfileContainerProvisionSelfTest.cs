using G19Control.Localization;
using G19Control.Core.Devices;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Headless checks for first-time provisioning. The fake transport never opens a device, so success,
/// refusal and rollback paths can be exercised without touching the G19.
/// </summary>
public static class ProfileContainerProvisionSelfTest
{
    private static readonly byte[] ContainerUuid =
        UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

    private static readonly byte[] DeviceId =
        UuidUtil.ParseCanonical("22223333-4444-5555-6666-777788889999");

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

            lines.Add(Translator.Tf("{0} {1}", condition ? "PASS" : "FAIL", Translator.T(name))
                + (string.IsNullOrEmpty(detail) ? "" : " - " + Translator.T(detail)));
        }

        var root = Path.Combine(
            Path.GetTempPath(), "g19-provision-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var target = BuildAB(5);

            // Success path: an erased device receives both slots in crash-safe order.
            var empty = new FakeMemory(Erased());
            var backupPath = Path.Combine(root, "backup-ab.bin");
            var result = new ProfileContainerProvisioner(empty).Provision(
                target, Request(backupPath));

            Check(Translator.T("Provision A/B succeeds"), result.Success, result.Error);
            Check(Translator.T("Provision reports A/B mode"), result.Mode == ContainerMode.AB);
            Check(Translator.T("Provision reports the target generation"), result.Generation == 5);
            Check(Translator.T("Provision writes byte-exact target"), empty.Image.AsSpan().SequenceEqual(target));
            Check(
                Translator.T("Provision erases upper half before lower half"),
                empty.Erases.Count == 2 && empty.Erases[0] == 1 && empty.Erases[1] == 0,
                string.Join(",", empty.Erases));
            Check(
                Translator.T("Provision writes page 128 last in slot B"),
                empty.LastWriteOfPage(128) == empty.LastWriteInHalf(1));
            Check(
                Translator.T("Provision writes page 0 last overall"),
                empty.LastWriteOfPage(0) == empty.Writes - 1);

            var backup = File.ReadAllBytes(backupPath);
            Check(Translator.T("Provision backup is byte-exact"), backup.AsSpan().SequenceEqual(Erased()));

            // A valid existing container must never be overwritten by first-time provisioning.
            var writesBefore = empty.Writes;
            var second = new ProfileContainerProvisioner(empty).Provision(
                target, Request(Path.Combine(root, "backup-second.bin")));
            Check(Translator.T("Provision refuses an existing valid container"), !second.Success);
            Check(Translator.T("Refusal performs no writes"), empty.Writes == writesBefore);
            Check(
                Translator.T("Refusal keeps the device byte-exact"),
                empty.Image.AsSpan().SequenceEqual(target));

            // Invalid targets are rejected before any erase or write.
            var invalidTarget = Erased();
            var invalidFake = new FakeMemory(Erased());
            var invalid = new ProfileContainerProvisioner(invalidFake).Provision(
                invalidTarget, Request(Path.Combine(root, "backup-invalid.bin")));
            Check(Translator.T("Provision rejects an invalid target"), !invalid.Success);
            Check(Translator.T("Invalid target performs no writes"), invalidFake.Writes == 0);

            // A failed write must restore the byte-exact previous image.
            var previous = Erased();
            previous.AsSpan(254 * ContainerConstants.PageSize, ContainerConstants.PageSize)
                .Fill(0xAA);
            var failing = new FakeMemory(previous) { ShouldFailWrite = number => number == 40 };
            var rollback = new ProfileContainerProvisioner(failing).Provision(
                target, Request(Path.Combine(root, "backup-rollback.bin")));
            Check(Translator.T("Write failure is reported"), !rollback.Success && rollback.Error is not null);
            Check(Translator.T("Write failure is rolled back"), rollback.Restored);
            Check(Translator.T("Rollback has no explicit error"), rollback.RollbackError is null);
            Check(Translator.T("Rollback restores the previous image"), failing.Image.AsSpan().SequenceEqual(previous));
        }
        catch (Exception ex)
        {
            Check(Translator.T("Provision selftest run"), false, ex.Message);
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

    private static ContainerSyncRequest Request(string recoveryPath) => new()
    {
        Profiles = [],
        ContainerUuid = ContainerUuid,
        DeviceId = DeviceId,
        RecoveryPath = recoveryPath,
        TimestampUtc = new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero),
    };

    private static byte[] BuildAB(uint generation)
    {
        var document = new ProfileSuperJson
        {
            Id = UuidUtil.ToCanonical(ProfileId),
            Name = "Test",
        };

        SlotBuildPlan Plan(byte physical, byte logical, SlotRole role) => new()
        {
            Mode = ContainerMode.AB,
            PhysicalSlotIndex = physical,
            LogicalSlotIndex = logical,
            Generation = generation,
            Role = role,
            ContainerUuid = ContainerUuid,
            DeviceId = DeviceId,
            Profiles = [ProfileSource.FromDocument(ProfileId, "Test", document, true)],
        };

        return ProfileContainerBuilder.BuildAB(
            Plan(0, 0, SlotRole.Active),
            Plan(1, 1, SlotRole.Backup));
    }

    private static byte[] Erased()
    {
        var image = new byte[ContainerConstants.TotalSize];
        Array.Fill(image, (byte)0xFF);
        return image;
    }

    private sealed class FakeMemory : IOnboardMemoryAccess
    {
        private readonly List<int> _writes = [];

        public FakeMemory(byte[] initial)
        {
            Image = initial.ToArray();
        }

        public byte[] Image { get; private set; }

        public int Writes => _writes.Count;

        public List<int> Erases { get; } = [];

        public Func<int, bool>? ShouldFailWrite { get; init; }

        public bool TryReadImage(out byte[] image, out string error)
        {
            image = Image.ToArray();
            error = "";
            return true;
        }

        public bool TryWritePage(int page, ReadOnlySpan<byte> data, out string error)
        {
            _writes.Add(page);
            if (ShouldFailWrite?.Invoke(_writes.Count) == true)
            {
                error = Translator.TFormat($"simulierter Schreibfehler bei Schreibvorgang {_writes.Count}");
                return false;
            }

            data.CopyTo(Image.AsSpan(page * ContainerConstants.PageSize, ContainerConstants.PageSize));
            error = "";
            return true;
        }

        public bool TryEraseHalf(int half, out string error)
        {
            Erases.Add(half);
            Array.Fill(
                Image, (byte)0xFF,
                half * ContainerConstants.SlotSize, ContainerConstants.SlotSize);
            error = "";
            return true;
        }

        public bool TryCommit(out string error)
        {
            error = "";
            return true;
        }

        public int LastWriteOfPage(int page) =>
            Array.FindLastIndex(_writes.ToArray(), item => item == page);

        public int LastWriteInHalf(int half)
        {
            var minimum = half * ContainerConstants.SlotPages;
            var maximum = minimum + ContainerConstants.SlotPages;
            return Array.FindLastIndex(_writes.ToArray(), item => item >= minimum && item < maximum);
        }
    }
}
