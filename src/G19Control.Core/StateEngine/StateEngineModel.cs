using G19Control.Localization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace G19Control.Core.StateEngine;

/// <summary>Which kind of capability a module registered with the central engine.</summary>
public enum EngineCapabilityKind
{
    Event,
    Condition,
    Action,
}

/// <summary>
/// Explicit permission boundaries. A capability is available to a module only when its registry
/// entry contains that scope; this is enforced at invocation time as well as in the editor.
/// </summary>
[Flags]
public enum EngineScope
{
    None = 0,
    Host = 1,
    Macro = 2,
    Card = 4,
    GlobalLayer = 8,
    CardLayer = 16,
    Plugin = 32,
    RuleEditor = 64,
    All = Host | Macro | Card | GlobalLayer | CardLayer | Plugin | RuleEditor,
}

/// <summary>Metadata the visual editor uses to build input fields for a parameter.</summary>
public sealed record EngineParameter(
    string Name,
    string Type,
    bool Required,
    string? Default = null,
    string[]? Allowed = null,
    string? Description = null);

/// <summary>Describes one registered building block without exposing its implementation.</summary>
public sealed record EngineCapability(
    string Id,
    EngineCapabilityKind Kind,
    string Label,
    string Description,
    string Category,
    string Owner,
    EngineScope Scope,
    IReadOnlyList<EngineParameter> Parameters,
    IReadOnlyList<string> Requires);

/// <summary>Generic event. Payloads stay strings so no Fachmodell leaks into the core.</summary>
public readonly record struct EngineEvent(
    string Source,
    string Name,
    string? Payload = null,
    string? CorrelationId = null,
    DateTimeOffset? Timestamp = null)
{
    public static EngineEvent Create(string source, string name, string? payload = null) =>
        new(source, name, payload, Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow);
}

/// <summary>Read-only facts supplied by the host. The core never reads hardware or UI itself.</summary>
public sealed class EngineContext
{
    public EngineContext(
        DateTimeOffset now,
        IReadOnlyDictionary<string, string>? facts = null,
        IReadOnlyDictionary<string, bool>? flags = null)
    {
        Now = now;
        Facts = facts ?? new Dictionary<string, string>();
        Flags = flags ?? new Dictionary<string, bool>();
    }

    public DateTimeOffset Now { get; }
    public IReadOnlyDictionary<string, string> Facts { get; }
    public IReadOnlyDictionary<string, bool> Flags { get; }

    public string Fact(string key) => Facts.TryGetValue(key, out var value) ? value : "";

    public bool Flag(string key) => Flags.TryGetValue(key, out var value) && value;

    public static EngineContext Empty => new(DateTimeOffset.Now);
}

/// <summary>Execution context carried through a rule, including the recursion guard chain.</summary>
public sealed record EngineTrace(
    string CorrelationId, int Depth, string Chain, string RuleId = "");

/// <summary>Services an action may use to report back without depending on the engine type.</summary>
public interface IStateEngineServices
{
    void Publish(EngineEvent evt);
    void SetState(string name, string value);
    void Log(string ruleId, EngineLogLevel level, string message, string? correlationId = null);
    string BeginOperation(string name, string owner, string ruleId);
    void CompleteOperation(string operationId, EngineActionResult result);
}

/// <summary>Everything an action receives. No module-specific types are part of this contract.</summary>
public sealed record ActionInvocation(
    string ActionId,
    string RuleId,
    EngineTrace Trace,
    IReadOnlyDictionary<string, string> Parameters,
    EngineContext Context,
    IStateEngineServices Services,
    bool Simulation = false);

/// <summary>Result of one action, including an optional pending operation for async replies.</summary>
public sealed record EngineActionResult(
    bool Success,
    string? Message = null,
    string? Reply = null,
    string? OperationId = null)
{
    public static EngineActionResult Ok(string? message = null, string? reply = null) =>
        new(true, message, reply);

    public static EngineActionResult Failed(string message) => new(false, message);

    public static EngineActionResult Pending(string operationId) =>
        new(true, "ausstehend", null, operationId);
}

