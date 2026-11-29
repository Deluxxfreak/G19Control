using G19Control.Localization;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace G19Control.Core.Interop.Sandbox;

/// <summary>
/// A worker that is still suspended. The caller must resume it only after the job assignment has
/// succeeded; disposing before Resume terminates it.
/// </summary>
public sealed class SandboxLaunchResult : IDisposable
{
    private bool _resumed;
    private bool _disposed;

    internal SandboxLaunchResult(PluginSandboxLauncher.PROCESS_INFORMATION information)
    {
        ProcessId = (int)information.dwProcessId;
        ProcessHandle = new NativeHandle(information.hProcess, ownsHandle: true);
        ThreadHandle = new NativeHandle(information.hThread, ownsHandle: true);
    }

    public int ProcessId { get; }

    public NativeHandle ProcessHandle { get; }

    public NativeHandle ThreadHandle { get; }

    public void Resume()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_resumed)
            return;

        var previous = PluginSandboxLauncher.ResumeThread(ThreadHandle.DangerousGetHandle());
        if (previous == uint.MaxValue)
            throw new Win32Exception(Marshal.GetLastWin32Error(), Translator.T("Worker-Thread konnte nicht fortgesetzt werden."));

        _resumed = true;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ThreadHandle.Dispose();
        ProcessHandle.Dispose();
    }
}

/// <summary>
/// Creates the process suspended, assigns the job, and only then allows execution. Handle
/// inheritance is off; the AppContainer capabilities are passed through STARTUPINFOEX.
/// </summary>
public static class PluginSandboxLauncher
{
    private const uint CreateSuspended = 0x00000004;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateNoWindow = 0x08000000;
    private const nuint ProcThreadAttributeSecurityCapabilities = 0x00020008;

    public static SandboxLaunchResult Launch(
        string application,
        IReadOnlyList<string> arguments,
        string environmentBlock,
        string workingDirectory,
        SecurityIdentifier workerSid,
        PluginJobObject job)
    {
        if (!File.Exists(application))
            throw new FileNotFoundException(Translator.T("Worker-Executable fehlt."), application);

        foreach (var argument in arguments)
        {
            if (argument.Contains('"'))
                throw new ArgumentException(Translator.T("Argumente dürfen keine Anführungszeichen enthalten."));
        }

        var commandLine = new StringBuilder();
        commandLine.Append('"').Append(application).Append('"');
        foreach (var argument in arguments)
            commandLine.Append(' ').Append('"').Append(argument).Append('"');

        var sidBinary = new byte[workerSid.BinaryLength];
        workerSid.GetBinaryForm(sidBinary, 0);
        var sidPointer = Marshal.AllocHGlobal(sidBinary.Length);
        var capabilitiesPointer = Marshal.AllocHGlobal(Marshal.SizeOf<SECURITY_CAPABILITIES>());
        var environmentPointer = Marshal.StringToHGlobalUni(environmentBlock);
        var attributeList = IntPtr.Zero;
        NativeHandle? process = null;
        NativeHandle? thread = null;

        try
        {
            Marshal.Copy(sidBinary, 0, sidPointer, sidBinary.Length);
            Marshal.StructureToPtr(new SECURITY_CAPABILITIES
            {
                AppContainerSid = sidPointer,
                Capabilities = IntPtr.Zero,
                CapabilityCount = 0,
            }, capabilitiesPointer, fDeleteOld: false);

            var attributeSize = UIntPtr.Zero;
            if (!InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attributeSize) && attributeSize == UIntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    Translator.T("Größe der Proc-Thread-Attribute konnte nicht ermittelt werden."));

            attributeList = Marshal.AllocHGlobal((int)attributeSize);
            if (!InitializeProcThreadAttributeList(attributeList, 1, 0, ref attributeSize))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    Translator.T("Proc-Thread-Attribute konnten nicht initialisiert werden."));

            if (!UpdateProcThreadAttribute(
                    attributeList,
                    0,
                    (IntPtr)ProcThreadAttributeSecurityCapabilities,
                    capabilitiesPointer,
                    (UIntPtr)(uint)Marshal.SizeOf<SECURITY_CAPABILITIES>(),
                    IntPtr.Zero,
                    IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    Translator.T("AppContainer-SID konnte nicht an den Start übergeben werden."));

            var startup = new STARTUPINFOEX
            {
                StartupInfo = new STARTUPINFO
                {
                    // With EXTENDED_STARTUPINFO_PRESENT Windows validates cb against STARTUPINFOEX.
                    cb = Marshal.SizeOf<STARTUPINFOEX>(),
                },
                lpAttributeList = attributeList,
            };

            if (!CreateProcess(
                    application,
                    commandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    bInheritHandles: false,
                    CreateSuspended | CreateUnicodeEnvironment | ExtendedStartupInfoPresent | CreateNoWindow,
                    environmentPointer,
                    workingDirectory,
                    ref startup,
                    out var information))
            {
                var error = Marshal.GetLastWin32Error();
                throw new Win32Exception(error, Translator.TFormat($"Worker konnte nicht gestartet werden (Win32={error})."));
            }

            process = new NativeHandle(information.hProcess, ownsHandle: true);
            thread = new NativeHandle(information.hThread, ownsHandle: true);

            try
            {
                job.Assign(process.DangerousGetHandle());
            }
            catch
            {
                TerminateProcess(process.DangerousGetHandle(), 1);
                throw;
            }

            var result = new SandboxLaunchResult(information);
            process = null;
            thread = null;
            return result;
        }
        finally
        {
            if (attributeList != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attributeList);
                Marshal.FreeHGlobal(attributeList);
            }

            Marshal.FreeHGlobal(environmentPointer);
            Marshal.FreeHGlobal(capabilitiesPointer);
            Marshal.FreeHGlobal(sidPointer);
            thread?.Dispose();
            process?.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_CAPABILITIES
    {
        public IntPtr AppContainerSid;
        public IntPtr Capabilities;
        public uint CapabilityCount;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(
        IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref UIntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(
        IntPtr lpAttributeList,
        uint dwFlags,
        IntPtr attribute,
        IntPtr lpValue,
        UIntPtr cbSize,
        IntPtr lpPreviousValue,
        IntPtr lpReturnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOEX lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint ResumeThread(IntPtr hThread);
}
