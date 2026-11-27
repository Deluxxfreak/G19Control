using System.Text.RegularExpressions;
using G19Control.Core.Interop;

namespace G19Control.Core.Devices;

/// <summary>
/// Immutable description of one HID collection found on the system.
/// Built from the device interface path plus HidD_/HidP_ queries.
/// </summary>
public sealed partial class HidDeviceInfo
{
    public required string DevicePath { get; init; }

    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public ushort VersionNumber { get; init; }

    public string? Manufacturer { get; init; }
    public string? Product { get; init; }
    public string? SerialNumber { get; init; }

    public ushort UsagePage { get; init; }
    public ushort Usage { get; init; }

    public int InputReportByteLength { get; init; }
    public int OutputReportByteLength { get; init; }
    public int FeatureReportByteLength { get; init; }

    public IReadOnlyList<byte> InputReportIds { get; init; } = [];
    public IReadOnlyList<byte> FeatureReportIds { get; init; } = [];

    /// <summary>False when the collection could not be opened at all (e.g. exclusive system claim).</summary>
    public bool IsAccessible { get; init; }

    /// <summary>True when the collection uses numbered reports (first byte of every read is the ID).</summary>
    public bool UsesReportIds => InputReportIds.Count > 0 || FeatureReportIds.Count > 0;

    /// <summary>e.g. "MI_01/COL02" parsed from the interface path.</summary>
    public string Instance
    {
        get
        {
            var mi = MiRegex().Match(DevicePath);
            var col = ColRegex().Match(DevicePath);
            var parts = new List<string>(2);
            if (mi.Success) parts.Add("MI_" + mi.Groups[1].Value);
            if (col.Success) parts.Add("COL" + col.Groups[1].Value);
            return parts.Count == 0 ? "COL00" : string.Join("/", parts);
        }
    }

    /// <summary>Short, human readable identity such as "C229 MI_01/COL02".</summary>
    public string ShortId => $"{ProductId:X4} {Instance}";

    public bool IsG19 => VendorId == DeviceIds.LogitechVendorId
                         && (ProductId == DeviceIds.G19HubProductId || ProductId == DeviceIds.G19KeyboardProductId);

    public string UsageName => (UsagePage, Usage) switch
    {
        (0x01, 0x02) => "Mouse",
        (0x01, 0x06) => "Keyboard",
        (0x01, 0x07) => "Keypad",
        (0x01, 0x80) => "SystemControl",
        (0x0C, 0x01) => "ConsumerControl",
        (0x0C, 0x02) => "ConsumerControl",
        (0xFF00, _) => $"VendorFF00/{Usage:X2}",
        (0xFFA0, _) => $"VendorFFA0/{Usage:X2}",
        _ => $"Usage {UsagePage:X4}/{Usage:X4}",
    };

    public string Describe() =>
        $"{ShortId}  vid={VendorId:X4} pid={ProductId:X4} ver={VersionNumber:X4}  " +
        $"usage={UsagePage:X4}/{Usage:X4} ({UsageName})  " +
        $"in={InputReportByteLength} out={OutputReportByteLength} feat={FeatureReportByteLength}  " +
        $"inIds=[{string.Join(",", InputReportIds.Select(b => b.ToString("X2")))}] " +
        $"featIds=[{string.Join(",", FeatureReportIds.Select(b => b.ToString("X2")))}]" +
        (IsAccessible ? string.Empty : "  [no access]");

    [GeneratedRegex(@"mi_([0-9a-f]{2})", RegexOptions.IgnoreCase)]
    private static partial Regex MiRegex();

    [GeneratedRegex(@"col(\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex ColRegex();
}
