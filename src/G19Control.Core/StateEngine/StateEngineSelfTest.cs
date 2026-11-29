using G19Control.Localization;
namespace G19Control.Core.StateEngine;

/// <summary>
/// Headless contract tests for the central engine: normal execution, errors, capability boundaries,
/// transitions, persistence, recursion, cancellation, scheduler and the six end-to-end scenarios.
/// No device, UI or plugin folder is required.
/// </summary>
public static class StateEngineSelfTest
{
    public static IReadOnlyList<string> Run(out bool allPassed)
    {
        var lines = new List<string>();
        var passed = true;

        void Check(string name, bool condition, string? detail = null)
        {
            if (!condition)
                passed = false;
            lines.Add(Translator.Tf("{0} {1}", condition ? "PASS" : "FAIL", Translator.T(name))
                      + (string.IsNullOrEmpty(detail) ? "" : " - " + Translator.T(detail)));
        }

        void Section(string name) => lines.Add(Translator.TFormat($"== {name} =="));

        var path = Path.Combine(
            Path.GetTempPath(), $"g19stateengine-{Guid.NewGuid():N}.json");
        var facts = new Dictionary<string, string> { ["profile"] = "Spiel" };
        var flags = new Dictionary<string, bool> { ["process.game"] = true };

        StateEngine CreateEngine() =>
            new(path, () => new EngineContext(DateTimeOffset.Now, facts, flags));

        static string? WaitForPending(EngineRuntimeState runtime, int timeoutMs)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                var pending = runtime.PendingSnapshot().FirstOrDefault(candidate =>
                    candidate.Status == PendingOperationStatus.Pending);
                if (pending is not null)
                    return pending.Id;
                Thread.Sleep(5);
            }
            return null;
        }

        try
        {
            var engine = CreateEngine();
            RegisterCapabilities(engine);

            Section(Translator.T("Registrierung"));
            Check(Translator.T("Bausteine registriert"), engine.Registry.Capabilities.Count >= 12);
            Check("Scope-Filter", engine.Registry.ForScope(EngineScope.Macro)
                .Any(capability => capability.Id == "layer.activate"));
            Check(Translator.T("Verbotene Fähigkeit nicht im Scope"),
                !engine.Registry.IsAllowed("macro.create", EngineScope.Card));
            Check(Translator.T("Voraussetzung geprüft"),
                engine.ValidateRule(new RuleDefinition
                {
                    Name = Translator.T("Abhängigkeit"),
                    CallerScope = nameof(EngineScope.RuleEditor),
                    Actions = [new ActionSpec { Type = "needs.dependency" }],
                }).Any(error => error.Contains(
                    Translator.TFormat($"\"{"needs.dependency"}\" benötigt die nicht registrierte Fähigkeit \"{"missing.capability"}\""),
                    StringComparison.Ordinal)));

            Section("Normalfall");
            engine.UpsertRule(new RuleDefinition
            {
                Id = "normal", Name = "Normalfall", Triggers = ["test.trigger"],
                Actions = [new ActionSpec
                {
                    Type = "test.set",
                    Parameters = new Dictionary<string, string> { ["value"] = Translator.T("ok") },
                }],
            });
            engine.Submit(EngineEvent.Create("test", "test.trigger"));
            engine.WaitForIdle();
            Check(Translator.T("Aktion ausgeführt"), engine.Runtime.Get("result") == Translator.T("ok"));

            Section(Translator.T("Simulation"));
            engine.Runtime.Set("result", "");
            engine.Simulate(EngineEvent.Create("test", "test.trigger"));
            engine.WaitForIdle();
            Check(Translator.T("Simulation führt keine Aktion aus"), engine.Runtime.Get("result") == "");
            Check(Translator.T("Simulation protokolliert"), engine.Runtime.Log().Any(entry =>
                entry.Message.Contains(Translator.T("Simulation: Aktion"))));

            Section(Translator.T("Fehlerfall"));
            engine.Runtime.Set("result", "");
            engine.UpsertRule(new RuleDefinition
            {
                Id = "failure", Name = Translator.T("Fehlerfall"), Triggers = ["test.error"],
                Actions =
                [
                    new ActionSpec { Type = "test.fail" },
                    new ActionSpec
                    {
                        Type = "test.set",
                        Parameters = new Dictionary<string, string> { ["value"] = Translator.T("weiter") },
                    },
                ],
            });
            engine.Submit(EngineEvent.Create("test", "test.error"));
            engine.WaitForIdle();
            Check(Translator.T("Fehler protokolliert"), engine.Runtime.Log().Any(entry =>
                entry.Level == EngineLogLevel.Error && entry.Message.Contains(Translator.T("Testfehler"))));
            Check(Translator.T("Fehler stoppt nachfolgende Aktion nicht"), engine.Runtime.Get("result") == Translator.T("weiter"));

            Section(Translator.T("Berechtigung zur Laufzeit"));
            var denied = new RuleDefinition
            {
                Id = "denied", Name = "Verboten", CallerScope = nameof(EngineScope.Card),
                Triggers = ["test.denied"],
                Actions = [new ActionSpec { Type = "macro.create" }],
            };
            Check(Translator.T("Editor-Validierung erkennt fehlende Rechte"),
                engine.ValidateRule(denied).Any(error => error.Contains(Translator.T("nicht freigegeben"))));
            engine.UpsertRule(denied);
            engine.Runtime.Set("capability.done", "");
            engine.Submit(EngineEvent.Create("test", "test.denied"));
            engine.WaitForIdle();
            Check(Translator.T("Laufzeit verweigert Aktion"), engine.Runtime.Get("capability.done") == "");
            Check(Translator.T("Verweigerung protokolliert"), engine.Runtime.Log().Any(entry =>
                entry.Level == EngineLogLevel.Error
                && entry.Message.Contains(Translator.T("nicht freigegeben"))));

            Section(Translator.T("Zustandsübergang"));
            engine.UpsertRule(new RuleDefinition
            {
                Id = "transition", Name = Translator.T("Übergang"), Triggers = ["test.transition"],
                Transitions = [new TransitionSpec { StateName = Translator.T("phase"), To = "DONE" }],
            });
            engine.Submit(EngineEvent.Create("test", "test.transition"));
            engine.WaitForIdle();
            Check(Translator.T("Zustand gesetzt"), engine.Runtime.Get(Translator.T("phase")) == "DONE");
            Check(Translator.T("Übergang protokolliert"), engine.Runtime.Log().Any(entry =>
                entry.Message.Contains(Translator.T("Übergang phase"))));

            Section("Rekursion");
            engine.UpsertRule(new RuleDefinition
            {
                Id = "loop", Name = Translator.T("Selbstauslösung"), Triggers = ["loop.self"],
                Actions = [new ActionSpec
                {
                    Type = "test.publish",
                    Parameters = new Dictionary<string, string> { ["name"] = "loop.self" },
                }],
            });
            var beforeRecursion = engine.RecursionCount;
            engine.Submit(EngineEvent.Create("test", "loop.self"));
            engine.WaitForIdle();
            Check(Translator.T("Zyklus erkannt"), engine.RecursionCount > beforeRecursion);
            Check(Translator.T("Zyklus protokolliert"), engine.Runtime.Log().Any(entry =>
                entry.Message.Contains(Translator.T("Rekursion erkannt"))));

            Section(Translator.T("Asynchrone Antwort"));
            engine.UpsertRule(new RuleDefinition
            {
                Id = "async", Name = "Asynchron", Triggers = ["test.async"],
                Actions = [new ActionSpec { Type = "test.async", AwaitReply = true, TimeoutMs = 1500 }],
            });
            engine.Submit(EngineEvent.Create("test", "test.async"));
            var operationId = WaitForPending(engine.Runtime, 1500);
            Check(Translator.T("Vorgang ausstehend"), operationId is not null);
            if (operationId is not null)
                engine.CompleteOperation(operationId,
                    EngineActionResult.Ok("quittiert", "reply-ok"));
            engine.WaitForIdle();
            Check(Translator.T("Antwort verarbeitet"), engine.Runtime.Log().Any(entry =>
                entry.Message.Contains(Translator.T("Antwort auf \"test.async\""))
                && entry.Message.Contains("reply-ok")));
            Check(Translator.T("Vorgang abgeschlossen"),
                engine.Runtime.PendingSnapshot().All(item =>
                    item.Status != PendingOperationStatus.Pending));

            Section(Translator.T("Scheduler und Abbruch"));
            engine.Runtime.Set("result", "");
            engine.UpsertRule(new RuleDefinition
            {
                Id = "timer", Name = "Timer", Triggers = ["timer.expired"],
                Actions = [new ActionSpec
                {
                    Type = "test.set",
                    Parameters = new Dictionary<string, string> { ["value"] = "timer" },
                }],
            });
            var scheduleId = engine.Schedule("test", "timer.expired", TimeSpan.FromMilliseconds(40));
            Check(Translator.T("Timer registriert"), engine.Scheduled.Any(item => item.Id == scheduleId));
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (engine.Runtime.Get("result") != "timer" && DateTime.UtcNow < deadline)
                Thread.Sleep(10);
            Check(Translator.T("Timer-Event ausgeführt"), engine.Runtime.Get("result") == "timer");
            Check(Translator.T("Timer verbraucht"), !engine.Scheduled.Any(item => item.Id == scheduleId));

            engine.Runtime.Set("result", "");
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                engine.Submit(EngineEvent.Create("test", "test.trigger"), cancelled.Token);
                engine.WaitForIdle();
                Check(Translator.T("abgebrochenes Event ohne Wirkung"), engine.Runtime.Get("result") == "");
            }

            Section(Translator.T("Ende-zu-Ende: Makro und Layer"));
            engine.UpsertRule(new RuleDefinition
            {
                Id = "e2e-macro-layer", Name = Translator.T("Makro aktiviert Layer"),
                Triggers = ["macro.finished"],
                Actions = [new ActionSpec
                {
                    Type = "layer.activate",
                    Parameters = new Dictionary<string, string> { ["name"] = "{payload}" },
                }],
            });
            engine.Submit(EngineEvent.Create("macro", "macro.finished", Translator.T("Spielhinweis")));
            engine.WaitForIdle();
            Check(Translator.T("Makro → Layer"), engine.Runtime.Get("layer.active") == Translator.T("Spielhinweis"));

            engine.UpsertRule(new RuleDefinition
            {
                Id = "e2e-layer-macro", Name = Translator.T("Layer startet Makro"),
                Triggers = ["layer.interact"],
                Actions = [new ActionSpec
                {
                    Type = "macro.start",
                    Parameters = new Dictionary<string, string> { ["name"] = "{payload}" },
                }],
            });
            engine.Submit(EngineEvent.Create("layer", "layer.interact", "Notizen"));
            engine.WaitForIdle();
            Check(Translator.T("Layer → Makro"), engine.Runtime.Get("macro.started") == "Notizen");

            Section(Translator.T("Ende-zu-Ende: Host-Text"));
            engine.UpsertRule(new RuleDefinition
            {
                Id = "e2e-host-show", Name = Translator.T("Prozess läuft"), Triggers = ["host.process.running"],
                Conditions = [new ConditionSpec
                {
                    Type = "flag.is",
                    Parameters = new Dictionary<string, string>
                    {
                        ["name"] = "process.game", ["value"] = "true",
                    },
                }],
                Actions = [new ActionSpec
                {
                    Type = "text.show",
                    Parameters = new Dictionary<string, string> { ["text"] = "{payload}" },
                }],
            });
            engine.UpsertRule(new RuleDefinition
            {
                Id = "e2e-host-hide", Name = Translator.T("Prozess beendet"), Triggers = ["host.process.stopped"],
                Actions = [new ActionSpec { Type = "text.hide" }],
            });
            engine.Submit(EngineEvent.Create("host", "host.process.running", Translator.T("Spiel läuft noch")));
            engine.WaitForIdle();
            Check(Translator.T("Host → Text eingeblendet"), engine.Runtime.Get("text") == Translator.T("Spiel läuft noch"));
            flags["process.game"] = false;
            engine.Submit(EngineEvent.Create("host", "host.process.running", "ignoriert"));
            engine.WaitForIdle();
            Check(Translator.T("Condition blockiert Text"), engine.Runtime.Get("text") == Translator.T("Spiel läuft noch"));
            engine.Submit(EngineEvent.Create("host", "host.process.stopped"));
            engine.WaitForIdle();
            Check(Translator.T("Text ausgeblendet"), engine.Runtime.Get("text") == "");

            Section(Translator.T("Ende-zu-Ende: Plugin und Workflow"));
            engine.UpsertRule(new RuleDefinition
            {
                Id = "e2e-plugin-layer", Name = "Plugin-Benachrichtigung",
                Triggers = ["plugin.notification"],
                Actions =
                [
                    new ActionSpec
                    {
                        Type = "layer.activate",
                        Parameters = new Dictionary<string, string>
                        {
                            ["name"] = "WashingMachineNotification",
                        },
                    },
                    new ActionSpec
                    {
                        Type = "state.write",
                        Parameters = new Dictionary<string, string>
                        {
                            ["state"] = "workflow", ["value"] = "PENDING",
                        },
                    },
                ],
            });
            engine.Submit(EngineEvent.Create("plugin.washer", "plugin.notification", Translator.T("fertig")));
            engine.WaitForIdle();
            Check(Translator.T("Plugin → Layer"), engine.Runtime.Get("layer.active") == "WashingMachineNotification");
            Check(Translator.T("Workflow angelegt"), engine.Runtime.Get("workflow") == "PENDING");

            engine.Runtime.Set("layer.visible", "false");
            Check(Translator.T("Layer-Ausblendung erhält Workflow"), engine.Runtime.Get("workflow") == "PENDING");

            engine.UpsertRule(new RuleDefinition
            {
                Id = "e2e-layer-plugin", Name = Translator.T("Layer quittiert an Plugin"),
                Triggers = ["layer.ack"],
                Actions =
                [
                    new ActionSpec { Type = "plugin.ack", AwaitReply = true, TimeoutMs = 1500 },
                    new ActionSpec
                    {
                        Type = "state.write",
                        Parameters = new Dictionary<string, string>
                        {
                            ["state"] = "workflow", ["value"] = "ACKNOWLEDGED",
                        },
                    },
                ],
            });
            engine.Submit(EngineEvent.Create("layer", "layer.ack", Translator.T("ok")));
            var pluginOperation = WaitForPending(engine.Runtime, 1500);
            Check(Translator.T("Plugin-Antwort ausstehend"), pluginOperation is not null);
            if (pluginOperation is not null)
                engine.CompleteOperation(pluginOperation,
                    EngineActionResult.Ok(Translator.T("an Plugin gesendet"), "ha-ack"));
            engine.WaitForIdle();
            Check(Translator.T("Layer → Plugin mit Rückmeldung"), engine.Runtime.Log().Any(entry =>
                entry.Message.Contains(Translator.T("Antwort auf \"plugin.ack\""))
                && entry.Message.Contains("ha-ack")));
            Check(Translator.T("Workflow abgeschlossen"), engine.Runtime.Get("workflow") == "ACKNOWLEDGED");
            Check(Translator.T("Quittierung ist nicht 'erledigt'"), engine.Runtime.Get("workflow") != "DONE");

            Section("Persistenz");
            engine.Save(out var saveError);
            Check(Translator.T("Speichern ohne Fehler"), saveError is null, saveError);
            var rulesBeforeDispose = engine.Rules.Count;
            engine.Dispose();

            var restored = CreateEngine();
            RegisterCapabilities(restored);
            Check(Translator.T("Regeln geladen"), restored.Rules.Count >= rulesBeforeDispose,
                Translator.TFormat($"{restored.Rules.Count} von {rulesBeforeDispose}"));
            Check(Translator.T("Zustände geladen"), restored.Runtime.Get("workflow") == "ACKNOWLEDGED"
                                      && restored.Runtime.Get("layer.active") == "WashingMachineNotification");
            Check(Translator.T("Gespeicherte Regel aktiv"), restored.FindRule("e2e-macro-layer") is not null);
            restored.Dispose();
        }
        catch (Exception ex)
        {
            passed = false;
            lines.Add(Translator.T("FAIL unerwartete Ausnahme – ") + ex.Message);
        }
        finally
        {
            try
            {
                File.Delete(path);
                File.Delete(path + ".tmp");
            }
            catch (IOException)
            {
                // Temporary test files are best effort.
            }
        }

        allPassed = passed;
        return lines;
    }

    private static void RegisterCapabilities(StateEngine engine)
    {
        static EngineCapability Describe(
            string id, EngineCapabilityKind kind, EngineScope scope,
            params EngineParameter[] parameters) =>
            new(id, kind, id, id, kind.ToString(), "StateEngineSelfTest", scope, parameters, []);

        var all = EngineScope.All;
        var owner = "StateEngineSelfTest";

        engine.Registry.Register(Describe("test.trigger", EngineCapabilityKind.Event, all), owner);
        engine.Registry.Register(Describe("loop.self", EngineCapabilityKind.Event, all), owner);
        engine.Registry.Register(Describe("macro.finished", EngineCapabilityKind.Event, all), owner);
        engine.Registry.Register(Describe("layer.interact", EngineCapabilityKind.Event, all), owner);
        engine.Registry.Register(Describe("host.process.running", EngineCapabilityKind.Event, all), owner);

        engine.Registry.Register(Describe("always", EngineCapabilityKind.Condition, all), owner,
            condition: (_, _) => true);
        engine.Registry.Register(Describe("flag.is", EngineCapabilityKind.Condition, all,
            new EngineParameter("name", "text", true),
            new EngineParameter("value", "text", true)), owner,
            condition: (parameters, context) =>
                context.Flag(parameters.GetValueOrDefault("name", ""))
                == string.Equals(parameters.GetValueOrDefault("value", ""), "true",
                    StringComparison.OrdinalIgnoreCase));

        engine.Registry.Register(Describe("test.set", EngineCapabilityKind.Action, all,
            new EngineParameter("value", "text", true)), owner,
            action: (invocation, _) =>
            {
                invocation.Services.SetState("result", invocation.Parameters.GetValueOrDefault("value", ""));
                return Task.FromResult(EngineActionResult.Ok("gesetzt"));
            });
        engine.Registry.Register(Describe("state.write", EngineCapabilityKind.Action, all,
            new EngineParameter("state", "text", true),
            new EngineParameter("value", "text", true)), owner,
            action: (invocation, _) =>
            {
                invocation.Services.SetState(
                    invocation.Parameters.GetValueOrDefault("state", ""),
                    invocation.Parameters.GetValueOrDefault("value", ""));
                return Task.FromResult(EngineActionResult.Ok(Translator.T("Zustand geschrieben")));
            });
        engine.Registry.Register(Describe("test.fail", EngineCapabilityKind.Action, all), owner,
            action: (_, _) => throw new InvalidOperationException(Translator.T("Testfehler")));
        engine.Registry.Register(Describe("test.publish", EngineCapabilityKind.Action, all,
            new EngineParameter("name", "text", true)), owner,
            action: (invocation, _) =>
            {
                invocation.Services.Publish(EngineEvent.Create(
                    "test", invocation.Parameters.GetValueOrDefault("name", "")));
                return Task.FromResult(EngineActionResult.Ok(Translator.T("veröffentlicht")));
            });
        engine.Registry.Register(Describe("test.async", EngineCapabilityKind.Action, all), owner,
            action: (invocation, _) => Task.FromResult(EngineActionResult.Pending(
                invocation.Services.BeginOperation("Testantwort", owner, invocation.RuleId))));
        engine.Registry.Register(Describe("macro.create", EngineCapabilityKind.Action,
            EngineScope.Macro), owner,
            action: (invocation, _) =>
            {
                invocation.Services.SetState("capability.done", "yes");
                return Task.FromResult(EngineActionResult.Ok(Translator.T("Makro angelegt")));
            });
        engine.Registry.Register(new EngineCapability(
            "needs.dependency", EngineCapabilityKind.Action, Translator.T("Abhängig"), Translator.T("Abhängig"), "Test",
            owner, all, [], ["missing.capability"]), owner,
            action: (_, _) => Task.FromResult(EngineActionResult.Ok()));
        engine.Registry.Register(Describe("macro.start", EngineCapabilityKind.Action,
            EngineScope.Macro | EngineScope.RuleEditor,
            new EngineParameter("name", "text", true)), owner,
            action: (invocation, _) =>
            {
                invocation.Services.SetState("macro.started",
                    invocation.Parameters.GetValueOrDefault("name", ""));
                return Task.FromResult(EngineActionResult.Ok(Translator.T("Makro gestartet")));
            });
        engine.Registry.Register(Describe("layer.activate", EngineCapabilityKind.Action,
            EngineScope.GlobalLayer | EngineScope.Macro | EngineScope.RuleEditor,
            new EngineParameter("name", "text", true)), owner,
            action: (invocation, _) =>
            {
                invocation.Services.SetState("layer.active",
                    invocation.Parameters.GetValueOrDefault("name", ""));
                return Task.FromResult(EngineActionResult.Ok(Translator.T("Layer aktiviert")));
            });
        engine.Registry.Register(Describe("text.show", EngineCapabilityKind.Action,
            EngineScope.Host | EngineScope.Card | EngineScope.RuleEditor,
            new EngineParameter("text", "text", true)), owner,
            action: (invocation, _) =>
            {
                invocation.Services.SetState("text", invocation.Parameters.GetValueOrDefault("text", ""));
                return Task.FromResult(EngineActionResult.Ok(Translator.T("Text eingeblendet")));
            });
        engine.Registry.Register(Describe("text.hide", EngineCapabilityKind.Action,
            EngineScope.Host | EngineScope.Card | EngineScope.RuleEditor), owner,
            action: (invocation, _) =>
            {
                invocation.Services.SetState("text", "");
                return Task.FromResult(EngineActionResult.Ok(Translator.T("Text ausgeblendet")));
            });
        engine.Registry.Register(Describe("plugin.ack", EngineCapabilityKind.Action,
            EngineScope.Plugin | EngineScope.RuleEditor), owner,
            action: (invocation, _) => Task.FromResult(EngineActionResult.Pending(
                invocation.Services.BeginOperation("Plugin-Quittierung", owner, invocation.RuleId))));
    }
}
