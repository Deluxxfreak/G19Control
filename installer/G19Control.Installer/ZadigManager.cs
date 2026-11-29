using System.Diagnostics;
using System.Security.Principal;
using G19Control.Localization;

namespace G19Control.Installer;

internal sealed record ZadigDeployment(string Executable, string Directory, string Source);

/// <summary>
/// Locates, deploys and starts the bundled Zadig GUI. Zadig has no supported CLI install,
/// so the installer prepares zadig.ini, starts the verified binary and verifies the binding
/// itself afterwards. Only the G19 LCD interface may be selected by the user.
/// </summary>
internal static class ZadigManager
{
    internal const string ExpectedSha256 =
        "4ECAA95DF3DA3621486A043AEF8B3050B8BAFE7C901402871E816229EF82039B";

    private const string ExeName = "zadig.exe";
    private const string RelativeFolder = "Tools/Zadig";
    private const string DefaultTimeoutSeconds = "600";

    private const string DefaultIni = """
        # G19Control 1.0: vorbereitete Zadig-Oberfläche für VID_046D&PID_C229&MI_00.
        # Zadig ist GUI-only. Der Klick auf "Install Driver" bleibt bewusst erforderlich.
        [general]
        advanced_mode=true
        exit_on_success=true

        [device]
        list_all=true
        include_hubs=false

        [driver]
        default_driver=2
        extract_only=false
        default_dir=C:\ProgramData\G19Control\Zadig
        """;

    private const string DefaultPreset = """
        # Optionales Preset: Device -> Load Preset Device ... -> g19-mi00.cfg
        [device]
        VID = 0x046D
        PID = 0xC229
        MI = 0x00
        """;

    /// <summary>Bundled copy first, then installed copy, PATH and known program folders.</summary>
    public static ZadigDeployment? Deploy(PathLayout layout, Options options, Reporter reporter)
    {
        if (options.Has("zadig") && options.Has("no-zadig"))
        {
            reporter.Error(Translator.T("--zadig und --no-zadig schließen sich gegenseitig aus."));
            return null;
        }
        if (options.Has("no-zadig"))
        {
            reporter.Info(Translator.T("Zadig wurde mit --no-zadig deaktiviert."));
            return null;
        }

        var explicitPath = options.Get("zadig-path");
        var payload = Path.GetFullPath(options.Get("payload")
            ?? Path.Combine(AppContext.BaseDirectory, "payload"));
        var targets = new List<(string Path, bool Bundled)>
        {
            (explicitPath is null ? "" : Path.GetFullPath(explicitPath), false),
            (Path.Combine(payload, RelativeFolder.Replace('/', Path.DirectorySeparatorChar), ExeName), true),
            (Path.Combine(AppContext.BaseDirectory, RelativeFolder.Replace('/', Path.DirectorySeparatorChar), ExeName), true),
            (Path.Combine(layout.AppDir, RelativeFolder.Replace('/', Path.DirectorySeparatorChar), ExeName), true),
        };
        foreach (var folder in SearchFolders())
            targets.Add((Path.Combine(folder, ExeName), false));

        string? source = null;
        var bundled = false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in targets)
        {
            if (candidate.Path.Length == 0 || !seen.Add(candidate.Path) || !File.Exists(candidate.Path))
                continue;
            source = candidate.Path;
            bundled = candidate.Bundled;
            break;
        }

        if (source is null)
        {
            reporter.Error(Translator.T("Zadig nicht gefunden. Erwartet: payload/Tools/Zadig/zadig.exe"));
            return null;
        }

