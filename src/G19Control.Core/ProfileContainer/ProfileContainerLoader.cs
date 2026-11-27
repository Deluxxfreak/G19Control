namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Detects the mode from page 0, validates physical slots and applies the documented A/B selection
/// rule. Relocations are reported as diagnostics but never change validity or selection.
/// </summary>
public static class ProfileContainerLoader
{
    public static bool TryLoad(byte[] image, out ContainerLoadResult? result, out string? error)
    {
        result = null;
        if (image.Length != ContainerConstants.TotalSize)
        {
            error = "Container image must be exactly 64 KiB";
            return false;
        }

        var reports = new List<ContainerSlotReport>();
        var diagnostics = new List<SlotRelocationEvent>();
        LoadedContainer? selected = null;

        var pageZeroValid = ProfileContainerValidator.IsHeaderValid(
            image, 0, out var firstHeader, out var firstErrors);

        if (pageZeroValid && firstHeader!.Mode == ContainerConstants.ModeSingle)
        {
            if (ProfileContainerValidator.TryValidateSlot(image, 0, out var single, out var singleErrors))
            {
                selected = single;
                reports.Add(new ContainerSlotReport
                {
                    PhysicalStartPage = 0,
                    IsValid = true,
                    Header = firstHeader,
                    Container = single,
                });
            }
            else
            {
                // A still valid Single header deliberately does not activate the A/B fallback,
                // even when its payload was overwritten (format draft 3.1, rule 4).
                error = "Single container is invalid: " + string.Join("; ", singleErrors);
                return false;
            }
        }
        else if (pageZeroValid && firstHeader!.Mode == ContainerConstants.ModeAB)
        {
            AddSlot(0, image);
            AddSlot(1, image);
            selected = Select(reports);
            if (selected is null)
            {
                error = "No A/B slot is fully valid: "
                    + string.Join("; ", reports.SelectMany(report => report.Errors));
                return false;
            }
        }
        else
        {
            // Explicit invalidation or damage of page 0 makes the upper A/B slot reachable.
            var upperValid = ProfileContainerValidator.IsHeaderValid(
                image, 1, out var upperHeader, out var upperErrors);

            if (upperValid && upperHeader!.Mode == ContainerConstants.ModeAB)
            {
                AddSlot(1, image);
                selected = Select(reports);
                if (selected is null)
                {
                    error = "The A/B fallback slot is not fully valid: "
                        + string.Join("; ", reports.SelectMany(report => report.Errors));
                    return false;
                }
            }
            else
            {
                error = "No valid container header found (page 0: "
                    + string.Join("; ", firstErrors) + "; page 128: "
                    + string.Join("; ", upperErrors) + ")";
                return false;
            }
        }

        result = new ContainerLoadResult
        {
            Selected = selected,
            Slots = reports,
            Diagnostics = diagnostics,
        };
        error = null;
        return true;

        void AddSlot(int physicalSlotIndex, byte[] source)
        {
            var valid = ProfileContainerValidator.TryValidateSlot(
                source, physicalSlotIndex, out var container, out var errors);

            reports.Add(new ContainerSlotReport
            {
                PhysicalStartPage = physicalSlotIndex * ContainerConstants.SlotPages,
                IsValid = valid,
                Header = valid ? container!.Header : ReadHeader(source, physicalSlotIndex),
                Container = container,
                Errors = errors,
            });

            if (!valid || container is null)
                return;

            if (container.Header.SlotIndex != physicalSlotIndex)
            {
                diagnostics.Add(new SlotRelocationEvent(
                    UuidUtil.ToCanonical(container.Header.ContainerUuid),
                    container.Header.Generation,
                    container.Header.SlotIndex,
                    container.PhysicalStartPage,
                    DateTimeOffset.UtcNow));
            }
        }
    }

    private static ContainerHeader? ReadHeader(byte[] image, int physicalSlotIndex)
    {
        var offset = physicalSlotIndex * ContainerConstants.SlotSize;
        return ContainerHeader.TryParse(
            image.AsSpan(offset, ContainerConstants.HeaderSize), out var header, out _)
            ? header
            : null;
    }

    private static LoadedContainer? Select(IEnumerable<ContainerSlotReport> reports) =>
        reports
            .Where(report => report.IsValid && report.Container is not null)
            .OrderByDescending(report => report.Container!.Header.Generation)
            .ThenBy(report => RoleRank(report.Container!.Header))
            .ThenBy(report => report.Container!.Header.SlotIndex)
            .ThenBy(report => report.PhysicalStartPage)
            .Select(report => report.Container)
            .FirstOrDefault();

    private static int RoleRank(ContainerHeader header)
    {
        if (header.HasConflictingRoles)
            return 2;

        return header.Role switch
        {
            SlotRole.Active => 0,
            SlotRole.Backup => 1,
            _ => 2,
        };
    }
}
