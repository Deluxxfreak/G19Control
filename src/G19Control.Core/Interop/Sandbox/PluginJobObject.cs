using G19Control.Localization;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace G19Control.Core.Interop.Sandbox;

/// <summary>Memory and CPU limits are policy inputs, not validated guarantees.</summary>
/// <param name="ProcessMemoryBytes">JOB_OBJECT_LIMIT_PROCESS_MEMORY (commit), not working set.</param>
/// <param name="JobMemoryBytes">JOB_OBJECT_LIMIT_JOB_MEMORY (commit for the whole job).</param>
/// <param name="CpuRatePercentTimes100">Hard cap in percent × 100 of total system CPU, or null.</param>
public sealed record PluginJobLimits(
    uint? ProcessMemoryBytes = null,
    uint? JobMemoryBytes = null,
    uint? CpuRatePercentTimes100 = null);

/// <summary>
/// One job per plugin worker. Breakaway is never granted, the job is kill-on-close, and only one
/// process may be a member at a time so a plugin cannot leave a job-free child behind.
/// </summary>
public sealed class PluginJobObject : IDisposable
{
    private const uint ActiveProcess = 0x00000008;
    private const uint PriorityClass = 0x00000020;
    private const uint ProcessMemory = 0x00000100;
    private const uint JobMemory = 0x00000200;
    private const uint KillOnJobClose = 0x00002000;
    private const uint BelowNormalPriorityClass = 0x00004000;
    private const uint CpuRateControlEnable = 0x00000001;
    private const uint CpuRateControlHardCap = 0x00000004;
    private const int JobObjectExtendedLimitInformation = 9;
    private const int JobObjectCpuRateControlInformation = 15;

    private readonly NativeHandle _handle;
    private bool _disposed;

    public PluginJobObject(PluginJobLimits? limits = null)
    {
        limits ??= new PluginJobLimits();

        _handle = CreateJobObject(IntPtr.Zero, null);
        if (_handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                Translator.T("Plugin-Job-Object konnte nicht erstellt werden."));

        var flags = KillOnJobClose | ActiveProcess | PriorityClass;
        if (limits.ProcessMemoryBytes is not null)
            flags |= ProcessMemory;
        if (limits.JobMemoryBytes is not null)
            flags |= JobMemory;

        var extended = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = flags,
                ActiveProcessLimit = 1,
                PriorityClass = BelowNormalPriorityClass,
            },
            ProcessMemoryLimit = new UIntPtr(limits.ProcessMemoryBytes ?? 0),
            JobMemoryLimit = new UIntPtr(limits.JobMemoryBytes ?? 0),
        };

        if (!SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ref extended,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                Translator.T("Plugin-Job-Limits konnten nicht gesetzt werden."));

        if (limits.CpuRatePercentTimes100 is { } cpuRate)
        {
            var cpu = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
            {
                ControlFlags = CpuRateControlEnable | CpuRateControlHardCap,
                CpuRate = cpuRate,
            };
            if (!SetInformationJobObject(_handle, JobObjectCpuRateControlInformation, ref cpu,
                    (uint)Marshal.SizeOf<JOBOBJECT_CPU_RATE_CONTROL_INFORMATION>()))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    Translator.T("Plugin-CPU-Limit konnte nicht gesetzt werden."));
        }
    }

    /// <summary>
    /// Must succeed before the suspended worker's main thread is resumed. A raw process handle
    /// from CreateProcess is used so no second, inheritable handle has to be opened.
    /// </summary>
    public void Assign(IntPtr processHandle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!AssignProcessToJobObject(_handle.DangerousGetHandle(), processHandle))
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                Translator.T("Worker konnte vor dem Resume nicht dem Job-Object zugewiesen werden."));
    }

    public bool IsMember(IntPtr processHandle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsProcessInJob(processHandle, _handle.DangerousGetHandle(), out var result))
            throw new Win32Exception(Marshal.GetLastWin32Error(), Translator.T("Job-Zugehörigkeit nicht prüfbar."));
        return result;
    }

    public void Terminate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!TerminateJobObject(_handle.DangerousGetHandle(), 1))
            throw new Win32Exception(Marshal.GetLastWin32Error(), Translator.T("Plugin-Job konnte nicht beendet werden."));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        // Closing the last handle is the crash safety net; it kills all remaining members.
        _handle.Dispose();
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

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
    {
        public uint ControlFlags;
        public uint CpuRate;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern NativeHandle CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(
        NativeHandle hJob, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(
        NativeHandle hJob, int infoClass, ref JOBOBJECT_CPU_RATE_CONTROL_INFORMATION info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(IntPtr hProcess, IntPtr hJob,
        [MarshalAs(UnmanagedType.Bool)] out bool result);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);
}
