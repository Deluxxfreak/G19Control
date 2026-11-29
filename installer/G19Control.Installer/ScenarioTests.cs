using System.Text.Json;
using G19Control.Bridge;
using G19Control.Localization;
using Microsoft.Win32;

namespace G19Control.Installer;

/// <summary>
/// Seven reproducible migration scenarios against temporary fixture trees. No registry writes,
/// no LGS changes, no hardware access. Scenario 6 holds an exclusive file lock to force a real
/// backup failure instead of simulating the result.
/// </summary>
internal static class ScenarioTests
{
    private static int _failures;

    public static int Run(Reporter reporter)
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Temp", "g19install-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        reporter.Info("Szenario-Wurzel: " + root);

        NoLgs(root, reporter);
        LgsWithoutApplets(root, reporter);
        SeveralApplets(root, reporter);
        MultipleIdentities(root, reporter);
        UnsupportedDependency(root, reporter);
        IncompleteBackup(root, reporter);
        ExistingRegistrations(root, reporter);
        BridgeEnableBacksUp(root, reporter);
        BridgeDisableRestores(root, reporter);
        BridgeRejectsForeignValue(root, reporter);
        BridgeRollsBackFailedWrite(root, reporter);

        reporter.Info(_failures == 0
            ? Translator.T("Alle 11 Szenarien bestanden.")
            : Translator.TFormat($"{_failures} Prüfung(en) fehlgeschlagen."));
        return _failures == 0 ? 0 : 1;
    }

    private static void NoLgs(string root, Reporter reporter)
    {
        var layout = Layout(root, "s1");
        var lgs = LgsDetector.Detect(layout);
        var applets = AppletInventory.Read(layout, lgs);
        var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
        Check(Translator.T("S1 LGS nicht installiert"), !lgs.Installed, reporter);
        Check(Translator.T("S1 keine Applets"), applets.Count == 0 && report.AppletsFound == 0, reporter);
        Check(Translator.T("S1 Bericht vorhanden"), File.Exists(layout.ReportJson), reporter);
    }

    private static void LgsWithoutApplets(string root, Reporter reporter)
    {
        var layout = Layout(root, "s2");
        MakeLgs(layout, []);
        var lgs = LgsDetector.Detect(layout);
        var applets = AppletInventory.Read(layout, lgs);
        var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
        Check(Translator.T("S2 LGS erkannt"), lgs.Installed, reporter);
        Check(Translator.T("S2 Komponenten erkannt"), lgs.Components.Contains("LCore.exe"), reporter);
        Check(Translator.T("S2 keine Applets"), applets.Count == 0 && report.AppletsRegistered == 0, reporter);
    }

    private static void SeveralApplets(string root, Reporter reporter)
    {
        var layout = Layout(root, "s3");
        MakeLgs(layout,
        [
            new Fixture("clock.1", Translator.T("Logitech LCD-Uhr"), "LCDClock", true, [], true),
            new Fixture("media.1", "Logitech Medienanzeige", "LCDMedia", true, [], true),
            new Fixture("rss.1", "Logitech LCD-RSS-Reader", "LCDRSS", true, [], false),
        ]);
        var lgs = LgsDetector.Detect(layout);
        var applets = AppletInventory.Read(layout, lgs);
        var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
        Check(Translator.T("S3 drei Applets gefunden"), applets.Count == 3, reporter);
        Check(Translator.T("S3 drei gesichert"), report.AppletsBackedUp == 3, reporter);
        Check(Translator.T("S3 drei registriert"), report.AppletsRegistered == 3, reporter);
        Check(Translator.T("S3 keine Fehler"), report.Errors.Count == 0, reporter);
        Check(Translator.T("S3 Originaldateien vorhanden"),
            Directory.EnumerateFiles(Path.Combine(layout.LgsRoot!, "Applets"), "*.exe").Count() == 3,
            reporter);
    }

    private static void MultipleIdentities(string root, Reporter reporter)
    {
        var layout = Layout(root, "s4");
        MakeLgs(layout,
        [
            new Fixture("clock.performance", "Logitech Leistungsanzeige", "LCDClock", true, [], true),
            new Fixture("clock.time", Translator.T("Logitech LCD-Uhr"), "LCDClock", true, [], true),
        ]);
        var lgs = LgsDetector.Detect(layout);
        var applets = AppletInventory.Read(layout, lgs);
        var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
        Check(Translator.T("S4 zwei Identitäten gefunden"), applets.Count == 2, reporter);
        Check(Translator.T("S4 Identität performance erhalten"),
            applets.Any(a => a.Id == "clock.performance"), reporter);
        Check(Translator.T("S4 Identität time erhalten"), applets.Any(a => a.Id == "clock.time"), reporter);
        Check(Translator.T("S4 beide registriert"), report.AppletsRegistered == 2, reporter);
    }

    private static void UnsupportedDependency(string root, Reporter reporter)
    {
        var layout = Layout(root, "s5");
        MakeLgs(layout,
        [
            new Fixture("clock.1", Translator.T("Logitech LCD-Uhr"), "LCDClock", true, [], true),
            new Fixture("custom.1", Translator.T("Benutzer-Applet"), "LCDCustom", true, ["MissingDep.dll"], true),
        ]);
        var lgs = LgsDetector.Detect(layout);
        var applets = AppletInventory.Read(layout, lgs);
        var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
        Check(Translator.T("S5 zwei Applets erkannt"), report.AppletsFound == 2, reporter);
        Check(Translator.T("S5 beide gesichert"), report.AppletsBackedUp == 2, reporter);
        Check(Translator.T("S5 nur kompatibles registriert"), report.AppletsRegistered == 1, reporter);
        Check(Translator.T("S5 Abhängigkeit dokumentiert"),
            report.Applets.Any(a => a.Issues.Any(i => i.Contains("MissingDep.dll"))), reporter);
        Check(Translator.T("S5 nicht übernommen gezählt"), report.AppletsUnsupported == 1, reporter);
    }

    private static void IncompleteBackup(string root, Reporter reporter)
    {
        var layout = Layout(root, "s6");
        MakeLgs(layout,
        [
            new Fixture("clock.1", Translator.T("Logitech LCD-Uhr"), "LCDClock", true, [], true),
            new Fixture("media.1", "Logitech Medienanzeige", "LCDMedia", true, [], true),
        ]);

        var locked = Path.Combine(layout.LgsRoot!, "Applets", "LCDMedia.exe");
        using var handle = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        var lgs = LgsDetector.Detect(layout);
        var applets = AppletInventory.Read(layout, lgs);
        var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
        Check(Translator.T("S6 beide erkannt"), report.AppletsFound == 2, reporter);
        Check(Translator.T("S6 fehlgeschlagene Sicherung nicht registriert"),
            report.Applets.Single(a => a.Id == "media.1").BackedUp == false
            && report.Applets.Single(a => a.Id == "media.1").Registered == false, reporter);
        Check(Translator.T("S6 erfolgreiches Applet registriert"),
            report.Applets.Single(a => a.Id == "clock.1").Registered, reporter);
        Check(Translator.T("S6 Problem im Bericht"),
            report.Applets.Single(a => a.Id == "media.1").Issues
                .Any(i => !i.StartsWith(Translator.T("Abhängigkeit nicht gefunden"), StringComparison.Ordinal)),
            reporter);
    }

    private static void ExistingRegistrations(string root, Reporter reporter)
    {
        var layout = Layout(root, "s7");
        MakeLgs(layout,
        [
            new Fixture("clock.1", Translator.T("Logitech LCD-Uhr"), "LCDClock", true, [], true),
        ]);

        var existingFolder = Path.Combine(root, "s7", "Existing");
        Directory.CreateDirectory(existingFolder);
        var keep = Path.Combine(existingFolder, "OldApplet.exe");
        File.Copy(Environment.ProcessPath!, keep, overwrite: true);
        Fs.WriteJson(layout.RegisteredAppletsPath, new RegisteredCatalog
        {
            Applets =
            [
                new RegisteredApplet
                {
                    Id = "old.1", Name = Translator.T("Bereits registriert"), LgsId = "old.1",
                    FriendlyName = Translator.T("Bereits registriert"), AppPath = keep,
                },
            ],
        });

        var lgs = LgsDetector.Detect(layout);
        var applets = AppletInventory.Read(layout, lgs);
        var report = AppletMigrator.Migrate(layout, lgs, applets, reporter);
        var catalog = Fs.ReadJson<RegisteredCatalog>(layout.RegisteredAppletsPath);
        Check(Translator.T("S7 vorhandene Registrierung erhalten"),
            catalog is not null && catalog.Applets.Any(a => a.Id == "old.1"), reporter);
        Check(Translator.T("S7 neue Registrierung hinzugefügt"),
            catalog is not null && catalog.Applets.Any(a => a.Id == "clock.1"), reporter);
        Check(Translator.T("S7 keine Identität zusammengeführt"),
            catalog is not null && catalog.Applets.Count == 2, reporter);
        var raw = File.ReadAllText(layout.RegisteredAppletsPath);
        Check("S7 Loader-Vertrag camelCase",
            raw.Contains("\"applets\"", StringComparison.Ordinal)
            && raw.Contains("\"appPath\"", StringComparison.Ordinal)
            && raw.Contains("\"friendlyName\"", StringComparison.Ordinal), reporter);
    }

    // ---------------------------------------------------------------- LGS-Applet-Bridge
    // These scenarios use an in-memory registry and temporary DLL files: no HKLM access.

    private sealed class FakeBridgeRegistry : IBridgeRegistry
    {
        private readonly Dictionary<(string Key, RegistryView View), string?> _values = [];

        public HashSet<(string Key, RegistryView View)> FailWrites { get; } = [];

        public string? Read(string subKey, RegistryView view) =>
            _values.TryGetValue((subKey, view), out var value) ? value : null;

        public void Write(string subKey, RegistryView view, string value)
        {
            if (FailWrites.Contains((subKey, view)))
                throw new IOException(Translator.T("Simulierter Schreibfehler"));
            _values[(subKey, view)] = value;
        }

        public void Delete(string subKey, RegistryView view) => _values.Remove((subKey, view));
    }

    private static BridgePaths BridgeLayout(string root, string scenario, out FakeBridgeRegistry registry)
    {
        var baseDir = Path.Combine(root, scenario);
        var bridgeDir = Path.Combine(baseDir, "Bridge");
        foreach (var view in BridgeRegistryLayout.ViewNames)
        {
            var folder = Path.Combine(bridgeDir, view);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "LgLcdApi.dll"), [1, 2, 3]);
        }
        registry = new FakeBridgeRegistry();
        return new BridgePaths(
            Path.Combine(baseDir, "PD"), Path.Combine(baseDir, "AD"), bridgeDir);
    }

    private static void SeedOriginals(FakeBridgeRegistry registry)
    {
        foreach (var view in BridgeRegistryLayout.ViewNames)
        {
            registry.Write(BridgeRegistryLayout.SubKey(view), BridgeRegistryLayout.ViewFor(view),
                $@"C:\Program Files\Logitech Gaming Software\SDK\LCD\{view}\LgLcdApi.dll");
        }
    }

    private static void BridgeEnableBacksUp(string root, Reporter reporter)
    {
        var paths = BridgeLayout(root, "s8", out var registry);
        SeedOriginals(registry);
        var result = new BridgeController(paths, registry).Enable();
        var status = new BridgeController(paths, registry).Status();
        Check(Translator.T("S8 Bridge aktiviert"), result.Ok && status.Active, reporter);
        Check(Translator.T("S8 Sicherung angelegt"), status.BackupExists && File.Exists(paths.StatePath), reporter);
        Check(Translator.T("S8 beide Pfade registriert"), status.Views["x86"].MatchesExpected
            && status.Views["x64"].MatchesExpected, reporter);
    }

    private static void BridgeDisableRestores(string root, Reporter reporter)
    {
        var paths = BridgeLayout(root, "s9", out var registry);
        SeedOriginals(registry);
        var enable = new BridgeController(paths, registry).Enable();
        var disable = new BridgeController(paths, registry).Disable();
        var status = new BridgeController(paths, registry).Status();
        Check(Translator.T("S9 Deaktivierung erfolgreich"), enable.Ok && disable.Ok && !status.Active, reporter);
        Check("S9 x86-Original wiederhergestellt",
            status.Views["x86"].Value.Contains(@"\SDK\LCD\x86\", StringComparison.Ordinal), reporter);
        Check("S9 x64-Original wiederhergestellt",
            status.Views["x64"].Value.Contains(@"\SDK\LCD\x64\", StringComparison.Ordinal), reporter);
        Check(Translator.T("S9 Sicherung bleibt erhalten"), status.BackupExists, reporter);
    }

    private static void BridgeRejectsForeignValue(string root, Reporter reporter)
    {
        var paths = BridgeLayout(root, "s10", out var registry);
        SeedOriginals(registry);
        var foreign = @"C:\Other\Vendor\LgLcdApi.dll";
        registry.Write(BridgeRegistryLayout.SubKey("x64"), BridgeRegistryLayout.ViewFor("x64"), foreign);
        var result = new BridgeController(paths, registry).Enable();
        var status = new BridgeController(paths, registry).Status();
        Check(Translator.T("S10 Fremdwert abgelehnt"),
              !result.Ok && result.Message.Contains(Translator.T("Fremder Registry-Wert"), StringComparison.Ordinal),
              reporter);
        Check(Translator.T("S10 Fremdwert nicht überschrieben"), status.Views["x64"].Value == foreign, reporter);
        Check(Translator.T("S10 keine halbe Installation"), !status.Views["x86"].MatchesExpected, reporter);
    }

    private static void BridgeRollsBackFailedWrite(string root, Reporter reporter)
    {
        var paths = BridgeLayout(root, "s11", out var registry);
        SeedOriginals(registry);
        registry.FailWrites.Add((BridgeRegistryLayout.SubKey("x64"), BridgeRegistryLayout.ViewFor("x64")));
        var result = new BridgeController(paths, registry).Enable();
        var status = new BridgeController(paths, registry).Status();
        Check(Translator.T("S11 Fehler gemeldet"), !result.Ok && result.Message.Contains(Translator.T("zurückgesetzt"), StringComparison.Ordinal), reporter);
        Check(Translator.T("S11 x86 zurückgesetzt"), !status.Views["x86"].MatchesExpected, reporter);
        Check(Translator.T("S11 x64 Original erhalten"),
            status.Views["x64"].Value.Contains(@"\SDK\LCD\x64\", StringComparison.Ordinal), reporter);
        Check(Translator.T("S11 kein aktiver Zustand"), !status.Active, reporter);
    }

    private sealed record Fixture(
        string Id, string FriendlyName, string Stem, bool Autostartable,
        IReadOnlyList<string> Dependencies, bool Enabled);

    private static PathLayout Layout(string root, string scenario) => new()
    {
        ProgramFiles = Path.Combine(root, scenario, "PF"),
        ProgramData = Path.Combine(root, scenario, "PD"),
        AppData = Path.Combine(root, scenario, "AD"),
        LocalAppData = Path.Combine(root, scenario, "LA"),
        LgsRoot = Path.Combine(root, scenario, "LGS"),
        LgsSettingsPath = Path.Combine(root, scenario, "LA", "Logitech",
            "Logitech Gaming Software", "settings.json"),
        UseRegistry = false,
    };

    private static void MakeLgs(PathLayout layout, IReadOnlyList<Fixture> fixtures)
    {
        Directory.CreateDirectory(layout.LgsRoot!);
        File.WriteAllText(Path.Combine(layout.LgsRoot!, "LCore.exe"), "test");
        var appletsDir = Path.Combine(layout.LgsRoot!, "Applets");
        Directory.CreateDirectory(appletsDir);

        foreach (var stem in fixtures.Select(f => f.Stem).Distinct(StringComparer.OrdinalIgnoreCase))
            File.Copy(Environment.ProcessPath!, Path.Combine(appletsDir, stem + ".exe"), overwrite: true);

        var applets = new Dictionary<string, object>(StringComparer.Ordinal);
        var states = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var fixture in fixtures)
        {
            var path = Path.Combine(appletsDir, fixture.Stem + ".exe").Replace('\\', '/');
            applets[fixture.Id] = new Dictionary<string, object>
            {
                ["name"] = fixture.FriendlyName,
                ["appPath"] = path,
                ["autostartable"] = fixture.Autostartable,
                ["dependencies"] = fixture.Dependencies.ToArray(),
                ["appFriendlyName"] = fixture.Id,
            };
            states[fixture.Id] = new Dictionary<string, object> { ["enabled"] = fixture.Enabled };
        }

        var settings = new Dictionary<string, object>
        {
            ["lcd"] = new Dictionary<string, object>
            {
                ["applets"] = applets,
                ["devices"] = new Dictionary<string, object>
                {
                    ["Logitech.Gaming.Keyboard.G19"] = new Dictionary<string, object>
                    {
                        ["applets"] = states,
                    },
                },
            },
        };

        Directory.CreateDirectory(Path.GetDirectoryName(layout.SettingsPath)!);
        File.WriteAllText(layout.SettingsPath, JsonSerializer.Serialize(settings));
    }

    private static void Check(string name, bool condition, Reporter reporter)
    {
        if (condition)
            reporter.Info("PASS  " + name);
        else
        {
            _failures++;
            reporter.Error("FAIL  " + name);
        }
    }
}
