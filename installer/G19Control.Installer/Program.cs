using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using G19Control.Localization;

namespace G19Control.Installer;

internal static class Program
{
    private const string Version = "1.0.1";

    private static int Main(string[] args)
    {
        var options = Options.Parse(args, 1, out var command);
        Translator.Initialize(options.Get("language"));
        var reporter = new Reporter();

        try
        {
            return command.ToLowerInvariant() switch
            {
                "help" or "--help" or "-h" => Help(),
                "version" => VersionCommand(),
                "inventory" => Inventory(options, reporter),
                "report" => Report(options, reporter),
                "install" => RunElevated(args, () =>
                    InstallerActions.Install(PathLayout.From(options), options, reporter)),
                "uninstall" => RunElevated(args, () =>
                    InstallerActions.Uninstall(PathLayout.From(options), options, reporter)),
                "driver" => Driver(options, reporter),
                "bridge" => BridgeCommand(options, reporter),
                "scenarios" => ScenarioTests.Run(reporter),
                _ => Unknown(command),
            };
        }
        catch (Exception ex)
        {
            reporter.Error(ex.GetType().Name + ": " + ex.Message);
            reporter.Flush(PathLayout.From(options).LogPath);
            return 1;
        }
    }

    private static int Help()
    {
        Console.WriteLine("""
            G19Control 1.0 Installer (g19install)

            Usage:
              g19install inventory [--lgs-root DIR] [--lgs-settings FILE] [--program-data DIR]
              g19install install   [--payload DIR] [--report PATH] [--no-migrate] [--no-driver]
                                   [--bridge enable|disable] [--no-bridge]
                                   [--zadig] [--no-zadig] [--zadig-path FILE]
                                   [--zadig-timeout SECONDS] [--dry-run] [path overrides]
              g19install uninstall [--dry-run] [path overrides]
              g19install driver --status | --install [--inf FILE] [--zadig | --no-zadig]
                                   [--zadig-path FILE] [--zadig-timeout SECONDS] | --restore | --capture
              g19install bridge --status | --enable | --disable [--bridge-dir DIR]
              g19install report
              g19install scenarios
              g19install version

            Path overrides (mainly for tests): --program-files --program-data --appdata
            --localappdata --lgs-root --lgs-settings

            Zadig 2.9.788 is bundled in payload/Tools/Zadig. If the silent pnputil path
            cannot prove success, the installer starts the prepared Zadig GUI and verifies
            MI_00 = libusbK afterwards. --zadig forces that GUI path; --no-zadig disables it.
            Zadig is GUI-only: one click on 'Install Driver' is still required.

            LGS applet bridge: the first install asks once; an active bridge is detected and is
            never asked about again. A decline leaves the registry untouched. The choice can be
            changed later in G19Control settings. Both the installer ZIP and the portable ZIP
            carry g19bridge.exe for this; G19Control itself never runs with permanent admin rights.

            install/uninstall/driver --install/--restore and bridge --enable/--disable request
            administrator rights themselves. inventory/report/scenarios/driver --status and
            bridge --status never need elevation.
            """);
        return 0;
    }

    private static int VersionCommand()
    {
        Console.WriteLine(Version);
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine(Translator.T("Unbekannter Befehl: ") + command);
        return 2;
    }

    private static int Inventory(Options options, Reporter reporter)
    {
        var layout = PathLayout.From(options);
        var lgs = LgsDetector.Detect(layout);
        reporter.Info(Translator.TFormat($"LGS installiert: {(lgs.Installed ? Translator.T("ja") : Translator.T("nein"))}"));
        reporter.Info($"Version: {(lgs.Version.Length > 0 ? lgs.Version : "unbekannt")}");
        reporter.Info($"Pfad: {(lgs.Path.Length > 0 ? lgs.Path : "unbekannt")}");
        reporter.Info(Translator.TFormat($"Einstellungen: {lgs.SettingsPath}"));
        foreach (var evidence in lgs.Evidence)
            reporter.Info("Nachweis: " + evidence);
        foreach (var component in lgs.Components)
            reporter.Info("Komponente: " + component);

        var applets = AppletInventory.Read(layout, lgs);
        reporter.Info($"Applets: {applets.Count}");
        foreach (var applet in applets)
        {
            reporter.Info($"  {applet.Id} | {applet.Name} | {applet.ExecutablePath}");
            reporter.Info(Translator.TFormat($"    Version={applet.Version ?? "?"} · aktiv={applet.Enabled}")
                + Translator.TFormat($" · autostart={applet.Autostartable} · Quelle={applet.Source}"));
            foreach (var dependency in applet.Dependencies)
                reporter.Info(Translator.T("    Abhängigkeit: ") + dependency);
            foreach (var key in applet.RegistrationKeys)
                reporter.Info(Translator.T("    Registrierung: ") + key);
            if (applet.Error is not null)
                reporter.Warn("    Problem: " + applet.Error);
        }
        return 0;
    }

