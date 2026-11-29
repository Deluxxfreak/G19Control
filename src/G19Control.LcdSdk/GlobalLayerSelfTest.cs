using G19Control.Localization;
using System.Text.Json;
using G19Control.Core.Capture;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;

namespace G19Control.LcdSdk;

/// <summary>
/// Headless checks for optional plugin layers, the host-owned registry and the user-owned layer
/// catalog. No device or UI.
/// </summary>
public static class GlobalLayerSelfTest
{
    public static IReadOnlyList<string> Run(out bool allPassed)
    {
        var lines = new List<string>();
        var passed = true;

        void Check(string name, bool condition, string? detail = null)
        {
            if (!condition)
                passed = false;

            lines.Add(Translator.TFormat($"{(condition ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? "" : " – " + detail)}"));
        }

        using var registry = new LcdGlobalLayerRegistry();
        var firstHost = new FakeHost("plugin.alpha");
        var secondHost = new FakeHost("plugin.omega");
        var thirdHost = new FakeHost("plugin.hidden");
        var low = new FakeLayer("Alpha", 1, true);
        var high = new FakeLayer("Omega", 9, true);
        var hidden = new FakeLayer("Hidden", 5, false);

        Check(Translator.T("Registry leer"), registry.Count == 0);
        registry.Register(firstHost, low);
        registry.Register(secondHost, high);
        registry.Register(thirdHost, hidden);
        Check(Translator.T("drei Layer registriert"), registry.Count == 3);

        var visible = registry.VisibleLayers;
        Check(Translator.T("nur sichtbare Layer"), visible.Count == 2
            && visible.All(layer => layer.IsLayerVisible));
        Check("Draw-Reihenfolge", visible.Count == 2
            && string.Equals(visible[0].LayerName, "Alpha", StringComparison.Ordinal)
            && string.Equals(visible[1].LayerName, "Omega", StringComparison.Ordinal));

        var sources = registry.AvailableSources;
        Check(Translator.T("alle Quellen auch wenn unsichtbar"), sources.Count == 3
            && sources.Any(source => string.Equals(source.LayerName, "Hidden", StringComparison.Ordinal)));
        Check(Translator.T("Quelle trägt Plugin-ID"), sources.Any(source =>
            string.Equals(source.PluginId, "plugin.alpha", StringComparison.OrdinalIgnoreCase)
            && string.Equals(source.LayerName, "Alpha", StringComparison.Ordinal)));
        Check(Translator.T("TryResolve findet Anbieter"),
            registry.TryResolve(firstHost, out var resolved)
            && ReferenceEquals(resolved, low));

        registry.Unregister(firstHost);
        registry.Unregister(secondHost);
        registry.Unregister(thirdHost);
        Check(Translator.T("Abmeldung entfernt alle Layer des Owners"),
            registry.Count == 0 && registry.VisibleLayers.Count == 0
            && registry.AvailableSources.Count == 0);
        Check(Translator.T("TryResolve nach Abmeldung negativ"),
            !registry.TryResolve(firstHost, out _));

        var removable = new GlobalLayerManager();
        var removableLayer = removable.Ensure("Geloescht");
        removableLayer.Visible = true;
        removable.Remove("Geloescht");
        Check(Translator.T("Entfernte Layer verschwinden sofort aus der Renderliste"),
            removable.Find("Geloescht") is null && removable.VisibleLayers.Count == 0);

        Check(Translator.T("API-Version 1.4"), LcdPluginApi.Current == new Version(1, 4, 0, 0),
            LcdPluginApi.Current.ToString());

        CheckLayerConfig(Check);
        CheckBackgroundKeyer(Check);
        CheckBackgroundStabilizer(Check);
        CheckBackgroundSourceGate(Check);
        CheckBackgroundSourceClassification(Check);
        CheckPluginBackgroundOptOut(Check);

        allPassed = passed;
        return lines;
    }

