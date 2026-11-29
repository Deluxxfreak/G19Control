using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using G19Control.Localization;
using Microsoft.Win32;

namespace G19Control.Installer;

internal sealed record LgsInstallation(
    bool Installed,
    string Version,
    string Path,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> Components,
    string SettingsPath,
    IReadOnlyList<string> Errors);

/// <summary>
/// Read-only discovery of an existing Logitech Gaming Software installation. Several registry
/// locations and installation folders are consulted; no single hard-coded path is trusted.
/// </summary>
internal static class LgsDetector
{
    private sealed record Candidate(string Name, string Version, string InstallLocation, string Source);

    public static LgsInstallation Detect(PathLayout layout)
    {
        var evidence = new List<string>();
        var errors = new List<string>();
        var candidates = layout.UseRegistry ? ReadUninstallEntries() : [];

        foreach (var candidate in candidates)
            evidence.Add($"{candidate.Source}: {candidate.Name} {candidate.Version}".Trim());

        var directories = new List<string>();
        foreach (var candidate in candidates)
        {
            if (candidate.InstallLocation.Length > 0)
                directories.Add(candidate.InstallLocation);
        }

        if (layout.LgsRoot is { Length: > 0 } root)
            directories.Add(root);

        if (layout.UseRegistry)
        {
            foreach (var variable in new[] { "ProgramFiles", "ProgramFiles(x86)" })
            {
                var envRoot = Environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrEmpty(envRoot))
                    directories.Add(System.IO.Path.Combine(envRoot, "Logitech Gaming Software"));
            }
        }

        directories.Add(System.IO.Path.Combine(layout.ProgramFiles, "Logitech Gaming Software"));
        directories.Add(System.IO.Path.Combine(layout.ProgramFiles, "Logitech", "Gaming Software"));

