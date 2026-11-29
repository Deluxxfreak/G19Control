using G19Control.Localization;
using G19Control.Core.Layers;

namespace G19Control.Core.Events;

/// <summary>Headless checks for the event bus, rule matching and global layer state. No device or UI.</summary>
public static class LayerEventSelfTest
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

        static bool WaitFor(Func<bool> predicate, int timeoutMs = 2000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < until)
            {
                if (predicate())
                    return true;
                Thread.Sleep(10);
            }

            return predicate();
        }

        Section(lines, Translator.T("Event-Bus"));
        using (var bus = new HostEventBus())
        {
            var first = new object();
            var second = new object();
            var broken = new object();
            var firstCount = 0;
            var secondCount = 0;
            bus.Subscribe(first, _ => Interlocked.Increment(ref firstCount));
            bus.Subscribe(second, _ => Interlocked.Increment(ref secondCount));
            bus.Subscribe(broken, _ => throw new InvalidOperationException(Translator.T("test receiver")));

            Check(Translator.T("drei Empfänger registriert"), bus.SubscriberCount == 3);
            bus.Publish(LcdHostEvent.Create("test", "probe"));
            Check(Translator.T("Zustellung an alle Empfänger"),
                WaitFor(() => Volatile.Read(ref firstCount) == 1 && Volatile.Read(ref secondCount) == 1),
                Translator.TFormat($"{Volatile.Read(ref firstCount)}/{Volatile.Read(ref secondCount)}"));

            bus.Unsubscribe(first);
            bus.Publish(LcdHostEvent.Create("test", "probe"));
            Check(Translator.T("Abmeldung wirkt"), WaitFor(() => Volatile.Read(ref secondCount) == 2)
                && Volatile.Read(ref firstCount) == 1);
        }

        Section(lines, Translator.T("Regeln und JSON"));
        var missingPath = Path.Combine(Path.GetTempPath(), "g19-layerevents-missing-test.json");
        if (File.Exists(missingPath))
            File.Delete(missingPath);
        var missing = LayerEventConfig.Load(missingPath, out var missingWarning);
        Check(Translator.T("fehlende Datei ist harmlos"), missing.Rules.Count == 0 && missingWarning is null);

        var configPath = Path.Combine(Path.GetTempPath(), "g19-layerevents-selftest.json");
        try
        {
            File.WriteAllText(configPath, """
                {
                  "rules": [
                    { "event": "key.g1.press", "action": "toggle", "scope": "global", "target": "Status" },
                    { "event": "media.playpause", "action": "show", "scope": "card", "target": "Pause", "card": "Media" }
                  ]
                }
                """);

            var config = LayerEventConfig.Load(configPath, out var warning);
            var rules = config.BuildRules(out var errors);
            Check(Translator.T("Regeln gelesen"), warning is null && rules.Count == 2 && errors.Count == 0,
                Translator.TFormat($"{rules.Count} Regeln, {errors.Count} Fehler"));

            var processor = new EventRuleProcessor();
            processor.SetRules(rules);
            Check(Translator.T("Regelanzahl"), processor.Count == 2);

            var keyMatches = processor.Match(LcdHostEvent.Create("key", "key.g1.press"));
            Check(Translator.T("globale Regel matcht"), keyMatches.Count == 1
                && keyMatches[0].Scope == LayerTargetScope.Global
                && keyMatches[0].Target == "Status");

            var mediaMatches = processor.Match(LcdHostEvent.Create("media", "media.playpause"));
            Check(Translator.T("Kartenregel behält Kartenbezug"), mediaMatches.Count == 1
                && mediaMatches[0].Scope == LayerTargetScope.Card
                && mediaMatches[0].Card == "Media");
        }
        finally
        {
            TryDelete(configPath);
        }

        Section(lines, Translator.T("Globale Layer"));
        var layers = new GlobalLayerManager();
        layers.Apply(new LayerActionRequest(
            LayerActionKind.Show, LayerTargetScope.Global, "Status", null, Translator.T("Bereit")));
        var status = layers.Find("Status");
        Check(Translator.T("Show erzeugt sichtbaren Layer"),
              status is { Visible: true } && status.Text == Translator.T("Bereit"));

        layers.Apply(new LayerActionRequest(
            LayerActionKind.Toggle, LayerTargetScope.Global, "Status", null, null));
        Check(Translator.T("Toggle blendet aus"), status is { Visible: false });

        layers.Apply(new LayerActionRequest(
            LayerActionKind.Update, LayerTargetScope.Global, "Status", null, Translator.T("Aktualisiert")));
        Check(Translator.T("Update setzt Text und Sichtbarkeit"),
              status is { Visible: true } && status.Text == Translator.T("Aktualisiert"));

        var hint = layers.Ensure(Translator.T("Hinweis"));
        hint.ZOrder = 10;
        hint.Visible = true;
        var ordered = layers.VisibleLayers;
        Check(Translator.T("Z-Reihenfolge stabil"), ordered.Count == 2
            && string.Equals(ordered[0].Name, "Status", StringComparison.Ordinal)
            && string.Equals(ordered[1].Name, Translator.T("Hinweis"), StringComparison.Ordinal));

        layers.HideAll();
        Check(Translator.T("HideAll lässt keine Renderlast"), layers.VisibleLayers.Count == 0);

        allPassed = passed;
        return lines;
    }

    private static void Section(List<string> lines, string name) => lines.Add("--- " + name);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // Temporary file cleanup is best-effort.
        }
        catch (UnauthorizedAccessException)
        {
            // Temporary file cleanup is best-effort.
        }
    }
}
