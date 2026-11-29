using G19Control.Localization;
using System.Buffers.Binary;
using System.Text;

namespace G19Control.Core.ProfileContainer;

/// <summary>One length-prefixed entry of the profile directory.</summary>
public sealed class ProfileDirectoryEntry
{
    public byte[] ProfileId { get; set; } = new byte[16];
    public string Name { get; set; } = "";
    public uint DataOffset { get; set; }
    public uint CompressedSize { get; set; }
    public uint UncompressedSize { get; set; }
    public byte CompressionId { get; set; } = ContainerConstants.CompressionBrotli;
    public ushort ProfileFlags { get; set; }
    public uint ProfileCrc32 { get; set; }

    public bool IsActive => (ProfileFlags & 0x0001) != 0;

    public int EntrySize => Align4(41 + Encoding.UTF8.GetByteCount(Name));

    public byte[] ToBytes()
    {
        var name = Encoding.UTF8.GetBytes(Name);
        var bytes = new byte[EntrySize];
        Array.Fill(bytes, (byte)0xFF);

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0), (uint)bytes.Length);
        ProfileId.CopyTo(bytes, 4);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20), (ushort)name.Length);
        name.CopyTo(bytes, 22);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(22 + name.Length), DataOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(26 + name.Length), CompressedSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(30 + name.Length), UncompressedSize);
        bytes[34 + name.Length] = CompressionId;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(35 + name.Length), ProfileFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(37 + name.Length), ProfileCrc32);
        return bytes;
    }

    public static bool TryParse(
        ReadOnlySpan<byte> directory,
        int offset,
        out ProfileDirectoryEntry? entry,
        out int nextOffset,
        out string? error)
    {
        entry = null;
        nextOffset = offset;
        if (offset < 0 || offset + 4 > directory.Length)
        {
            error = Translator.T("Profile entry header is outside the directory");
            return false;
        }

        var rawSize = BinaryPrimitives.ReadUInt32LittleEndian(directory[offset..]);
        if (rawSize > int.MaxValue)
        {
            error = Translator.TFormat($"Invalid profile entry size {rawSize}");
            return false;
        }

        var entrySize = (int)rawSize;
        if (entrySize < 41 || entrySize % 4 != 0 || (long)offset + entrySize > directory.Length)
        {
            error = Translator.TFormat($"Invalid profile entry size {entrySize}");
            return false;
        }

        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(directory[(offset + 20)..]);
        if (41 + nameLength > entrySize)
        {
            error = Translator.T("Profile name does not fit into the entry");
            return false;
        }

        var name = Encoding.UTF8.GetString(directory.Slice(offset + 22, nameLength));

        entry = new ProfileDirectoryEntry
        {
            ProfileId = directory.Slice(offset + 4, 16).ToArray(),
            Name = name,
            DataOffset = BinaryPrimitives.ReadUInt32LittleEndian(directory[(offset + 22 + nameLength)..]),
            CompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(directory[(offset + 26 + nameLength)..]),
            UncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(directory[(offset + 30 + nameLength)..]),
            CompressionId = directory[offset + 34 + nameLength],
            ProfileFlags = BinaryPrimitives.ReadUInt16LittleEndian(directory[(offset + 35 + nameLength)..]),
            ProfileCrc32 = BinaryPrimitives.ReadUInt32LittleEndian(directory[(offset + 37 + nameLength)..]),
        };
        nextOffset = offset + entrySize;
        error = null;
        return true;
    }

    public static int Align4(int value) => (value + 3) & ~3;
}
