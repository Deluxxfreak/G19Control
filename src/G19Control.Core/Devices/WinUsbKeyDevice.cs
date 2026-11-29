using G19Control.Localization;
using System.Runtime.InteropServices;
using G19Control.Core.Keys;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace G19Control.Core.Devices;

/// <summary>
/// G-/M-key source for the WinUSB-bound macro interface (C229 MI_01). Once that
/// interface uses WinUSB the HID vendor collection disappears, so report 0x02 has
/// to be read from interrupt-IN endpoint 0x83 directly.
/// </summary>
public sealed class WinUsbKeyDevice : IDisposable
{
    // Device interface class published by the installed WinUSB binding for MI_01.
    private const string InterfaceClassGuid = "{78de6852-c537-4a71-aadc-3bbd23cf0fd9}";
    private const byte KeyEndpoint = 0x83;
    private const uint UsbdPipeTypeInterrupt = 3;

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;

    private readonly SafeFileHandle _file;
    private readonly IntPtr _usb;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _reader;
    private volatile bool _disposed;

    public bool IsOpen => !_disposed && !_file.IsInvalid && _usb != IntPtr.Zero;

    /// <summary>Last read error, for diagnostics after <see cref="Lost"/>.</summary>
    public string? LastError { get; private set; }

    /// <summary>Decoded G-/M-key transitions from report 0x02.</summary>
    public event Action<G19KeyEvent>? KeyChanged;

    /// <summary>Raised when the device disappears or a read fails while running.</summary>
    public event Action? Lost;

    private WinUsbKeyDevice(SafeFileHandle file, IntPtr usb)
    {
        _file = file;
        _usb = usb;
    }

    public static WinUsbKeyDevice? TryOpen(out string? error)
    {
        error = null;

        var path = FindDevicePath();
        if (path is null)
        {
            error = Translator.T("Kein WinUSB-Interface fuer C229 MI_01 gefunden.");
            return null;
        }

        var file = NativeMethods.CreateFileW(
            path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero,
            OpenExisting, FileFlagOverlapped, IntPtr.Zero);

        if (file.IsInvalid)
        {
            error = Translator.TFormat($"WinUSB-Interface nicht oeffenbar (Win32 {Marshal.GetLastWin32Error()}).");
            file.Dispose();
            return null;
        }

        if (!NativeMethods.WinUsb_Initialize(file, out var usb))
        {
            error = Translator.TFormat($"WinUsb_Initialize fehlgeschlagen (Win32 {Marshal.GetLastWin32Error()}).");
            file.Dispose();
            return null;
        }

        if (!HasKeyPipe(usb))
        {
            error = Translator.T("Interrupt-IN 0x83 fehlt am WinUSB-Interface.");
            NativeMethods.WinUsb_Free(usb);
            file.Dispose();
            return null;
        }

        return new WinUsbKeyDevice(file, usb);
    }

    /// <summary>Starts the blocking reader loop on a dedicated background thread.</summary>
    public void StartReading()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_reader is not null)
            throw new InvalidOperationException(Translator.T("Reader already started."));

        _reader = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "winusb-key-reader",
            Priority = ThreadPriority.BelowNormal,
        };
        _reader.Start();
    }

    private void ReadLoop()
    {
        var buffer = new byte[32];
        var pending = new List<byte>();
        var decoder = new G19KeyDecoder();

        try
        {
            while (!_cts.IsCancellationRequested)
            {
                uint read = 0;
                if (!NativeMethods.WinUsb_ReadPipe(_usb, KeyEndpoint, buffer, (uint)buffer.Length, out read, IntPtr.Zero))
                {
                    var win32Error = Marshal.GetLastWin32Error();
                    if (!_cts.IsCancellationRequested)
                    {
                        LastError = Translator.TFormat($"WinUSB 0x83 Read fehlgeschlagen (Win32 {win32Error}).");
                        Lost?.Invoke();
                    }
                    return;
                }

                if (read == 0)
                {
                    Thread.Sleep(5);
                    continue;
                }

                var timestamp = DateTimeOffset.Now;
                WinUsbKeyProtocol.Process(buffer.AsSpan(0, (int)read), pending, payload =>
                {
                    foreach (var keyEvent in decoder.Decode(payload, timestamp))
                        KeyChanged?.Invoke(keyEvent);
                });
            }
        }
        catch (ObjectDisposedException)
        {
            // Expected on dispose while a read is in flight.
        }
        catch (Exception)
        {
            if (!_cts.IsCancellationRequested)
                Lost?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cts.Cancel();

        try
        {
            NativeMethods.WinUsb_AbortPipe(_usb, KeyEndpoint);
        }
        catch (Exception)
        {
            // The device may already be gone.
        }

        _reader?.Join(TimeSpan.FromSeconds(2));
        NativeMethods.WinUsb_Free(_usb);
        _file.Dispose();
    }

    private static bool HasKeyPipe(IntPtr usb)
    {
        if (!NativeMethods.WinUsb_QueryInterfaceSettings(usb, 0, out var settings))
            return false;

        for (byte index = 0; index < settings.NumEndpoints; index++)
        {
            if (!NativeMethods.WinUsb_QueryPipe(usb, 0, index, out var pipe))
                continue;

            if (pipe.PipeId == KeyEndpoint && pipe.PipeType == UsbdPipeTypeInterrupt)
                return true;
        }

        return false;
    }

    private static string? FindDevicePath()
    {
        using var root = Registry.LocalMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Control\DeviceClasses\{InterfaceClassGuid}");

        foreach (var name in root?.GetSubKeyNames() ?? [])
        {
            if (name.StartsWith("##?#", StringComparison.OrdinalIgnoreCase) &&
                name.Contains("USB#VID_046D&PID_C229&MI_01#", StringComparison.OrdinalIgnoreCase))
                return @"\\?\" + name[4..];
        }

        return null;
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern SafeFileHandle CreateFileW(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("winusb.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WinUsb_Initialize(SafeFileHandle fileHandle, out IntPtr interfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WinUsb_Free(IntPtr interfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WinUsb_QueryInterfaceSettings(
            IntPtr interfaceHandle,
            byte alternateInterfaceNumber,
            out UsbInterfaceDescriptor descriptor);

        [DllImport("winusb.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WinUsb_QueryPipe(
            IntPtr interfaceHandle,
            byte alternateInterfaceNumber,
            byte pipeIndex,
            out UsbPipeInformation pipeInformation);

        [DllImport("winusb.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WinUsb_ReadPipe(
            IntPtr interfaceHandle,
            byte pipeId,
            byte[] buffer,
            uint bufferLength,
            out uint lengthTransferred,
            IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WinUsb_AbortPipe(IntPtr interfaceHandle, byte pipeId);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UsbInterfaceDescriptor
    {
        public byte Length;
        public byte DescriptorType;
        public byte InterfaceNumber;
        public byte AlternateSetting;
        public byte NumEndpoints;
        public byte InterfaceClass;
        public byte InterfaceSubClass;
        public byte InterfaceProtocol;
        public byte InterfaceIndex;
    }

    // WINUSB_PIPE_INFORMATION uses default Win32 packing: PipeType(4), PipeId(1),
    // padding(1), MaximumPacketSize(2), Interval(1), padding(3).
    [StructLayout(LayoutKind.Sequential)]
    private struct UsbPipeInformation
    {
        public uint PipeType;
        public byte PipeId;
        public ushort MaximumPacketSize;
        public byte Interval;
    }
}
