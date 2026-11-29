using G19Control.Localization;
using System.Security.Cryptography;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Full validation of one physical slot. A slot is valid only when every referenced block passes
/// its checksum and decompression check.
/// </summary>
public static class ProfileContainerValidator
{
    /// <summary>
    /// Header-only check used by the loader for mode detection. It covers magic, version, CRC,
    /// flags, mode, SlotIndex and reserved bytes, but not the payload.
    /// </summary>
    public static bool IsHeaderValid(
        byte[] image,
        int physicalSlotIndex,
        out ContainerHeader? header,
        out IReadOnlyList<string> errors)
    {
        var messages = new List<string>();
        TryParseAndValidateHeader(image, physicalSlotIndex, messages, out header);
        errors = messages;
        return messages.Count == 0;
    }

    public static bool TryValidateSlot(
        byte[] image,
        int physicalSlotIndex,
        out LoadedContainer? container,
        out IReadOnlyList<string> errors)
    {
        var messages = new List<string>();
        container = null;
        errors = messages;

        if (image.Length != ContainerConstants.TotalSize)
        {
            messages.Add("Container image must be exactly 64 KiB");
            return false;
        }

        if (physicalSlotIndex is not (0 or 1))
        {
            messages.Add("Physical slot index must be 0 or 1");
            return false;
        }

        if (!TryParseAndValidateHeader(image, physicalSlotIndex, messages, out var parsed))
            return false;

        var header = parsed!;
        var slotStart = physicalSlotIndex * ContainerConstants.SlotSize;
        var slotEnd = physicalSlotIndex == 0 && header.Mode == ContainerConstants.ModeSingle
            ? ContainerConstants.TotalSize
            : slotStart + ContainerConstants.SlotSize;

        if (!TryReadDirectory(
                image, slotStart, slotEnd, header.DirectoryOffset, header.DirectorySize, header.DirectoryCrc32,
                "profile", messages, out var profileDirectory))
        {
            return false;
        }

        if (!TryReadDirectory(
                image, slotStart, slotEnd, header.ResourceDirectoryOffset, header.ResourceDirectorySize, header.ResourceDirectoryCrc32,
                "resource", messages, out var resourceDirectory))
        {
            return false;
        }

        var profileEntries = new List<ProfileDirectoryEntry>();
        var position = 0;
        while (position < profileDirectory.Length && !IsPadding(profileDirectory, position))
        {
            if (!ProfileDirectoryEntry.TryParse(profileDirectory, position, out var entry, out var next, out var error))
            {
                messages.Add(error ?? Translator.T("Invalid profile entry"));
                return false;
            }

            profileEntries.Add(entry!);
            position = next;
        }

        if (profileEntries.Count != header.ProfileCount)
            messages.Add(Translator.TFormat($"ProfileCount {header.ProfileCount} does not match {profileEntries.Count} entries"));

        var resourceEntries = new List<ResourceDirectoryEntry>();
        position = 0;
        while (position < resourceDirectory.Length && !IsPadding(resourceDirectory, position))
        {
            if (!ResourceDirectoryEntry.TryParse(resourceDirectory, position, out var entry, out var next, out var error))
            {
                messages.Add(error ?? "Invalid resource entry");
                return false;
            }

            resourceEntries.Add(entry!);
            position = next;
        }

        var ranges = new List<BlockRange>
        {
            new(slotStart, slotStart + ContainerConstants.HeaderSize, "header", null),
            new(header.DirectoryOffset, header.DirectoryOffset + (long)profileDirectory.Length, Translator.T("profile directory"), null),
            new(header.ResourceDirectoryOffset, header.ResourceDirectoryOffset + (long)resourceDirectory.Length, "resource directory", null),
        };

        var profileIds = new HashSet<string>(StringComparer.Ordinal);
        var resourceIds = new HashSet<string>(StringComparer.Ordinal);
        var dedup = new Dictionary<string, (uint Size, byte CompressionId, uint Offset)>(StringComparer.Ordinal);
        var loadedResources = new List<LoadedResource>();

        foreach (var entry in resourceEntries)
        {
            var id = UuidUtil.ToCanonical(entry.ResourceId);
            if (!resourceIds.Add(id))
                messages.Add($"Duplicate ResourceID {id}");
            if (entry.Type is < ContainerConstants.ResourceTypeImage or > ContainerConstants.ResourceTypeVideo)
                messages.Add($"Resource {id} has unknown type {entry.Type}");
            if (!ContainerConstants.IsValidCompression(entry.CompressionId))
                messages.Add($"Resource {id} has unknown compression {entry.CompressionId}");
            if ((entry.ResourceFlags & 0x00FF) != 0)
                messages.Add($"Resource {id} has unknown mandatory flags 0x{entry.ResourceFlags:X4}");
            if (entry.CompressionId == ContainerConstants.CompressionNone && entry.Size != entry.UncompressedSize)
                messages.Add($"Resource {id} has mismatched stored and uncompressed sizes");

            if (!TryGetBlock(image, slotStart, slotEnd, entry.Offset, entry.Size, id, messages, out var stored))
                continue;

            var actualHash = Convert.ToHexString(SHA256.HashData(stored));
            if (!actualHash.Equals(Convert.ToHexString(entry.Sha256), StringComparison.Ordinal))
                messages.Add($"Resource {id} SHA-256 mismatch");

            if (entry.UncompressedSize > int.MaxValue)
            {
                messages.Add($"Resource {id} uncompressed size is too large");
                continue;
            }

            if (!CompressionCodec.TryDecompress(
                    stored, entry.CompressionId, (int)entry.UncompressedSize,
                    ContainerConstants.MaxResourceUncompressedSize, out var data, out var decompressError))
            {
                messages.Add($"Resource {id}: {decompressError}");
            }
            else
            {
                loadedResources.Add(new LoadedResource { Entry = entry, StoredBytes = stored.ToArray(), Data = data });
            }

            var key = Convert.ToHexString(entry.Sha256) + ":" + entry.Size + ":" + entry.CompressionId;
            if (dedup.TryGetValue(key, out var previous))
            {
                if (previous.Size != entry.Size || previous.CompressionId != entry.CompressionId)
                    messages.Add($"Resource {id} reuses a hash with different size or compression");
                if (previous.Offset != entry.Offset)
                    messages.Add($"Resource {id} reuses a hash at a different offset");
            }
            else
            {
                dedup[key] = (entry.Size, entry.CompressionId, entry.Offset);
            }

            ranges.Add(new BlockRange(entry.Offset, entry.Offset + (long)entry.Size, "resource " + id, key));
        }

        var loadedProfiles = new List<LoadedProfile>();
        var activeCount = 0;

        foreach (var entry in profileEntries)
        {
            var id = UuidUtil.ToCanonical(entry.ProfileId);
            if (!profileIds.Add(id))
                messages.Add(Translator.TFormat($"Duplicate ProfileID {id}"));
            if (!ContainerConstants.IsValidCompression(entry.CompressionId))
                messages.Add(Translator.TFormat($"Profile {id} has unknown compression {entry.CompressionId}"));
            if ((entry.ProfileFlags & 0x0002) != 0 || (entry.ProfileFlags & 0x00FC) != 0)
                messages.Add(Translator.TFormat($"Profile {id} has invalid mandatory flags 0x{entry.ProfileFlags:X4}"));
            if (entry.IsActive)
                activeCount++;

            if (!TryGetBlock(
                    image, slotStart, slotEnd, entry.DataOffset, entry.CompressedSize,
                    id, messages, out var stored))
            {
                continue;
            }

            if (Crc32.Compute(stored) != entry.ProfileCrc32)
                messages.Add(Translator.TFormat($"Profile {id} CRC32 mismatch"));

            if (entry.UncompressedSize > int.MaxValue)
            {
                messages.Add(Translator.TFormat($"Profile {id} uncompressed size is too large"));
                continue;
            }

            if (!CompressionCodec.TryDecompress(
                    stored, entry.CompressionId, (int)entry.UncompressedSize,
                    ContainerConstants.MaxProfileUncompressedSize, out var json, out var decompressError))
            {
                messages.Add(Translator.TFormat($"Profile {id}: {decompressError}"));
                continue;
            }

            if (!ProfileSuperJson.TryValidate(json, out var document, out var jsonError))
            {
                messages.Add(Translator.TFormat($"Profile {id}: {jsonError}"));
                continue;
            }

            if (!string.Equals(document!.Id, id, StringComparison.OrdinalIgnoreCase))
                messages.Add(Translator.TFormat($"Profile {id} does not match Super-JSON id {document.Id}"));

            foreach (var reference in document.Resources.AllIds())
            {
                if (!resourceIds.Contains(reference))
                    messages.Add(Translator.TFormat($"Profile {id} references missing resource {reference}"));
            }

            loadedProfiles.Add(new LoadedProfile
            {
                Entry = entry,
                StoredBytes = stored.ToArray(),
                SuperJson = json,
                Document = document,
            });
            ranges.Add(new BlockRange(entry.DataOffset, entry.DataOffset + (long)entry.CompressedSize, Translator.T("profile ") + id, null));
        }

        if (profileEntries.Count > 0 && activeCount != 1)
            messages.Add(Translator.TFormat($"Expected exactly one ACTIVE profile, found {activeCount}"));

        CheckOverlaps(ranges, messages);

        if (messages.Count > 0)
            return false;

        container = new LoadedContainer
        {
            Header = header,
            PhysicalStartPage = physicalSlotIndex * ContainerConstants.SlotPages,
            Profiles = loadedProfiles,
            Resources = loadedResources,
        };
        return true;
    }

