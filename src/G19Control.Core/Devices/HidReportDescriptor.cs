using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using G19Control.Core.Interop;
using Microsoft.Win32;

namespace G19Control.Core.Devices;

/// <summary>One field of a HID report descriptor (an Input, Output or Feature main item).</summary>
public sealed record HidField(
    string Kind,
    byte ReportId,
    int BitOffset,
    int ReportSize,
    int ReportCount,
    long LogicalMinimum,
    long LogicalMaximum,
    ushort UsagePage,
    IReadOnlyList<ushort> Usages)
{
    public int BitLength => ReportSize * ReportCount;

    /// <summary>Usages as "Page:Usage" strings, with ranges already expanded.</summary>
    public IEnumerable<string> UsageNames => Usages.Select(u => $"{UsagePage:X4}:{u:X4}");

    public override string ToString() =>
        $"{Kind,-7} id={ReportId:X2} bit={BitOffset,5} size={ReportSize,2} count={ReportCount,3} "
        + $"logical={LogicalMinimum}..{LogicalMaximum} "
        + $"page={UsagePage:X4} usages={string.Join(",", UsageNames)}";
}

/// <summary>
/// Reads and parses the raw HID report descriptor of a collection.
/// </summary>
/// <remarks>
/// <para>
/// The descriptor is the only authoritative answer to "which usages does this collection send?".
/// Windows exposes it in the device's registry key (<c>Device Parameters\ReportDescriptor</c>),
/// which is readable without administrator rights and also works for the keyboard top-level
/// collections that <c>HidD_GetPreparsedData</c> refuses to describe.
/// </para>
/// <para>
/// The <c>IOCTL_HID_GET_REPORT_DESCRIPTOR</c> route is not used: it is a METHOD_NEITHER IOCTL and
/// therefore not callable from user mode with a normal device handle.
/// </para>
/// </remarks>
public static class HidReportDescriptor
{
    private const string EnumRoot = @"SYSTEM\CurrentControlSet\Enum\HID";

