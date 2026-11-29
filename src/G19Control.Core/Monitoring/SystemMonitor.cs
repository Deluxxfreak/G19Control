using System.Runtime.InteropServices;

namespace G19Control.Core.Monitoring;

/// <summary>One sample of the machine's load values.</summary>
public readonly record struct SystemSnapshot(
    double CpuPercent,
    ulong TotalMemory,
    ulong AvailableMemory,
    TimeSpan Uptime)
{
    public double UsedMemoryPercent =>
        TotalMemory == 0 ? 0 : 100.0 * (TotalMemory - AvailableMemory) / TotalMemory;

    public ulong UsedMemory => TotalMemory - AvailableMemory;
}

/// <summary>
/// Minimal system load sampler (CPU, RAM, uptime) using only kernel32, no extra packages.
/// The first CPU sample is always 0 because it needs a previous reference point.
/// </summary>
/// <remarks>
/// The LCD can redraw 30 times per second, but a 33 ms CPU delta is mostly scheduler noise and
/// jumps between 0 and 100. The sampler therefore keeps the reference point for half a second
/// and smooths the value, which gives a readable load instead of a flickering number.
/// </remarks>
public sealed class SystemMonitor
{
    private const long MinimumCpuIntervalMs = 500;
    private const long ResetIntervalMs = 5000;
    private const double CpuSmoothing = 0.4;

    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private bool _hasPrevious;
    private bool _hasCpuValue;
    private long _lastCpuSample;
    private double _cpuPercent;

    public SystemSnapshot Sample()
    {
        var cpu = SampleCpu();

        var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        var total = 0UL;
        var available = 0UL;
        if (GlobalMemoryStatusEx(ref memory))
        {
            total = memory.TotalPhysical;
            available = memory.AvailablePhysical;
        }

        return new SystemSnapshot(cpu, total, available, TimeSpan.FromMilliseconds(GetTickCount64()));
    }

    private double SampleCpu()
    {
        var now = Environment.TickCount64;

        // Keep the previous reference point until the interval is long enough to mean something.
        if (_hasPrevious && now - _lastCpuSample < MinimumCpuIntervalMs)
            return _cpuPercent;

        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
            return _cpuPercent;

        var idle = ToUInt64(idleTime);
        var kernel = ToUInt64(kernelTime);
        var user = ToUInt64(userTime);

        if (!_hasPrevious)
        {
            _previousIdle = idle;
            _previousKernel = kernel;
            _previousUser = user;
            _hasPrevious = true;
            _lastCpuSample = now;
            return _cpuPercent;
        }

        // After standby the counters cover an unknown, long interval; rebase instead of showing a
        // meaningless average for the sleep time.
        if (now - _lastCpuSample > ResetIntervalMs)
        {
            _previousIdle = idle;
            _previousKernel = kernel;
            _previousUser = user;
            _lastCpuSample = now;
            return _cpuPercent;
        }

        var idleDelta = idle - _previousIdle;
        var kernelDelta = kernel - _previousKernel;
        var userDelta = user - _previousUser;

        _previousIdle = idle;
        _previousKernel = kernel;
        _previousUser = user;
        _lastCpuSample = now;

        var total = kernelDelta + userDelta;
        if (total == 0)
            return _cpuPercent;

        var raw = Math.Clamp(100.0 * (total - idleDelta) / total, 0, 100);

        // Smooth the half-second samples; the first real value is taken as-is.
        _cpuPercent = _hasCpuValue
            ? _cpuPercent + (raw - _cpuPercent) * CpuSmoothing
            : raw;
        _hasCpuValue = true;

        return _cpuPercent;
    }

    private static ulong ToUInt64(FileTime value) => ((ulong)value.High << 32) | value.Low;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();
}
