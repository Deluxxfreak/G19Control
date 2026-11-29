using System.Runtime.InteropServices;
using G19Control.Core.Interop;

namespace G19Control.Core.Devices;

/// <summary>Enumerates arbitrary device interfaces (not just HID).</summary>
public static class DeviceInterfaces
{
    public static IReadOnlyList<string> Enumerate(Guid interfaceClass, bool presentOnly = true)
    {
        var paths = new List<string>();
        var flags = HidNative.DigcfDeviceInterface | (presentOnly ? HidNative.DigcfPresent : 0u);
        var set = HidNative.SetupDiGetClassDevs(ref interfaceClass, null, IntPtr.Zero, flags);

        if (set == new IntPtr(-1))
            return paths;

        try
        {
            var did = new HidNative.SpDeviceInterfaceData
            {
                Size = (uint)Marshal.SizeOf<HidNative.SpDeviceInterfaceData>(),
            };

            for (uint index = 0;
                 HidNative.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref interfaceClass, index, ref did);
                 index++)
            {
                HidNative.SetupDiGetDeviceInterfaceDetail(
                    set, ref did, IntPtr.Zero, 0, out var required, IntPtr.Zero);

                if (required == 0)
                    continue;

                var buffer = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(buffer, 0, IntPtr.Size == 8 ? 8 : 4);
                    if (!HidNative.SetupDiGetDeviceInterfaceDetail(
                            set, ref did, buffer, required, out _, IntPtr.Zero))
                        continue;

                    var path = Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
                    if (path is not null)
                        paths.Add(path);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            HidNative.SetupDiDestroyDeviceInfoList(set);
        }

        return paths;
    }
}
