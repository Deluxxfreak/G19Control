using G19Control.App.Lcd;
using G19Control.Core.Events;
using G19Control.Core.Layers;
using G19Control.Core.StateEngine;
using G19Control.LcdSdk;

namespace G19Control.App.Rules;

/// <summary>
/// Registers the capabilities the host already owns with the central engine. Modules keep their own
/// data and APIs; they only advertise explicit, scoped building blocks. No SDK contract is changed
/// and no new automation engine is introduced.
/// </summary>
internal sealed class StateEngineHostAdapter : IDisposable
{
    private readonly object _owner = new();
    private readonly StateEngine _engine;
    private readonly PluginRuntime _runtime;
    private readonly Func<string, bool> _startMacro;
    private readonly Action<LayerActionRequest>? _cardLayerAction;
    private readonly Action _invalidateRender;
    private readonly object _gate = new();
    private string? _activeMacro;
    private bool _disposed;

    public StateEngineHostAdapter(
        StateEngine engine,
        PluginRuntime runtime,
        Func<string, bool> startMacro,
        Action<LayerActionRequest>? cardLayerAction,
        Action invalidateRender)
    {
        _engine = engine;
        _runtime = runtime;
        _startMacro = startMacro;
        _cardLayerAction = cardLayerAction;
        _invalidateRender = invalidateRender;

        RegisterCapabilities();
        runtime.Events.Subscribe(_owner, OnHostEvent);
    }

    /// <summary>Reports completion of the macro started through the engine, if any.</summary>
    public void NotifyMacroFinished(Exception? error)
    {
        string? name;
        lock (_gate)
        {
            name = _activeMacro;
            _activeMacro = null;
        }

        if (name is null)
            return;

        var payload = error is null ? name : $"{name}|{error.Message}";
        _engine.Submit(EngineEvent.Create("macro", "macro.finished", payload));
    }