    private static bool TryParseAndValidateHeader(
        byte[] image,
        int physicalSlotIndex,
        List<string> messages,
        out ContainerHeader? header)
    {
        header = null;
        if (physicalSlotIndex is not (0 or 1))
        {
            messages.Add("Physical slot index must be 0 or 1");
            return false;
        }

        var slotStart = physicalSlotIndex * ContainerConstants.SlotSize;
        if (image.Length - slotStart < ContainerConstants.HeaderSize)
        {
            messages.Add("Header page is too short");
            return false;
        }

        if (!ContainerHeader.TryParse(image.AsSpan(slotStart, ContainerConstants.HeaderSize), out var parsed, out var headerError))
        {
            messages.Add(headerError ?? "Invalid header");
            return false;
        }

        header = parsed;
        ValidateHeader(parsed!, physicalSlotIndex, messages);
        CheckReservedBytes(image, slotStart, messages);
        return messages.Count == 0;
    }

    /// <summary>0xFF at an entry boundary terminates the directory; 0xFF inside an entry is padding.</summary>
    private static bool IsPadding(ReadOnlySpan<byte> directory, int position)
    {
        for (var i = position; i < directory.Length; i++)
        {
            if (directory[i] != 0xFF)
                return false;
        }

        return true;
    }

    private static void ValidateHeader(ContainerHeader header, int physicalSlotIndex, List<string> messages)
    {
        if (!ContainerConstants.IsValidHeaderFlags(header.Flags))
            messages.Add($"Invalid header flags 0x{header.Flags:X8}");
        if (header.Generation == 0)
            messages.Add("Generation must be greater than zero");
        if (header.Mode is not (ContainerConstants.ModeSingle or ContainerConstants.ModeAB))
            messages.Add($"Unknown mode {header.Mode}");

        if (header.Mode == ContainerConstants.ModeSingle)
        {
            if (physicalSlotIndex != 0 || header.SlotIndex != 0)
                messages.Add("Single mode requires physical slot 0 and SlotIndex 0");
            if ((header.Flags & (ContainerConstants.FlagSlotActive | ContainerConstants.FlagSlotBackup)) != 0)
                messages.Add("Single mode must not carry role flags");
        }
        else if (header.Mode == ContainerConstants.ModeAB && header.SlotIndex > 1)
        {
            messages.Add("A/B mode requires SlotIndex 0 or 1");
        }
    }

