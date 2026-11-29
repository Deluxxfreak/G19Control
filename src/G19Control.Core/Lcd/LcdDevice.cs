using G19Control.Localization;
using System.Runtime.InteropServices;
using G19Control.Core.Devices;
using G19Control.Core.Interop;

namespace G19Control.Core.Lcd;

/// <summary>Identity reported by the LCD node (IOCTL 0x220000).</summary>
public readonly record struct LcdInfo(ushort VendorId, ushort ProductId, ushort DeviceVersion)
{
    public override string ToString() => $"vid={VendorId:X4} pid={ProductId:X4} ver={DeviceVersion:X4}";
}

/// <summary>
/// Fallback pixel and brightness transport for the G19 LCD through the Logitech-signed
/// <c>LGPBTDD</c> driver. libusbK is the standard path; this writer is used only when no
/// usable libusbK display is available.
/// </summary>
/// <remarks>
/// <para>
/// The driver exposes two different paths on the same interface:
/// </para>
/// <list type="bullet">
/// <item><see cref="SetBrightness"/> uses <c>DeviceIoControl(0x220014)</c>, which the driver
/// turns into a vendor control request on interface 0.</item>
/// <item><see cref="SendFrame"/> uses <c>WriteFile</c>: the driver's IRP_MJ_WRITE handler builds
/// a bulk URB (<c>URB_FUNCTION_BULK_OR_INTERRUPT_TRANSFER</c>) and submits it to the LCD pipe.
/// </item>
/// </list>
/// <para>
/// The frame handle is opened with <c>FILE_FLAG_OVERLAPPED</c> on purpose. On a synchronous
/// handle the driver takes roughly 90-150 ms per 154112-byte frame (~7-11 fps), on the
/// asynchronous path the same frame completes in about 13 ms (~77 fps, measured 2026-10-28).
/// Control transfers still use a separate synchronous handle because
/// <c>DeviceIoControl</c> would need its own OVERLAPPED otherwise.
/// </para>
/// </remarks>
public sealed class LcdDevice : ILcdDevice
{
    private const uint IoctlGetDeviceInfo = 0x00220000;
    private const uint IoctlWrite = 0x00220014;
    private const uint IoctlRead = 0x00220010;

    private const int ErrorIoPending = 997;
    private const uint WriteTimeoutMilliseconds = 2000;

    private static readonly IntPtr InvalidHandle = new(-1);

    private readonly object _writeGate = new();

    private IntPtr _controlHandle;
    private IntPtr _frameHandle;
    private IntPtr _writeEvent;
    private IntPtr _overlapped;
    private bool _disposed;

    private LcdDevice(string interfacePath, IntPtr controlHandle, IntPtr frameHandle)
    {
        InterfacePath = interfacePath;
        _controlHandle = controlHandle;
        _frameHandle = frameHandle;

        _writeEvent = HidNative.CreateEventW(IntPtr.Zero, true, false, null);
        _overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<HidNative.NativeOverlapped>());
        Marshal.StructureToPtr(
            new HidNative.NativeOverlapped { EventHandle = _writeEvent },
            _overlapped,
            false);

