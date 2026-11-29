using System.Reflection.PortableExecutable;
using G19Control.Localization;

namespace G19Control.Installer;

internal sealed class AppletStatus
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public string Path { get; set; } = "";
    public bool BackedUp { get; set; }
    public bool Registered { get; set; }
    public bool StaticProbeOk { get; set; }
    public List<string> Issues { get; set; } = [];
}

internal sealed class MigrationReport
{
    public string Timestamp { get; set; } = "";
    public bool LgsInstalled { get; set; }
    public string LgsVersion { get; set; } = "";
    public string LgsPath { get; set; } = "";
    public string SettingsPath { get; set; } = "";
    public string BackupPath { get; set; } = "";
    public string RegistrationPath { get; set; } = "";
    public int AppletsFound { get; set; }
    public int AppletsBackedUp { get; set; }
    public int AppletsRegistered { get; set; }
    public int AppletsUnsupported { get; set; }
    public List<string> Errors { get; set; } = [];
    public List<AppletStatus> Applets { get; set; } = [];

    public string ToText()
    {
        var lines = new List<string>
        {
            Translator.T("G19Control 1.0 – LGS-Migrationsbericht"),
            "Zeitpunkt: " + Timestamp,
            Translator.T("LGS installiert: ") + (LgsInstalled ? Translator.T("ja") : Translator.T("nein")),
            "LGS-Version: " + (LgsVersion.Length > 0 ? LgsVersion : Translator.T("nicht ermittelbar")),
            "LGS-Pfad: " + (LgsPath.Length > 0 ? LgsPath : Translator.T("nicht ermittelbar")),
            Translator.T("LGS-Einstellungen: ") + SettingsPath,
            Translator.T("Applets gefunden: ") + AppletsFound,
            Translator.T("Applets erfolgreich gesichert: ") + AppletsBackedUp,
            Translator.T("Applets in G19Control registriert: ") + AppletsRegistered,
            Translator.T("Applets nicht unterstützt/fehlerhaft: ") + AppletsUnsupported,
            Translator.T("Sicherung: ") + BackupPath,
            "Applet-Register: " + RegistrationPath,
            "",
            "Einzelne Applets:",
        };

        foreach (var applet in Applets)
        {
            lines.Add(Translator.TFormat($"  {applet.Id} | {applet.FriendlyName} | gesichert={applet.BackedUp}")
                + Translator.TFormat($" | registriert={applet.Registered} | statisch_geprüft={applet.StaticProbeOk}"));
            lines.Add(Translator.T("    Datei: ") + applet.Path);
            foreach (var issue in applet.Issues)
                lines.Add(Translator.T("    Problem: ") + issue);
        }

        if (Errors.Count > 0)
        {
            lines.Add("");
            lines.Add(Translator.T("Fehler:"));
            lines.AddRange(Errors.Select(e => "  " + e));
        }

        lines.Add("");
        lines.Add(Translator.T("Hinweis: Die tatsächliche Ausführbarkeit wird erst beim Start durch den"));
        lines.Add(Translator.T("G19Control-LGS-Shim mit angeschlossener Hardware festgestellt. Dieser Bericht"));
        lines.Add(Translator.T("behauptet keine erfolgreiche Ausführung, sondern nur Sicherung und Registrierung."));
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}

internal sealed class RegisteredApplet
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string LgsId { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public string AppPath { get; set; } = "";
}

internal sealed class RegisteredCatalog
{
    public int Version { get; set; } = 1;
    public string Source { get; set; } = "LGS-Migration";
    public string Backup { get; set; } = "";
    public List<RegisteredApplet> Applets { get; set; } = [];
}

/// <summary>
/// Backs up LGS applets without touching the originals, then adds compatible identities to the
/// catalog consumed by the existing G19Control applet loader. Backup, registration and static
/// executability stay separate steps and are reported separately.
/// </summary>
internal static class AppletMigrator
{
    public static MigrationReport Migrate(
        PathLayout layout,
        LgsInstallation lgs,
        IReadOnlyList<AppletRecord> applets,
        Reporter reporter)
    {
        var report = new MigrationReport
        {
            Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            LgsInstalled = lgs.Installed,
            LgsVersion = lgs.Version,
            LgsPath = lgs.Path,
            SettingsPath = lgs.SettingsPath,
            RegistrationPath = layout.RegisteredAppletsPath,
            AppletsFound = applets.Count,
        };

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var backup = System.IO.Path.Combine(layout.BackupRoot, stamp);
        var suffix = 1;
        while (Directory.Exists(backup))
            backup = System.IO.Path.Combine(layout.BackupRoot, $"{stamp}-{suffix++}");
        report.BackupPath = backup;

        Directory.CreateDirectory(backup);
        Fs.WriteJson(System.IO.Path.Combine(backup, "lgs-installation.json"), new
        {
            lgs.Installed,
            lgs.Version,
            lgs.Path,
            lgs.Evidence,
            lgs.Components,
            lgs.SettingsPath,
            CapturedAt = report.Timestamp,
        });

        if (File.Exists(lgs.SettingsPath))
        {
            var error = Fs.CopyVerified(
                lgs.SettingsPath, System.IO.Path.Combine(backup, "Metadata", "settings.json"));
            if (error is not null)
                report.Errors.Add(Translator.T("LGS-Einstellungen konnten nicht gesichert werden: ") + error);
        }
        else if (lgs.Installed)
        {
            report.Errors.Add(Translator.T("LGS-Einstellungsdatei nicht gefunden: ") + lgs.SettingsPath);
        }

        foreach (var applet in applets)
        {
            var status = new AppletStatus
            {
                Id = applet.Id,
                Name = applet.Name,
                FriendlyName = applet.FriendlyName,
                Path = applet.ExecutablePath,
            };

            try
            {
                var folder = System.IO.Path.Combine(backup, "Applets", Fs.SafeName(applet.Id));
                Directory.CreateDirectory(folder);

                if (!File.Exists(applet.ExecutablePath))
                {
                    status.Issues.Add(Translator.T("Applet-Datei fehlt: ") + applet.ExecutablePath);
                }
                else
                {
                    var issue = Fs.CopyVerified(
                        applet.ExecutablePath,
                        System.IO.Path.Combine(folder, System.IO.Path.GetFileName(applet.ExecutablePath)));
                    if (issue is not null)
                        status.Issues.Add(issue);
                }

                var directory = applet.ExecutablePath.Length > 0
                    ? System.IO.Path.GetDirectoryName(applet.ExecutablePath) ?? ""
                    : "";
                var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (var dependency in applet.Dependencies)
                {
                    var source = System.IO.Path.Combine(directory, dependency);
                    if (!File.Exists(source))
                        continue;
                    var error = Fs.CopyVerified(source, System.IO.Path.Combine(folder, dependency));
                    if (error is not null)
                        status.Issues.Add(error);
                    else
                        copied[dependency] = Fs.Sha256(source);
                }

                // Only dependencies explicitly declared in the LGS metadata can block takeover.
                // PE imports such as api-ms-win-* are resolved by the Windows loader at runtime.
                foreach (var dependency in applet.DeclaredDependencies)
                {
                    var source = System.IO.Path.Combine(directory, dependency);
                    var system = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.System), dependency);
                    if (!File.Exists(source) && !File.Exists(system))
                        status.Issues.Add(Translator.T("Abhängigkeit nicht gefunden: ") + dependency);
                }

                if (directory.Length > 0 && Directory.Exists(directory))
                {
                    var stem = System.IO.Path.GetFileNameWithoutExtension(applet.ExecutablePath);
                    foreach (var pattern in new[] { stem + ".config", stem + ".ini", stem + ".json" })
                    {
                        foreach (var source in Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly))
                        {
                            var name = System.IO.Path.GetFileName(source);
                            var error = Fs.CopyVerified(source, System.IO.Path.Combine(folder, name));
                            if (error is not null)
                                status.Issues.Add(error);
                            else
                                copied[name] = Fs.Sha256(source);
                        }
                    }
                }

