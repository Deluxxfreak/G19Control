using System.Security.Cryptography;
using System.Text.Json;
using G19Control.Localization;

namespace G19Control.Installer;

/// <summary>Simple --key=value / --key value parser. Unknown keys stay available to callers.</summary>
internal sealed class Options
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public string? Get(string key) => _values.TryGetValue(key, out var value) ? value : null;
    public bool Has(string key) => _values.ContainsKey(key);

    public static Options Parse(string[] args, int start, out string command)
    {
        command = args.Length > 0 ? args[0] : "help";
        var options = new Options();
        for (var i = start; i < args.Length; i++)
        {
            var argument = args[i];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                continue;

            var separator = argument.IndexOf('=');
            if (separator > 2)
            {
                options._values[argument[2..separator]] = argument[(separator + 1)..];
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                options._values[argument[2..]] = args[++i];
            }
            else
            {
                options._values[argument[2..]] = "true";
            }
        }
        return options;
    }
}

/// <summary>
/// All target roots are injectable so the migration scenarios can run against a temporary
/// fixture tree instead of the real user profile. Production defaults keep the documented paths.
/// </summary>
internal sealed class PathLayout
{
    public required string ProgramFiles { get; init; }
    public required string ProgramData { get; init; }
    public required string AppData { get; init; }
    public required string LocalAppData { get; init; }
    public string? LgsRoot { get; init; }
    public string? LgsSettingsPath { get; init; }
    /// <summary>Scenario fixtures set this to false so real registry/program files stay untouched.</summary>
    public bool UseRegistry { get; init; } = true;

    public static PathLayout From(Options options) => new()
    {
        ProgramFiles = options.Get("program-files")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        ProgramData = options.Get("program-data")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        AppData = options.Get("appdata")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        LocalAppData = options.Get("localappdata")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        LgsRoot = options.Get("lgs-root"),
        LgsSettingsPath = options.Get("lgs-settings"),
    };

    public string AppDir => System.IO.Path.Combine(ProgramFiles, "G19Control");
    public string ProgramPlugins => System.IO.Path.Combine(AppDir, "Plugins");
    public string ProgramApplets => System.IO.Path.Combine(AppDir, "Applets");
    public string DataDir => System.IO.Path.Combine(ProgramData, "G19Control");
    public string BackupRoot => System.IO.Path.Combine(DataDir, "LgsBackup");
    public string DriverBackup => System.IO.Path.Combine(DataDir, "DriverBackup");
    public string RegisteredAppletsPath => System.IO.Path.Combine(DataDir, "Applets", "applets.json");
    public string UserConfig => System.IO.Path.Combine(AppData, "G19Control");
    public string UserPlugins => System.IO.Path.Combine(UserConfig, "plugins");
    public string LocalData => System.IO.Path.Combine(LocalAppData, "G19Control");
    public string ReportJson => System.IO.Path.Combine(DataDir, "MigrationReport.json");
    public string ReportText => System.IO.Path.Combine(DataDir, "MigrationReport.txt");
    public string StatePath => System.IO.Path.Combine(DataDir, "InstallState.json");
    public string LogPath => System.IO.Path.Combine(LocalData, "installer.log");

    public string SettingsPath => LgsSettingsPath
        ?? System.IO.Path.Combine(LocalAppData, "Logitech", "Logitech Gaming Software", "settings.json");

    public const string UninstallKey =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\G19Control";

    public string ShortcutPath => System.IO.Path.Combine(
        ProgramData, "Microsoft", "Windows", "Start Menu", "Programs", "G19Control.lnk");
}

/// <summary>Console plus log sink. Never throws on log I/O so an install can still finish.</summary>
internal sealed class Reporter
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines => _lines;

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message) => Write(Translator.T("FEHLER"), message);

    private void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {level}: {message}";
        _lines.Add(line);
        Console.WriteLine(line);
    }

    public void Flush(string path)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, _lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(Translator.T("Protokoll konnte nicht geschrieben werden: ") + ex.Message);
        }
    }
}

internal static class Fs
{
    // The existing WPF applet loader consumes camelCase keys (LGS settings.json format).
    // Serialization and deserialization must use the same policy, otherwise registrations
    // written by the installer would be invisible to that loader.
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static string Sha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json));
        File.Move(temporary, path, overwrite: true);
    }

    public static T? ReadJson<T>(string path) where T : class
    {
        if (!File.Exists(path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Copies a file and verifies the copy by hash. Returns null on success, error text otherwise.</summary>
    public static string? CopyVerified(string source, string destination)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, overwrite: true);
            var expected = Sha256(source);
            var actual = Sha256(destination);
            return string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)
                ? null
                : Translator.TFormat($"Prüfsumme abweichend: {source}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            return $"{source}: {ex.Message}";
        }
    }

    /// <summary>Config files are never overwritten; shipped binaries are refreshed on every install.</summary>
    public static string? CopyIfMissing(string source, string destination)
    {
        if (File.Exists(destination))
            return null;
        return CopyVerified(source, destination);
    }

    public static string SafeName(string value)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var chars = value.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var name = new string(chars).Trim().Trim('.');
        return name.Length == 0 ? Translator.T("unbekannt") : name;
    }
}