    private static void CheckBackgroundKeyer(Action<string, bool, string?> check)
    {
        const int keyWidth = 5;
        const int keyHeight = 5;
        var keyed = new byte[keyWidth * keyHeight * 4];
        Fill(keyed, keyWidth, keyHeight, (10, 20, 30));
        for (var y = 1; y <= 3; y++)
        {
            for (var x = 1; x <= 3; x++)
            {
                if (x != 2 || y != 2)
                    SetPixel(keyed, keyWidth, x, y, (200, 100, 50));
            }
        }

        var colorKey = new BackgroundDetectionConfig
        {
            Mode = BackgroundDetectionMode.ColorKey,
            KeyColor = "#0A141E",
            ColorTolerancePercent = 10,
            ProtectEnclosed = true,
        };
        check(Translator.T("ColorKey keyt den Rand und schützt eingeschlossene Bereiche"),
            BackgroundKeyer.Apply(keyed, colorKey, keyWidth, keyHeight)
            && Alpha(keyed, keyWidth, 0, 0) == 0
            && Alpha(keyed, keyWidth, 1, 1) == 255
            && Alpha(keyed, keyWidth, 2, 2) == 255, null);

        const int maskWidth = 4;
        const int maskHeight = 4;
        var masked = new byte[maskWidth * maskHeight * 4];
        Fill(masked, maskWidth, maskHeight, (40, 50, 60));
        var manual = new BackgroundDetectionConfig
        {
            Mode = BackgroundDetectionMode.ManualMask,
            MaskRegions =
            [
                new BackgroundMaskRegion
                {
                    Kind = BackgroundMaskRegionKind.Transparent,
                    X = 0,
                    Y = 0,
                    Width = 2,
                    Height = 2,
                },
                new BackgroundMaskRegion
                {
                    Kind = BackgroundMaskRegionKind.Protected,
                    X = 1,
                    Y = 1,
                    Width = 1,
                    Height = 1,
                },
            ],
        };
        check(Translator.T("ManualMask schützt überlagernde Bereiche"),
            BackgroundKeyer.Apply(masked, manual, maskWidth, maskHeight)
            && Alpha(masked, maskWidth, 0, 0) == 0
            && Alpha(masked, maskWidth, 1, 1) == 255
            && Alpha(masked, maskWidth, 3, 3) == 255, null);

        const int autoWidth = 7;
        const int autoHeight = 7;
        var automaticFrame = new byte[autoWidth * autoHeight * 4];
        Fill(automaticFrame, autoWidth, autoHeight, (12, 24, 36));
        for (var y = 2; y <= 4; y++)
        {
            for (var x = 2; x <= 4; x++)
                SetPixel(automaticFrame, autoWidth, x, y, (210, 120, 60));
        }

        var automatic = new BackgroundDetectionConfig
        {
            Mode = BackgroundDetectionMode.Automatic,
            MinCoveragePercent = 40,
            ColorTolerancePercent = 10,
        };
        var detected = BackgroundKeyer.DetectAutomatic(
            automaticFrame, automatic, autoWidth, autoHeight);
        var automaticCopy = (byte[])automaticFrame.Clone();
        check(Translator.T("Automatic erkennt randverbundenen Hintergrund"),
            detected.Found
            && detected.CoveragePercent >= 40
            && detected.R >= 10 && detected.R <= 14
            && BackgroundKeyer.Apply(automaticCopy, automatic, autoWidth, autoHeight)
            && Alpha(automaticCopy, autoWidth, 0, 0) == 0
            && Alpha(automaticCopy, autoWidth, 3, 3) == 255
            && Alpha(automaticFrame, autoWidth, 0, 0) == 255, null);

        const int outlineWidth = 9;
        const int outlineHeight = 9;
        var outlineFrame = new byte[outlineWidth * outlineHeight * 4];
        Fill(outlineFrame, outlineWidth, outlineHeight, (45, 45, 45));
        for (var i = 2; i <= 6; i++)
        {
            SetPixel(outlineFrame, outlineWidth, i, 2, (0, 0, 0));
            SetPixel(outlineFrame, outlineWidth, i, 6, (0, 0, 0));
            SetPixel(outlineFrame, outlineWidth, 2, i, (0, 0, 0));
            SetPixel(outlineFrame, outlineWidth, 6, i, (0, 0, 0));
        }

        var outlined = new BackgroundDetectionConfig
        {
            Mode = BackgroundDetectionMode.ColorKey,
            KeyColor = "#2D2D2D",
            ColorTolerancePercent = 5,
            ProtectEnclosed = false,
            OutlineColor = "#000000",
            OutlineTolerancePercent = 5,
        };
        var withoutOutline = new BackgroundDetectionConfig
        {
            Mode = BackgroundDetectionMode.ColorKey,
            KeyColor = "#2D2D2D",
            ColorTolerancePercent = 5,
            ProtectEnclosed = false,
            OutlineColor = "#FF0000",
            OutlineTolerancePercent = 5,
        };
        var outlineCopy = (byte[])outlineFrame.Clone();
        var unprotectedCopy = (byte[])outlineFrame.Clone();
        check(Translator.T("Konturfarbe schützt eingeschlossenen Bereich"),
            BackgroundKeyer.Apply(outlineCopy, outlined, outlineWidth, outlineHeight)
            && Alpha(outlineCopy, outlineWidth, 0, 0) == 0
            && Alpha(outlineCopy, outlineWidth, 4, 4) == 255
            && BackgroundKeyer.Apply(unprotectedCopy, withoutOutline, outlineWidth, outlineHeight)
            && Alpha(unprotectedCopy, outlineWidth, 4, 4) == 0, null);

        const int videoWidth = 5;
        const int videoHeight = 5;
        var videoFrame = new byte[videoWidth * videoHeight * 4];
        Fill(videoFrame, videoWidth, videoHeight, (10, 20, 30));
        var videoProtection = BackgroundKeyer.BuildProtectionMask(
            [new BackgroundProtectionRegion(1, 1, 3, 3)], videoWidth, videoHeight);
        check(Translator.T("Video-Region bleibt bei ColorKey deckend"),
            BackgroundKeyer.Apply(
                videoFrame, colorKey, videoWidth, videoHeight, videoProtection)
            && Alpha(videoFrame, videoWidth, 0, 0) == 0
            && Alpha(videoFrame, videoWidth, 2, 2) == 255, null);
    }