        Info = ReadInfo();
    }

    public string InterfacePath { get; }

    public LcdInfo Info { get; }

    public bool IsOpen => !_disposed && _controlHandle != IntPtr.Zero && _controlHandle != InvalidHandle;

    /// <summary>True when a G19 LCD interface node is present (driver installed and device attached).</summary>
    public static bool IsPresent => DeviceInterfaces.Enumerate(DeviceIds.LcdInterfaceClass).Count > 0;

    public static LcdDevice Open()
    {
        var paths = DeviceInterfaces.Enumerate(DeviceIds.LcdInterfaceClass);
        if (paths.Count == 0)
            throw new IOException("G19 LCD interface not found. Is the keyboard attached? "
                + Translator.T("LGPBTDD is only a fallback; libusbK is the standard transport."));

        var controlHandle = CreateHandle(paths[0], 0);
        if (controlHandle == InvalidHandle || controlHandle == IntPtr.Zero)
            throw OpenError("control");

        var frameHandle = CreateHandle(paths[0], HidNative.FileFlagOverlapped);
        if (frameHandle == InvalidHandle || frameHandle == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            HidNative.CloseHandle(controlHandle);
            throw new IOException($"Cannot open the LCD frame handle (Win32 error {error}).", error);
        }

        return new LcdDevice(paths[0], controlHandle, frameHandle);
    }

    public static bool TryOpen(out LcdDevice? device)
    {
        try
        {
            device = Open();
            return true;
        }
        catch (IOException)
        {
            device = null;
            return false;
        }
    }

    /// <summary>Sends a complete 154112 byte frame (header + pixels) as one bulk transfer.</summary>
    public void SendFrame(LcdFrame frame) => SendFrame(frame.Buffer);

    /// <summary>
    /// Sends a complete 154112 byte frame as one asynchronous bulk transfer and waits for its
    /// completion. The buffer is pinned only while the transfer is running.
    /// </summary>
    public void SendFrame(byte[] frame)
    {
        if (frame.Length != LcdFrame.FrameByteCount)
        {
            throw new ArgumentException(
                $"LCD frames must be {LcdFrame.FrameByteCount} bytes, got {frame.Length}.",
                nameof(frame));
        }

        lock (_writeGate)
        {
            // Check under the same gate Dispose() uses: otherwise a concurrent Dispose could close
            // the handles and free the overlapped buffer after this check but before the transfer.
            ObjectDisposedException.ThrowIf(_disposed, this);

            var pinned = GCHandle.Alloc(frame, GCHandleType.Pinned);
            try
            {
                HidNative.ResetEvent(_writeEvent);

                if (!HidNative.WriteFile(
                        _frameHandle,
                        pinned.AddrOfPinnedObject(),
                        (uint)frame.Length,
                        out _,
                        _overlapped))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorIoPending)
                        throw new IOException($"LCD write failed (Win32 error {error}).", error);
                }

                HidNative.WaitForSingleObject(_writeEvent, WriteTimeoutMilliseconds);

                if (!HidNative.GetOverlappedResult(_frameHandle, _overlapped, out var transferred, false))
                {
                    var error = Marshal.GetLastWin32Error();
                    throw new IOException($"LCD write did not complete (Win32 error {error}).", error);
                }

                if (transferred != frame.Length)
                    throw new IOException($"LCD write was short: {transferred}/{frame.Length} bytes.");
            }
            finally
            {
                pinned.Free();
            }
        }
    }

    /// <summary>Sends a frame from a span; copies once because the buffer must stay pinned.</summary>
    public void SendFrame(ReadOnlySpan<byte> frame) => SendFrame(frame.ToArray());

    /// <summary>Sets the LCD backlight brightness, 0-100.</summary>
    public bool SetBrightness(int percent)
    {
        lock (_writeGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var value = (byte)Math.Clamp(percent, 0, 100);
            // header = bRequest(0x0A), pad, wValue LE, wIndex LE, wLength LE, then the payload byte
            var buffer = new byte[9];
            buffer[0] = 0x0A;
            buffer[6] = 0x01;
            buffer[8] = value;

            return HidNative.DeviceIoControl(
                _controlHandle, IoctlWrite, buffer, (uint)buffer.Length, null, 0, out _, IntPtr.Zero);
        }
    }

    /// <summary>Issues a raw vendor control transfer through IOCTL 0x220014 (diagnostics).</summary>
    public bool Control(ReadOnlySpan<byte> header, ReadOnlySpan<byte> payload)
    {
        if (header.Length != 8)
            throw new ArgumentException("the control header must be exactly 8 bytes", nameof(header));

        if (payload.Length > ushort.MaxValue)
            throw new ArgumentException("payload too large", nameof(payload));

        lock (_writeGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var buffer = new byte[8 + payload.Length];
            header.CopyTo(buffer);
            payload.CopyTo(buffer.AsSpan(8));

            return HidNative.DeviceIoControl(
                _controlHandle, IoctlWrite, buffer, (uint)buffer.Length, null, 0, out _, IntPtr.Zero);
        }
    }

    private static IntPtr CreateHandle(string path, uint flags) =>
        HidNative.CreateFileW(
            path,
            HidNative.GenericRead | HidNative.GenericWrite,
            HidNative.FileShareRead | HidNative.FileShareWrite,
            IntPtr.Zero,
            HidNative.OpenExisting,
            flags,
            IntPtr.Zero);

    private static IOException OpenError(string what)
    {
        var error = Marshal.GetLastWin32Error();
        return new IOException($"Cannot open the LCD {what} handle (Win32 error {error}).", error);
    }

    private LcdInfo ReadInfo()
    {
        var output = new byte[8];
        if (!HidNative.DeviceIoControl(
                _controlHandle, IoctlGetDeviceInfo, null, 0, output, (uint)output.Length, out var returned, IntPtr.Zero) ||
            returned < 6)
        {
            return default;
        }

        return new LcdInfo(
            BitConverter.ToUInt16(output, 0),
            BitConverter.ToUInt16(output, 2),
            BitConverter.ToUInt16(output, 4));
    }

    public void Dispose()
    {
        // Serialize with every write path so no transfer is in flight (and no new one can start)
        // while the handles and the overlapped buffer are released.
        lock (_writeGate)
        {
            if (_disposed)
                return;

            _disposed = true;

            if (_overlapped != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_overlapped);
                _overlapped = IntPtr.Zero;
            }

            if (_writeEvent != IntPtr.Zero)
            {
                HidNative.CloseHandle(_writeEvent);
                _writeEvent = IntPtr.Zero;
            }

            if (_frameHandle != IntPtr.Zero && _frameHandle != InvalidHandle)
                HidNative.CloseHandle(_frameHandle);

            if (_controlHandle != IntPtr.Zero && _controlHandle != InvalidHandle)
                HidNative.CloseHandle(_controlHandle);

            _frameHandle = IntPtr.Zero;
            _controlHandle = IntPtr.Zero;
        }
    }
}