    private static int Report(Options options, Reporter reporter)
    {
        var path = options.Get("path") ?? PathLayout.From(options).ReportJson;
        var report = Fs.ReadJson<MigrationReport>(path);
        if (report is null)
        {
            reporter.Error(Translator.T("Kein Migrationsbericht: ") + path);
            return 1;
        }
        Console.Write(report.ToText());
        return 0;
    }

    private static int Driver(Options options, Reporter reporter)
    {
        var layout = PathLayout.From(options);
        if (options.Has("status") || options.Get("action") == "status")
        {
            DriverManager.PrintStatus(reporter);
            return 0;
        }

        if (options.Has("capture"))
        {
            DriverManager.Capture(layout);
            reporter.Info(Translator.T("Treiberzustand gesichert."));
            return 0;
        }

        if (options.Has("restore"))
            return RunElevated(Environment.GetCommandLineArgs().Skip(1).ToArray(),
                () => DriverManager.Restore(layout, reporter));

        if (options.Has("install"))
        {
            var inf = options.Get("inf");
            if (string.IsNullOrEmpty(inf))
            {
                inf = Directory.EnumerateFiles(
                        Path.Combine(AppContext.BaseDirectory, "payload", "Drivers", "libusbK"),
                        "*.inf", SearchOption.TopDirectoryOnly)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
            }
            return RunElevated(Environment.GetCommandLineArgs().Skip(1).ToArray(),
                () => DriverManager.Install(layout, inf, reporter, options.Has("dry-run"), options));
        }

        DriverManager.PrintStatus(reporter);
        reporter.Info(Translator.T("Keine Aktion angegeben. --status, --install, --restore oder --capture verwenden."));
        return 0;
    }

    /// <summary>
    /// Delegates bridge changes to the dedicated elevated helper. Status is plain output;
    /// enable/disable ask for rights inside the helper, never in the installer itself.
    /// </summary>
    private static int BridgeCommand(Options options, Reporter reporter)
    {
        var helper = Path.Combine(AppContext.BaseDirectory, "g19bridge.exe");
        if (!File.Exists(helper))
        {
            reporter.Error(Translator.T("Bridge-Hilfsprogramm fehlt: ") + helper);
            return 1;
        }

        var action = options.Has("enable") ? "enable"
            : options.Has("disable") ? "disable" : "status";
        var start = new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(action);
        var bridgeDir = options.Get("bridge-dir");
        if (bridgeDir is not null)
        {
            start.ArgumentList.Add("--bridge-dir");
            start.ArgumentList.Add(bridgeDir);
        }

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException(Translator.T("g19bridge konnte nicht gestartet werden."));
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (!string.IsNullOrWhiteSpace(output))
            Console.Write(output);
        if (!string.IsNullOrWhiteSpace(error))
            Console.Error.Write(error);
        return process.ExitCode;
    }

    internal static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static int RunElevated(string[] args, Func<bool> action)
    {
        if (IsAdministrator())
            return action() ? 0 : 2;

        var executable = Environment.ProcessPath;
        if (executable is null)
        {
            Console.Error.WriteLine(Translator.T("Elevation nicht möglich: Prozesspfad unbekannt."));
            return 2;
        }

        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        foreach (var argument in args)
            start.ArgumentList.Add(argument);

        try
        {
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null)
                return 2;
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex)
        {
            Console.Error.WriteLine(Translator.T("Administratorrechte wurden nicht gewährt: ") + ex.Message);
            return 2;
        }
    }
}