        string sourceHash;
        try
        {
            sourceHash = Fs.Sha256(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reporter.Error(Translator.TFormat($"Zadig nicht lesbar: {source}: {ex.Message}"));
            return null;
        }

        var pinned = string.Equals(sourceHash, ExpectedSha256, StringComparison.OrdinalIgnoreCase);
        if (bundled && !pinned)
        {
            reporter.Error(Translator.TFormat($"Mitgeliefertes Zadig hat eine unerwartete Prüfsumme: {sourceHash}"));
            return null;
        }
        reporter.Info(Translator.TFormat($"Zadig gefunden: {source} · SHA256={sourceHash}")
            + (pinned ? Translator.T(" · geprüfte Version 2.9.788") : " · externe Version"));

        var directory = Path.Combine(layout.AppDir, RelativeFolder.Replace('/', Path.DirectorySeparatorChar));
        var executable = Path.Combine(directory, ExeName);
        if (options.Has("dry-run"))
        {
            reporter.Info(Translator.T("Trockenlauf: Zadig würde nach ") + executable
                + Translator.T(" bereitgestellt."));
            return new ZadigDeployment(executable, directory, source);
        }

        try
        {
            Directory.CreateDirectory(directory);
            if (!File.Exists(executable)
                || !string.Equals(Fs.Sha256(executable), sourceHash, StringComparison.OrdinalIgnoreCase))
            {
                var error = Fs.CopyVerified(source, executable);
                if (error is not null)
                {
                    reporter.Error(Translator.T("Zadig konnte nicht bereitgestellt werden: ") + error);
                    return null;
                }
            }

            CopyConfig(payload, Path.GetDirectoryName(source)!, directory, "zadig.ini", DefaultIni, reporter);
            CopyConfig(payload, Path.GetDirectoryName(source)!, directory, "g19-mi00.cfg", DefaultPreset, reporter);
            foreach (var name in new[] { "README.md", "LICENSE-GPLv3.txt", "LICENSE-LGPLv3.txt" })
                CopyConfig(payload, Path.GetDirectoryName(source)!, directory, name, null, reporter);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            reporter.Error(Translator.T("Zadig-Bereitstellung fehlgeschlagen: ") + ex.Message);
            return null;
        }

        reporter.Info(Translator.T("Zadig bereitgestellt: ") + executable);
        return new ZadigDeployment(executable, directory, source);
    }

    /// <summary>Starts the GUI and waits for the user's click. Verification happens in DriverManager.</summary>
    public static bool Run(ZadigDeployment deployment, Options options, Reporter reporter)
    {
        reporter.Info(Translator.T("Zadig-GUI wird geöffnet. Bitte VID 046D / PID C229 / MI 00 auswählen,"));
        reporter.Info(Translator.T("Treiber libusbK prüfen und 'Install Driver' klicken. Danach schließt Zadig sich."));
        reporter.Info("Optionales Preset: Device -> Load Preset Device ... -> g19-mi00.cfg");

        var start = new ProcessStartInfo(deployment.Executable)
        {
            UseShellExecute = true,
            WorkingDirectory = deployment.Directory,
        };
        if (!IsAdministrator())
            start.Verb = "runas";

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                reporter.Error(Translator.T("Zadig konnte nicht gestartet werden."));
                return false;
            }

            if (!int.TryParse(options.Get("zadig-timeout") ?? DefaultTimeoutSeconds,
                    out var seconds) || seconds <= 0)
                seconds = int.Parse(DefaultTimeoutSeconds);

            if (!process.WaitForExit(seconds * 1000))
            {
                reporter.Error(Translator.TFormat($"Zadig wurde nach {seconds} s nicht beendet. Bitte den Vorgang in der GUI abschließen"));
                reporter.Error(Translator.T("und 'g19install driver --install --zadig' erneut ausführen. Treiber nicht verifiziert."));
                return false;
            }
            reporter.Info(Translator.T("Zadig beendet (Exit=") + process.ExitCode + ").");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            reporter.Error(Translator.T("Zadig-Start fehlgeschlagen: ") + ex.Message);
            return false;
        }
    }

    private static void CopyConfig(
        string payload, string sourceDirectory, string targetDirectory,
        string name, string? fallbackContent, Reporter reporter)
    {
        var target = Path.Combine(targetDirectory, name);
        if (File.Exists(target))
            return;

        var source = Path.Combine(payload, RelativeFolder.Replace('/', Path.DirectorySeparatorChar), name);
        if (!File.Exists(source))
            source = Path.Combine(sourceDirectory, name);
        if (File.Exists(source))
        {
            var error = Fs.CopyIfMissing(source, target);
            if (error is not null)
                reporter.Warn(Translator.TFormat($"Zadig-Konfiguration {name} nicht kopiert: {error}"));
            return;
        }

        if (fallbackContent is null)
        {
            reporter.Warn(Translator.TFormat($"Zadig-Begleitdatei {name} fehlt in der Installationsquelle."));
            return;
        }
        File.WriteAllText(target, fallbackContent);
        reporter.Info($"Zadig-Konfiguration erzeugt: {target}");
    }

    private static IEnumerable<string> SearchFolders()
    {
        var folders = new List<string>();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (programFiles.Length > 0)
            folders.Add(Path.Combine(programFiles, "Zadig"));
        var programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
        if (!string.IsNullOrWhiteSpace(programFilesX86))
            folders.Add(Path.Combine(programFilesX86!, "Zadig"));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length > 0)
            folders.Add(Path.Combine(local, "Zadig"));

        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(
                     Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var folder = entry.Trim('"');
            if (folder.Length > 0 && Path.IsPathRooted(folder))
                folders.Add(folder);
        }
        return folders;
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
