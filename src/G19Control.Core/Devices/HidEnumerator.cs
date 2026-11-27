using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using G19Control.Core.Interop;

namespace G19Control.Core.Devices;

/// <summary>
/// Enumerates HID collections through SetupAPI and CfgMgr32 and reads their capabilities.
/// Two sources are used because SetupAPI with DIGCF_PRESENT omits collections that are
/// claimed by the system (keyboard/mouse top-level collections).
/// </summary>
public static class HidEnumerator
{
    private static readonly IntPtr InvalidHandle = new(-1);

    public static IReadOnlyList<HidDeviceInfo> Enumerate(bool openForDetails = true)
    {
        var result = new List<HidDeviceInfo>();

        foreach (var path in EnumerateInterfacePaths())
        {
            var info = openForDetails ? ReadDetails(path) : Minimal(path);
            if (info is not null)
                result.Add(info);
        }

        return result;
    }

    public static IReadOnlyList<string> EnumerateInterfacePaths()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectSetupApiPaths(paths);
        CollectCfgMgrPaths(paths);
        return paths.ToList();
    }

    public static IReadOnlyList<HidDeviceInfo> EnumerateG19(bool openForDetails = true) =>
        Enumerate(openForDetails).Where(d => d.IsG19).ToList();

    public static HidDeviceInfo? FindByPath(string path) => ReadDetails(path);

    private static void CollectSetupApiPaths(HashSet<string> paths)
    {
        var guid = HidNative.HidInterfaceClass;
        var set = HidNative.SetupDiGetClassDevs(
            ref guid, null, IntPtr.Zero, HidNative.DigcfPresent | HidNative.DigcfDeviceInterface);

        if (set == InvalidHandle)
            return;

        try
        {
            var did = new HidNative.SpDeviceInterfaceData
            {
                Size = (uint)Marshal.SizeOf<HidNative.SpDeviceInterfaceData>(),
            };

            for (uint index = 0;
                 HidNative.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref did);
                 index++)
            {
                var path = GetDevicePath(set, ref did);
                if (path is not null)
                    paths.Add(path);
            }
        }
        finally
        {
            HidNative.SetupDiDestroyDeviceInfoList(set);
        }
    }

    /// <summary>Walks every HID device node and asks CfgMgr for its interfaces.</summary>
    private static void CollectCfgMgrPaths(HashSet<string> paths)
    {
        const string enumerator = "HID";

        if (HidNative.CM_Get_Device_ID_List_SizeW(out var idListLength, enumerator, 0) != 0 ||
            idListLength <= 1)
            return;

        var idBuffer = new char[idListLength];
        if (HidNative.CM_Get_Device_ID_ListW(enumerator, idBuffer, idListLength, 0) != 0)
            return;

        var ids = new string(idBuffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        foreach (var instanceId in ids)
        {
            var guid = HidNative.HidInterfaceClass;
            if (HidNative.CM_Get_Device_Interface_List_SizeW(out var listLength, ref guid, instanceId, 0) != 0 ||
                listLength <= 1)
                continue;

            var buffer = new char[listLength];
            if (HidNative.CM_Get_Device_Interface_ListW(ref guid, instanceId, buffer, listLength, 0) != 0)
                continue;

            foreach (var path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
                paths.Add(path);
        }
    }

    private static string? GetDevicePath(IntPtr set, ref HidNative.SpDeviceInterfaceData did)
    {
        HidNative.SetupDiGetDeviceInterfaceDetail(
            set, ref did, IntPtr.Zero, 0, out var required, IntPtr.Zero);

        if (required == 0)
            return null;

        var buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 4 bytes on x86, 8 on x64
            Marshal.WriteInt32(buffer, 0, IntPtr.Size == 8 ? 8 : 4);

            if (!HidNative.SetupDiGetDeviceInterfaceDetail(
                    set, ref did, buffer, required, out _, IntPtr.Zero))
                return null;

            return Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>One usage range of a collection, as reported by HIDP_GET_*_CAPS.</summary>
    public sealed record HidUsageRange(
        string ReportType, byte ReportId, ushort UsagePage, ushort UsageMin, ushort UsageMax)
    {
        public bool IsRange => UsageMax != UsageMin;

        public override string ToString() =>
            $"{ReportType,-7} id={ReportId:X2} page={UsagePage:X4} "
            + $"{(IsRange ? $"{UsageMin:X4}..{UsageMax:X4}" : $"{UsageMin:X4}")}";
    }

    /// <summary>
    /// Reads the usages a collection declares, without needing the raw report descriptor.
    /// </summary>
    /// <remarks>
    /// HIDP_BUTTON_CAPS and HIDP_VALUE_CAPS share the same 72-byte header:
    /// UsagePage(0), ReportID(2), ..., IsRange(12), Reserved[10], then a union at 56 whose first
    /// two USHORTs are UsageMin/UsageMax (range) or Usage (not range). This is enough to list what
    /// a collection can send, which is how the G19's auxiliary keys are identified.
    /// </remarks>
    public static IReadOnlyList<HidUsageRange> ReadUsages(string path)
    {
        var result = new List<HidUsageRange>();
        var handle = OpenHandle(path, HidNative.GenericRead, HidNative.FileShareRead | HidNative.FileShareWrite);

        if (handle == IntPtr.Zero)
            handle = OpenHandle(path, 0, HidNative.FileShareRead | HidNative.FileShareWrite);

        if (handle == IntPtr.Zero)
            return result;

        try
        {
            if (!HidNative.HidD_GetPreparsedData(handle, out var preparsed))
                return result;

            try
            {
                for (var type = 0; type <= 2; type++)
                {
                    var name = type switch { 0 => "Input", 1 => "Output", _ => "Feature" };
                    CollectPreparsed(result, preparsed, type, name, buttons: true);
                    CollectPreparsed(result, preparsed, type, name, buttons: false);
                }
            }
            finally
            {
                HidNative.HidD_FreePreparsedData(preparsed);
            }
        }
        finally
        {
            HidNative.CloseHandle(handle);
        }

        return result;

        static void CollectPreparsed(
            List<HidUsageRange> output, IntPtr preparsed, int reportType, string name, bool buttons)
        {
            var capacity = (ushort)128;
            var size = HidNative.HidpCapStructSize * capacity;
            var buffer = Marshal.AllocHGlobal(size);

            try
            {
                var length = capacity;
                var status = buttons
                    ? HidNative.HidP_GetButtonCaps(reportType, buffer, ref length, preparsed)
                    : HidNative.HidP_GetValueCaps(reportType, buffer, ref length, preparsed);

                if (status != HidNative.HidpStatusSuccess)
                    return;

                for (var i = 0; i < length; i++)
                {
                    var at = i * HidNative.HidpCapStructSize;
                    var page = (ushort)Marshal.ReadInt16(buffer, at);
                    var reportId = Marshal.ReadByte(buffer, at + 2);
                    var usageMin = (ushort)Marshal.ReadInt16(buffer, at + 56);
                    var usageMax = (ushort)Marshal.ReadInt16(buffer, at + 58);

                    output.Add(new HidUsageRange(name, reportId, page, usageMin, usageMax));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static HidDeviceInfo Minimal(string path)
    {
        var (vid, pid) = ParsePathIds(path);
        return new HidDeviceInfo
        {
            DevicePath = path,
            VendorId = vid,
            ProductId = pid,
        };
    }

    private static HidDeviceInfo? ReadDetails(string path)
    {
        var (pathVid, pathPid) = ParsePathIds(path);
        var handle = OpenHandle(path, HidNative.GenericRead, HidNative.FileShareRead | HidNative.FileShareWrite);
        if (handle == IntPtr.Zero)
            handle = OpenHandle(path, 0, HidNative.FileShareRead | HidNative.FileShareWrite);
        if (handle == IntPtr.Zero)
            return Minimal(path);

        try
        {
            var attributes = new HidNative.HidAttributes
            {
                Size = (uint)Marshal.SizeOf<HidNative.HidAttributes>(),
            };

            var vid = pathVid;
            var pid = pathPid;
            ushort version = 0;

            if (HidNative.HidD_GetAttributes(handle, ref attributes) && attributes.VendorId != 0)
            {
                vid = attributes.VendorId;
                pid = attributes.ProductId;
                version = attributes.VersionNumber;
            }

            if (!HidNative.HidD_GetPreparsedData(handle, out var preparsed))
            {
                return new HidDeviceInfo
                {
                    DevicePath = path,
                    VendorId = vid,
                    ProductId = pid,
                    VersionNumber = version,
                    IsAccessible = true,
                };
            }

            try
            {
                var caps = HidNative.HidpCaps.Create();
                if (HidNative.HidP_GetCaps(preparsed, ref caps) != HidNative.HidpStatusSuccess)
                    caps = HidNative.HidpCaps.Create();

                return new HidDeviceInfo
                {
                    DevicePath = path,
                    VendorId = vid,
                    ProductId = pid,
                    VersionNumber = version,
                    Manufacturer = ReadString(handle, HidNative.HidD_GetManufacturerString),
                    Product = ReadString(handle, HidNative.HidD_GetProductString),
                    SerialNumber = ReadString(handle, HidNative.HidD_GetSerialNumberString),
                    UsagePage = caps.UsagePage,
                    Usage = caps.Usage,
                    InputReportByteLength = caps.InputReportByteLength,
                    OutputReportByteLength = caps.OutputReportByteLength,
                    FeatureReportByteLength = caps.FeatureReportByteLength,
                    InputReportIds = ReadReportIds(preparsed, input: true),
                    FeatureReportIds = ReadReportIds(preparsed, input: false),
                    IsAccessible = true,
                };
            }
            finally
            {
                HidNative.HidD_FreePreparsedData(preparsed);
            }
        }
        finally
        {
            HidNative.CloseHandle(handle);
        }
    }

    /// <summary>Collects the distinct report IDs of all input (or feature) caps.</summary>
    private static IReadOnlyList<byte> ReadReportIds(IntPtr preparsed, bool input)
    {
        const int hidpInput = 0;
        const int hidpFeature = 1;
        var reportType = input ? hidpInput : hidpFeature;
        var ids = new SortedSet<byte>();

        Collect(ids, preparsed, reportType, buttons: true);
        Collect(ids, preparsed, reportType, buttons: false);

        return ids.ToArray();

        static void Collect(SortedSet<byte> ids, IntPtr preparsed, int reportType, bool buttons)
        {
            var capacity = (ushort)64;
            var size = HidNative.HidpCapStructSize * capacity;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var length = capacity;
                var status = buttons
                    ? HidNative.HidP_GetButtonCaps(reportType, buffer, ref length, preparsed)
                    : HidNative.HidP_GetValueCaps(reportType, buffer, ref length, preparsed);

                if (status != HidNative.HidpStatusSuccess)
                    return;

                for (var i = 0; i < length; i++)
                {
                    var reportId = Marshal.ReadByte(buffer, i * HidNative.HidpCapStructSize + 2);
                    if (reportId != 0)
                        ids.Add(reportId);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static string? ReadString(IntPtr handle, Func<IntPtr, byte[], uint, bool> reader)
    {
        var buffer = new byte[512];
        if (!reader(handle, buffer, (uint)buffer.Length))
            return null;

        var text = Encoding.Unicode.GetString(buffer);
        var nul = text.IndexOf('\0');
        return nul >= 0 ? text[..nul] : text;
    }

    private static (ushort vid, ushort pid) ParsePathIds(string path)
    {
        var v = Regex.Match(path, @"vid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
        var p = Regex.Match(path, @"pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);

        var vid = v.Success ? Convert.ToUInt16(v.Groups[1].Value, 16) : (ushort)0;
        var pid = p.Success ? Convert.ToUInt16(p.Groups[1].Value, 16) : (ushort)0;
        return (vid, pid);
    }

    internal static IntPtr OpenHandle(string path, uint access, uint share)
    {
        var handle = HidNative.CreateFileW(
            path, access, share, IntPtr.Zero, HidNative.OpenExisting, HidNative.FileFlagOverlapped, IntPtr.Zero);

        return handle == new IntPtr(-1) ? IntPtr.Zero : handle;
    }
}
