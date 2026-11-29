using G19Control.Localization;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace G19Control.Core.Interop.Sandbox;

/// <summary>
/// Creates a named pipe with an explicit, protected DACL at creation time. The descriptor is not
/// inherited from the host process and never grants WRITE_DAC to the worker. Peer identity is
/// checked separately against the PID the host started itself.
/// </summary>
public static class SandboxPipe
{
    private const uint PipeAccessInbound = 0x00000001;
    private const uint PipeAccessOutbound = 0x00000002;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint PipeTypeByte = 0;
    private const uint PipeReadmodeByte = 0;
    private const uint PipeWait = 0;
    private const int InvalidHandleValue = -1;

    public static NamedPipeServerStream CreateServer(
        string name, PipeDirection direction, SecurityIdentifier workerSid)
    {
        var hostSid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException(Translator.T("Host-Benutzer-SID nicht verfügbar."));

        // READ_CONTROL | SYNCHRONIZE plus file read/write; deliberately no WRITE_DAC.
        const string read = "0x00120089";
        const string write = "0x00120116";
        var sddl = $"O:{hostSid.Value}G:{hostSid.Value}D:PAI"
            + $"(A;;{read};;;{hostSid.Value})(A;;{write};;;{hostSid.Value})"
            + $"(A;;{read};;;{workerSid.Value})(A;;{write};;;{workerSid.Value})";

        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out var descriptor, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error(), Translator.T("Pipe-SDDL konnte nicht erstellt werden."));

        try
        {
            var attributes = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = descriptor,
                bInheritHandle = false,
            };

            var openMode = direction switch
            {
                PipeDirection.In => PipeAccessInbound,
                PipeDirection.Out => PipeAccessOutbound,
                PipeDirection.InOut => PipeAccessInbound | PipeAccessOutbound,
                _ => throw new ArgumentOutOfRangeException(nameof(direction)),
            };

            var handle = CreateNamedPipe(
                @"\\.\pipe\" + name,
                openMode | FileFlagOverlapped,
                PipeTypeByte | PipeReadmodeByte | PipeWait,
                1,
                1 << 20,
                1 << 20,
                0,
                ref attributes);

            if (handle == new IntPtr(InvalidHandleValue) || handle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), Translator.T("Sandbox-Pipe konnte nicht erstellt werden."));

            return new NamedPipeServerStream(
                direction, true, false, new SafePipeHandle(handle, ownsHandle: true));
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    /// <summary>Named-pipe peer identity is checked against the PID the host started itself.</summary>
    public static bool TryGetClientProcessId(SafePipeHandle handle, out uint processId) =>
        GetNamedPipeClientProcessId(handle, out processId);

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bInheritHandle;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string stringSecurityDescriptor,
        uint stringSdRevision,
        out IntPtr securityDescriptor,
        out uint securityDescriptorLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateNamedPipe(
        string lpName,
        uint dwOpenMode,
        uint dwPipeMode,
        uint nMaxInstances,
        uint nOutBufferSize,
        uint nInBufferSize,
        uint nDefaultTimeOut,
        ref SECURITY_ATTRIBUTES lpSecurityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(
        SafePipeHandle hPipe, out uint clientProcessId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