public enum EngineLogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

public sealed record EngineLogEntry(
    DateTimeOffset Timestamp,
    EngineLogLevel Level,
    string RuleId,
    string Message,
    string? CorrelationId);

public enum RuleRunState
{
    Active,
    Paused,
    Stopped,
}

public enum EngineConditionLogic
{
    And,
    Or,
}

/// <summary>One condition of a rule. The type refers to a registered condition capability.</summary>
public sealed class ConditionSpec
{
    public string Type { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = [];
    public bool Negate { get; set; }
}

/// <summary>One action of a rule. The type refers to a registered action capability.</summary>
public sealed class ActionSpec
{
    public string Type { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = [];
    public bool AwaitReply { get; set; }

    /// <summary>Maximum wait for an asynchronous reply; zero waits indefinitely.</summary>
    public int TimeoutMs { get; set; } = 2000;
}

/// <summary>State change triggered by an event and optional conditions.</summary>
public sealed class TransitionSpec
{
    /// <summary>Name of the managed state variable.</summary>
    public string StateName { get; set; } = "state";

    /// <summary>Required source state; empty means any state.</summary>
    public string From { get; set; } = "";

    public string To { get; set; } = "";

    /// <summary>Optional event name filter; empty means the rule's trigger is enough.</summary>
    public string Event { get; set; } = "";

    public List<ConditionSpec> Conditions { get; set; } = [];

    public List<ActionSpec> Actions { get; set; } = [];
}

/// <summary>A complete, persisted rule. It contains no Fachmodul logic, only registered ids.</summary>
public sealed class RuleDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public RuleRunState State { get; set; } = RuleRunState.Active;

    /// <summary>Lower values run first. Ordering is by priority, then id, then name.</summary>
    public int Priority { get; set; }

    /// <summary>Scope used for the runtime capability check of this rule's actions.</summary>
    public string CallerScope { get; set; } = nameof(EngineScope.RuleEditor);

    /// <summary>Event names that start this rule. A source may be addressed as <c>source:name</c>.</summary>
    public List<string> Triggers { get; set; } = [];

    /// <summary>True: any trigger matches; false: every listed trigger must match the event.</summary>
    public bool MatchAnyTrigger { get; set; } = true;

    public List<ConditionSpec> Conditions { get; set; } = [];

    public EngineConditionLogic Logic { get; set; } = EngineConditionLogic.And;

    public List<ActionSpec> Actions { get; set; } = [];

    public List<TransitionSpec> Transitions { get; set; } = [];

    /// <summary>Stop executing further actions when one action fails.</summary>
    public bool StopOnError { get; set; }
}

/// <summary>Root of <c>state-engine.json</c>.</summary>
public sealed class StateEngineConfig
{
    public int Version { get; set; } = 1;
    public List<RuleDefinition> Rules { get; set; } = [];
    public Dictionary<string, string> States { get; set; } = [];

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control", "state-engine.json");

    public static StateEngineConfig Load(string? path, out string? warning)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path))
            {
                warning = null;
                return new StateEngineConfig();
            }

            var config = JsonSerializer.Deserialize<StateEngineConfig>(
                File.ReadAllText(path), Options);
            if (config is null)
            {
                warning = Translator.T("State-Engine-Konfiguration leer");
                return new StateEngineConfig();
            }

            config.Rules ??= [];
            config.States ??= [];
            foreach (var rule in config.Rules)
            {
                rule.Triggers ??= [];
                rule.Conditions ??= [];
                rule.Actions ??= [];
                rule.Transitions ??= [];
                foreach (var transition in rule.Transitions)
                {
                    transition.Conditions ??= [];
                    transition.Actions ??= [];
                }
            }

            warning = null;
            return config;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = ex.Message;
            return new StateEngineConfig();
        }
    }

    public void Save(string? path, out string? error)
    {
        path ??= DefaultPath;
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, Options));
            File.Move(temporary, path, overwrite: true);
            error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };
}