                var files = Directory.Exists(folder)
                    ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                    : [];
                status.BackedUp = files.Length > 0
                    && status.Issues.All(issue => issue.StartsWith(Translator.T("Abhängigkeit nicht gefunden"), StringComparison.Ordinal));

                Fs.WriteJson(System.IO.Path.Combine(folder, "manifest.json"), new
                {
                    applet.Id,
                    applet.FriendlyName,
                    applet.Name,
                    OriginalPath = applet.ExecutablePath,
                    applet.Version,
                    applet.Source,
                    applet.Autostartable,
                    applet.Enabled,
                    applet.Dependencies,
                    applet.RegistrationKeys,
                    LgsPath = lgs.Path,
                    BackedUpAt = report.Timestamp,
                    Files = files.Select(f => new
                    {
                        Name = System.IO.Path.GetFileName(f),
                        Sha256 = Fs.Sha256(f),
                    }),
                });

                var probe = Probe(applet);
                status.StaticProbeOk = probe.Ok;
                if (!probe.Ok)
                    status.Issues.Add(probe.Reason);

                if (status.BackedUp && status.StaticProbeOk && applet.Supported)
                    status.Registered = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or ArgumentException or NotSupportedException)
            {
                status.Issues.Add(Translator.T("Sicherung fehlgeschlagen: ") + ex.Message);
            }

