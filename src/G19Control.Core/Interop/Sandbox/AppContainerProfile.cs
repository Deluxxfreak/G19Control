using G19Control.Localization;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace G19Control.Core.Interop.Sandbox;

/// <summary>
/// Stable AppContainer identity for one plugin. No capabilities are granted; file and pipe access
/// is granted exclusively through explicit ACLs for <see cref="Sid"/>. The profile is kept across
/// unloads because its SID is part of the plugin's stable identity.
/// </summary>
public sealed class AppContainerProfile : IDisposable
{
    private const int ErrorAlreadyExists = unchecked((int)0x800700B7);
    private bool _disposed;

    public AppContainerProfile(string name, string displayName)
    {
        Name = ValidateName(name);
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? name : displayName.Trim();

        var result = CreateAppContainerProfile(Name, DisplayName, DisplayName, IntPtr.Zero, 0, out var sid);
        if (result == ErrorAlreadyExists)
        {
            // OpenAppContainerProfile is not exported on every supported Windows build. The SID is
            // derived from the stable profile name by the OS, so this is equivalent and portable.
            result = DeriveAppContainerSidFromAppContainerName(Name, out sid);
        }

        if (result != 0 || sid == IntPtr.Zero)
            throw new Win32Exception(result, Translator.TFormat($"AppContainer-Profil {Name} konnte nicht erstellt werden."));

        try
        {
            var length = (int)GetLengthSid(sid);
            var binary = new byte[length];
            Marshal.Copy(sid, binary, 0, length);
            Sid = new SecurityIdentifier(binary, 0);
        }
        finally
        {
            FreeSid(sid);
        }
    }

    public string Name { get; }

    public string DisplayName { get; }

    public SecurityIdentifier Sid { get; }

    public void Dispose() => _disposed = true;

    /// <summary>Deletes the profile permanently. Only for plugin removal, never for a page unload.</summary>
    public void DeleteProfile()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var result = DeleteAppContainerProfile(Name);
        if (result != 0)
            throw new Win32Exception(result, Translator.TFormat($"AppContainer-Profil {Name} konnte nicht gelöscht werden."));
    }

    private static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64)
            throw new ArgumentException(Translator.T("AppContainer-Name muss 1–64 Zeichen lang sein."), nameof(name));

        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '-'))
                throw new ArgumentException(Translator.T("AppContainer-Name enthält unzulässige Zeichen."), nameof(name));
        }

        return name;
    }

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int CreateAppContainerProfile(
        string pszAppContainerName,
        string pszDisplayName,
        string pszDescription,
        IntPtr pCapabilities,
        int dwCapabilityCount,
        out IntPtr ppSidAppContainerSid);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeriveAppContainerSidFromAppContainerName(
        string pszAppContainerName, out IntPtr ppSidAppContainerSid);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeleteAppContainerProfile(string pszAppContainerName);

    [DllImport("advapi32.dll")]
    private static extern IntPtr FreeSid(IntPtr pSid);

    [DllImport("advapi32.dll")]
    private static extern uint GetLengthSid(IntPtr pSid);
}
