using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using G19Control.Bridge;
using G19Control.Localization;
using Microsoft.Win32;

namespace G19Control.Installer;

internal sealed class InstallState
{
    public string Version { get; set; } = "1.0.1";
    public string InstalledAt { get; set; } = "";
    public string AppDir { get; set; } = "";
    public string Payload { get; set; } = "";
    /// <summary>Bridge choice of this install: aktiviert, deaktiviert or unverändert.</summary>
    public string LgsAppletBridge { get; set; } = Translator.T("unverändert");
    public List<string> Files { get; set; } = [];
    public Dictionary<string, string> PluginHashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal static class InstallerActions
{
    private static readonly string[] RequiredPluginFiles =
    [
        "Plugins/pr0gramm.py",
        "Plugins/pr0gramm.py.json",
        "Plugins/G19Emu/G19EmuPlugin.dll",
        "Plugins/G19Emu/libmgba.dll",
        "Plugins/G19Emu/mgba_shim.dll",
        "Plugins/G19Emu/libmgba.LICENSE",
        "Plugins/G19Emu/plugin.json",
        "Plugins/Sample/G19Control.SamplePlugin.dll",
        "Plugins/Sample/plugin.json",
    ];

    public static bool Install(PathLayout layout, Options options, Reporter reporter)
    {
        var payload = Path.GetFullPath(options.Get("payload")
            ?? Path.Combine(AppContext.BaseDirectory, "payload"));
        var dryRun = options.Has("dry-run");

        if (!ValidatePayload(payload, options, reporter))
            return false;

        var bridgeRequest = ResolveBridgeChoice(layout, options, reporter, dryRun);

        reporter.Info(Translator.T("Installationsquelle: ") + payload);
        reporter.Info(Translator.T("Ziel: ") + layout.AppDir);

        Directory.CreateDirectory(layout.AppDir);
        Directory.CreateDirectory(layout.ProgramPlugins);
        Directory.CreateDirectory(layout.ProgramApplets);
        Directory.CreateDirectory(layout.DataDir);
        Directory.CreateDirectory(layout.BackupRoot);
        Directory.CreateDirectory(layout.UserConfig);
        Directory.CreateDirectory(layout.UserPlugins);
        Directory.CreateDirectory(layout.LocalData);

        var state = new InstallState
        {
            InstalledAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            AppDir = layout.AppDir,
            Payload = payload,
        };

        var zadigDeployment = ZadigManager.Deploy(layout, options, reporter);
        if (!options.Has("no-zadig") && zadigDeployment is null)
        {
            reporter.Error(Translator.T("Zadig konnte nicht bereitgestellt werden; Installation abgebrochen."));
            reporter.Flush(layout.LogPath);
            return false;
        }
        if (zadigDeployment is not null && !dryRun)
        {
            foreach (var file in Directory.EnumerateFiles(
                         zadigDeployment.Directory, "*", SearchOption.AllDirectories))
                state.Files.Add(Path.GetRelativePath(layout.AppDir, file));
        }

        if (!dryRun)
        {
            foreach (var source in Directory.EnumerateFiles(
                         Path.Combine(payload, "Core"), "*", SearchOption.AllDirectories))
            {
                if (source.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
                    continue;
                var relative = Path.GetRelativePath(Path.Combine(payload, "Core"), source);
                var target = Path.Combine(layout.AppDir, relative);
                var error = Fs.CopyVerified(source, target);
                if (error is not null)
                {
                    reporter.Error(error);
                    return false;
                }
                state.Files.Add(relative);
            }

            foreach (var source in RequiredPluginFiles)
            {
                var origin = Path.Combine(payload, source.Replace('/', Path.DirectorySeparatorChar));
                var target = Path.Combine(layout.ProgramPlugins,
                    source["Plugins/".Length..].Replace('/', Path.DirectorySeparatorChar));
                var error = Fs.CopyVerified(origin, target);
                if (error is not null)
                {
                    reporter.Error(error);
                    return false;
                }
                state.Files.Add(Path.GetRelativePath(layout.AppDir, target));
            }

            DeployUserPlugins(payload, layout, state, reporter);
        }

        var migrationOk = true;
        if (!options.Has("no-migrate"))
        {
            var lgs = LgsDetector.Detect(layout);
            reporter.Info(Translator.TFormat($"LGS erkannt: {(lgs.Installed ? "ja" : "nein")}")
                + $" · Version={(lgs.Version.Length > 0 ? lgs.Version : "unbekannt")}"
                + $" · Pfad={(lgs.Path.Length > 0 ? lgs.Path : "unbekannt")}");
            foreach (var evidence in lgs.Evidence)
                reporter.Info("  Nachweis: " + evidence);
            if (!dryRun)
            {
                var applets = AppletInventory.Read(layout, lgs);
                reporter.Info($"Applets inventarisiert: {applets.Count}");
                foreach (var applet in applets)
                    reporter.Info($"  {applet.Id} · {applet.Name} · {applet.ExecutablePath}"
                        + (applet.Error is null ? "" : " · " + applet.Error));
                var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
                migrationOk = report.AppletsUnsupported == 0 || report.Errors.Count == 0;
            }
        }

        var driverOk = true;
        if (!options.Has("no-driver"))
        {
            var inf = Directory.EnumerateFiles(
                    Path.Combine(payload, "Drivers", "libusbK"), "*.inf", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            driverOk = DriverManager.Install(layout, inf, reporter, dryRun, options);
        }

        var bridgeOk = ApplyBridge(bridgeRequest, layout, reporter, dryRun);

        if (!dryRun)
        {
            state.LgsAppletBridge = bridgeRequest switch
            {
                true => "aktiviert",
                false => "deaktiviert",
                _ => Translator.T("unverändert"),
            };
            WriteRegistry(layout, reporter);
            WriteShortcut(layout, reporter);
            Fs.WriteJson(layout.StatePath, state);
            reporter.Info(Translator.T("Installationszustand: ") + layout.StatePath);
        }

        reporter.Flush(layout.LogPath);
        return driverOk && migrationOk && bridgeOk;
    }

    public static bool Uninstall(PathLayout layout, Options options, Reporter reporter)
    {
        var state = Fs.ReadJson<InstallState>(layout.StatePath);
        var dryRun = options.Has("dry-run");

        if (!dryRun)
        {
            // Restore the original registry values before the helper and bridge DLLs are removed.
            if (state?.LgsAppletBridge == "aktiviert")
            {
                reporter.Info(Translator.T("LGS-Applet-Bridge wird vor der Deinstallation deaktiviert."));
                if (!ApplyBridge(false, layout, reporter, dryRun: false))
                    reporter.Warn(Translator.T("Bridge konnte nicht deaktiviert werden. Bitte g19bridge.exe disable mit Admin ausführen."));
            }

            if (state is not null)
            {
                foreach (var relative in state.Files)
                {
                    var target = Path.Combine(layout.AppDir, relative);
                    if (!File.Exists(target))
                        continue;
                    try
                    {
                        File.Delete(target);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        reporter.Warn(Translator.TFormat($"Datei bleibt: {target} ({ex.Message})"));
                    }
                }

                foreach (var pair in state.PluginHashes)
                {
                    if (!File.Exists(pair.Key))
                        continue;
                    string actual;
                    try
                    {
                        actual = Fs.Sha256(pair.Key);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        reporter.Warn(Translator.TFormat($"{pair.Key} nicht prüfbar: {ex.Message}"));
                        continue;
                    }

                    if (!string.Equals(actual, pair.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        reporter.Warn(Translator.TFormat($"{pair.Key} wurde geändert und bleibt erhalten."));
                        continue;
                    }

                    try
                    {
                        File.Delete(pair.Key);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        reporter.Warn(Translator.TFormat($"{pair.Key} konnte nicht entfernt werden: {ex.Message}"));
                    }
                }

                foreach (var folder in new[] { "Sample", "G19Emu" })
                {
                    var path = Path.Combine(layout.UserPlugins, folder);
                    if (!Directory.Exists(path))
                        continue;
                    var left = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                        .Count(f => !Path.GetFileName(f).Equals("plugin.json", StringComparison.OrdinalIgnoreCase));
                    if (left == 0)
                        Directory.Delete(path, recursive: true);
                }
            }

            RemoveEmptyDirectories(layout.AppDir);
            RemoveRegistry(layout);
            RemoveShortcut(layout);
            File.Delete(layout.StatePath);
        }

        reporter.Info("Deinstallation abgeschlossen. Benutzerkonfiguration, LGS, LGS-Sicherungen");
        reporter.Info(Translator.T("und libusbK wurden nicht angefasst."));
        reporter.Flush(layout.LogPath);
        return true;
    }

    private static BridgePaths BridgePathsFor(PathLayout layout) =>
        new(layout.ProgramData, layout.AppData, Path.Combine(layout.AppDir, "Bridge"));

    private static bool BridgeActive(BridgePaths paths) =>
        new BridgeController(paths, new WindowsBridgeRegistry()).Status().Active;

    /// <summary>
    /// First install asks once. An already active bridge, an existing decision or a declined
    /// choice never leads to another question. A decline returns null: no registry access at all.
    /// </summary>
    private static bool? ResolveBridgeChoice(
        PathLayout layout, Options options, Reporter reporter, bool dryRun)
    {
        var paths = BridgePathsFor(layout);

        var requested = options.Get("bridge");
        if (requested is not null)
        {
            if (requested.Equals("enable", StringComparison.OrdinalIgnoreCase)
                || requested.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                if (!dryRun) BridgeDecisionStore.Write(paths, true, "Installer");
                return true;
            }
            if (requested.Equals("disable", StringComparison.OrdinalIgnoreCase)
                || requested.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                if (!dryRun) BridgeDecisionStore.Write(paths, false, "Installer");
                return false;
            }
            reporter.Warn(Translator.T("Unbekannte Bridge-Option: ") + requested);
            return null;
        }

        if (options.Has("no-bridge"))
        {
            reporter.Info(Translator.T("LGS-Applet-Bridge: --no-bridge, keine Registry-Änderung."));
            if (!dryRun) BridgeDecisionStore.Write(paths, false, "Installer");
            return null;
        }

        var decision = BridgeDecisionStore.Read(paths);
        if (decision?.Asked == true)
        {
            reporter.Info(Translator.TFormat($"LGS-Applet-Bridge: gespeicherte Auswahl von {decision.Source} ")
                + Translator.TFormat($"({(decision.Enabled ? Translator.T("aktiv") : Translator.T("inaktiv"))}) wird übernommen."));
            return decision.Enabled && !BridgeActive(paths) ? true : null;
        }

        var status = new BridgeController(paths, new WindowsBridgeRegistry()).Status();
        if (status.Active)
        {
            reporter.Info(Translator.T("LGS-Applet-Bridge bereits aktiv – keine erneute Abfrage."));
            if (!dryRun)
                BridgeDecisionStore.Write(paths, true, "Erkennung");
            return null;
        }

        if (File.Exists(layout.StatePath))
        {
            reporter.Info(Translator.T("LGS-Applet-Bridge: bestehende Installation, keine erneute Abfrage."));
            if (!dryRun)
                BridgeDecisionStore.Write(paths, false, "Upgrade");
            return null;
        }

        var enable = ConsolePrompts.AskBridge();
        if (!dryRun)
            BridgeDecisionStore.Write(paths, enable, "Installer");
        reporter.Info(enable
            ? Translator.T("LGS-Applet-Bridge wird aktiviert.")
            : Translator.T("LGS-Applet-Bridge abgelehnt – keine Registry-Änderung."));
        return enable ? true : null;
    }

    private static bool ApplyBridge(bool? request, PathLayout layout, Reporter reporter, bool dryRun)
    {
        if (request is null)
            return true;

        var helper = Path.Combine(layout.AppDir, "g19bridge.exe");
        if (!File.Exists(helper))
        {
            reporter.Error(Translator.T("Bridge-Hilfsprogramm fehlt: ") + helper);
            return false;
        }

        if (dryRun)
        {
            reporter.Info(Translator.TFormat($"Trockenlauf: Bridge würde {(request == true ? Translator.T("aktiviert") : Translator.T("deaktiviert"))}."));
            return true;
        }

        var start = new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(request == true ? "enable" : "disable");
        start.ArgumentList.Add("--bridge-dir");
        start.ArgumentList.Add(Path.Combine(layout.AppDir, "Bridge"));
        start.ArgumentList.Add("--program-data");
        start.ArgumentList.Add(layout.ProgramData);
        start.ArgumentList.Add("--appdata");
        start.ArgumentList.Add(layout.AppData);

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException(Translator.T("g19bridge konnte nicht gestartet werden."));
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        foreach (var line in output.Split('\n'))
        {
            var text = line.Trim();
            if (text.StartsWith("[g19bridge]", StringComparison.Ordinal))
                reporter.Info(text);
        }
        if (!string.IsNullOrWhiteSpace(error))
            reporter.Warn("g19bridge: " + error.Trim());

        var json = output.Split('\n').Select(line => line.Trim())
            .LastOrDefault(line => line.StartsWith("{", StringComparison.Ordinal));
        var result = json is null ? null : JsonSerializer.Deserialize<BridgeResult>(json, BridgeJson.Options);
        if (result is null)
        {
            reporter.Error(Translator.T("g19bridge lieferte kein auswertbares Ergebnis (Exit ") + process.ExitCode + ").");
            return false;
        }

        reporter.Info(result.Message);
        return result.Ok && process.ExitCode == 0;
    }

    private static bool ValidatePayload(string payload, Options options, Reporter reporter)
    {
        var core = Path.Combine(payload, "Core", "g19control.exe");
        if (!File.Exists(core))
        {
            reporter.Error(Translator.T("Payload unvollständig: ") + core);
            return false;
        }

        var missing = RequiredPluginFiles
            .Select(relative => Path.Combine(payload,
                relative.Replace('/', Path.DirectorySeparatorChar)))
            .Where(file => !File.Exists(file))
            .ToArray();
        if (missing.Length > 0)
        {
            reporter.Error(Translator.T("Payload unvollständig, fehlen:"));
            foreach (var file in missing)
                reporter.Error("  " + file);
            return false;
        }

        if (!options.Has("no-zadig"))
        {
            var zadigFolder = Path.Combine(payload, "Tools", "Zadig");
            var zadigExe = Path.Combine(zadigFolder, "zadig.exe");
            var companions = new[] { "zadig.ini", "g19-mi00.cfg", "README.md", "LICENSE-GPLv3.txt" };
            if (!File.Exists(zadigExe) || companions.Any(name => !File.Exists(Path.Combine(zadigFolder, name))))
            {
                reporter.Error(Translator.T("Payload unvollständig: Tools/Zadig (zadig.ini, Preset, Lizenz) fehlt."));
                return false;
            }
            var actual = Fs.Sha256(zadigExe);
            if (!string.Equals(actual, ZadigManager.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                reporter.Error(Translator.T("Zadig im Payload hat eine unerwartete Prüfsumme: ") + actual);
                return false;
            }
            reporter.Info(Translator.T("Zadig im Payload geprüft: 2.9.788, SHA256 ") + actual);
        }

        reporter.Info(Translator.T("Payload geprüft: Core + 3 Beispielplugins")
            + (options.Has("no-zadig") ? "." : " + Zadig."));
        return true;
    }

    private static void DeployUserPlugins(
        string payload, PathLayout layout, InstallState state, Reporter reporter)
    {
        var root = Path.Combine(payload, "Plugins");
        var python = Path.Combine(root, "pr0gramm.py");
        var pythonTarget = Path.Combine(layout.UserPlugins, "pr0gramm.py");
        var error = Fs.CopyVerified(python, pythonTarget);
        if (error is not null)
            reporter.Error(error);
        else
            state.PluginHashes[pythonTarget] = Fs.Sha256(pythonTarget);

        var manifest = Path.Combine(root, "pr0gramm.py.json");
        error = Fs.CopyIfMissing(manifest, Path.Combine(layout.UserPlugins, "pr0gramm.py.json"));
        if (error is not null)
            reporter.Error(error);

        foreach (var folder in new[] { "G19Emu", "Sample" })
        {
            var sourceFolder = Path.Combine(root, folder);
            var targetFolder = Path.Combine(layout.UserPlugins, folder);
            Directory.CreateDirectory(targetFolder);
            foreach (var source in Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(sourceFolder, source);
                var target = Path.Combine(targetFolder, relative);
                var isConfig = Path.GetFileName(source).EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(source).Equals("libmgba.LICENSE", StringComparison.OrdinalIgnoreCase);
                var copyError = isConfig
                    ? Fs.CopyIfMissing(source, target)
                    : Fs.CopyVerified(source, target);
                if (copyError is not null)
                {
                    reporter.Error(copyError);
                    continue;
                }
                if (!isConfig)
                    state.PluginHashes[target] = Fs.Sha256(target);
            }
        }
    }

    private static void WriteRegistry(PathLayout layout, Reporter reporter)
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(PathLayout.UninstallKey);
            if (key is null)
                throw new InvalidOperationException(Translator.T("Registry-Schlüssel nicht geöffnet."));
            key.SetValue("DisplayName", "G19Control 1.0");
            key.SetValue("DisplayVersion", "1.0.1");
            key.SetValue("Publisher", "G19Control");
            key.SetValue("InstallLocation", layout.AppDir);
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("UninstallString", "\"" + Path.Combine(AppContext.BaseDirectory, "g19install.exe")
                + "\" uninstall");
            key.SetValue("DisplayIcon", Path.Combine(layout.AppDir, "g19control.exe"));
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            reporter.Info(Translator.T("Add/Remove-Eintrag geschrieben: HKLM\\") + PathLayout.UninstallKey);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or InvalidOperationException or PlatformNotSupportedException)
        {
            reporter.Warn(Translator.T("Add/Remove-Eintrag nicht geschrieben: ") + ex.Message);
        }
    }

    private static void RemoveRegistry(PathLayout layout)
    {
        try
        {
            Registry.LocalMachine.DeleteSubKeyTree(PathLayout.UninstallKey, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or PlatformNotSupportedException)
        {
            Console.Error.WriteLine(Translator.T("Uninstall-Eintrag nicht entfernbar: ") + ex.Message);
        }
    }

    private static void WriteShortcut(PathLayout layout, Reporter reporter)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
                return;
            var shell = Activator.CreateInstance(shellType);
            var link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod,
                null, shell, [layout.ShortcutPath]);
            shellType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link,
                [Path.Combine(layout.AppDir, "g19control.exe")]);
            shellType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, [layout.AppDir]);
            shellType.InvokeMember("Description", BindingFlags.SetProperty, null, link, ["G19Control"]);
            shellType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            reporter.Info(Translator.T("Startmenü-Verknüpfung: ") + layout.ShortcutPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or TargetInvocationException or COMException)
        {
            reporter.Warn(Translator.T("Startmenü-Verknüpfung nicht erstellt: ") + ex.Message);
        }
    }

    private static void RemoveShortcut(PathLayout layout)
    {
        try
        {
            if (File.Exists(layout.ShortcutPath))
                File.Delete(layout.ShortcutPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(Translator.T("Verknüpfung nicht entfernbar: ") + ex.Message);
        }
    }

    private static void RemoveEmptyDirectories(string root)
    {
        if (!Directory.Exists(root))
            return;

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                    Directory.Delete(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Non-empty directories are intentionally kept.
            }
        }
    }
}