            report.Applets.Add(status);
        }

        report.AppletsBackedUp = report.Applets.Count(a => a.BackedUp);
        report.AppletsRegistered = Register(layout, backup, report.Applets, report, reporter);
        report.AppletsUnsupported = report.Applets.Count(a => !a.Registered);

        Fs.WriteJson(layout.ReportJson, report);
        Fs.WriteJson(System.IO.Path.Combine(backup, "migration-report.json"), report);
        WriteReportFile(layout.ReportText, report);
        WriteReportFile(System.IO.Path.Combine(backup, "migration-report.txt"), report);

        reporter.Info(Translator.TFormat($"LGS-Migration: {report.AppletsFound} gefunden, ")
            + Translator.TFormat($"{report.AppletsBackedUp} gesichert, {report.AppletsRegistered} registriert, ")
            + Translator.TFormat($"{report.AppletsUnsupported} nicht übernommen."));
        reporter.Info(Translator.T("Migrationsbericht: ") + layout.ReportText);
        reporter.Info("LGS-Sicherung: " + backup);

        return report;
    }

    /// <summary>Static check only. A running shim with hardware is required for dynamic proof.</summary>
    private static (bool Ok, string Reason) Probe(AppletRecord applet)
    {
        if (!File.Exists(applet.ExecutablePath))
            return (false, Translator.T("Keine ausführbare Datei vorhanden"));

        try
        {
            using var stream = new FileStream(
                applet.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var pe = new PEReader(stream);
            var machine = pe.PEHeaders.CoffHeader.Machine;
            if (machine is not (Machine.I386 or Machine.Amd64 or Machine.Arm64))
                return (false, Translator.T("Unbekannte PE-Architektur: ") + machine);

            var directory = System.IO.Path.GetDirectoryName(applet.ExecutablePath) ?? "";
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            // Only explicitly declared dependencies block registration. PE imports are recorded
            // as metadata because managed assemblies import loader DLLs that are never shipped.
            foreach (var dependency in applet.DeclaredDependencies)
            {
                if (File.Exists(System.IO.Path.Combine(directory, dependency))
                    || File.Exists(System.IO.Path.Combine(system, dependency)))
                    continue;
                return (false, Translator.T("Deklarierte Abhängigkeit fehlt: ") + dependency);
            }
            return (true, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or BadImageFormatException or InvalidOperationException)
        {
            return (false, Translator.T("PE-Prüfung fehlgeschlagen: ") + ex.Message);
        }
    }

    private static int Register(
        PathLayout layout,
        string backup,
        IReadOnlyList<AppletStatus> statuses,
        MigrationReport report,
        Reporter reporter)
    {
        var existing = Fs.ReadJson<RegisteredCatalog>(layout.RegisteredAppletsPath)
            ?? new RegisteredCatalog();
        var registeredIds = statuses.Where(s => s.Registered)
            .Select(s => s.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var merged = existing.Applets
            .Where(a => !registeredIds.Contains(a.Id))
            .ToList();

        foreach (var status in statuses.Where(s => s.Registered))
        {
            var folder = System.IO.Path.Combine(backup, "Applets", Fs.SafeName(status.Id));
            var executable = Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (executable is null)
            {
                status.Registered = false;
                status.Issues.Add(Translator.T("Registrierung ohne gesicherte EXE nicht möglich"));
                continue;
            }

            merged.Add(new RegisteredApplet
            {
                Id = status.Id,
                Name = status.Name,
                LgsId = status.Id,
                FriendlyName = status.FriendlyName,
                AppPath = executable,
            });
        }

        var catalog = new RegisteredCatalog
        {
            Version = 1,
            Source = "LGS-Migration",
            Backup = backup,
            Applets = merged,
        };

        try
        {
            Fs.WriteJson(layout.RegisteredAppletsPath, catalog);
            var verify = Fs.ReadJson<RegisteredCatalog>(layout.RegisteredAppletsPath);
            if (verify is null || verify.Applets.Count != merged.Count)
            {
                report.Errors.Add(Translator.T("Applet-Register konnte nicht verifiziert werden"));
                return 0;
            }
            return statuses.Count(s => s.Registered);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            report.Errors.Add(Translator.T("Applet-Register nicht schreibbar: ") + ex.Message);
            reporter.Error(Translator.T("Applet-Register nicht schreibbar: ") + ex.Message);
            return 0;
        }
    }

    private static void WriteReportFile(string path, MigrationReport report)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, report.ToText());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(Translator.T("Migrationsbericht nicht schreibbar: ") + ex.Message);
        }
    }
}
