using G19Control.Localization;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace G19Control.Core.StateEngine;

/// <summary>One timer scheduled through the engine, shown in the editor and cancellable by id.</summary>
public sealed record EngineScheduleInfo(
    string Id, string Source, string Name, string? Payload, DateTimeOffset Created, DateTimeOffset Due);

/// <summary>
/// Central, generic rule engine. One deterministic worker consumes events, evaluates registered
/// conditions, executes registered actions, applies state transitions and awaits asynchronous
/// replies. The engine owns no Fachmodul and touches no hardware.
/// </summary>
public sealed class StateEngine : IStateEngineServices, IDisposable
{
    private const int MaxDepth = 16;

    private sealed record Envelope(
        EngineEvent Event,
        CancellationToken Token,
        int Depth,
        string Chain,
        bool Simulation);

    private readonly object _gate = new();
    private readonly EngineCapabilityRegistry _registry = new();
    private readonly EngineRuntimeState _runtime = new();
    private readonly Channel<Envelope> _queue = Channel.CreateBounded<Envelope>(
        new BoundedChannelOptions(1024)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
    private readonly CancellationTokenSource _shutdown = new();
    private readonly AsyncLocal<EngineTrace?> _trace = new();
    private readonly Dictionary<string, (Timer Timer, EngineScheduleInfo Info)> _timers =
        new(StringComparer.Ordinal);
    private readonly Func<EngineContext> _contextFactory;
    private readonly string _configPath;
    private readonly Task _worker;
    private List<RuleDefinition> _rules = [];
    private int _inFlight;
    private long _submitted;
    private long _completed;
    private int _dropped;
    private int _recursions;
    private int _processed;
    private bool _disposed;

    public StateEngine(string? configPath = null, Func<EngineContext>? contextFactory = null)
    {
        _configPath = configPath ?? StateEngineConfig.DefaultPath;
        _contextFactory = contextFactory ?? (() => EngineContext.Empty);
        var config = StateEngineConfig.Load(_configPath, out var warning);
        _rules = [.. config.Rules.OrderBy(rule => rule.Priority).ThenBy(rule => rule.Id, StringComparer.Ordinal)];
        _runtime.LoadStates(config.States);
        if (warning is not null)
            _runtime.AppendLog(EngineLogLevel.Warn, "", $"Konfiguration: {warning}", null);
        _worker = Task.Run(RunAsync);
    }

    public EngineCapabilityRegistry Registry => _registry;

    public EngineRuntimeState Runtime => _runtime;

    public IReadOnlyList<RuleDefinition> Rules
    {
        get
        {
            lock (_gate)
                return [.. _rules.OrderBy(rule => rule.Priority)
                    .ThenBy(rule => rule.Id, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public IReadOnlyList<EngineScheduleInfo> Scheduled
    {
        get
        {
            lock (_gate)
                return _timers.Values.Select(entry => entry.Info)
                    .OrderBy(info => info.Due).ThenBy(info => info.Id, StringComparer.Ordinal)
                    .ToArray();
        }
    }

    public bool IsRunning => !_shutdown.IsCancellationRequested;

    public bool IsIdle =>
        Volatile.Read(ref _completed) >= Volatile.Read(ref _submitted)
        && Volatile.Read(ref _inFlight) == 0;

    public int DroppedCount => Volatile.Read(ref _dropped);

    public int RecursionCount => Volatile.Read(ref _recursions);

    public int ProcessedCount => Volatile.Read(ref _processed);

    public string ConfigPath => _configPath;

    /// <summary>Enqueues an event. The publisher never runs rule code on its own thread.</summary>
    public void Submit(EngineEvent evt, CancellationToken token = default)
    {
        Enqueue(new Envelope(
            evt with { CorrelationId = evt.CorrelationId ?? Guid.NewGuid().ToString("N") },
            token, 0, "", false));
    }

    /// <summary>Test hook: identical to Submit but marks the originating log entries.</summary>
    public void Simulate(EngineEvent evt) =>
        Enqueue(new Envelope(
            evt with { CorrelationId = evt.CorrelationId ?? Guid.NewGuid().ToString("N") },
            CancellationToken.None, 0, "", true));

    private void Enqueue(Envelope envelope)
    {
        if (_queue.Writer.TryWrite(envelope))
        {
            Interlocked.Increment(ref _submitted);
            return;
        }

        Interlocked.Increment(ref _dropped);
        _runtime.AppendLog(EngineLogLevel.Error, "", Translator.T("Event-Queue voll – Ereignis verworfen"),
            envelope.Event.CorrelationId);
    }

    /// <summary>Waits until the worker has consumed all queued events. Intended for tests and UI.</summary>
    public bool WaitForIdle(int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!IsIdle && DateTime.UtcNow < deadline)
            Thread.Sleep(5);
        return IsIdle;
    }

    public void SetRules(IEnumerable<RuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        lock (_gate)
            _rules = [.. rules.OrderBy(rule => rule.Priority)
                .ThenBy(rule => rule.Id, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Reloads rules and states from disk without restarting the worker.</summary>
    public void Reload(out string? warning)
    {
        var config = StateEngineConfig.Load(_configPath, out warning);
        SetRules(config.Rules);
        _runtime.LoadStates(config.States);
        _runtime.ClearLog();
        _runtime.AppendLog(EngineLogLevel.Info, "", Translator.TFormat($"Regeln geladen: {_configPath}"), null);
    }

    public void UpsertRule(RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (string.IsNullOrWhiteSpace(rule.Id))
            rule.Id = Guid.NewGuid().ToString("N");

        lock (_gate)
        {
            var index = _rules.FindIndex(candidate =>
                string.Equals(candidate.Id, rule.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                _rules[index] = rule;
            else
                _rules.Add(rule);
        }
    }

    public bool RemoveRule(string id)
    {
        lock (_gate)
        {
            var index = _rules.FindIndex(candidate =>
                string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return false;
            _rules.RemoveAt(index);
            return true;
        }
    }

    public RuleDefinition? FindRule(string id)
    {
        lock (_gate)
            return _rules.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public bool SetRuleState(string id, RuleRunState state)
    {
        lock (_gate)
        {
            var rule = _rules.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
            if (rule is null)
                return false;
            rule.State = state;
            return true;
        }
    }

    /// <summary>Checks a rule against the live registry before it can be enabled or saved.</summary>
    public string[] ValidateRule(RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(rule.Name))
            errors.Add(Translator.T("Name fehlt"));
        if (rule.Triggers.Count == 0 || rule.Triggers.All(string.IsNullOrWhiteSpace))
            errors.Add(Translator.T("mindestens ein Trigger fehlt"));

        var scope = ParseScope(rule.CallerScope, EngineScope.RuleEditor);
        ValidateConditions(rule.Conditions, scope, errors);
        ValidateActions(rule.Actions, scope, errors);
        foreach (var transition in rule.Transitions)
        {
            if (string.IsNullOrWhiteSpace(transition.To))
                errors.Add(Translator.T("Zielzustand einer Transition fehlt"));
            ValidateConditions(transition.Conditions, scope, errors);
            ValidateActions(transition.Actions, scope, errors);
        }

        return [.. errors];
    }

    public void Save(out string? error)
    {
        var config = new StateEngineConfig
        {
            Rules = [.. Rules],
            States = new Dictionary<string, string>(_runtime.SnapshotStates()),
        };
        config.Save(_configPath, out error);
        if (error is null)
            _runtime.AppendLog(EngineLogLevel.Info, "", Translator.TFormat($"Regeln gespeichert: {_configPath}"), null);
    }

    /// <summary>Schedules a future event. Reusing an id replaces the previous timer.</summary>
    public string Schedule(
        string source, string name, TimeSpan delay, string? payload = null, string? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var key = id ?? Guid.NewGuid().ToString("N");
        var info = new EngineScheduleInfo(
            key, source, name, payload, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.Add(delay));

        lock (_gate)
        {
            if (_timers.TryGetValue(key, out var existing))
                existing.Timer.Dispose();
            var timer = new Timer(_ => OnScheduleFired(key), null, delay, Timeout.InfiniteTimeSpan);
            _timers[key] = (timer, info);
        }

        return key;
    }

    public bool CancelSchedule(string id)
    {
        Timer? timer = null;
        lock (_gate)
        {
            if (_timers.Remove(id, out var entry))
                timer = entry.Timer;
        }
        timer?.Dispose();
        return timer is not null;
    }

    public void Stop()
    {
        lock (_gate)
        {
            foreach (var key in _timers.Keys.ToArray())
            {
                _timers[key].Timer.Dispose();
                _timers.Remove(key);
            }
        }

        _runtime.CancelAll();
        _shutdown.Cancel();
        _queue.Writer.TryComplete();
        try
        {
            _worker.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch (AggregateException)
        {
            // Shutdown is best effort; the worker isolates rule errors itself.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
        _shutdown.Dispose();
    }

    // ---- IStateEngineServices ---------------------------------------------------------------

    public void Publish(EngineEvent evt) => PublishInternal(evt, _trace.Value?.RuleId);

    public void SetState(string name, string value)
    {
        _runtime.Set(name, value);
        Log("", EngineLogLevel.Info, Translator.TFormat($"Zustand {name} = {value}"), _trace.Value?.CorrelationId);
    }

    public void Log(string ruleId, EngineLogLevel level, string message, string? correlationId = null) =>
        _runtime.AppendLog(level, ruleId, message,
            correlationId ?? _trace.Value?.CorrelationId);

    public string BeginOperation(string name, string owner, string ruleId) =>
        _runtime.BeginOperation(name, owner, string.IsNullOrEmpty(ruleId)
            ? _trace.Value?.RuleId ?? ""
            : ruleId);

    public void CompleteOperation(string operationId, EngineActionResult result) =>
        _runtime.CompleteOperation(operationId, result);

    // ---- Worker -----------------------------------------------------------------------------

    private async Task RunAsync()
    {
        try
        {
            await foreach (var envelope in _queue.Reader.ReadAllAsync(_shutdown.Token)
                               .ConfigureAwait(false))
            {
                Interlocked.Increment(ref _inFlight);
                try
                {
                    await ProcessAsync(envelope).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _runtime.AppendLog(EngineLogLevel.Error, "", Translator.TFormat($"Engine-Fehler: {ex.Message}"),
                        envelope.Event.CorrelationId);
                }
                finally
                {
                    Interlocked.Decrement(ref _inFlight);
                    Interlocked.Increment(ref _completed);
                    if (!envelope.Simulation)
                        Interlocked.Increment(ref _processed);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private async Task ProcessAsync(Envelope envelope)
    {
        var context = _contextFactory();
        var correlation = envelope.Event.CorrelationId ?? Guid.NewGuid().ToString("N");
        var chain = envelope.Chain;

        RuleDefinition[] rules;
        lock (_gate)
            rules = [.. _rules
                .Where(rule => rule.Enabled && rule.State == RuleRunState.Active)
                .OrderBy(rule => rule.Priority)
                .ThenBy(rule => rule.Id, StringComparer.OrdinalIgnoreCase)
                .ThenBy(rule => rule.Name, StringComparer.OrdinalIgnoreCase)];

        foreach (var rule in rules)
        {
            if (_shutdown.IsCancellationRequested || envelope.Token.IsCancellationRequested)
            {
                _runtime.AppendLog(EngineLogLevel.Info, rule.Id, Translator.T("Ausführung abgebrochen"), correlation);
                break;
            }

            if (!MatchesTrigger(rule, envelope.Event))
                continue;

            var parts = chain.Split('>', StringSplitOptions.RemoveEmptyEntries);
            if (envelope.Depth > MaxDepth
                || parts.Contains(rule.Id, StringComparer.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref _recursions);
                _runtime.AppendLog(EngineLogLevel.Error, rule.Id,
                    Translator.TFormat($"Rekursion erkannt und gestoppt (Tiefe {envelope.Depth}, Kette \"{chain}\")"),
                    correlation);
                continue;
            }

            var trace = new EngineTrace(correlation, envelope.Depth, chain, rule.Id);
            _trace.Value = trace;
            try
            {
                if (!EvaluateConditions(rule.Conditions, rule.Logic, rule, context, correlation))
                    continue;

                await ExecuteActionsAsync(rule.Actions, rule, envelope.Event, context, trace,
                    envelope.Token, envelope.Simulation).ConfigureAwait(false);

                foreach (var transition in rule.Transitions
                             .OrderBy(item => item.StateName, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(item => item.From, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(item => item.To, StringComparer.OrdinalIgnoreCase))
                {
                    if (_shutdown.IsCancellationRequested || envelope.Token.IsCancellationRequested)
                        break;

                    if (!string.IsNullOrWhiteSpace(transition.Event)
                        && !string.Equals(transition.Event, envelope.Event.Name,
                            StringComparison.OrdinalIgnoreCase))
                        continue;

                    var current = _runtime.Get(transition.StateName);
                    if (!string.IsNullOrWhiteSpace(transition.From)
                        && !string.Equals(current, transition.From, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!EvaluateConditions(transition.Conditions, EngineConditionLogic.And,
                            rule, context, correlation))
                        continue;

                    if (envelope.Simulation)
                    {
                        _runtime.AppendLog(EngineLogLevel.Info, rule.Id,
                            Translator.TFormat($"Simulation: Übergang {transition.StateName}: {current} → {transition.To}"),
                            correlation);
                    }
                    else
                    {
                        _runtime.Set(transition.StateName, transition.To);
                        _runtime.AppendLog(EngineLogLevel.Info, rule.Id,
                            Translator.TFormat($"Übergang {transition.StateName}: {current} → {transition.To}"), correlation);
                    }

                    await ExecuteActionsAsync(transition.Actions, rule, envelope.Event, context,
                        trace, envelope.Token, envelope.Simulation).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _runtime.AppendLog(EngineLogLevel.Error, rule.Id, Translator.TFormat($"Regelfehler: {ex.Message}"),
                    correlation);
            }
            finally
            {
                _trace.Value = null;
            }
        }
    }

    private async Task ExecuteActionsAsync(
        IReadOnlyList<ActionSpec> specs,
        RuleDefinition rule,
        EngineEvent evt,
        EngineContext context,
        EngineTrace trace,
        CancellationToken callerToken,
        bool simulation)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            callerToken, _shutdown.Token);

        foreach (var spec in specs)
        {
            if (linked.IsCancellationRequested)
                break;

            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in spec.Parameters)
                parameters[key] = Expand(value, evt.Payload, context);

            var invocation = new ActionInvocation(
                spec.Type, rule.Id, trace, parameters, context, this, simulation);
            if (simulation)
            {
                _runtime.AppendLog(EngineLogLevel.Info, rule.Id,
                    Translator.TFormat($"Simulation: Aktion \"{spec.Type}\" würde ausgeführt"), trace.CorrelationId);
                continue;
            }

            var result = await _registry.InvokeActionAsync(
                spec.Type, ParseScope(rule.CallerScope, EngineScope.RuleEditor),
                invocation, linked.Token).ConfigureAwait(false);

            if (!result.Success)
            {
                _runtime.AppendLog(EngineLogLevel.Error, rule.Id,
                    Translator.TFormat($"Aktion \"{spec.Type}\" fehlgeschlagen: {result.Message}"), trace.CorrelationId);
                if (rule.StopOnError)
                    break;
                continue;
            }

            if (spec.AwaitReply && !string.IsNullOrWhiteSpace(result.OperationId))
            {
                var reply = await _runtime.WaitForOperationAsync(
                    result.OperationId, spec.TimeoutMs, linked.Token).ConfigureAwait(false);
                _runtime.AppendLog(reply.Success ? EngineLogLevel.Info : EngineLogLevel.Error,
                    rule.Id,
                    Translator.TFormat($"Antwort auf \"{spec.Type}\": {reply.Reply ?? reply.Message}"),
                    trace.CorrelationId);
                if (!reply.Success && rule.StopOnError)
                    break;
            }
            else
            {
                _runtime.AppendLog(EngineLogLevel.Info, rule.Id,
                    Translator.TFormat($"Aktion \"{spec.Type}\": {result.Message ?? "ok"}"), trace.CorrelationId);
            }
        }
    }

    private bool EvaluateConditions(
        IReadOnlyList<ConditionSpec> conditions,
        EngineConditionLogic logic,
        RuleDefinition rule,
        EngineContext context,
        string correlation)
    {
        if (conditions.Count == 0)
            return true;

        var scope = ParseScope(rule.CallerScope, EngineScope.RuleEditor);
        var any = false;
        foreach (var condition in conditions)
        {
            if (string.IsNullOrWhiteSpace(condition.Type))
                continue;

            if (!_registry.TryEvaluateCondition(condition.Type, scope, condition.Parameters,
                    context, out var value, out var error))
            {
                _runtime.AppendLog(EngineLogLevel.Error, rule.Id,
                    $"Condition \"{condition.Type}\": {error}", correlation);
                if (logic == EngineConditionLogic.And)
                    return false;
                continue;
            }

            var result = condition.Negate ? !value : value;
            _runtime.AppendLog(EngineLogLevel.Debug, rule.Id,
                $"Condition \"{condition.Type}\" = {result}", correlation);

            if (logic == EngineConditionLogic.And && !result)
                return false;
            if (result)
                any = true;
        }

        return logic == EngineConditionLogic.And || any;
    }

    private void ValidateConditions(
        IReadOnlyList<ConditionSpec> conditions, EngineScope scope, List<string> errors)
    {
        foreach (var condition in conditions)
        {
            var error = _registry.Validate(condition.Type, EngineCapabilityKind.Condition,
                scope, condition.Parameters);
            if (error is not null)
                errors.Add($"Condition \"{condition.Type}\": {error}");
        }
    }

    private void ValidateActions(
        IReadOnlyList<ActionSpec> actions, EngineScope scope, List<string> errors)
    {
        foreach (var action in actions)
        {
            var error = _registry.Validate(action.Type, EngineCapabilityKind.Action,
                scope, action.Parameters);
            if (error is not null)
                errors.Add(Translator.TFormat($"Aktion \"{action.Type}\": {error}"));
        }
    }

    private static bool MatchesTrigger(RuleDefinition rule, EngineEvent evt)
    {
        var matches = rule.Triggers
            .Where(trigger => !string.IsNullOrWhiteSpace(trigger))
            .Select(trigger => trigger.Trim())
            .Select(trigger =>
            {
                var separator = trigger.IndexOf(':');
                if (separator <= 0)
                    return string.Equals(trigger, evt.Name, StringComparison.OrdinalIgnoreCase);
                var source = trigger[..separator];
                var name = trigger[(separator + 1)..];
                return string.Equals(source, evt.Source, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(name, evt.Name, StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();

        return rule.MatchAnyTrigger ? matches.Contains(true) : matches.Length > 0 && matches.All(value => value);
    }

    private static EngineScope ParseScope(string? value, EngineScope fallback) =>
        Enum.TryParse<EngineScope>(value, ignoreCase: true, out var scope) ? scope : fallback;

    private string Expand(string value, string? payload, EngineContext context)
    {
        if (string.IsNullOrEmpty(value))
            return value;

        var result = value.Replace("{payload}", payload ?? "", StringComparison.OrdinalIgnoreCase);
        result = Regex.Replace(result, @"\{state:([^}]+)\}",
            match => _runtime.Get(match.Groups[1].Value), RegexOptions.IgnoreCase);
        result = Regex.Replace(result, @"\{fact:([^}]+)\}",
            match => context.Fact(match.Groups[1].Value), RegexOptions.IgnoreCase);
        return result;
    }

    private void PublishInternal(EngineEvent evt, string? fromRule)
    {
        var current = _trace.Value;
        var depth = (current?.Depth ?? 0) + 1;
        var chain = string.IsNullOrEmpty(fromRule)
            ? current?.Chain ?? ""
            : string.IsNullOrEmpty(current?.Chain)
                ? fromRule
                : current!.Chain + ">" + fromRule;

        Enqueue(new Envelope(
            evt with { CorrelationId = current?.CorrelationId ?? evt.CorrelationId },
            CancellationToken.None, depth, chain, false));
    }

    private void OnScheduleFired(string key)
    {
        EngineScheduleInfo info;
        lock (_gate)
        {
            if (!_timers.TryGetValue(key, out var entry))
                return;
            info = entry.Info;
        }

        CancelSchedule(key);
        Submit(EngineEvent.Create(info.Source, info.Name, info.Payload));
    }
}
