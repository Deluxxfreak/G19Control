using G19Control.Localization;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace G19Control.Core.Interop;

/// <summary>
/// Windows job object that owns registered LGS applet processes. The kill-on-close limit makes the
/// kernel terminate its members when g19control exits, crashes or is task-killed; no service, no
/// elevation and no registry change is involved. Processes that cannot be opened with the required
/// rights are reported to the caller instead of being silently skipped. AIDA64 is deliberately
/// never tracked here because it stays self-contained when g19control closes.
/// </summary>
public sealed class AppletProcessJob : IDisposable
{
    private const uint KillOnJobClose = 0x00002000;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessTerminate = 0x0001;
    private const uint WmClose = 0x0010;

    private readonly JobHandle _handle;
    private bool _disposed;

    public AppletProcessJob()
    {
        var handle = CreateJobObject(IntPtr.Zero, null);
        if (handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                Translator.T("Job-Object für LGS-Applets konnte nicht erstellt werden."));

        _handle = handle;
        var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = KillOnJobClose,
            },
        };

        if (!SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ref limits,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                Translator.T("Kill-on-close konnte für das Applet-Job nicht gesetzt werden."));
    }

    /// <summary>
    /// Identifies the one registered applet that must keep running on its own. Both the raw
    /// process name and the LGS friendly name are checked because the identity arrives later than
    /// the first IPC frame.
    /// </summary>
    public static bool IsSelfContainedName(string? processName, string? friendlyName = null)
    {
        if (friendlyName is not null
            && friendlyName.Contains("AIDA64", StringComparison.OrdinalIgnoreCase))
            return true;

        if (processName is null)
            return false;

        var stem = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;
        return string.Equals(stem, "aida64", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Binds a running process to this job. A second call for the same process is harmless. Open
    /// failures (already gone, elevated process, foreign job) are returned as text for diagnostics.
    /// </summary>
    public bool Track(int processId, out string error)
    {
        error = "";
        ObjectDisposedException.ThrowIf(_disposed, this);

        var access = OpenProcess(ProcessSetQuota | ProcessTerminate, false, (uint)processId);
        if (access.IsInvalid)
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        using (access)
        {
            if (IsProcessInJob(access, _handle, out var already) && already)
                return true;

            if (AssignProcessToJobObject(_handle, access))
                return true;

            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }
    }

    /// <summary>Ends the job and every member after the graceful close window has elapsed.</summary>
    public bool Terminate(out string error)
    {
        error = "";
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (TerminateJobObject(_handle, 1))
            return true;

        error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
        return false;
    }

    /// <summary>
    /// Posts WM_CLOSE to a top-level window. UIPI blocks this for a higher-integrity applet; the
    /// resulting error is returned so the host can report that it needs privileges.
    /// </summary>
    public static bool TryPostClose(IntPtr window, out string error)
    {
        if (PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero))
        {
            error = "";
            return true;
        }

        error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
        return false;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        // Closing the last job handle is the crash/taskkill safety net: the kernel terminates the
        // remaining members even when this process never reaches Terminate().
        _handle.Dispose();
    }

    /// <summary>Job handles are not inherited; closing them may not be skipped by a finalizer.</summary>
    internal sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public JobHandle() : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle() => CloseHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern JobHandle CreateJobObject(IntPtr jobAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(JobHandle job, int infoClass,
        ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint infoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenProcess(uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(SafeFileHandle process, JobHandle job,
        [MarshalAs(UnmanagedType.Bool)] out bool result);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(JobHandle job, SafeFileHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(JobHandle job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
