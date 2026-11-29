using G19Control.Localization;
namespace G19Control.Core.StateEngine;

/// <summary>Raised when a module tries to use a capability that was not granted to its scope.</summary>
public sealed class EngineCapabilityException(string message) : InvalidOperationException(message);

public delegate bool EngineConditionDelegate(
    IReadOnlyDictionary<string, string> parameters, EngineContext context);

public delegate Task<EngineActionResult> EngineActionDelegate(
    ActionInvocation invocation, CancellationToken cancellationToken);

/// <summary>
/// Central, typed registry of events, conditions and actions. Every invocation checks the caller's
/// scope again at runtime; hiding a button in the editor is never the only permission boundary.
/// </summary>
public sealed class EngineCapabilityRegistry
{
    private sealed class Entry(
        EngineCapability capability,
        object owner,
        EngineConditionDelegate? condition,
        EngineActionDelegate? action)
    {
        public EngineCapability Capability { get; } = capability;
        public object Owner { get; } = owner;
        public EngineConditionDelegate? Condition { get; } = condition;
        public EngineActionDelegate? Action { get; } = action;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>All capabilities in stable order, suitable for an editor palette.</summary>
    public IReadOnlyList<EngineCapability> Capabilities
    {
        get
        {
            lock (_gate)
                return _entries.Values.Select(entry => entry.Capability)
                    .OrderBy(capability => capability.Kind)
                    .ThenBy(capability => capability.Category, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(capability => capability.Id, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
        }
    }

    /// <summary>The filtered view a module is allowed to see and use.</summary>
    public IReadOnlyList<EngineCapability> ForScope(EngineScope scope) => Capabilities
        .Where(capability => (capability.Scope & scope) != 0)
        .ToArray();

    public IReadOnlyList<EngineCapability> OfKind(EngineCapabilityKind kind) => Capabilities
        .Where(capability => capability.Kind == kind)
        .ToArray();

    /// <summary>Registers one building block. Existing ids are rejected to keep rules unambiguous.</summary>
    public void Register(
        EngineCapability capability,
        object owner,
        EngineConditionDelegate? condition = null,
        EngineActionDelegate? action = null)
    {
        ArgumentNullException.ThrowIfNull(capability);
        ArgumentNullException.ThrowIfNull(owner);
        if (string.IsNullOrWhiteSpace(capability.Id))
            throw new ArgumentException(Translator.T("Capability-Id fehlt"), nameof(capability));
        if (capability.Kind == EngineCapabilityKind.Condition && condition is null)
            throw new ArgumentException(Translator.T("Condition-Handler fehlt"), nameof(condition));
        if (capability.Kind == EngineCapabilityKind.Action && action is null)
            throw new ArgumentException(Translator.T("Action-Handler fehlt"), nameof(action));

        lock (_gate)
        {
            if (_entries.ContainsKey(capability.Id))
                throw new EngineCapabilityException(Translator.TFormat($"Capability \"{capability.Id}\" ist bereits registriert"));
            _entries.Add(capability.Id, new Entry(capability, owner, condition, action));
        }
    }

    /// <summary>Removes every capability owned by one module, for example on plugin unload.</summary>
    public void UnregisterOwner(object owner)
    {
        lock (_gate)
        {
            foreach (var pair in _entries.Where(pair => ReferenceEquals(pair.Value.Owner, owner)).ToArray())
                _entries.Remove(pair.Key);
        }
    }

    public bool IsRegistered(string id, EngineCapabilityKind kind)
    {
        lock (_gate)
            return _entries.TryGetValue(id, out var entry) && entry.Capability.Kind == kind;
    }

    public bool IsAllowed(string id, EngineScope caller)
    {
        lock (_gate)
            return _entries.TryGetValue(id, out var entry)
                   && (entry.Capability.Scope & caller) != 0;
    }

    /// <summary>
    /// Validates registration, scope, dependencies and required parameters the same way invocation
    /// does. Returns null when the capability can be used by <paramref name="caller"/>.
    /// </summary>
    public string? Validate(
        string id,
        EngineCapabilityKind kind,
        EngineScope caller,
        IReadOnlyDictionary<string, string>? parameters = null)
    {
        try
        {
            var entry = Ensure(id, kind, caller);
            if (parameters is null)
                return null;
            var missing = MissingRequired(parameters, entry.Capability);
            return missing.Length == 0
                ? null
                : $"Pflichtparameter fehlen: {string.Join(", ", missing)}";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Evaluates a registered condition. Returns false only for evaluation errors; a condition that
    /// evaluates to false still returns true with <paramref name="value"/> set to false.
    /// </summary>
    public bool TryEvaluateCondition(
        string id,
        EngineScope caller,
        IReadOnlyDictionary<string, string> parameters,
        EngineContext context,
        out bool value,
        out string error)
    {
        value = false;
        try
        {
            var entry = Ensure(id, EngineCapabilityKind.Condition, caller);
            ValidateRequired(parameters, entry.Capability);
            var handler = entry.Condition!;
            value = handler(parameters, context);
            error = "";
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Invokes a registered action. Failures become results, never unhandled exceptions.</summary>
    public async Task<EngineActionResult> InvokeActionAsync(
        string id,
        EngineScope caller,
        ActionInvocation invocation,
        CancellationToken cancellationToken)
    {
        try
        {
            var entry = Ensure(id, EngineCapabilityKind.Action, caller);
            var missing = MissingRequired(invocation.Parameters, entry.Capability);
            if (missing.Length > 0)
                return EngineActionResult.Failed($"Pflichtparameter fehlen: {string.Join(", ", missing)}");

            return await entry.Action!(invocation, cancellationToken).ConfigureAwait(false)
                   ?? EngineActionResult.Failed(Translator.T("Aktion lieferte kein Ergebnis"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return EngineActionResult.Failed(Translator.T("abgebrochen"));
        }
        catch (Exception ex)
        {
            return EngineActionResult.Failed(ex.Message);
        }
    }

    private Entry Ensure(string id, EngineCapabilityKind kind, EngineScope caller)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(id, out var entry))
                throw new EngineCapabilityException(Translator.TFormat($"Unbekannte Fähigkeit \"{id}\""));
            if (entry.Capability.Kind != kind)
                throw new EngineCapabilityException(Translator.TFormat($"\"{id}\" ist keine {kind}"));
            if ((entry.Capability.Scope & caller) == 0)
                throw new EngineCapabilityException(
                    Translator.TFormat($"\"{id}\" ist für {caller} nicht freigegeben"));

            foreach (var required in entry.Capability.Requires)
            {
                if (!_entries.TryGetValue(required, out var dependency))
                    throw new EngineCapabilityException(
                        Translator.TFormat($"\"{id}\" benötigt die nicht registrierte Fähigkeit \"{required}\""));
                if ((dependency.Capability.Scope & caller) == 0)
                    throw new EngineCapabilityException(
                        Translator.TFormat($"\"{id}\" benötigt \"{required}\", das für {caller} nicht freigegeben ist"));
            }

            return entry;
        }
    }

    private static void ValidateRequired(
        IReadOnlyDictionary<string, string> parameters, EngineCapability capability)
    {
        var missing = MissingRequired(parameters, capability);
        if (missing.Length > 0)
            throw new EngineCapabilityException($"Pflichtparameter fehlen: {string.Join(", ", missing)}");
    }

    private static string[] MissingRequired(
        IReadOnlyDictionary<string, string> parameters, EngineCapability capability) =>
        capability.Parameters
            .Where(parameter => parameter.Required
                                && (!parameters.TryGetValue(parameter.Name, out var value)
                                    || string.IsNullOrWhiteSpace(value)))
            .Select(parameter => parameter.Name)
            .ToArray();
}
