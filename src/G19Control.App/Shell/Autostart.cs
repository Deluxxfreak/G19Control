using System.IO;
using G19Control.App.Localization;
using Microsoft.Win32;

namespace G19Control.App.Shell;

/// <summary>
/// Start with Windows through <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>. No admin
/// rights needed and no service, which matches how the rest of the app works.
/// </summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "G19Control";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string value && value.Length > 0;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                return false;
            }
        }
    }

    public static bool TrySet(bool enabled, out string? error)
    {
        error = null;

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
                ?? throw new InvalidOperationException(UiLanguage.T("Run-Schlüssel nicht verfügbar"));

            if (enabled)
                key.SetValue(ValueName, Quote(ExecutablePath), RegistryValueKind.String);
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException
            or InvalidOperationException or IOException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Path of the running exe, preferring the real apphost over the dll host.</summary>
    public static string ExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;

            if (string.IsNullOrEmpty(path) || path.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                var local = Path.Combine(AppContext.BaseDirectory, "g19control.exe");
                if (File.Exists(local))
                    path = local;
            }

            return path ?? Path.Combine(AppContext.BaseDirectory, "g19control.exe");
        }
    }

    private static string Quote(string path) => path.Contains(' ') ? $"\"{path}\"" : path;
}