    private static void CheckReservedBytes(byte[] image, int slotStart, List<string> messages)
    {
        for (var offset = 30; offset < 32; offset++)
        {
            if (image[slotStart + offset] != 0)
                messages.Add("Reserved header bytes at offset 30 are not zero");
        }

        for (var offset = 102; offset < ContainerConstants.HeaderSize; offset++)
        {
            if (image[slotStart + offset] != 0)
            {
                messages.Add("Reserved header bytes at offset 102 are not zero");
                break;
            }
        }
    }

    private static bool TryReadDirectory(
        byte[] image,
        int slotStart,
        int slotEnd,
        uint offset,
        uint size,
        uint expectedCrc,
        string name,
        List<string> messages,
        out byte[] directory)
    {
        directory = [];
        if (size == 0 || size % ContainerConstants.PageSize != 0)
        {
            messages.Add($"{name} directory size must be a non-zero multiple of 256");
            return false;
        }

        var start = (long)offset;
        var end = start + size;
        if (start % ContainerConstants.PageSize != 0 || start < slotStart || end > slotEnd)
        {
            messages.Add($"{name} directory lies outside the physical slot or is unaligned");
            return false;
        }

        directory = image.AsSpan((int)start, (int)size).ToArray();
        if (Crc32.Compute(directory) != expectedCrc)
            messages.Add($"{name} directory CRC32 mismatch");

        return true;
    }

    private static bool TryGetBlock(
        byte[] image,
        int slotStart,
        int slotEnd,
        uint offset,
        uint size,
        string id,
        List<string> messages,
        out ReadOnlySpan<byte> block)
    {
        block = [];
        if (size == 0 || offset % ContainerConstants.PageSize != 0)
        {
            messages.Add($"{id} data offset or size is invalid");
            return false;
        }

        var start = (long)offset;
        var end = start + size;
        if (start < slotStart || end > slotEnd)
        {
            messages.Add($"{id} data lies outside its physical slot");
            return false;
        }

        block = image.AsSpan((int)start, (int)size);
        return true;
    }

    private static void CheckOverlaps(List<BlockRange> ranges, List<string> messages)
    {
        var ordered = ranges.OrderBy(range => range.Start).ThenBy(range => range.End).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            var previous = ordered[i - 1];
            var current = ordered[i];
            if (current.Start >= previous.End)
                continue;

            var sharedResourceBlock = previous.DedupKey is not null
                && current.DedupKey is not null
                && string.Equals(previous.DedupKey, current.DedupKey, StringComparison.Ordinal)
                && previous.Start == current.Start
                && previous.End == current.End;

            if (!sharedResourceBlock)
                messages.Add($"{current.Kind} overlaps {previous.Kind}");
        }
    }

    private sealed record BlockRange(long Start, long End, string Kind, string? DedupKey);
}