    private static void CheckBackgroundStabilizer(Action<string, bool, string?> check)
    {
        var stabilizer = new BackgroundDetectionStabilizer();
        var first = new BackgroundDetectionResult(true, 12, 24, 36, 80);
        var second = new BackgroundDetectionResult(true, 60, 70, 80, 78);
        const long start = 1000;

        check(Translator.T("Stabilisierung bestätigt neuen Key erst nach drei Frames"),
            !stabilizer.Update("confirm", first, start).Found
            && !stabilizer.Update("confirm", first, start + 16).Found
            && SameKey(stabilizer.Update("confirm", first, start + 32), first), null);

        for (var frame = 0; frame < BackgroundDetectionStabilizer.ConfirmFrames; frame++)
            stabilizer.Update("hold", first, start + frame * 16);

        var holdOk = true;
        var missStart = start + BackgroundDetectionStabilizer.ConfirmFrames * 16;
        for (var miss = 0; miss < BackgroundDetectionStabilizer.HoldFrames; miss++)
        {
            holdOk = holdOk && SameKey(
                stabilizer.Update("hold", BackgroundDetectionResult.None, missStart + miss * 16),
                first);
        }

        check(Translator.T("Stabilisierung hält einen Key bei kurzen Fehlschlägen"), holdOk, null);
        check(Translator.T("Stabilisierung verwirft den Key nach Dauerfehler"),
            !stabilizer.Update("hold", BackgroundDetectionResult.None,
                missStart + BackgroundDetectionStabilizer.HoldFrames * 16).Found, null);

        for (var frame = 0; frame < BackgroundDetectionStabilizer.ConfirmFrames; frame++)
            stabilizer.Update("switch", first, start + frame * 16);

        var switchStart = start + BackgroundDetectionStabilizer.ConfirmFrames * 16;
        var switched = SameKey(
            stabilizer.Update("switch", second, switchStart), first)
            && SameKey(stabilizer.Update("switch", second, switchStart + 16), first)
            && SameKey(stabilizer.Update("switch", second, switchStart + 32), second);
        check(Translator.T("Stabilisierung übernimmt einen neuen Key erst nach Bestätigung"), switched, null);

        for (var frame = 0; frame < BackgroundDetectionStabilizer.ConfirmFrames; frame++)
            stabilizer.Update("timeout", first, start + frame * 16);

        var expired = start
            + BackgroundDetectionStabilizer.ConfirmFrames * 16
            + (long)BackgroundDetectionStabilizer.HoldWindow.TotalMilliseconds + 1;
        check(Translator.T("Stabilisierung verwendet keinen Key unbegrenzt weiter"),
            !stabilizer.Update("timeout", BackgroundDetectionResult.None, expired).Found, null);

        stabilizer.Update("reset", first, start);
        stabilizer.Update("reset", first, start + 16);
        stabilizer.Reset("reset");
        check(Translator.T("Reset entfernt einen unbestätigten Kandidaten"),
            !stabilizer.Update("reset", first, start + 32).Found, null);

        // A live frame's representative background colour shifts by a few levels when its content
        // changes. Exact matching never reached three confirmations and left Automatic inactive.
        var jittering = new BackgroundDetectionStabilizer();
        var jitterColors = new[]
        {
            new BackgroundDetectionResult(true, 0x17, 0x16, 0x17, 82),
            new BackgroundDetectionResult(true, 0x16, 0x15, 0x16, 84),
            new BackgroundDetectionResult(true, 0x18, 0x17, 0x18, 83),
        };
        var jitterResult = BackgroundDetectionResult.None;
        var jitterStart = start + 1000;
        for (var frame = 0; frame < BackgroundDetectionStabilizer.ConfirmFrames; frame++)
            jitterResult = jittering.Update(
                "jitter", jitterColors[frame], jitterStart + frame * 16);

        check(Translator.T("Stabilisierung akzeptiert leichte Farbstreuung"),
            jitterResult.Found
            && jitterResult.R >= 0x16 && jitterResult.R <= 0x18
            && jitterResult.G >= 0x15 && jitterResult.G <= 0x17
            && jitterResult.B >= 0x16 && jitterResult.B <= 0x18, null);

        // Static cards are recomposed by the host's one-second tick, not by a 60 fps loop. The old
        // 500 ms confirmation window expired before the third frame, so Automatic never started.
        var slow = new BackgroundDetectionStabilizer();
        var slowResult = BackgroundDetectionResult.None;
        var slowStart = start + 2000;
        for (var frame = 0; frame < BackgroundDetectionStabilizer.ConfirmFrames; frame++)
            slowResult = slow.Update("slow", first, slowStart + frame * 1000);

        check(Translator.T("Stabilisierung bestätigt auch bei 1-Hz-Karten"),
            slowResult.Found && SameKey(slowResult, first), null);

        var slowHold = new BackgroundDetectionStabilizer();
        for (var frame = 0; frame < BackgroundDetectionStabilizer.ConfirmFrames; frame++)
            slowHold.Update("slowhold", first, slowStart + frame * 1000);

        var heldSlow1 = slowHold.Update("slowhold", BackgroundDetectionResult.None, slowStart + 3000);
        var heldSlow2 = slowHold.Update("slowhold", BackgroundDetectionResult.None, slowStart + 4000);
        var droppedSlow = slowHold.Update("slowhold", BackgroundDetectionResult.None, slowStart + 9000);
        check(Translator.T("Stabilisierung passt Haltezeit an den 1-Hz-Takt an"),
            SameKey(heldSlow1, first) && SameKey(heldSlow2, first) && !droppedSlow.Found, null);
    }

