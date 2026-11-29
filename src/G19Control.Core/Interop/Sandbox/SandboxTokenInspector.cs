using System.ComponentModel;
using System.Runtime.InteropServices;

namespace G19Control.Core.Interop.Sandbox;

/// <summary>
/// Read-only verification of the token a suspended worker actually received. This is a diagnostic
/// helper: it never changes the token and is not part of the plugin API.
/// </summary>
public static class SandboxTokenInspector
{
    private const uint TokenQuery = 0x0008;
    private const int TokenIsAppContainer = 29;
    private const int TokenCapabilities = 30;

    public static bool TryInspect(
        IntPtr processHandle,
        out bool isAppContainer,
        out int capabilityCount,
        out string error)
    {
        isAppContainer = false;
        capabilityCount = 0;
        error = "";

        if (!OpenProcessToken(processHandle, TokenQuery, out var token) || token.IsInvalid)
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        using (token)
        {
            var value = 0;
            if (!GetTokenInformationInt(token.DangerousGetHandle(), TokenIsAppContainer, ref value,
                    sizeof(int), out _))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            isAppContainer = value != 0;

            var length = 0u;
            _ = GetTokenInformationPtr(token.DangerousGetHandle(), TokenCapabilities, IntPtr.Zero, 0, out length);
            if (length > 0)
            {
                var buffer = Marshal.AllocHGlobal((int)length);
                try
                {
                    if (!GetTokenInformationPtr(token.DangerousGetHandle(), TokenCapabilities, buffer, (int)length, out var actual))
                    {
                        error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                        return false;
                    }

                    capabilityCount = (int)(actual / (uint)(2 * IntPtr.Size));
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }

            return true;
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out NativeHandle tokenHandle);

    [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
    private static extern bool GetTokenInformationInt(
        IntPtr tokenHandle,
        int tokenInformationClass,
        ref int tokenInformation,
        int tokenInformationLength,
        out uint returnLength);

    [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
    private static extern bool GetTokenInformationPtr(
        IntPtr tokenHandle,
        int tokenInformationClass,
        IntPtr tokenInformation,
        int tokenInformationLength,
        out uint returnLength);
}
