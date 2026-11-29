using System.Buffers.Binary;

namespace G19Control.Core.ProfileContainer;

/// <summary>The 256-byte superblock at the start of a physical slot.</summary>
public sealed class ContainerHeader
{
    public ushort FormatVersion { get; set; } = ContainerConstants.FormatVersion;
    public ushort HeaderSize { get; set; } = ContainerConstants.HeaderSize;
    public uint Flags { get; set; } = ContainerConstants.BaseFlags;
    public uint Generation { get; set; }
    public uint DirectoryOffset { get; set; }
    public uint DirectorySize { get; set; }
    public ushort ProfileCount { get; set; }
    public uint DirectoryCrc32 { get; set; }
    public uint HeaderCrc32 { get; set; }
    public byte[] DeviceId { get; set; } = new byte[16];
    public byte[] ContainerUuid { get; set; } = new byte[16];
    public ulong CreatedTimestamp { get; set; }
    public ulong ModifiedTimestamp { get; set; }
    public byte Mode { get; set; }
    public byte SlotIndex { get; set; }
    public uint ResourceDirectoryOffset { get; set; }
    public uint ResourceDirectorySize { get; set; }
    public uint ResourceDirectoryCrc32 { get; set; }

    public bool IsCommitted => (Flags & ContainerConstants.FlagCommitted) != 0;
    public bool IsSealed => (Flags & ContainerConstants.FlagSealed) != 0;

    public bool HasConflictingRoles =>
        (Flags & ContainerConstants.FlagSlotActive) != 0
        && (Flags & ContainerConstants.FlagSlotBackup) != 0;

    public SlotRole Role
    {
        get
        {
            var active = (Flags & ContainerConstants.FlagSlotActive) != 0;
            var backup = (Flags & ContainerConstants.FlagSlotBackup) != 0;
            if (active == backup)
                return SlotRole.None;

            return active ? SlotRole.Active : SlotRole.Backup;
        }
    }

    public byte[] ToBytes()
    {
        if (DeviceId.Length != 16)
            throw new ArgumentException("DeviceId must be 16 bytes", nameof(DeviceId));
        if (ContainerUuid.Length != 16)
            throw new ArgumentException("ContainerUuid must be 16 bytes", nameof(ContainerUuid));

        var page = new byte[ContainerConstants.HeaderSize];
        ContainerConstants.MagicBytes.CopyTo(page, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(page.AsSpan(8), FormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(page.AsSpan(10), HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(12), Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(16), Generation);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(20), DirectoryOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(24), DirectorySize);
        BinaryPrimitives.WriteUInt16LittleEndian(page.AsSpan(28), ProfileCount);
        // Offset 30 stays zero: ActiveProfile was removed in v1.4.
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(32), DirectoryCrc32);
        // Offset 36 is left zero while the CRC is calculated over the final header bytes.
        DeviceId.CopyTo(page, 40);
        ContainerUuid.CopyTo(page, 56);
        BinaryPrimitives.WriteUInt64LittleEndian(page.AsSpan(72), CreatedTimestamp);
        BinaryPrimitives.WriteUInt64LittleEndian(page.AsSpan(80), ModifiedTimestamp);
        page[88] = Mode;
        page[89] = SlotIndex;
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(90), ResourceDirectoryOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(94), ResourceDirectorySize);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(98), ResourceDirectoryCrc32);

        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(36), Crc32.Compute(page));
        return page;
    }

    public static bool TryParse(ReadOnlySpan<byte> page, out ContainerHeader? header, out string? error)
    {
        header = null;
        if (page.Length < ContainerConstants.HeaderSize)
        {
            error = "Header page is too short";
            return false;
        }

        if (!page[..8].SequenceEqual(ContainerConstants.MagicBytes))
        {
            error = "Magic does not match G19CTP01";
            return false;
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(page[8..]);
        if (version != ContainerConstants.FormatVersion)
        {
            error = $"Unsupported format version {version}";
            return false;
        }

        var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(page[10..]);
        if (headerSize != ContainerConstants.HeaderSize)
        {
            error = $"Unexpected header size {headerSize}";
            return false;
        }

        var candidate = new byte[ContainerConstants.HeaderSize];
        page[..ContainerConstants.HeaderSize].CopyTo(candidate);
        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(candidate.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(candidate.AsSpan(36), 0);
        if (Crc32.Compute(candidate) != storedCrc)
        {
            error = "HeaderCRC32 mismatch";
            return false;
        }

        header = new ContainerHeader
        {
            FormatVersion = version,
            HeaderSize = headerSize,
            Flags = BinaryPrimitives.ReadUInt32LittleEndian(page[12..]),
            Generation = BinaryPrimitives.ReadUInt32LittleEndian(page[16..]),
            DirectoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(page[20..]),
            DirectorySize = BinaryPrimitives.ReadUInt32LittleEndian(page[24..]),
            ProfileCount = BinaryPrimitives.ReadUInt16LittleEndian(page[28..]),
            DirectoryCrc32 = BinaryPrimitives.ReadUInt32LittleEndian(page[32..]),
            HeaderCrc32 = storedCrc,
            DeviceId = page.Slice(40, 16).ToArray(),
            ContainerUuid = page.Slice(56, 16).ToArray(),
            CreatedTimestamp = BinaryPrimitives.ReadUInt64LittleEndian(page[72..]),
            ModifiedTimestamp = BinaryPrimitives.ReadUInt64LittleEndian(page[80..]),
            Mode = page[88],
            SlotIndex = page[89],
            ResourceDirectoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(page[90..]),
            ResourceDirectorySize = BinaryPrimitives.ReadUInt32LittleEndian(page[94..]),
            ResourceDirectoryCrc32 = BinaryPrimitives.ReadUInt32LittleEndian(page[98..]),
        };
        error = null;
        return true;
    }
}
