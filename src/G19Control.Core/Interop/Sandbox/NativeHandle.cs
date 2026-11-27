using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace G19Control.Core.Interop.Sandbox;

/// <summary>
/// Owns a raw Win32 handle returned by CreateProcess. The handle is never inherited: the job and
/// the IPC pipes are reachable only through the explicitly granted AppContainer SID.
/// </summary>
public sealed class NativeHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public NativeHandle() : base(ownsHandle: true)
    {
    }

    public NativeHandle(IntPtr handle, bool ownsHandle) : base(ownsHandle) => SetHandle(handle);

    protected override bool ReleaseHandle() => CloseHandle(handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
