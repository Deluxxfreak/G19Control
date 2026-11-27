using System.Text;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Fixed sizes and wire values of the G19Control Profile Container v1.
/// All offsets in the format are absolute bytes inside the 64 KiB address space.
/// </summary>
public static class ContainerConstants
{
    public const int PageSize = 256;
    public const int TotalPages = 256;
    public const int TotalSize = TotalPages * PageSize;
    public const int SlotPages = 128;
    public const int SlotSize = SlotPages * PageSize;

    public const string Magic = "G19CTP01";
    public const ushort FormatVersion = 1;
    public const ushort HeaderSize = PageSize;

    public const uint FlagCommitted = 0x0001;
    public const uint FlagSealed = 0x0002;
    public const uint FlagSlotActive = 0x0004;
    public const uint FlagSlotBackup = 0x0008;
    public const uint BaseFlags = FlagCommitted | FlagSealed;
    public const uint MandatoryFlagsMask = 0x0003;
    public const uint RejectFlagsMask = 0x0000FFF0;

    public const byte ModeSingle = 0;
    public const byte ModeAB = 1;

    public const byte CompressionNone = 0;
    public const byte CompressionBrotli = 1;

    public const byte ResourceTypeImage = 1;
    public const byte ResourceTypeAnimation = 2;
    public const byte ResourceTypeVideo = 3;
    public const byte ResourceTypeOther = 4;

    public const string SuperJsonSchema = "g19-profile";
    public const int SuperJsonVersion = 1;

    // The upper bound is a safety net for malformed size fields, not a capacity target.
    public const int MaxProfileUncompressedSize = 4 * 1024 * 1024;
    public const int MaxResourceUncompressedSize = 8 * 1024 * 1024;

    public const int BrotliQuality = 11;
    public const int BrotliWindow = 22;

    /// <summary>Namespace used to derive stable 16-byte profile IDs from the existing string IDs.</summary>
    public const string ProfileIdNamespace = "f47e1c3a-6b92-4d05-9a8e-1c3f5b7d9e02";

    /// <summary>
    /// Namespace for deterministic resource IDs. A resource ID is derived from the SHA-256 of its
    /// exported bytes, so the same derived file always gets the same UUID in every export.
    /// </summary>
    public const string ResourceIdNamespace = "2d7c9b14-8e63-4a05-b1f9-0c6d5e8a3b27";

    public static readonly byte[] MagicBytes = Encoding.ASCII.GetBytes(Magic);

    public static bool IsValidHeaderFlags(uint flags) =>
        (flags & MandatoryFlagsMask) == MandatoryFlagsMask
        && (flags & RejectFlagsMask) == 0;

    public static bool IsValidCompression(byte compressionId) =>
        compressionId is CompressionNone or CompressionBrotli;
}
