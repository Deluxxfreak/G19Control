namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Updates only the persistent role bits of a sealed A/B header in a 64 KiB image. This is the
/// documented SEALED exception: directories, generation and payload stay byte-identical. The caller
/// still has to write the full page to the device, commit it and read it back; this type is pure
/// in-memory byte handling.
/// </summary>
public static class ProfileContainerRoleUpdater
{
    public static bool TryUpdateRoles(
        byte[] image,
        int physicalSlotIndex,
        SlotRole role,
        out ContainerHeader? header,
        out IReadOnlyList<string> errors)
    {
        var messages = new List<string>();
        header = null;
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

        var slotStart = physicalSlotIndex * ContainerConstants.SlotSize;
        if (!ContainerHeader.TryParse(image.AsSpan(slotStart, ContainerConstants.HeaderSize), out var parsed, out var parseError))
        {
            messages.Add(parseError ?? "Invalid header");
            return false;
        }

        var current = parsed!;
        if (current.Mode != ContainerConstants.ModeAB)
            messages.Add("Role updates are only defined in A/B mode");
        if (!current.IsCommitted || !current.IsSealed)
            messages.Add("Role updates require a committed and sealed header");
        if (role is not (SlotRole.None or SlotRole.Active or SlotRole.Backup))
            messages.Add("Unknown slot role");
        if (messages.Count > 0)
            return false;

        var flags = current.Flags & ~(ContainerConstants.FlagSlotActive | ContainerConstants.FlagSlotBackup);
        flags |= role switch
        {
            SlotRole.Active => ContainerConstants.FlagSlotActive,
            SlotRole.Backup => ContainerConstants.FlagSlotBackup,
            _ => 0,
        };

        // Only flags and the CRC field change. Every other byte of the 256-byte page is preserved.
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(slotStart + 12), flags);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(slotStart + 36), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            image.AsSpan(slotStart + 36),
            Crc32.Compute(image.AsSpan(slotStart, ContainerConstants.HeaderSize)));

        if (!ProfileContainerValidator.IsHeaderValid(image, physicalSlotIndex, out var updated, out var validationErrors))
        {
            messages.AddRange(validationErrors);
            return false;
        }

        header = updated;
        return true;
    }
}
