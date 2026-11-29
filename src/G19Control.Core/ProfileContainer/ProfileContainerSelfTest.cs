using G19Control.Localization;
using System.Buffers.Binary;

namespace G19Control.Core.ProfileContainer;

/// <summary>Headless round-trip checks for the v1 container format. No device access.</summary>
public static class ProfileContainerSelfTest
{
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

        Check(Translator.T("CRC32/ISO-HDLC reference vector"), Crc32.Compute(System.Text.Encoding.ASCII.GetBytes("123456789")) == 0xCBF43926);

        var uuid = UuidUtil.ParseCanonical("00112233-4455-6677-8899-AABBCCDDEEFF");
        Check(
            Translator.T("UUID canonical byte order"),
            Convert.ToHexString(uuid) == "00112233445566778899AABBCCDDEEFF"
            && UuidUtil.ToCanonical(uuid) == "00112233-4455-6677-8899-AABBCCDDEEFF");

        var derived = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "M1");
        var derivedAgain = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "M1");
        Check(
            Translator.T("Deterministic profile UUID"),
            derived.SequenceEqual(derivedAgain) && (derived[6] & 0xF0) == 0x50 && (derived[8] & 0xC0) == 0x80);

        var profileA = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "M1");
        var profileB = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "P4");
        var resourceA = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "image:wallpaper");
        var resourceB = UuidUtil.DeriveFromString(ContainerConstants.ProfileIdNamespace, "image:wallpaper-copy");
        var containerUuid = UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

        var singlePlan = Plan(
            ContainerMode.Single, 0, 0, 1, SlotRole.None, containerUuid,
            [
                Profile(profileA, "Desktop", resourceA, true),
                Profile(profileB, "Spiel", resourceB, false),
            ],
            [
                Resource(resourceA, [1, 2, 3, 4, 5]),
                Resource(resourceB, [1, 2, 3, 4, 5]),
            ]);

        try
        {
            var image = ProfileContainerBuilder.BuildSingle(singlePlan);
            var loaded = Load(image);
            Check(Translator.T("Single round-trip size"), image.Length == ContainerConstants.TotalSize);
            Check(Translator.T("Single round-trip profiles"), loaded.Selected?.Profiles.Count == 2);
            Check(Translator.T("Single round-trip resources"), loaded.Selected?.Resources.Count == 2);
            Check(
                Translator.T("Exactly one ACTIVE profile"),
                loaded.Selected?.ActiveProfile is not null
                && UuidUtil.ToCanonical(loaded.Selected.ActiveProfile.Entry.ProfileId) == UuidUtil.ToCanonical(profileA));
            Check(
                Translator.T("Resource dedup shares one block"),
                loaded.Selected!.Resources[0].Entry.Offset == loaded.Selected.Resources[1].Entry.Offset);
            Check(Translator.T("No relocation diagnostic in single mode"), loaded.Diagnostics.Count == 0);
        }
        catch (Exception ex)
        {
            Check(Translator.T("Single round-trip"), false, ex.ToString());
        }

        try
        {
            var lower = Plan(
                ContainerMode.AB, 0, 0, 10, SlotRole.Backup, containerUuid,
                [Profile(profileA, "Alt", resourceA, true)], [Resource(resourceA, [9, 8, 7])]);
            var upper = Plan(
                ContainerMode.AB, 1, 1, 11, SlotRole.Active, containerUuid,
                [Profile(profileB, "Neu", resourceB, true)], [Resource(resourceB, [6, 5, 4])]);

            var image = ProfileContainerBuilder.BuildAB(lower, upper);
            var loaded = Load(image);
            Check(Translator.T("A/B selects higher generation"), loaded.Selected?.Header.Generation == 11);
            Check(Translator.T("A/B selected slot is upper half"), loaded.Selected?.PhysicalStartPage == ContainerConstants.SlotPages);

            var upperHeaderOffset = ContainerConstants.SlotSize;
            var upperDirectory = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(upperHeaderOffset + 20));
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan((int)upperDirectory + 20));
            var firstProfileOffset = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan((int)upperDirectory + 22 + nameLength));
            image[(int)firstProfileOffset] ^= 0xFF;
            var afterDamage = Load(image);
            Check(
                Translator.T("Damaged high slot falls back to valid lower slot"),
                afterDamage.Selected?.Header.Generation == 10
                && afterDamage.Selected.PhysicalStartPage == 0);
        }
        catch (Exception ex)
        {
            Check(Translator.T("A/B selection and fallback"), false, ex.ToString());
        }

        try
        {
            var lower = Plan(
                ContainerMode.AB, 0, 0, 10, SlotRole.Backup, containerUuid,
                [Profile(profileA, "Alt", resourceA, true)], [Resource(resourceA, [3, 2, 1])]);
            var upper = Plan(
                ContainerMode.AB, 1, 1, 11, SlotRole.Active, containerUuid,
                [Profile(profileB, "Neu", resourceB, true)], [Resource(resourceB, [4, 5, 6])]);
            var image = ProfileContainerBuilder.BuildAB(lower, upper);

            Array.Fill(image, (byte)0xFF, 0, ContainerConstants.HeaderSize);
            var fallback = Load(image);
            Check(Translator.T("Invalidated page 0 falls back to slot B"), fallback.Selected?.Header.Generation == 11);
            Check(Translator.T("Fallback reports only one valid slot"), fallback.Slots.Count(report => report.IsValid) == 1);
        }
        catch (Exception ex)
        {
            Check(Translator.T("A/B fallback after page 0 invalidation"), false, ex.ToString());
        }

        try
        {
            var lower = Plan(
                ContainerMode.AB, 0, 0, 10, SlotRole.Backup, containerUuid,
                [Profile(profileA, "Alt", resourceA, true)], [Resource(resourceA, [7, 7, 7])]);
            var upper = Plan(
                ContainerMode.AB, 1, 0, 11, SlotRole.Active, containerUuid,
                [Profile(profileB, "Neu", resourceB, true)], [Resource(resourceB, [8, 8, 8])]);
            var image = ProfileContainerBuilder.BuildAB(lower, upper);
            var relocated = Load(image);

            Check(Translator.T("Relocated SlotIndex stays valid"), relocated.Selected?.Header.Generation == 11);
            Check(
                Translator.T("Relocation diagnostic is reported"),
                relocated.Diagnostics.Any(evt => evt.SlotIndex == 0 && evt.PhysicalStartPage == ContainerConstants.SlotPages));

            var headerOffset = ContainerConstants.SlotSize;
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(headerOffset + 12)) | 0x00010000u;
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headerOffset + 12), flags);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headerOffset + 36), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(
                image.AsSpan(headerOffset + 36),
                Crc32.Compute(image.AsSpan(headerOffset, ContainerConstants.HeaderSize)));
            var optionalBits = Load(image);
            Check(Translator.T("Optional flag bits 16-31 are ignored"), optionalBits.Selected?.Header.Generation == 11);
        }
        catch (Exception ex)
        {
            Check(Translator.T("Relocation and optional flags"), false, ex.ToString());
        }

        try
        {
            var lower = Plan(
                ContainerMode.AB, 0, 0, 12, SlotRole.Backup, containerUuid,
                [Profile(profileA, "Alt", resourceA, true)], [Resource(resourceA, [1, 1, 2])]);
            var upper = Plan(
                ContainerMode.AB, 1, 1, 12, SlotRole.Active, containerUuid,
                [Profile(profileB, "Neu", resourceB, true)], [Resource(resourceB, [2, 2, 1])]);
            var image = ProfileContainerBuilder.BuildAB(lower, upper);

            Check(
                Translator.T("Same generation: ACTIVE role wins"),
                Load(image).Selected?.PhysicalStartPage == ContainerConstants.SlotPages);

            ProfileContainerValidator.IsHeaderValid(image, 0, out var beforeLower, out _);
            ProfileContainerValidator.IsHeaderValid(image, 1, out var beforeUpper, out _);
            var generation = beforeLower!.Generation;
            var directoryCrc = beforeLower.DirectoryCrc32;

            var lowerUpdated = ProfileContainerRoleUpdater.TryUpdateRoles(image, 0, SlotRole.Active, out _, out var lowerErrors);
            var upperUpdated = ProfileContainerRoleUpdater.TryUpdateRoles(image, 1, SlotRole.Backup, out _, out var upperErrors);
            Check(Translator.T("SEALED role update lower"), lowerUpdated, string.Join("; ", lowerErrors));
            Check(Translator.T("SEALED role update upper"), upperUpdated, string.Join("; ", upperErrors));

            var afterRoles = Load(image);
            Check(Translator.T("Role update flips same-generation selection"), afterRoles.Selected?.PhysicalStartPage == 0);
            Check(
                Translator.T("Role update keeps generation and directory CRC"),
                afterRoles.Selected?.Header.Generation == generation
                && afterRoles.Selected?.Header.DirectoryCrc32 == directoryCrc
                && beforeUpper!.Generation == generation);

            var flags = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(12)) | 0x00000010u;
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), flags);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(36), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(
                image.AsSpan(36),
                Crc32.Compute(image.AsSpan(0, ContainerConstants.HeaderSize)));
            var invalidFlagsFallback = Load(image);
            Check(
                Translator.T("Invalid mandatory flag on page 0 falls back to slot B"),
                invalidFlagsFallback.Selected?.PhysicalStartPage == ContainerConstants.SlotPages);
        }
        catch (Exception ex)
        {
            Check(Translator.T("SEALED role update and header fallback"), false, ex.ToString());
        }

        allPassed = passed;
        return lines;
    }

    private static ContainerLoadResult Load(byte[] image)
    {
        if (!ProfileContainerLoader.TryLoad(image, out var result, out var error))
            throw new InvalidOperationException(error);

        return result!;
    }

    private static SlotBuildPlan Plan(
        ContainerMode mode, byte physical, byte logical, uint generation, SlotRole role,
        byte[] containerUuid, IReadOnlyList<ProfileSource> profiles, IReadOnlyList<ResourceSource> resources) =>
        new()
        {
            Mode = mode,
            PhysicalSlotIndex = physical,
            LogicalSlotIndex = logical,
            Generation = generation,
            Role = role,
            ContainerUuid = containerUuid,
            Profiles = profiles,
            Resources = resources,
        };

    private static ProfileSource Profile(byte[] id, string name, byte[] resourceId, bool active)
    {
        var document = new ProfileSuperJson
        {
            Id = UuidUtil.ToCanonical(id),
            Name = name,
        };
        document.Resources.Images["background"] = UuidUtil.ToCanonical(resourceId);
        return ProfileSource.FromDocument(id, name, document, active);
    }

    private static ResourceSource Resource(byte[] id, byte[] bytes) =>
        new(id, bytes, ContainerConstants.ResourceTypeImage, ContainerConstants.CompressionNone);
}
