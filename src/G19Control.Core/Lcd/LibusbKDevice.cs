using System.Runtime.InteropServices;
using G19Control.Core.Interop;
using G19Control.Core.Keys;

namespace G19Control.Core.Lcd;

/// <summary>One libusbK list entry for the G19 display interface.</summary>
public readonly record struct LibusbKDeviceInfo(
    int VendorId,
    int ProductId,
    int InterfaceNumber,
    string InstanceId,
    string DeviceId,
    string DeviceInterfaceGuid,
    string Service,
    int DriverId,
    string DevicePath)
{
    public override string ToString() =>
        $"vid={VendorId:X4} pid={ProductId:X4} mi={InterfaceNumber} service={Service}";
}

/// <summary>
/// Opt-in test transport for the G19 LCD through the libusbK driver on <c>C229 MI_00</c>.
/// </summary>
/// <remarks>
/// <para>
/// This is the standard transport: automatic selection uses it whenever a libusbK display is
/// available. <see cref="LcdDevice"/> remains the fallback, and the explicit
/// <see cref="LcdTransportKind.LibusbK"/> selection still forces this path. No driver binding is
/// changed here.
/// </para>
/// <para>
/// Frames use the same 154112-byte bulk OUT transfer on endpoint <c>0x02</c> as LGPBTDD.
/// Brightness uses the recovered vendor control request <c>bmRequestType 0x41</c>,
/// <c>bRequest 0x0A</c>, <c>wLength 1</c>; verified on hardware on 2026-11-19.
/// </para>
/// </remarks>
public sealed class LibusbKDevice : ILcdDevice
{
    private const int G19VendorId = 0x046D;
    private const int G19ProductId = 0xC229;
    private const byte LcdInterfaceNumber = 0;
    private const byte LcdBulkEndpoint = 0x02;
    private const byte LcdInterruptInEndpoint = 0x81;
    private const byte VendorInterfaceOut = 0x41;
    private const byte BrightnessRequest = 0x0A;

    private readonly object _writeGate = new();
    private readonly object _navGate = new();
    private readonly LibusbKDeviceInfo _deviceInfo;
    private IntPtr _listHandle;
    private IntPtr _handle;
    private CancellationTokenSource? _navCts;
    private Task? _navTask;
    private bool _disposed;

    private LibusbKDevice(IntPtr listHandle, IntPtr handle, LibusbKDeviceInfo deviceInfo)
    {
        _listHandle = listHandle;
        _handle = handle;
        _deviceInfo = deviceInfo;
    }

    public LcdInfo Info => new((ushort)_deviceInfo.VendorId, (ushort)_deviceInfo.ProductId, 0);

    public string InterfacePath => _deviceInfo.DevicePath;

    public bool IsOpen => !_disposed && _handle != IntPtr.Zero;

    /// <summary>Raised on the reader thread when the interrupt endpoint stops delivering reports.</summary>
    public event Action? Lost;

