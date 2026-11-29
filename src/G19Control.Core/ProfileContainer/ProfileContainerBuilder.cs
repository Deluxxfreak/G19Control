using G19Control.Localization;
using System.Security.Cryptography;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Creates a complete 64 KiB container image in memory. It never touches a device; writing pages is
/// a separate layer.
/// </summary>
public static class ProfileContainerBuilder
{
    public static byte[] BuildSingle(SlotBuildPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Mode != ContainerMode.Single || plan.PhysicalSlotIndex != 0)
            throw new ArgumentException("A single container occupies slot 0", nameof(plan));

        var image = NewImage();
        BuildSlot(image, plan);
        return image;
    }

    public static byte[] BuildAB(SlotBuildPlan lower, SlotBuildPlan upper)
    {
        ArgumentNullException.ThrowIfNull(lower);
        ArgumentNullException.ThrowIfNull(upper);
        if (lower.Mode != ContainerMode.AB || upper.Mode != ContainerMode.AB)
            throw new ArgumentException("Both plans must use A/B mode", nameof(lower));
        if (lower.PhysicalSlotIndex != 0 || upper.PhysicalSlotIndex != 1)
            throw new ArgumentException("Expected physical slots 0 and 1", nameof(lower));

        var image = NewImage();
        BuildSlot(image, lower);
        BuildSlot(image, upper);
        return image;
    }

    public static bool TryBuildSingle(SlotBuildPlan plan, out byte[]? image, out string? error)
    {
        image = null;
        try
        {
            image = BuildSingle(plan);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryBuildAB(SlotBuildPlan lower, SlotBuildPlan upper, out byte[]? image, out string? error)
    {
        image = null;
        try
        {
            image = BuildAB(lower, upper);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Builds one slot into a fresh image; all unused pages stay 0xFF.</summary>
    public static byte[] BuildSlotImage(SlotBuildPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var image = NewImage();
        BuildSlot(image, plan);
        return image;
    }

    /// <summary>
    /// Fully padded size of one generation, including header, both directories, payload and
    /// padding. This is the value that decides A/B versus Single mode.
    /// </summary>
    public static bool TryMeasureSlot(SlotBuildPlan plan, out int size, out string? error)
    {
        size = 0;
        try
        {
            // Measuring must report an oversized result instead of throwing, so the exporter can
            // retry without optional media before it gives up.
            size = BuildSlot(new byte[ContainerConstants.TotalSize], plan, measureOnly: true);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Writes one slot into an existing 64 KiB image. Used for an A/B generation update.</summary>
    public static void WriteSlot(byte[] image, SlotBuildPlan plan)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length != ContainerConstants.TotalSize)
            throw new ArgumentException("Container image must be exactly 64 KiB", nameof(image));

        BuildSlot(image, plan);
    }

    private static byte[] NewImage()
    {
        var image = new byte[ContainerConstants.TotalSize];
        Array.Fill(image, (byte)0xFF);
        return image;
    }

    /// <returns>The fully padded byte count of this slot, measured from the slot start.</returns>
    private static int BuildSlot(byte[] image, SlotBuildPlan plan, bool measureOnly = false)
    {
        if (plan.ContainerUuid.Length != 16)
            throw new ArgumentException("ContainerUuid must be 16 bytes", nameof(plan));
        if (plan.DeviceId.Length != 16)
            throw new ArgumentException("DeviceId must be 16 bytes", nameof(plan));
        if (plan.LogicalSlotIndex > 1)
            throw new ArgumentException("LogicalSlotIndex must be 0 or 1", nameof(plan));
        if (plan.Generation == 0)
            throw new ArgumentException("Generation must be greater than zero", nameof(plan));
        if (plan.Profiles.Count > ushort.MaxValue)
            throw new ArgumentException(Translator.T("Too many profiles"), nameof(plan));

        var slotStart = plan.PhysicalSlotIndex * ContainerConstants.SlotSize;

        var profiles = plan.Profiles.Select(source => new PreparedProfile(
            source,
            CompressionCodec.Compress(source.SuperJson, source.CompressionId))).ToList();

        var resources = new List<PreparedResource>();
        var dedup = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var source in plan.Resources)
        {
            var stored = CompressionCodec.Compress(source.Bytes, source.CompressionId);
            var hash = SHA256.HashData(stored);
            var key = Convert.ToHexString(hash) + ":" + stored.Length + ":" + source.CompressionId;
            resources.Add(new PreparedResource(source, stored, hash, key));
        }

        var profileDirectorySize = Math.Max(
            ContainerConstants.PageSize,
            Align256(profiles.Sum(item => ProfileDirectoryEntry.Align4(41 + System.Text.Encoding.UTF8.GetByteCount(item.Source.Name)))));
        var resourceDirectorySize = Math.Max(
            ContainerConstants.PageSize,
            Align256(resources.Count * ResourceDirectoryEntry.FixedEntrySize));

        var cursor = slotStart + ContainerConstants.HeaderSize;
        var profileDirectoryOffset = cursor;
        cursor += profileDirectorySize;
        var resourceDirectoryOffset = cursor;
        cursor += resourceDirectorySize;

        foreach (var profile in profiles)
        {
            profile.Entry.DataOffset = (uint)cursor;
            profile.Entry.CompressedSize = (uint)profile.Stored.Length;
            profile.Entry.UncompressedSize = (uint)profile.Source.SuperJson.Length;
            profile.Entry.CompressionId = profile.Source.CompressionId;
            profile.Entry.ProfileFlags = profile.Source.Active ? (ushort)0x0001 : (ushort)0x0000;
            profile.Entry.ProfileCrc32 = Crc32.Compute(profile.Stored);
            cursor += Align256(profile.Stored.Length);
        }

        foreach (var resource in resources)
        {
            if (dedup.TryGetValue(resource.DedupKey, out var shared))
            {
                resource.Entry.Offset = shared;
            }
            else
            {
                resource.Entry.Offset = (uint)cursor;
                cursor += Align256(resource.Stored.Length);
                dedup[resource.DedupKey] = resource.Entry.Offset;
            }

            resource.Entry.Size = (uint)resource.Stored.Length;
            resource.Entry.UncompressedSize = (uint)resource.Source.Bytes.Length;
            resource.Entry.Type = resource.Source.Type;
            resource.Entry.CompressionId = resource.Source.CompressionId;
            resource.Entry.Sha256 = resource.Hash;
        }

        if (measureOnly)
            return cursor - slotStart;

        // Single mode owns the full 64 KiB; only A/B generations are limited to one 32 KiB half.
        var slotEnd = plan.Mode == ContainerMode.Single
            ? ContainerConstants.TotalSize
            : slotStart + ContainerConstants.SlotSize;
        if (cursor > slotEnd)
        {
            var used = cursor - slotStart;
            var limit = slotEnd - slotStart;
            throw new InvalidOperationException(
                $"Container needs {used} bytes but {plan.Mode} allows only {limit}");
        }

        var profileDirectory = BuildDirectory(profileDirectorySize, profiles.Select(item => item.Entry.ToBytes()));
        var resourceDirectory = BuildDirectory(resourceDirectorySize, resources.Select(item => item.Entry.ToBytes()));

        WriteBytes(image, profileDirectoryOffset, profileDirectory);
        WriteBytes(image, resourceDirectoryOffset, resourceDirectory);

        foreach (var profile in profiles)
            WriteBytes(image, (int)profile.Entry.DataOffset, profile.Stored);
        var writtenResourceOffsets = new HashSet<uint>();
        foreach (var resource in resources)
        {
            if (writtenResourceOffsets.Add(resource.Entry.Offset))
                WriteBytes(image, (int)resource.Entry.Offset, resource.Stored);
        }

        uint flags = ContainerConstants.BaseFlags;
        flags |= plan.Role switch
        {
            SlotRole.Active => ContainerConstants.FlagSlotActive,
            SlotRole.Backup => ContainerConstants.FlagSlotBackup,
            _ => 0,
        };
        if (plan.Mode == ContainerMode.Single)
            flags = ContainerConstants.BaseFlags;

        var header = new ContainerHeader
        {
            Flags = flags,
            Generation = plan.Generation,
            DirectoryOffset = (uint)profileDirectoryOffset,
            DirectorySize = (uint)profileDirectorySize,
            ProfileCount = (ushort)profiles.Count,
            DirectoryCrc32 = Crc32.Compute(profileDirectory),
            DeviceId = plan.DeviceId,
            ContainerUuid = plan.ContainerUuid,
            CreatedTimestamp = plan.CreatedTimestamp,
            ModifiedTimestamp = plan.ModifiedTimestamp,
            Mode = (byte)plan.Mode,
            SlotIndex = plan.Mode == ContainerMode.Single ? (byte)0 : plan.LogicalSlotIndex,
            ResourceDirectoryOffset = (uint)resourceDirectoryOffset,
            ResourceDirectorySize = (uint)resourceDirectorySize,
            ResourceDirectoryCrc32 = Crc32.Compute(resourceDirectory),
        };

        WriteBytes(image, slotStart, header.ToBytes());
        return Align256(cursor - slotStart);
    }

    private static byte[] BuildDirectory(int size, IEnumerable<byte[]> entries)
    {
        var directory = new byte[size];
        Array.Fill(directory, (byte)0xFF);
        var cursor = 0;
        foreach (var entry in entries)
        {
            entry.CopyTo(directory, cursor);
            cursor += entry.Length;
        }

        return directory;
    }

    private static void WriteBytes(byte[] image, int offset, ReadOnlySpan<byte> bytes)
    {
        if (offset < 0 || offset + bytes.Length > image.Length)
            throw new InvalidOperationException("Container write would leave the address space");

        bytes.CopyTo(image.AsSpan(offset));
    }

    private static int Align256(int value) => (value + ContainerConstants.PageSize - 1) & ~(ContainerConstants.PageSize - 1);

    private sealed record PreparedProfile(ProfileSource Source, byte[] Stored)
    {
        public ProfileDirectoryEntry Entry { get; } = new()
        {
            ProfileId = Source.ProfileId,
            Name = Source.Name,
        };
    }

    private sealed record PreparedResource(
        ResourceSource Source,
        byte[] Stored,
        byte[] Hash,
        string DedupKey)
    {
        public ResourceDirectoryEntry Entry { get; } = new()
        {
            ResourceId = Source.ResourceId,
        };
    }
}
