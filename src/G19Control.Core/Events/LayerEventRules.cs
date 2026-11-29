namespace G19Control.Core.Events;

/// <summary>What a rule does when its event arrives.</summary>
public enum LayerActionKind
{
    Show,
    Hide,
    Toggle,
    Update,
}

/// <summary>A card layer always needs a card; a global layer never does.</summary>
public enum LayerTargetScope
{
    Card,
    Global,
}

/// <summary>Declarative mapping from one event name to one layer action.</summary>
public sealed record LcdEventRule(
    string EventName,
    LayerActionKind Action,
    LayerTargetScope Scope,
    string Target,
    string? Source = null,
    string? Card = null);

/// <summary>Resolved action handed to the host. <see cref="Card"/> is only set for card actions.</summary>
public sealed record LayerActionRequest(
    LayerActionKind Action,
    LayerTargetScope Scope,
    string Target,
    string? Card,
    string? Payload);

/// <summary>Matches events against the configured rules. Contains no display or device logic.</summary>
public sealed class EventRuleProcessor
{
    private readonly object _gate = new();
    private LcdEventRule[] _rules = [];

    public int Count
    {
        get { lock (_gate) return _rules.Length; }
    }

    public void SetRules(IEnumerable<LcdEventRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        lock (_gate)
            _rules = [.. rules];
    }

    public IReadOnlyList<LayerActionRequest> Match(LcdHostEvent evt)
    {
        LcdEventRule[] rules;
        lock (_gate)
            rules = _rules;

        List<LayerActionRequest>? matches = null;
        foreach (var rule in rules)
        {
            if (!string.Equals(rule.EventName, evt.Name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(rule.Source)
                && !string.Equals(rule.Source, evt.Source, StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(rule.Target))
                continue;

            (matches ??= []).Add(new LayerActionRequest(
                rule.Action,
                rule.Scope,
                rule.Target,
                rule.Card,
                evt.Payload));
        }

        return matches ?? [];
    }
}