    /// <summary>Live host facts and flags supplied to registered conditions.</summary>
    public EngineContext CreateContext()
    {
        var context = _runtime.Context;
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["profile"] = context.ProfileName,
            ["page"] = context.PageTitle,
            ["page.index"] = context.PageIndex.ToString(),
            ["page.count"] = context.PageCount.ToString(),
        };
        var flags = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["lcd.connected"] = context.LcdConnected,
        };
        return new EngineContext(DateTimeOffset.Now, facts, flags);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _runtime.Events.Unsubscribe(_owner);
        _engine.Registry.UnregisterOwner(_owner);
    }

    private void RegisterCapabilities()
    {
        var host = EngineScope.Host;
        var macro = EngineScope.Macro;
        var card = EngineScope.Card;
        var layer = EngineScope.GlobalLayer;
        var plugin = EngineScope.Plugin;
        var editor = EngineScope.RuleEditor;
        var all = EngineScope.All;

        var events = new (string Id, string Label, string Description)[]
        {
            ("host.key", "Host-Taste", "G- oder LCD-Taste des Hosts"),
            ("host.page", "Kartenwechsel", "Aktive Karte oder aktives Profil hat gewechselt"),
            ("macro.finished", "Makro beendet", "Ein über die Engine gestartetes Makro ist fertig"),
            ("layer.interact", "Layer-Interaktion", "Benutzer hat mit einem Layer interagiert"),
            ("plugin.event", "Plugin-Ereignis", "Ein Plugin hat ein Ereignis veröffentlicht"),
            ("timer.expired", "Timer abgelaufen", "Ein über die Engine geplanter Timer ist fällig"),
            ("state.changed", "Zustand geändert", "Eine Engine-Zustandsvariable wurde geändert"),
        };
        foreach (var (id, label, description) in events)
            Register(id, EngineCapabilityKind.Event, label, description, all);

        Register("always", EngineCapabilityKind.Condition, "Immer", "Keine Einschränkung", all);
        Register("state.is", EngineCapabilityKind.Condition, "Zustand ist", "Engine-Zustand vergleichen",
            all, P("state", "Zustand"), P("value", "Wert"));
        Register("fact.is", EngineCapabilityKind.Condition, "Host-Fakt ist",
            "Profil, Karte oder Kartenindex vergleichen", all, P("name", "Fakt"), P("value", "Wert"));
        Register("flag.is", EngineCapabilityKind.Condition, "Kennzeichen ist",
            "Host-Kennzeichen wie lcd.connected vergleichen", all, P("name", "Kennzeichen"), P("value", "Wert"));
        Register("time.between", EngineCapabilityKind.Condition, "Uhrzeit im Bereich",
            "Lokale Zeit HH:mm, auch über Mitternacht", all, P("start", "Von"), P("end", "Bis"));
        Register("lcd.connected", EngineCapabilityKind.Condition, "LCD verbunden",
            "Nur ausführen, wenn ein LCD angeschlossen ist", all);

        Register("state.write", EngineCapabilityKind.Action, "Zustand schreiben",
            "Engine-Zustandsvariable setzen", editor | layer | macro | card | plugin | host,
            P("state", "Zustand"), P("value", "Wert"));
        Register("macro.start", EngineCapabilityKind.Action, "Makro starten",
            "Vorhandenes Makro über den bestehenden Makroplayer starten", macro | editor | layer | card,
            P("name", "Makroname"));
        Register("layer.show", EngineCapabilityKind.Action, "Globalen Layer einblenden",
            "Globalen Layer sichtbar machen", layer | editor | macro | card | plugin, P("name", "Layer"));
        Register("layer.hide", EngineCapabilityKind.Action, "Globalen Layer ausblenden",
            "Globalen Layer verbergen", layer | editor | macro | card | plugin, P("name", "Layer"));
        Register("layer.toggle", EngineCapabilityKind.Action, "Globalen Layer umschalten",
            "Sichtbarkeit eines globalen Layers wechseln", layer | editor | macro | card, P("name", "Layer"));
        Register("layer.text", EngineCapabilityKind.Action, "Layer-Text setzen",
            "Text eines globalen Layers aktualisieren und einblenden",
            layer | editor | macro | card | plugin, P("name", "Layer"), P("text", "Text"));
        Register("card.layer", EngineCapabilityKind.Action, "Kartenebene schalten",
            "Bestehende Kartenaktion über den Host ausführen", card | editor | layer | macro,
            P("action", "Aktion"), P("name", "Ebene"));
        Register("host.event", EngineCapabilityKind.Action, "Host-Ereignis senden",
            "Ereignis über die bestehende Host-Event-Bus veröffentlichen", host | editor | macro | plugin,
            P("name", "Ereignis"), P("payload", "Nutzlast", false));
        Register("plugin.request", EngineCapabilityKind.Action, "Plugin-Anfrage",
            "Anfrage an Plugin-Ereignisempfänger senden und auf Antwort warten",
            plugin | editor | layer | macro, P("name", "Ereignis"), P("text", "Text", false));
        Register("engine.log", EngineCapabilityKind.Action, "Diagnoseeintrag",
            "Nachricht im Engine-Protokoll hinterlegen", all, P("text", "Nachricht"));

        _engine.Registry.Register(
            new EngineCapability("engine.stop", EngineCapabilityKind.Action, "Engine stoppen",
                "Engine kontrolliert anhalten", "Engine", "Host", host, [], []),
            _owner,
            action: (_, _) =>
            {
                DispatchStop();
                return Task.FromResult(EngineActionResult.Ok("Engine gestoppt"));
            });
    }

    private void Register(
        string id,
        EngineCapabilityKind kind,
        string label,
        string description,
        EngineScope scope,
        params EngineParameter[] parameters)
    {
        var capability = new EngineCapability(
            id, kind, label, description, kind.ToString(), "Host", scope, parameters, []);
        var owner = _owner;

        switch (kind)
        {
            case EngineCapabilityKind.Event:
                _engine.Registry.Register(capability, owner);
                break;

            case EngineCapabilityKind.Condition:
                _engine.Registry.Register(capability, owner,
                    condition: (values, context) => Evaluate(id, values, context));
                break;

            case EngineCapabilityKind.Action:
                _engine.Registry.Register(capability, owner,
                    action: (invocation, token) => InvokeAsync(id, invocation, token));
                break;
        }
    }

    private static EngineParameter P(string name, string label, bool required = true) =>
        new(name, "text", required, null, null, label);

    private bool Evaluate(
        string id, IReadOnlyDictionary<string, string> values, EngineContext context)
    {
        var value = values.GetValueOrDefault("value", "");
        switch (id)
        {
            case "always":
                return true;
            case "state.is":
                return Text(_engine.Runtime.Get(values.GetValueOrDefault("state", ""))).Equals(
                    Text(value), StringComparison.OrdinalIgnoreCase);
            case "fact.is":
                return Text(context.Fact(values.GetValueOrDefault("name", ""))).Equals(
                    Text(value), StringComparison.OrdinalIgnoreCase);
            case "flag.is":
                return context.Flag(values.GetValueOrDefault("name", ""))
                       == (bool.TryParse(value, out var flag) && flag);
            case "lcd.connected":
                return context.Flag("lcd.connected");
            case "time.between":
                return IsTimeBetween(values.GetValueOrDefault("start", ""),
                    values.GetValueOrDefault("end", ""), context.Now.ToLocalTime().TimeOfDay);
            default:
                return false;
        }
    }

    private static bool IsTimeBetween(string startText, string endText, TimeSpan now)
    {
        if (!TimeSpan.TryParseExact(startText, @"hh\:mm", null, out var start)
            || !TimeSpan.TryParseExact(endText, @"hh\:mm", null, out var end))
            return false;

        return start <= end
            ? now >= start && now <= end
            : now >= start || now <= end;
    }

    private static string Text(string value) => value?.Trim() ?? "";

    private Task<EngineActionResult> InvokeAsync(
        string id, ActionInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var values = invocation.Parameters;
        var text = values.GetValueOrDefault("text", "");

        switch (id)
        {
            case "state.write":
                invocation.Services.SetState(values.GetValueOrDefault("state", ""), text);
                break;

            case "macro.start":
                var name = values.GetValueOrDefault("name", "");
                if (!_startMacro(name))
                    return Task.FromResult(EngineActionResult.Failed($"Makro \"{name}\" nicht gefunden"));
                lock (_gate)
                    _activeMacro = name;
                break;

            case "layer.show":
            case "layer.hide":
            case "layer.toggle":
            case "layer.text":
                var layerName = values.GetValueOrDefault("name", "");
                var action = id switch
                {
                    "layer.hide" => LayerActionKind.Hide,
                    "layer.toggle" => LayerActionKind.Toggle,
                    _ => LayerActionKind.Show,
                };
                _runtime.GlobalLayers.Apply(new LayerActionRequest(
                    action, LayerTargetScope.Global, layerName, null,
                    id == "layer.text" ? text : null));
                _invalidateRender();
                break;

            case "card.layer":
                if (_cardLayerAction is null)
                    return Task.FromResult(EngineActionResult.Failed("Keine Kartenebene verfügbar"));
                var cardAction = ParseLayerAction(values.GetValueOrDefault("action", "show"));
                var cardPayload = values.TryGetValue("payload", out var payloadText)
                    ? payloadText
                    : null;
                _cardLayerAction(new LayerActionRequest(
                    cardAction, LayerTargetScope.Card, values.GetValueOrDefault("name", ""),
                    null, cardPayload));
                break;

            case "host.event":
                var hostPayload = values.TryGetValue("payload", out var eventPayload)
                    ? eventPayload
                    : null;
                _runtime.PublishHostEvent("state-engine",
                    values.GetValueOrDefault("name", ""), hostPayload);
                break;

            case "plugin.request":
                var operationId = invocation.Services.BeginOperation(
                    values.GetValueOrDefault("name", "Plugin-Anfrage"), "Host", invocation.RuleId);
                _runtime.PublishHostEvent("state-engine", "state.engine.request",
                    $"{operationId}|{values.GetValueOrDefault("name", "")}|{text}");
                return Task.FromResult(EngineActionResult.Pending(operationId));

            case "engine.log":
                invocation.Services.Log(invocation.RuleId, EngineLogLevel.Info, text,
                    invocation.Trace.CorrelationId);
                break;

            default:
                return Task.FromResult(EngineActionResult.Failed($"Unbekannte Aktion \"{id}\""));
        }

        return Task.FromResult(EngineActionResult.Ok(id));
    }

    private static LayerActionKind ParseLayerAction(string value) => value.ToLowerInvariant() switch
    {
        "hide" => LayerActionKind.Hide,
        "toggle" => LayerActionKind.Toggle,
        "update" => LayerActionKind.Update,
        _ => LayerActionKind.Show,
    };

    private void DispatchStop()
    {
        // A posted stop keeps the action result deterministic; the worker exits after this event.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            _engine.Stop();
            _invalidateRender();
        }));
    }

    private void OnHostEvent(LcdHostEvent evt)
    {
        if (evt.Name.Equals("state.engine.reply", StringComparison.OrdinalIgnoreCase)
            && evt.Payload is not null)
        {
            var parts = evt.Payload.Split('|', 2);
            if (parts.Length == 2)
                _engine.Runtime.CompleteOperation(parts[0],
                    EngineActionResult.Ok("Plugin geantwortet", parts[1]));
        }

        // Outbound engine requests are not fed back into the engine; only real replies are.
        if (evt.Source.StartsWith("state-engine", StringComparison.OrdinalIgnoreCase))
            return;

        _engine.Submit(EngineEvent.Create(evt.Source, evt.Name, evt.Payload));
    }
}
