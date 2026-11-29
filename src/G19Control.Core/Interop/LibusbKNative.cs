using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Interop;

/// <summary>
/// Late-bound bindings for the <c>libusbK.dll</c> user-mode API. The DLL is loaded only when the
/// opt-in test path is selected, so an ordinary start of the app has no libusbK dependency.
/// </summary>
/// <remarks>
/// All exports use the Windows <c>WINAPI</c> (stdcall) calling convention. Handles are opaque
/// pointers. The structures below mirror <c>libusbk.h</c> 3.1 exactly; strings are fixed ANSI
/// buffers, not pointers.
/// </remarks>
internal static class LibusbKNative
{
    private const uint LoadLibrarySearchSystem32 = 0x00000800;

    private static readonly object Gate = new();
    private static IntPtr _library;
    private static string? _loadError;

    internal static LstKInitDelegate LstKInit { get; private set; } = null!;
    internal static LstKFreeDelegate LstKFree { get; private set; } = null!;
    internal static LstKMoveResetDelegate LstKMoveReset { get; private set; } = null!;
    internal static LstKMoveNextDelegate LstKMoveNext { get; private set; } = null!;
    internal static UsbKInitDelegate UsbKInit { get; private set; } = null!;
    internal static UsbKFreeDelegate UsbKFree { get; private set; } = null!;
    internal static UsbKClaimInterfaceDelegate UsbKClaimInterface { get; private set; } = null!;
    internal static UsbKWritePipeDelegate UsbKWritePipe { get; private set; } = null!;
    internal static UsbKReadPipeDelegate UsbKReadPipe { get; private set; } = null!;
    internal static UsbKAbortPipeDelegate UsbKAbortPipe { get; private set; } = null!;
    internal static UsbKControlTransferDelegate UsbKControlTransfer { get; private set; } = null!;
    internal static UsbKGetDescriptorDelegate UsbKGetDescriptor { get; private set; } = null!;

    /// <summary>Load error of the last failed <see cref="EnsureLoaded"/> attempt.</summary>
    internal static string? LoadError
    {
        get { lock (Gate) return _loadError; }
    }

    /// <summary>True when <c>libusbK.dll</c> and all required exports are available.</summary>
    internal static bool IsAvailable
    {
        get
        {
            try
            {
                EnsureLoaded();
                return true;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
        }
    }

    internal static void EnsureLoaded()
    {
        lock (Gate)
        {
            if (_library != IntPtr.Zero)
                return;

            var library = LoadLibraryExW("libusbK.dll", IntPtr.Zero, LoadLibrarySearchSystem32);
            if (library == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                _loadError = Translator.TFormat($"libusbK.dll konnte nicht geladen werden (Win32-Fehler {error}).");
                throw new DllNotFoundException(_loadError);
            }

            _library = library;

            try
            {
                LstKInit = Bind<LstKInitDelegate>("LstK_Init");
                LstKFree = Bind<LstKFreeDelegate>("LstK_Free");
                LstKMoveReset = Bind<LstKMoveResetDelegate>("LstK_MoveReset");
                LstKMoveNext = Bind<LstKMoveNextDelegate>("LstK_MoveNext");
                UsbKInit = Bind<UsbKInitDelegate>("UsbK_Init");
                UsbKFree = Bind<UsbKFreeDelegate>("UsbK_Free");
                UsbKClaimInterface = Bind<UsbKClaimInterfaceDelegate>("UsbK_ClaimInterface");
                UsbKWritePipe = Bind<UsbKWritePipeDelegate>("UsbK_WritePipe");
                UsbKReadPipe = Bind<UsbKReadPipeDelegate>("UsbK_ReadPipe");
                UsbKAbortPipe = Bind<UsbKAbortPipeDelegate>("UsbK_AbortPipe");
                UsbKControlTransfer = Bind<UsbKControlTransferDelegate>("UsbK_ControlTransfer");
                UsbKGetDescriptor = Bind<UsbKGetDescriptorDelegate>("UsbK_GetDescriptor");
            }
            catch (DllNotFoundException ex)
            {
                _loadError = ex.Message;
                _library = IntPtr.Zero;
                _ = FreeLibrary(library);
                throw;
            }

            _loadError = null;
        }
    }

    private static T Bind<T>(string name) where T : Delegate
    {
        var address = GetProcAddress(_library, name);
        if (address == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            throw new DllNotFoundException(
                Translator.TFormat($"libusbK.dll exportiert {name} nicht (Win32-Fehler {error})."));
        }

        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "LoadLibraryExW")]
    private static extern IntPtr LoadLibraryExW(string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, EntryPoint = "GetProcAddress")]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool LstKInitDelegate(out IntPtr deviceList, int flags);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool LstKFreeDelegate(IntPtr deviceList);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    internal delegate void LstKMoveResetDelegate(IntPtr deviceList);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool LstKMoveNextDelegate(IntPtr deviceList, out IntPtr deviceInfo);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKInitDelegate(out IntPtr interfaceHandle, IntPtr deviceInfo);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKFreeDelegate(IntPtr interfaceHandle);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKClaimInterfaceDelegate(
        IntPtr interfaceHandle, byte numberOrIndex, [MarshalAs(UnmanagedType.Bool)] bool isIndex);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKWritePipeDelegate(
        IntPtr interfaceHandle, byte pipeId, IntPtr buffer, uint bufferLength,
        out uint lengthTransferred, IntPtr overlapped);

    /// <summary>Mirror of <c>UsbK_ReadPipe</c>; identical layout to the write counterpart.</summary>
    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKReadPipeDelegate(
        IntPtr interfaceHandle, byte pipeId, IntPtr buffer, uint bufferLength,
        out uint lengthTransferred, IntPtr overlapped);

    /// <summary>Mirror of <c>UsbK_AbortPipe</c>, used to release a blocked interrupt read.</summary>
    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKAbortPipeDelegate(IntPtr interfaceHandle, byte pipeId);

    /// <summary>Mirror of <c>UsbK_GetDescriptor</c> for cached device/config descriptor reads.</summary>
    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKGetDescriptorDelegate(
        IntPtr interfaceHandle, byte descriptorType, byte index, ushort languageId,
        IntPtr buffer, uint bufferLength, out uint lengthTransferred);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool UsbKControlTransferDelegate(
        IntPtr interfaceHandle, UsbSetupPacket setupPacket, IntPtr buffer, uint bufferLength,
        out uint lengthTransferred, IntPtr overlapped);

    /// <summary>Mirror of <c>WINUSB_SETUP_PACKET</c> / <c>KUSB_SETUP_PACKET</c> (8 bytes).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct UsbSetupPacket
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    /// <summary>
    /// Mirror of <c>KLST_DEVINFO</c>. Every string is a 256-byte ANSI buffer inside the
    /// structure, so the total size is 2596 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
    internal struct KlstDeviceInfo
    {
        public int Vid;
        public int Pid;
        public int Mi;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string InstanceId;

        public int DriverId;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DeviceInterfaceGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DeviceId;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string ClassGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Mfg;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DeviceDesc;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Service;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string SymbolicLink;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DevicePath;

        public int LUsb0FilterIndex;
        public int Connected;
        public int SyncFlags;
        public int BusNumber;
        public int DeviceAddress;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string SerialNumber;
    }
}
