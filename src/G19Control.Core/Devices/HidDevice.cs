using G19Control.Localization;
using System.Runtime.InteropServices;
using G19Control.Core.Interop;

namespace G19Control.Core.Devices;

/// <summary>
/// An open HID collection with a background reader thread (overlapped I/O).
/// Multiple handles per collection are allowed by the HID class driver, so this
/// does not steal reports from LGS or from the Windows input stack.
/// </summary>
public sealed class HidDevice : IDisposable
{
    private readonly IntPtr _handle;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _reader;
    private volatile bool _disposed;

    public HidDeviceInfo Info { get; }

    public bool IsOpen => !_disposed && _handle != IntPtr.Zero;

    /// <summary>
    /// Raised on the reader thread when the collection disappears (unplugged, sleep, driver
    /// restart) instead of being closed on purpose. The receiver must dispose and reopen.
    /// </summary>
    public event Action<HidDevice>? Lost;

    private HidDevice(HidDeviceInfo info, IntPtr handle)
    {
        Info = info;
        _handle = handle;
    }

    /// <summary>Opens a collection. Read access is always requested; write access is optional.</summary>
    public static HidDevice Open(HidDeviceInfo info, bool writeAccess = false, bool throwOnFailure = true)
    {
        var access = HidNative.GenericRead | (writeAccess ? HidNative.GenericWrite : 0);
        var handle = HidEnumerator.OpenHandle(
            info.DevicePath, access, HidNative.FileShareRead | HidNative.FileShareWrite);

        if (handle == IntPtr.Zero && throwOnFailure)
        {
            var error = Marshal.GetLastWin32Error();
            throw new IOException($"Cannot open {info.ShortId} (Win32 error {error})", error);
        }

        return new HidDevice(info, handle);
    }

    public static bool TryOpen(HidDeviceInfo info, out HidDevice? device, bool writeAccess = false)
    {
        device = Open(info, writeAccess, throwOnFailure: false);
        if (device.IsOpen)
            return true;

        device.Dispose();
        device = null;
        return false;
    }

    /// <summary>Starts the blocking reader loop on a dedicated background thread.</summary>
    public void StartReading(Action<HidReport> onReport)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_reader is not null)
            throw new InvalidOperationException(Translator.T("Reader already started."));

        var length = Math.Max(Info.InputReportByteLength, 1);
        _reader = new Thread(() => ReadLoop(onReport, length))
        {
            IsBackground = true,
            Name = $"hid-reader-{Info.ShortId}",
            Priority = ThreadPriority.BelowNormal,
        };
        _reader.Start();
    }

    /// <summary>Reads the current value of an input report without consuming the queue.</summary>
    public byte[]? GetInputReport(byte reportId)
    {
        var buffer = new byte[Math.Max(Info.InputReportByteLength, 1)];
        if (Info.UsesReportIds || reportId != 0)
            buffer[0] = reportId;

        return HidNative.HidD_GetInputReport(_handle, buffer, (uint)buffer.Length) ? buffer : null;
    }

    public byte[]? GetFeature(byte reportId)
    {
        var length = Math.Max(Info.FeatureReportByteLength, 1);
        var buffer = new byte[length];
        buffer[0] = reportId;
        return HidNative.HidD_GetFeature(_handle, buffer, (uint)length) ? buffer : null;
    }

    public bool SetFeature(byte[] report)
    {
        var length = Math.Max(Info.FeatureReportByteLength, report.Length);
        var buffer = new byte[length];
        report.CopyTo(buffer, 0);
        return HidNative.HidD_SetFeature(_handle, buffer, (uint)length);
    }

    private void ReadLoop(Action<HidReport> onReport, int length)
    {
        var buffer = new byte[length];
        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        var readyEvent = HidNative.CreateEventW(IntPtr.Zero, true, false, null);
        var overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());

        try
        {
            unsafe
            {
                var nativeOverlapped = (NativeOverlapped*)overlapped;

                while (!_cts.IsCancellationRequested)
                {
                    HidNative.ResetEvent(readyEvent);

                    // Windows requires a zeroed OVERLAPPED for every operation. Reusing the
                    // completed structure left stale Internal/InternalHigh values behind and the
                    // reader could stall after a report, so no further G-keys arrived.
                    *nativeOverlapped = default;
                    nativeOverlapped->EventHandle = readyEvent;

                    if (HidNative.ReadFile(_handle, pinned.AddrOfPinnedObject(), (uint)length, out var read, overlapped))
                    {
                        if (read > 0)
                            Emit(buffer, read, onReport);
                        continue;
                    }

                    var error = Marshal.GetLastWin32Error();
                    if (error != HidNative.ErrorIoPending)
                    {
                        if (error is 1167 or 1 or 6) // ERROR_DEVICE_NOT_CONNECTED / INVALID_FUNCTION / INVALID_HANDLE
                            break;

                        Thread.Sleep(25);
                        continue;
                    }

                    var wait = HidNative.WaitForSingleObject(readyEvent, 250);
                    if (wait == HidNative.WaitObject0)
                    {
                        if (HidNative.GetOverlappedResult(_handle, overlapped, out read, wait: false))
                        {
                            if (read > 0)
                                Emit(buffer, read, onReport);
                            continue;
                        }

                        var completionError = Marshal.GetLastWin32Error();
                        if (completionError is HidNative.ErrorOperationAborted or 1167)
                            break;

                        Thread.Sleep(25);
                    }
                    else if (wait == HidNative.WaitTimeout)
                    {
                        // A report can land exactly at the timeout; do not drop it.
                        HidNative.CancelIoEx(_handle, overlapped);
                        if (HidNative.GetOverlappedResult(_handle, overlapped, out read, wait: true) && read > 0)
                            Emit(buffer, read, onReport);
                    }
                    else
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(overlapped);
            if (readyEvent != IntPtr.Zero)
                HidNative.CloseHandle(readyEvent);
            pinned.Free();

            // Cancellation is the normal shutdown; anything else means the device went away and
            // the owner has to reopen it (auto-reconnect after standby or a replug).
            if (!_cts.IsCancellationRequested && !_disposed)
                Lost?.Invoke(this);
        }
    }

    private void Emit(byte[] buffer, uint count, Action<HidReport> onReport)
    {
        var length = (int)Math.Min(count, (uint)buffer.Length);
        byte reportId = 0;
        int offset = 0;

        if (Info.UsesReportIds)
        {
            reportId = buffer[0];
            offset = 1;
        }

        var data = new byte[length - offset];
        Array.Copy(buffer, offset, data, 0, data.Length);

        onReport(new HidReport(DateTimeOffset.Now, Info.ShortId, reportId, data, length));
    }

    public void StopReading()
    {
        _cts.Cancel();
        HidNative.CancelIoEx(_handle, IntPtr.Zero);
        _reader?.Join(1500);
        _reader = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            StopReading();
        }
        catch
        {
            // shutdown races are irrelevant here
        }

        _cts.Dispose();
        if (_handle != IntPtr.Zero)
            HidNative.CloseHandle(_handle);
    }
}