    private static bool SameKey(BackgroundDetectionResult left, BackgroundDetectionResult right) =>
        left.Found == right.Found && left.R == right.R && left.G == right.G && left.B == right.B;

    private static void CheckBackgroundSourceGate(Action<string, bool, string?> check)
    {
        var defaultSource = BackgroundSourceInfo.ForInternal("gate.default");
        var deniedSource = BackgroundSourceInfo.ForInternal("gate.denied", false);
        var allowedSource = BackgroundSourceInfo.ForInternal("gate.allowed", true);
        check(Translator.T("RemoveBg-Default erlaubt interne Quellen"),
            BackgroundSourceGate.IsEnabled(defaultSource)
            && BackgroundSourceGate.IsEnabled(allowedSource), null);
        check(Translator.T("RemoveBg 0 sperrt trotz aktivem Layer"),
            !BackgroundSourceGate.IsEnabled(deniedSource), null);
        check(Translator.T("Mirror, Capture und Video bleiben hart ausgeschlossen"),
            !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForCapture(CaptureKind.Screen))
            && !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForCapture(CaptureKind.Window))
            && !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForVideo()), null);

#if DEBUG
        BackgroundSourceGate.SetDebugOverride(deniedSource.Key, true);
        var unlocked = BackgroundSourceGate.IsEnabled(deniedSource);
        BackgroundSourceGate.SetDebugOverride(deniedSource.Key, null);
        var restored = !BackgroundSourceGate.IsEnabled(deniedSource);
        BackgroundSourceGate.SetDebugOverride(BackgroundSourceInfo.ForVideo().Key, true);
        var videoStillOff = !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForVideo());
        BackgroundSourceGate.ResetDebugOverrides();
        check(Translator.T("Debug-Override gilt pro Quelle und nicht für harte Ausschlüsse"),
            unlocked && restored && videoStillOff, null);
#else
        BackgroundSourceGate.SetDebugOverride(deniedSource.Key, true);
        var unchanged = !BackgroundSourceGate.IsEnabled(deniedSource);
        BackgroundSourceGate.ResetDebugOverrides();
        check(Translator.T("Release ignoriert Debug-Override"), unchanged, null);