        var chosen = directories
            .Where(d => d.Length > 0)
            .Select(d => System.IO.Path.GetFullPath(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(d => Directory.Exists(d)
                && (File.Exists(System.IO.Path.Combine(d, "LCore.exe"))
                    || File.Exists(System.IO.Path.Combine(d, "LGS.exe"))
                    || Directory.Exists(System.IO.Path.Combine(d, "Applets"))));

        var components = new List<string>();
        if (chosen is not null)
        {
            evidence.Add("Installationsordner: " + chosen);
            foreach (var relative in new[] { "LGS.exe", "LCore.exe", "RestartLCore.exe", "Applets", "uninstallhlpr.exe" })
            {
                var full = System.IO.Path.Combine(chosen, relative);
                if (File.Exists(full) || Directory.Exists(full))
                    components.Add(relative);
            }
        }

        var settings = layout.SettingsPath;
        if (File.Exists(settings))
            evidence.Add(Translator.T("LGS-Einstellungen: ") + settings);

        var version = candidates.Select(c => c.Version).FirstOrDefault(v => v.Length > 0) ?? "";
        if (version.Length == 0 && chosen is not null)
        {
            foreach (var executable in new[] { "LGS.exe", "LCore.exe" })
            {
                var file = System.IO.Path.Combine(chosen, executable);
                if (!File.Exists(file))
                    continue;
                version = FileVersionInfo.GetVersionInfo(file).ProductVersion ?? "";
                if (version.Length > 0)
                    break;
            }
        }

        var installed = candidates.Count > 0 || chosen is not null || File.Exists(settings);
        if (!installed)
            evidence.Add(Translator.T("Keine LGS-Installation gefunden"));

        return new LgsInstallation(
            installed, version, chosen ?? "", evidence, components, settings, errors);
    }

    private static List<Candidate> ReadUninstallEntries()
    {
        var result = new List<Candidate>();
        var roots = new List<(RegistryHive Hive, RegistryView View, string Path)>
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (RegistryHive.LocalMachine, RegistryView.Registry32,
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (RegistryHive.CurrentUser, RegistryView.Default,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        };

        foreach (var root in roots)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(root.Hive, root.View);
                using var key = baseKey.OpenSubKey(root.Path);
                if (key is null)
                    continue;

                foreach (var name in key.GetSubKeyNames())
                {
                    using var entry = key.OpenSubKey(name);
                    if (entry is null)
                        continue;

                    var display = entry.GetValue("DisplayName")?.ToString() ?? "";
                    if (!display.Contains("Logitech Gaming Software", StringComparison.OrdinalIgnoreCase)
                        && !display.StartsWith("LGS ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var install = entry.GetValue("InstallLocation")?.ToString() ?? "";
                    if (install.Length == 0)
                    {
                        var uninstall = entry.GetValue("UninstallString")?.ToString() ?? "";
                        var match = System.Text.RegularExpressions.Regex.Match(
                            uninstall, @"""?(?<dir>[^""]+)\\uninstallhlpr\.exe",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (match.Success)
                            install = match.Groups["dir"].Value;
                    }

                    result.Add(new Candidate(
                        display,
                        entry.GetValue("DisplayVersion")?.ToString() ?? "",
                        install,
                        $"{root.Hive}\\{root.View}\\Uninstall\\{name}"));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or ArgumentException or PlatformNotSupportedException)
            {
                // Registry views are best effort; other views can still supply the answer.
            }
        }

        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Logitech\Logitech Gaming Software");
                if (key is null)
                    continue;
                var path = key.GetValue("InstallDir")?.ToString()
                    ?? key.GetValue("InstallLocation")?.ToString() ?? "";
                var version = key.GetValue("Version")?.ToString()
                    ?? key.GetValue("DisplayVersion")?.ToString() ?? "";
                if (path.Length > 0 || version.Length > 0)
                    result.Add(new Candidate("Logitech Gaming Software", version, path, $"{hive}\\Software\\Logitech"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or ArgumentException or PlatformNotSupportedException)
            {
                // Optional source.
            }
        }

        return result.DistinctBy(c => (c.Name, c.InstallLocation, c.Source)).ToList();
    }
}

internal sealed record AppletRecord(
    string Id,
    string FriendlyName,
    string Name,
    string ExecutablePath,
    string? Version,
    string Source,
    bool Autostartable,
    bool Enabled,
    IReadOnlyList<string> Dependencies,
    IReadOnlyList<string> DeclaredDependencies,
    IReadOnlyList<string> RegistrationKeys,
    string? Error)
{
    /// <summary>A record is usable when its executable exists and no blocking metadata error was found.</summary>
    public bool Supported => Error is null && File.Exists(ExecutablePath);
}

/// <summary>
/// Inventarisiert LGS-Applets aus settings.json und den bekannten Applet-Ordnern. Jede
/// appFriendlyName bleibt eine eigene Identität, auch wenn mehrere auf dieselbe EXE zeigen.
/// </summary>
internal static class AppletInventory
{
    public static IReadOnlyList<AppletRecord> Read(PathLayout layout, LgsInstallation lgs)
    {
        var result = new List<AppletRecord>();
        var settings = lgs.SettingsPath;

        if (File.Exists(settings))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(settings));
                var root = document.RootElement;
                if (root.TryGetProperty("lcd", out var lcd)
                    && lcd.ValueKind == JsonValueKind.Object
                    && lcd.TryGetProperty("applets", out var applets)
                    && applets.ValueKind == JsonValueKind.Object)
                {
                    var enabled = ReadEnabled(lcd);
                    foreach (var entry in applets.EnumerateObject())
                    {
                        var properties = entry.Value;
                        if (properties.ValueKind != JsonValueKind.Object)
                            continue;

                        var friendly = Text(properties, "name");
                        var appPath = Text(properties, "appPath");
                        var auto = properties.TryGetProperty("autostartable", out var autoValue)
                            && autoValue.ValueKind == JsonValueKind.True;
                        var isEnabled = enabled is null
                            || enabled.Contains(entry.Name);

                        var declared = properties.TryGetProperty("dependencies", out var dependencies)
                            && dependencies.ValueKind == JsonValueKind.Array
                                ? dependencies.EnumerateArray()
                                    .Where(v => v.ValueKind == JsonValueKind.String)
                                    .Select(v => v.GetString()!)
                                    .ToArray()
                                : [];

                        string? error = null;
                        if (appPath.Length == 0)
                            error = Translator.T("Kein appPath in den LGS-Metadaten");
                        else if (!File.Exists(appPath))
                            error = Translator.T("Applet-Datei fehlt: ") + appPath;
                        else if (!auto)
                            error = Translator.T("Applet ist nicht autostartfähig");

                        var fullPath = appPath.Length > 0
                            ? SafeFullPath(appPath)
                            : "";
                        var imports = fullPath.Length > 0 ? PeImports.Read(fullPath) : [];
                        var keys = properties.EnumerateObject()
                            .Select(p => $"{entry.Name}.{p.Name}")
                            .ToArray();

                        result.Add(new AppletRecord(
                            entry.Name,
                            friendly,
                            friendly.Length > 0
                                ? $"{friendly} ({System.IO.Path.GetFileNameWithoutExtension(fullPath)})"
                                : System.IO.Path.GetFileNameWithoutExtension(fullPath),
                            fullPath,
                            fullPath.Length > 0 && File.Exists(fullPath)
                                ? FileVersionInfo.GetVersionInfo(fullPath).FileVersion
                                : null,
                            "LGS settings.json",
                            auto,
                            isEnabled,
                            declared.Concat(imports).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                            declared,
                            keys,
                            error));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // The detector records the settings file, the migration report records the error.
            }
        }

        foreach (var directory in AppletDirectories(layout, lgs))
        {
            if (!Directory.Exists(directory))
                continue;

            try
            {
                foreach (var executable in Directory.EnumerateFiles(directory, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    var full = SafeFullPath(executable);
                    if (result.Any(item => string.Equals(item.ExecutablePath, full, StringComparison.OrdinalIgnoreCase)
                        && item.Source.StartsWith("LGS", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var stem = System.IO.Path.GetFileNameWithoutExtension(full);
                    result.Add(new AppletRecord(
                        stem, stem, stem, full,
                        FileVersionInfo.GetVersionInfo(full).FileVersion,
                        "Applet-Verzeichnis", true, true, PeImports.Read(full), [], [], null));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Unreadable directories are reported by the detector evidence, not by an exception.
            }
        }

        return result
            .GroupBy(item => $"{item.Id}|{item.ExecutablePath}|{item.Name}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IEnumerable<string> AppletDirectories(PathLayout layout, LgsInstallation lgs)
    {
        if (lgs.Path.Length > 0)
            yield return System.IO.Path.Combine(lgs.Path, "Applets");

        if (layout.UseRegistry)
        {
            foreach (var variable in new[] { "ProgramFiles", "ProgramFiles(x86)" })
            {
                var root = Environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrEmpty(root))
                    yield return System.IO.Path.Combine(root, "Logitech Gaming Software", "Applets");
            }
        }
    }

    private static HashSet<string>? ReadEnabled(JsonElement lcd)
    {
        if (!lcd.TryGetProperty("devices", out var devices)
            || devices.ValueKind != JsonValueKind.Object
            || !devices.TryGetProperty("Logitech.Gaming.Keyboard.G19", out var keyboard)
            || !keyboard.TryGetProperty("applets", out var states)
            || states.ValueKind != JsonValueKind.Object)
            return null;

        return states.EnumerateObject()
            .Where(state => state.Value.ValueKind == JsonValueKind.Object
                && state.Value.TryGetProperty("enabled", out var flag)
                && flag.ValueKind == JsonValueKind.True)
            .Select(state => state.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static string SafeFullPath(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path.Replace('/', '\\'));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}

/// <summary>Reads the PE import table without any external tool.</summary>
internal static class PeImports
{
    public static IReadOnlyList<string> Read(string path)
    {
        var result = new List<string>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var pe = new PEReader(stream);
            var headers = pe.PEHeaders;
            var directory = headers.PEHeader?.ImportTableDirectory;
            if (directory is null || directory.Value.Size == 0 || headers.SectionHeaders.Length == 0)
                return [];

            var offset = RvaToOffset(headers.SectionHeaders, directory.Value.RelativeVirtualAddress);
            if (offset < 0)
                return [];

            stream.Position = offset;
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
            var count = directory.Value.Size / 20;
            for (var i = 0; i < count; i++)
            {
                var descriptor = reader.ReadBytes(20);
                if (descriptor.Length < 20)
                    break;
                var nameRva = BitConverter.ToInt32(descriptor, 12);
                if (nameRva == 0)
                    break;

                var nameOffset = RvaToOffset(headers.SectionHeaders, nameRva);
                if (nameOffset < 0)
                    continue;

                var saved = stream.Position;
                stream.Position = nameOffset;
                var name = new StringBuilder();
                int value;
                while ((value = stream.ReadByte()) > 0 && name.Length < 260)
                    name.Append((char)value);
                stream.Position = saved;

                if (name.Length > 0)
                    result.Add(name.ToString());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or BadImageFormatException or InvalidOperationException)
        {
            // Non-PE files simply have no discoverable imports.
        }

        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static int RvaToOffset(System.Collections.Generic.IReadOnlyList<SectionHeader> sections, int rva)
    {
        foreach (var section in sections)
        {
            var size = Math.Max(section.VirtualSize, section.SizeOfRawData);
            if (rva >= section.VirtualAddress && rva < section.VirtualAddress + size)
                return section.PointerToRawData + (rva - section.VirtualAddress);
        }
        return -1;
    }
}
