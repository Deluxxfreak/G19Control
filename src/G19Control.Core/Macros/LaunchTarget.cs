using G19Control.Localization;
using System.IO;

namespace G19Control.Core.Macros;

/// <summary>
/// Validates a program path from editable configuration (macros, G-key actions) before it reaches
/// <see cref="System.Diagnostics.Process.Start(System.Diagnostics.ProcessStartInfo)"/>. Shell strings,
/// wildcards and missing files are rejected; the documented "start a program" feature itself is kept.
/// </summary>
public static class LaunchTarget
{
    /// <summary>
    /// Returns the canonical path of an existing program file, or a short German error message.
    /// No process is started and no file is written by this method.
    /// </summary>
    public static bool TryValidate(string? target, out string fullPath, out string error)
    {
        fullPath = "";
        var value = target?.Trim();

        if (string.IsNullOrEmpty(value))
        {
            error = Translator.T("Kein Programm angegeben");
            return false;
        }

        // ShellExecute would hand wildcards or a command line to the shell; a launch target must be
        // one concrete, existing file. Arguments remain a separate, explicitly configured field.
        if (value.IndexOfAny(['*', '?', '\0']) >= 0)
        {
            error = Translator.T("Platzhalter oder NUL im Programmpfad");
            return false;
        }

        try
        {
            var path = Path.GetFullPath(value);
            if (!File.Exists(path))
            {
                error = Translator.T("Programmdatei existiert nicht");
                return false;
            }

            fullPath = path;
            error = "";
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                                       or PathTooLongException or System.Security.SecurityException)
        {
            error = Translator.T("Ungültiger Programmpfad");
            return false;
        }
    }
}