#endif
    }

    private static void CheckBackgroundSourceClassification(Action<string, bool, string?> check)
    {
        var internalSources = new[]
        {
            BackgroundSourceInfo.ForScreen("System"),
            BackgroundSourceInfo.ForScreen(Translator.T("Gerät")),
            BackgroundSourceInfo.ForScreen(Translator.T("Widget: CPU")),
            BackgroundSourceInfo.ForScreen(Translator.T("Beispiel (Plugin-Seite)")),
            BackgroundSourceInfo.ForScreen("Plugin-Applet"),
            BackgroundSourceInfo.ForInternal("legacy"),
        };
        check(Translator.T("Karten, Widgets und Plugin-Seiten bleiben interne Quellen"),
            internalSources.Length == 6
            && internalSources.All(source => source.Category == BackgroundSourceCategory.Internal
                && !source.IsHardExcluded && BackgroundSourceGate.IsEnabled(source)), null);

        var appletSources = new[]
        {
            BackgroundSourceInfo.ForApplet("LCDWebcam"),
            BackgroundSourceInfo.ForApplet(Translator.T("LCD Film")),
            BackgroundSourceInfo.ForApplet("YouTube"),
            BackgroundSourceInfo.ForApplet("Bildanzeige"),
            BackgroundSourceInfo.ForApplet("Plugin-Applet"),
        };
        check(Translator.T("Applets mit externen Inhalten bleiben Applet-Quellen"),
            appletSources.Length == 5
            && appletSources.All(source => source.Category == BackgroundSourceCategory.Applet
                && !source.IsHardExcluded
                && source.Key.StartsWith("applet:", StringComparison.Ordinal)
                && BackgroundSourceGate.IsEnabled(source)), null);

        check(Translator.T("RemoveBg 0 sperrt Karten und Applets gleichermaßen"),
            !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForScreen("System", false))
            && !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForApplet("LCDWebcam", false))
            && BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForApplet("LCDWebcam", true)), null);

        var excluded = new[]
        {
            BackgroundSourceInfo.ForCapture(CaptureKind.Screen),
            BackgroundSourceInfo.ForCapture(CaptureKind.Window),
            BackgroundSourceInfo.ForVideo(),
        };
        check(Translator.T("Harte Ausschlüsse behalten eigene Kategorie und feste Sperre"),
            excluded[0].Category == BackgroundSourceCategory.ScreenMirror
            && excluded[1].Category == BackgroundSourceCategory.ProgramCapture
            && excluded[2].Category == BackgroundSourceCategory.Video
            && excluded.All(source => source.IsHardExcluded
                && source.RemoveBg == false
                && !BackgroundSourceGate.IsEnabled(source))
            && excluded.Select(source => source.Key).Distinct(StringComparer.Ordinal).Count() == 3,
            null);

        var padded = BackgroundSourceInfo.ForScreen("  System  ");
        var exact = BackgroundSourceInfo.ForScreen("System");
        var other = BackgroundSourceInfo.ForScreen(Translator.T("Gerät"));
        check(Translator.T("Quellschlüssel sind getrimmt, stabil und getrennt"),
            padded.Key == exact.Key
            && padded.Key != other.Key
            && BackgroundSourceInfo.ForApplet("System").Key != exact.Key
            && new[] { padded, other, excluded[2] }.All(source => source.Key == source.Key.Trim()),
            null);
    }

    private static void CheckPluginBackgroundOptOut(Action<string, bool, string?> check)
    {
        var plain = new FakePlainPlugin();
        var optOut = new FakeOptOutPlugin(true);
        check(Translator.T("Background-Opt-out ist additiv und default-aus"),
            !LcdPluginBackgroundPolicy.Suppresses(null)
            && !LcdPluginBackgroundPolicy.Suppresses(plain)
            && !LcdPluginBackgroundPolicy.Suppresses(new FakeOptOutPlugin(false)), null);
        check(Translator.T("Plugin schaltet Background-Entfernung für die eigene Seite ab"),
            LcdPluginBackgroundPolicy.Suppresses(optOut), null);
        check(Translator.T("Fehlerhafte Opt-out-Abfrage schützt den Plugin-Frame"),
            LcdPluginBackgroundPolicy.Suppresses(new ThrowingOptOutPlugin()), null);

        var title = Translator.T("Plugin (Selbsttest)");
        var allowed = BackgroundSourceInfo.ForScreen(title);
        var blocked = BackgroundSourceInfo.ForScreen(
            title, LcdPluginBackgroundPolicy.Suppresses(optOut) ? (bool?)false : null);
        check(Translator.T("Opt-out wird zur weichen Quellen-Sperre auf derselben Seite"),
            BackgroundSourceGate.IsEnabled(allowed)
            && !BackgroundSourceGate.IsEnabled(blocked)
            && blocked.Key == allowed.Key
            && blocked.Category == BackgroundSourceCategory.Internal
            && !blocked.IsHardExcluded, null);
        check(Translator.T("Harte Ausschlüsse bleiben vom Plugin-Opt-out unberührt"),
            !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForCapture(CaptureKind.Screen))
            && !BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForVideo()), null);

        optOut.SuppressBackgroundRemoval = false;
        check(Translator.T("Opt-out ist zur Laufzeit umschaltbar"),
            !LcdPluginBackgroundPolicy.Suppresses(optOut)
            && BackgroundSourceGate.IsEnabled(BackgroundSourceInfo.ForScreen(
                title, LcdPluginBackgroundPolicy.Suppresses(optOut) ? (bool?)false : null)),
            null);
    }

    private static void Fill(
        byte[] frame, int width, int height, (byte R, byte G, byte B) color)
    {
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
                SetPixel(frame, width, x, y, color);
        }
    }

    private static void SetPixel(
        byte[] frame, int width, int x, int y, (byte R, byte G, byte B) color)
    {
        var offset = (y * width + x) * 4;
        frame[offset] = color.R;
        frame[offset + 1] = color.G;
        frame[offset + 2] = color.B;
        frame[offset + 3] = 255;
    }

    private static byte Alpha(byte[] frame, int width, int x, int y) =>
        frame[(y * width + x) * 4 + 3];

    private static void CheckLayerConfig(Action<string, bool, string?> check)
    {
        var path = Path.Combine(Path.GetTempPath(), $"g19layerselftest-{Guid.NewGuid():N}.json");
        var registrationFolder = Path.Combine(
            Path.GetTempPath(), $"g19regselftest-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(registrationFolder);
            File.WriteAllText(
                Path.Combine(registrationFolder, "plugin.new.layer.json"),
                JsonSerializer.Serialize(new PluginLayerRegistration
                {
                    PluginId = "plugin.new",
                    LayerName = Translator.T("Neuer Vorschlag"),
                    Enabled = false,
                    Visible = true,
                    ZOrder = 4,
                }));
            File.WriteAllText(Path.Combine(registrationFolder, "broken.layer.json"), "{");
            var registrations = PluginLayerRegistration.Load(registrationFolder, out var regWarning);
            check(Translator.T("Plugin-Registrierung wird gelesen"),
                registrations.Count == 1
                && string.Equals(registrations[0].PluginId, "plugin.new", StringComparison.Ordinal)
                && !registrations[0].Enabled
                && regWarning is not null, regWarning);

            var config = new GlobalLayerConfig
            {
                Layers =
                [
                    new GlobalLayerDefinition
                    {
                        Name = "Plugin-Angebot",
                        SourceKind = nameof(GlobalLayerSourceKind.Plugin),
                        Origin = GlobalLayerOrigin.PluginInstaller,
                        Source = "plugin.alpha",
                        AllowWhen = "lcd && process:game",
                        Enabled = true,
                        Visible = true,
                        ZOrder = 7,
                        IsBackground = true,
                        Detection = new BackgroundDetectionConfig
                        {
                            Mode = BackgroundDetectionMode.ColorKey,
                            KeyColor = "#112233",
                            ColorTolerancePercent = 12,
                            MaskRegions =
                            [
                                new BackgroundMaskRegion
                                {
                                    Kind = BackgroundMaskRegionKind.Protected,
                                    X = 4,
                                    Y = 6,
                                    Width = 8,
                                    Height = 10,
                                },
                            ],
                        },
                    },
                    new GlobalLayerDefinition
                    {
                        Name = Translator.T("Kartenbild"),
                        SourceKind = nameof(GlobalLayerSourceKind.Card),
                        Source = "CPU",
                        Text = "ignore",
                        Opacity = 128,
                    },
                    new GlobalLayerDefinition
                    {
                        Name = Translator.T("Altes Applet"),
                        SourceKind = nameof(GlobalLayerSourceKind.Applet),
                        Source = "Uhr",
                        CropX = 12,
                        CropY = 34,
                        CropWidth = 160,
                        CropHeight = 90,
                    },
                    new GlobalLayerDefinition { Name = Translator.T("Hinweis"), Text = Translator.T("Bereit") },
                ],
            };

            config.RejectPluginSource("plugin.rejected");
            config.Save(path, out var saveError);
            check(Translator.T("Layer-Datei speichern"), saveError is null, saveError);

            var loaded = GlobalLayerConfig.Load(path, out var loadWarning);
            check(Translator.T("Layer-Datei laden"), loadWarning is null && loaded.Layers.Count == 4,
                loadWarning);
            check(Translator.T("Quelltypen überleben JSON"),
                loaded.Layers[0].Kind == GlobalLayerSourceKind.Plugin
                && loaded.Layers[1].Kind == GlobalLayerSourceKind.Card
                && loaded.Layers[2].Kind == GlobalLayerSourceKind.Applet
                && loaded.Layers[3].Kind == GlobalLayerSourceKind.Text, null);
            check(Translator.T("unbekannter Quelltyp wird Text"),
                new GlobalLayerDefinition { SourceKind = Translator.T("unbekannt") }.Kind
                == GlobalLayerSourceKind.Text, null);
            check(Translator.T("Plugin-Ursprung überlebt JSON"),
                loaded.Layers[0].Origin == GlobalLayerOrigin.PluginInstaller, null);
            check(Translator.T("Background-Flag überlebt JSON und Definition"),
                loaded.Layers[0].IsBackground
                && loaded.Layers[0].CreateLayer().IsBackground
                && !loaded.Layers[1].IsBackground
                && !loaded.Layers[1].CreateLayer().IsBackground, null);
            check(Translator.T("Erkennung überlebt JSON und Definition"),
                loaded.Layers[0].Detection.Mode == BackgroundDetectionMode.ColorKey
                && string.Equals(loaded.Layers[0].Detection.KeyColor, "#112233",
                    StringComparison.Ordinal)
                && loaded.Layers[0].CreateLayer().Detection.MaskRegions.Count == 1
                && loaded.Layers[0].CreateLayer().Detection.MaskRegions[0].Width == 8
                && loaded.Layers[1].Detection.Mode == BackgroundDetectionMode.Off, null);
            check(Translator.T("Ablehnung überlebt JSON"),
                loaded.IsPluginSourceRejected("PLUGIN.REJECTED"), null);

            var imagePath = Path.Combine(Path.GetTempPath(), "g19-layer.gif");
            config.Layers.Add(new GlobalLayerDefinition
            {
                Name = "Bild-Layer",
                SourceKind = nameof(GlobalLayerSourceKind.Image),
                Source = imagePath,
                Enabled = true,
                Visible = true,
            });
            config.Save(path, out var imageSaveError);
            var imageLoaded = GlobalLayerConfig.Load(path, out var imageLoadWarning);
            check(Translator.T("Bildquelle überlebt JSON"),
                imageSaveError is null && imageLoadWarning is null
                && imageLoaded.Layers.Count == 5
                && imageLoaded.Layers[^1].Kind == GlobalLayerSourceKind.Image
                && string.Equals(imageLoaded.Layers[^1].Source, imagePath,
                    StringComparison.Ordinal)
                && imageLoaded.Layers[^1].CreateLayer().SourceKind
                    == GlobalLayerSourceKind.Image,
                imageSaveError ?? imageLoadWarning);

            var layer = loaded.Layers[0].CreateLayer();
            check(Translator.T("Definition wird Laufzeit-Layer"),
                layer.SourceKind == GlobalLayerSourceKind.Plugin
                && string.Equals(layer.Source, "plugin.alpha", StringComparison.Ordinal)
                && string.Equals(layer.AllowWhen, "lcd && process:game", StringComparison.Ordinal)
                && layer.ZOrder == 7 && layer.Visible, null);
            check(Translator.T("Applet-Ausschnitt überlebt JSON"),
                loaded.Layers[2].CropX == 12 && loaded.Layers[2].CropY == 34
                && loaded.Layers[2].CropWidth == 160 && loaded.Layers[2].CropHeight == 90
                && loaded.Layers[2].CreateLayer().CropWidth == 160, null);

            var allowed = new LcdConditionData(
                Translator.T("Profil"), Translator.T("Profil"), 0, 1, true,
                IsProcessRunning: name => string.Equals(name, "game", StringComparison.OrdinalIgnoreCase));
            var denied = allowed with { LcdConnected = false };
            check("User-Gate-condition", LcdCondition.IsSatisfied(layer.AllowWhen, allowed)
                && !LcdCondition.IsSatisfied(layer.AllowWhen, denied), null);

            var registration = registrations[0];
            var adopted = loaded.AdoptPluginLayer(registration);
            check(Translator.T("Installation wird einmal übernommen"),
                adopted is not null
                && adopted.Origin == GlobalLayerOrigin.PluginInstaller
                && !adopted.Enabled && adopted.Visible
                && loaded.AdoptPluginLayer(registration) is null, null);

            loaded.RejectPluginSource("plugin.new");
            loaded.Layers.Remove(adopted!);
            check(Translator.T("Widerruf verhindert erneute Aktivierung"),
                loaded.AdoptPluginLayer(registration) is null, null);

            loaded.AcceptPluginSource("plugin.new");
            check(Translator.T("Manuelle Freigabe hebt Widerruf auf"),
                loaded.AdoptPluginLayer(registration) is not null, null);

            check(Translator.T("Plugin-Alias wird beim Speichern entfernt"),
                GlobalLayerSourceName.Normalize(
                    "plugin.alpha (Alpha)", GlobalLayerSourceKind.Plugin) == "plugin.alpha", null);
            check(Translator.T("Plugin-Seiten-Alias bleibt erhalten"),
                GlobalLayerSourceName.Normalize(
                    "Beispiel" + GlobalLayerSourceName.PluginPageSuffix,
                    GlobalLayerSourceKind.Plugin)
                == "Beispiel" + GlobalLayerSourceName.PluginPageSuffix, null);
            check(Translator.T("Plugin-Seiten-Alias liefert den Seitennamen"),
                GlobalLayerSourceName.TryGetPluginPageTitle(
                    "Beispiel" + GlobalLayerSourceName.PluginPageSuffix, out var pageTitle)
                && pageTitle == "Beispiel", null);
            check(Translator.T("Kartenname mit Klammern bleibt erhalten"),
                GlobalLayerSourceName.Normalize(
                    Translator.T("Speichertest (Plugin)"), GlobalLayerSourceKind.Card)
                == Translator.T("Speichertest (Plugin)"), null);
            check(Translator.T("Appletname mit Klammern bleibt erhalten"),
                GlobalLayerSourceName.Normalize(
                    Translator.T("LCD Clock (LCDClock)"), GlobalLayerSourceKind.Applet)
                == Translator.T("LCD Clock (LCDClock)"), null);
        }
        finally
        {
            try
            {
                File.Delete(path);
                Directory.Delete(registrationFolder, recursive: true);
            }
            catch (IOException)
            {
                // A temporary test file is best effort; no test should fail because of cleanup.
            }
            catch (UnauthorizedAccessException)
            {
                // Same best-effort cleanup rule for locked temporary files.
            }
        }
    }

    private sealed class FakePlainPlugin : ILcdPlugin
    {
        public string Title => Translator.T("Ohne Opt-out");

        public void Render(ILcdCanvas canvas, LcdRenderContext context)
        {
            // Contract probe only.
        }
    }

    private sealed class FakeOptOutPlugin(bool suppress) : ILcdPlugin, ILcdSuppressBackgroundRemoval
    {
        public string Title => Translator.T("Mit Opt-out");

        public bool SuppressBackgroundRemoval { get; set; } = suppress;

        public void Render(ILcdCanvas canvas, LcdRenderContext context)
        {
            // Contract probe only.
        }
    }

    private sealed class ThrowingOptOutPlugin : ILcdPlugin, ILcdSuppressBackgroundRemoval
    {
        public string Title => Translator.T("Fehlerhaftes Opt-out");

        public bool SuppressBackgroundRemoval => throw new InvalidOperationException("Test");

        public void Render(ILcdCanvas canvas, LcdRenderContext context)
        {
            // Contract probe only.
        }
    }

    private sealed class FakeLayer(string name, int zOrder, bool visible) : ILcdGlobalLayer
    {
        public string LayerName { get; } = name;

        public int LayerZOrder { get; } = zOrder;

        public bool IsLayerVisible { get; } = visible;

        public void RenderLayer(ILcdCanvas canvas, LcdRenderContext context)
        {
            // Registry tests do not render; the host renderer is covered by the WPF build.
        }
    }

    private sealed class FakeHost(string pluginId) : ILcdPluginHost
    {
        public string PluginId { get; } = pluginId;

        public Version ApiVersion => LcdPluginApi.Current;

        public IPluginStorage Storage => throw new NotSupportedException();

        public ILcdInputSource Input => throw new NotSupportedException();

        public void InvalidateRender()
        {
            // Not used by registry tests.
        }
    }
}