    /// <summary>True when a libusbK-bound G19 display interface is currently in the device list.</summary>
    public static bool IsPresent
    {
        get
        {
            try
            {
                return Enumerate().Count > 0;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }
    }

    /// <summary>Enumerates libusbK devices without opening or claiming an interface.</summary>
    public static IReadOnlyList<LibusbKDeviceInfo> Enumerate()
    {
        var list = CreateList();
        try
        {
            return ReadDevices(list);
        }
        finally
        {
            LibusbKNative.LstKFree(list);
        }
    }

    /// <summary>Opens and claims the libusbK-bound <c>C229 MI_00</c> interface.</summary>
    public static LibusbKDevice Open()
    {
        LibusbKNative.EnsureLoaded();
        var list = CreateList();

        try
        {
            LibusbKNative.LstKMoveReset(list);

            IntPtr deviceInfoPointer = IntPtr.Zero;
            LibusbKDeviceInfo? selected = null;

            while (LibusbKNative.LstKMoveNext(list, out var pointer) && pointer != IntPtr.Zero)
            {
                var raw = Marshal.PtrToStructure<LibusbKNative.KlstDeviceInfo>(pointer);
                if (raw.Vid != G19VendorId || raw.Pid != G19ProductId || raw.Mi != LcdInterfaceNumber)
                    continue;

                selected = new LibusbKDeviceInfo(
                    raw.Vid,
                    raw.Pid,
                    raw.Mi,
                    Trim(raw.InstanceId),
                    Trim(raw.DeviceId),
                    Trim(raw.DeviceInterfaceGuid),
                    Trim(raw.Service),
                    raw.DriverId,
                    Trim(raw.DevicePath));
                deviceInfoPointer = pointer;
                break;
            }

            if (selected is null)
            {
                throw new IOException(
                    "No libusbK-bound G19 display interface (VID_046D/PID_C229/MI_00) was found.");
            }

            if (!LibusbKNative.UsbKInit(out var handle, deviceInfoPointer))
            {
                var error = Marshal.GetLastWin32Error();
                throw new IOException($"UsbK_Init failed (Win32 error {error}).", error);
            }

            try
            {
                if (!LibusbKNative.UsbKClaimInterface(handle, LcdInterfaceNumber, false))
                {
                    var error = Marshal.GetLastWin32Error();
                    throw new IOException(
                        $"UsbK_ClaimInterface(0) failed (Win32 error {error}).", error);
                }
            }
            catch
            {
                LibusbKNative.UsbKFree(handle);
                throw;
            }

            return new LibusbKDevice(list, handle, selected.Value);
        }
        catch
        {
            LibusbKNative.LstKFree(list);
            throw;
        }
    }

    /// <summary>Sends a complete frame through the bulk OUT endpoint.</summary>
    public void SendFrame(LcdFrame frame) => SendFrame(frame.Buffer);

    /// <summary>Sends a complete frame through the bulk OUT endpoint.</summary>
    public void SendFrame(byte[] frame) => SendFrame((ReadOnlySpan<byte>)frame);

    /// <summary>
    /// Sends a complete 154112-byte frame synchronously through endpoint <c>0x02</c>.
    /// The caller's buffer stays pinned only for the duration of the transfer.
    /// </summary>
    public void SendFrame(ReadOnlySpan<byte> frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (frame.Length != LcdFrame.FrameByteCount)
        {
            throw new ArgumentException(
                $"LCD frames must be {LcdFrame.FrameByteCount} bytes, got {frame.Length}.",
                nameof(frame));
        }

        var buffer = frame.ToArray();
        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            lock (_writeGate)
            {
                if (!LibusbKNative.UsbKWritePipe(
                        _handle,
                        LcdBulkEndpoint,
                        pinned.AddrOfPinnedObject(),
                        (uint)buffer.Length,
                        out var transferred,
                        IntPtr.Zero))
                {
                    var error = Marshal.GetLastWin32Error();
                    throw new IOException($"libusbK bulk write failed (Win32 error {error}).", error);
                }

                if (transferred != buffer.Length)
                {
                    throw new IOException(
                        $"libusbK bulk write was short: {transferred}/{buffer.Length} bytes.");
                }
            }
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>
    /// Reads one interrupt-IN packet from the LCD navigation endpoint (<c>0x81</c>) using the
    /// already claimed interface handle. The call blocks until a packet arrives; the returned
    /// value is the number of bytes actually transferred into <paramref name="buffer"/>.
    /// </summary>
    public int ReadInterrupt(byte[] buffer) => ReadInterrupt(LcdInterruptInEndpoint, buffer);

    /// <summary>Reads one interrupt-IN packet from the given pipe on the claimed interface.</summary>
    public int ReadInterrupt(byte pipeId, byte[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            if (!LibusbKNative.UsbKReadPipe(
                    _handle,
                    pipeId,
                    pinned.AddrOfPinnedObject(),
                    (uint)buffer.Length,
                    out var transferred,
                    IntPtr.Zero))
            {
                var error = Marshal.GetLastWin32Error();
                throw new IOException($"libusbK interrupt read failed (Win32 error {error}).", error);
            }

            return (int)transferred;
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>
    /// Starts a background reader for the seven LCD navigation keys. The reports arrive on
    /// endpoint <c>0x81</c> of the same claimed interface that carries the frame writes, so no
    /// additional driver binding or handle is needed.
    /// </summary>
    public void StartNavKeyMonitor(Action<G19KeyEvent> onKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(onKey);

        lock (_navGate)
        {
            if (_navTask is not null)
                return;

            _navCts = new CancellationTokenSource();
            var token = _navCts.Token;
            _navTask = Task.Run(() => NavKeyLoop(onKey, token), CancellationToken.None);
        }
    }

    /// <summary>Stops the navigation reader and releases any blocked interrupt read.</summary>
    public void StopNavKeyMonitor()
    {
        CancellationTokenSource? cts;
        Task? task;
        lock (_navGate)
        {
            cts = _navCts;
            task = _navTask;
            _navCts = null;
            _navTask = null;
        }

        if (cts is null)
            return;

        cts.Cancel();
        if (!_disposed && _handle != IntPtr.Zero)
            _ = LibusbKNative.UsbKAbortPipe(_handle, LcdInterruptInEndpoint);

        try
        {
            task?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // The reader observed cancellation or a device error; both end the loop.
        }

        cts.Dispose();
    }

    private void NavKeyLoop(Action<G19KeyEvent> onKey, CancellationToken token)
    {
        var decoder = new LcdNavKeyDecoder();
        var buffer = new byte[LcdNavKeyMap.ReportLength];

        while (!token.IsCancellationRequested)
        {
            int read;
            try
            {
                read = ReadInterrupt(buffer);
            }
            catch (IOException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (IOException)
            {
                Lost?.Invoke();
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (read <= 0)
                continue;

            foreach (var keyEvent in decoder.Decode(buffer.AsSpan(0, read), DateTimeOffset.UtcNow))
                onKey(keyEvent);
        }
    }

    /// <summary>Reads a cached USB descriptor (1=device, 2=configuration) from the claimed interface.</summary>
    public byte[] GetDescriptor(byte descriptorType, byte index = 0, ushort languageId = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var buffer = new byte[512];
        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            if (!LibusbKNative.UsbKGetDescriptor(
                    _handle, descriptorType, index, languageId,
                    pinned.AddrOfPinnedObject(), (uint)buffer.Length, out var transferred))
            {
                var error = Marshal.GetLastWin32Error();
                throw new IOException(
                    $"libusbK descriptor read failed (type {descriptorType:X2}, Win32 error {error}).", error);
            }

            return buffer.AsSpan(0, (int)transferred).ToArray();
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>Sets the LCD backlight brightness through the recovered vendor request.</summary>
    public bool SetBrightness(int percent)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var value = (byte)Math.Clamp(percent, 0, 100);
        var payload = new byte[] { value };
        var setup = new LibusbKNative.UsbSetupPacket
        {
            RequestType = VendorInterfaceOut,
            Request = BrightnessRequest,
            Value = 0,
            Index = 0,
            Length = 1,
        };

        var pinned = GCHandle.Alloc(payload, GCHandleType.Pinned);
        try
        {
            return LibusbKNative.UsbKControlTransfer(
                _handle, setup, pinned.AddrOfPinnedObject(), 1, out _, IntPtr.Zero);
        }
        finally
        {
            pinned.Free();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        StopNavKeyMonitor();
        _disposed = true;

        if (_handle != IntPtr.Zero)
        {
            LibusbKNative.UsbKFree(_handle);
            _handle = IntPtr.Zero;
        }

        if (_listHandle != IntPtr.Zero)
        {
            LibusbKNative.LstKFree(_listHandle);
            _listHandle = IntPtr.Zero;
        }
    }

    private static IntPtr CreateList()
    {
        LibusbKNative.EnsureLoaded();

        if (!LibusbKNative.LstKInit(out var list, 0))
        {
            var error = Marshal.GetLastWin32Error();
            throw new IOException($"LstK_Init failed (Win32 error {error}).", error);
        }

        return list;
    }

    private static IReadOnlyList<LibusbKDeviceInfo> ReadDevices(IntPtr list)
    {
        var devices = new List<LibusbKDeviceInfo>();
        LibusbKNative.LstKMoveReset(list);

        while (LibusbKNative.LstKMoveNext(list, out var pointer) && pointer != IntPtr.Zero)
        {
            var raw = Marshal.PtrToStructure<LibusbKNative.KlstDeviceInfo>(pointer);
            devices.Add(new LibusbKDeviceInfo(
                raw.Vid,
                raw.Pid,
                raw.Mi,
                Trim(raw.InstanceId),
                Trim(raw.DeviceId),
                Trim(raw.DeviceInterfaceGuid),
                Trim(raw.Service),
                raw.DriverId,
                Trim(raw.DevicePath)));
        }

        return devices;
    }

    private static string Trim(string? value) => value?.TrimEnd('\0') ?? string.Empty;
}