    private static readonly Regex PathPattern = new(
        @"vid_(?<vid>[0-9a-f]{4})&pid_(?<pid>[0-9a-f]{4})(?:&mi_(?<mi>[0-9a-f]{2}))?(?:&col(?<col>[0-9a-f]{2}))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Reads the raw report descriptor, or returns <c>null</c> and sets <paramref name="error"/>.</summary>
    public static byte[]? TryRead(string devicePath, out int error)
    {
        error = 0;

        var match = PathPattern.Match(devicePath);

        if (!match.Success)
        {
            error = 87; // ERROR_INVALID_PARAMETER
            return null;
        }

        var collection = $"VID_{match.Groups["vid"].Value.ToUpperInvariant()}"
            + $"&PID_{match.Groups["pid"].Value.ToUpperInvariant()}";

        if (match.Groups["mi"].Success)
            collection += $"&MI_{match.Groups["mi"].Value.ToUpperInvariant()}";

        if (match.Groups["col"].Success)
            collection += $"&COL_{match.Groups["col"].Value.ToUpperInvariant()}";

        try
        {
            using var hid = Registry.LocalMachine.OpenSubKey(EnumRoot);

            if (hid is null)
            {
                error = 2;
                return null;
            }

            // Windows names the enum key without the underscore before the collection number:
            // VID_046D&PID_C229&MI_01&COL01.
            var keyName = collection.Replace("&COL_", "&COL");

            using var deviceKey = hid.OpenSubKey(keyName) ?? hid.OpenSubKey(collection);

            if (deviceKey is null)
            {
                error = 2;
                return null;
            }

            foreach (var instanceName in deviceKey.GetSubKeyNames())
            {
                using var instance = deviceKey.OpenSubKey(instanceName);
                using var parameters = instance?.OpenSubKey("Device Parameters");

                if (parameters?.GetValue("ReportDescriptor") is byte[] { Length: > 0 } descriptor)
                    return descriptor;
            }

            error = 2;
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            error = 5;
            return null;
        }
    }

    /// <summary>Parses the descriptor into its Input/Output/Feature fields.</summary>
    public static IReadOnlyList<HidField> Parse(ReadOnlySpan<byte> descriptor)
    {
        var fields = new List<HidField>();

        var usagePage = (ushort)0;
        int reportSize = 0, reportCount = 0;
        long logicalMin = 0, logicalMax = 0;
        var reportId = (byte)0;
        var usages = new List<ushort>();
        ushort? usageMin = null, usageMax = null;

        var globals = new Stack<(ushort Page, int Size, int Count, long Min, long Max, byte Id)>();

        // Bit offsets are counted separately per report id and report kind.
        var offsets = new Dictionary<(byte Id, int Kind), int>();

        for (var i = 0; i < descriptor.Length; i++)
        {
            var prefix = descriptor[i];

            if (prefix == 0xFE)
            {
                // Long item: bDataSize, bLongItemTag, data.
                if (i + 2 >= descriptor.Length)
                    break;

                var longSize = descriptor[i + 1];
                i += 2 + longSize;
                continue;
            }

            var sizeCode = prefix & 0x3;
            var size = sizeCode == 3 ? 4 : sizeCode;
            var type = (prefix >> 2) & 0x3;
            var tag = (prefix >> 4) & 0xF;

            if (i + size >= descriptor.Length)
                break;

            uint data = 0;

            for (var b = 0; b < size; b++)
                data |= (uint)descriptor[i + 1 + b] << (8 * b);

            i += size;

            switch (type)
            {
                case 1: // global
                    switch (tag)
                    {
                        case 0: usagePage = (ushort)data; break;
                        case 1: logicalMin = Signed(data, size); break;
                        case 2: logicalMax = Signed(data, size); break;
                        case 7: reportSize = (int)data; break;
                        case 8: reportId = (byte)data; break;
                        case 9: reportCount = (int)data; break;
                        case 10:
                            globals.Push((usagePage, reportSize, reportCount, logicalMin, logicalMax, reportId));
                            break;
                        case 11 when globals.Count > 0:
                            (usagePage, reportSize, reportCount, logicalMin, logicalMax, reportId) =
                                globals.Pop();
                            break;
                    }

                    break;

                case 2: // local
                    switch (tag)
                    {
                        case 0:
                            // A 4-byte usage carries its own page in the upper 16 bits.
                            usages.Add(size == 4 ? (ushort)(data & 0xFFFF) : (ushort)data);
                            if (size == 4)
                                usagePage = (ushort)(data >> 16);
                            break;
                        case 1: usageMin = (ushort)data; break;
                        case 2: usageMax = (ushort)data; break;
                    }

                    break;

                case 0: // main
                    switch (tag)
                    {
                        case 8:
                        case 9:
                        case 11:
                            var kind = tag switch { 8 => "Input", 9 => "Output", _ => "Feature" };
                            var key = (reportId, tag);
                            var offset = offsets.GetValueOrDefault(key);

                            var fieldUsages = new List<ushort>(usages);

                            if (fieldUsages.Count == 0 && usageMin is not null && usageMax is not null)
                            {
                                var from = usageMin.Value;
                                var to = Math.Min(usageMax.Value, (ushort)(from + 255));

                                for (var u = from; u <= to; u++)
                                    fieldUsages.Add(u);
                            }

                            fields.Add(new HidField(
                                kind, reportId, offset, reportSize, reportCount,
                                logicalMin, logicalMax, usagePage, fieldUsages));

                            offsets[key] = offset + reportSize * reportCount;
                            usages.Clear();
                            usageMin = usageMax = null;
                            break;

                        case 10:
                            // Collection: its local usages belong to the node, not to fields.
                            usages.Clear();
                            usageMin = usageMax = null;
                            break;

                        case 12:
                            usages.Clear();
                            usageMin = usageMax = null;
                            break;
                    }

                    break;
            }
        }

        return fields;
    }

    private static long Signed(uint data, int size) => size switch
    {
        1 => (sbyte)data,
        2 => (short)data,
        4 => (int)data,
        _ => 0,
    };
}
