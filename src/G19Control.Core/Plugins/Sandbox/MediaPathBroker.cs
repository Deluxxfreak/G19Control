using G19Control.Localization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace G19Control.Core.Plugins.Sandbox;

/// <summary>
/// Host-side guard against the confused-deputy path: a plugin passes a string, but the host opens
/// the file. Only explicitly shared roots are accepted, and the decision uses the final path of the
/// handle that was actually opened - not the string the plugin supplied.
/// </summary>
public static class MediaPathBroker
{
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool IsAllowed(string path, IReadOnlyList<string> roots) =>
        TryResolve(path, roots, out _, out _);

    /// <summary>Opens once and returns the canonical final path; use this path for cache identity.</summary>
    public static bool TryResolve(
        string path,
        IReadOnlyList<string> roots,
        out string finalPath,
        out string error)
    {
        finalPath = "";
        error = "";

        if (string.IsNullOrWhiteSpace(path))
        {
            error = Translator.T("Kein Medienpfad angegeben.");
            return false;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            error = Translator.T("UNC- und Gerätepfade sind nicht erlaubt.");
            return false;
        }

        if (path.IndexOfAny(['*', '?']) >= 0)
        {
            error = Translator.T("Platzhalter im Medienpfad sind nicht erlaubt.");
            return false;
        }

        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
        {
            error = Translator.T("Medienpfad ist nicht absolut.");
            return false;
        }

        // Everything after the drive separator would be an alternate data stream.
        if (path.IndexOf(':') > root.Length - 1)
        {
            error = Translator.T("Alternative Datenströme sind nicht erlaubt.");
            return false;
        }

        if (HasDeviceComponent(path))
        {
            error = Translator.T("Gerätenamen sind nicht erlaubt.");
            return false;
        }

        try
        {
            var full = Path.GetFullPath(path);
            if (!IsUnderRoots(full, roots))
            {
                error = Translator.T("Medienpfad liegt außerhalb der freigegebenen Verzeichnisse.");
                return false;
            }

            if (HasReparseComponent(full))
            {
                error = Translator.T("Reparse Points sind nicht erlaubt.");
                return false;
            }

            using var handle = File.OpenHandle(
                full, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, FileOptions.None);

            var opened = GetFinalPath(handle);
            if (!IsUnderRoots(opened, roots))
            {
                error = Translator.T("Der tatsächlich geöffnete Pfad liegt außerhalb der freigegebenen Verzeichnisse.");
                return false;
            }

            finalPath = opened;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool HasDeviceComponent(string path)
    {
        var root = Path.GetPathRoot(path) ?? "";
        var rest = path[root.Length..];
        foreach (var part in rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (DeviceNames.Contains(Path.GetFileNameWithoutExtension(part)))
                return true;
        }

        return false;
    }

    private static bool HasReparseComponent(string path)
    {
        var current = Path.GetPathRoot(path) ?? "";
        var rest = path[current.Length..];
        foreach (var part in rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or DirectoryNotFoundException or FileNotFoundException)
            {
                // The later open will produce the concrete failure; no path is substituted.
            }
        }

        return false;
    }

    private static bool IsUnderRoots(string path, IReadOnlyList<string> roots)
    {
        foreach (var candidate in roots)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            var root = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase))
                return true;
            if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string GetFinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(1024);
        var result = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (result == 0 || result >= buffer.Capacity)
            throw new IOException(Translator.T("Finalpfad konnte nicht ermittelt werden."));

        var value = buffer.ToString();
        if (value.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + value[8..];
        if (value.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            return value[4..];
        return value;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(
        SafeFileHandle hFile, StringBuilder lpszFilePath, uint cchFilePath, uint dwFlags);
}
