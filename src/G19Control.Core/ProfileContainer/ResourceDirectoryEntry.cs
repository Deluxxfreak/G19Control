using System.Buffers.Binary;

namespace G19Control.Core.ProfileContainer;

/// <summary>One length-prefixed entry of the global resource directory.</summary>
public sealed class ResourceDirectoryEntry
{
    public byte[] ResourceId { get; set; } = new byte[16];
    public byte[] Sha256 { get; set; } = new byte[32];
    public uint Offset { get; set; }
    public uint Size { get; set; }
    public byte Type { get; set; } = ContainerConstants.ResourceTypeOther;
    public byte CompressionId { get; set; }
    public ushort ResourceFlags { get; set; }
    public uint UncompressedSize { get; set; }

    public const int FixedEntrySize = 68;

    public int EntrySize => FixedEntrySize;

    public byte[] ToBytes()
    {
        var bytes = new byte[EntrySize];
        Array.Fill(bytes, (byte)0xFF);

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0), (uint)bytes.Length);
        ResourceId.CopyTo(bytes, 4);
        Sha256.CopyTo(bytes, 20);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(52), Offset);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(56), Size);
        bytes[60] = Type;
        bytes[61] = CompressionId;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(62), ResourceFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(64), UncompressedSize);
        return bytes;
    }

    public static bool TryParse(
        ReadOnlySpan<byte> directory,
        int offset,
        out ResourceDirectoryEntry? entry,
        out int nextOffset,
        out string? error)
    {
        entry = null;
        nextOffset = offset;
        if (offset < 0 || offset + 4 > directory.Length)
        {
            error = "Resource entry header is outside the directory";
            return false;
        }

        var rawSize = BinaryPrimitives.ReadUInt32LittleEndian(directory[offset..]);
        if (rawSize > int.MaxValue)
        {
            error = $"Invalid resource entry size {rawSize}";
            return false;
        }

        var entrySize = (int)rawSize;
        if (entrySize < FixedEntrySize || entrySize % 4 != 0 || (long)offset + entrySize > directory.Length)
        {
            error = $"Invalid resource entry size {entrySize}";
            return false;
        }

        entry = new ResourceDirectoryEntry
        {
            ResourceId = directory.Slice(offset + 4, 16).ToArray(),
            Sha256 = directory.Slice(offset + 20, 32).ToArray(),
            Offset = BinaryPrimitives.ReadUInt32LittleEndian(directory[(offset + 52)..]),
            Size = BinaryPrimitives.ReadUInt32LittleEndian(directory[(offset + 56)..]),
            Type = directory[offset + 60],
            CompressionId = directory[offset + 61],
            ResourceFlags = BinaryPrimitives.ReadUInt16LittleEndian(directory[(offset + 62)..]),
            UncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(directory[(offset + 64)..]),
        };
        nextOffset = offset + entrySize;
        error = null;
        return true;
    }
}
