using G19Control.Localization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace G19Control.Core.Events;

/// <summary>JSON root for <c>layerevents.json</c>. Missing or corrupt files yield an empty rule set.</summary>
public sealed class LayerEventConfig
{
    public List<LayerEventRuleEntry> Rules { get; set; } = [];

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control",
        "layerevents.json");

    public static LayerEventConfig Load(out string? warning) => Load(DefaultPath, out warning);

    public static LayerEventConfig Load(string? path, out string? warning)
    {
        path ??= DefaultPath;
        warning = null;

        if (!File.Exists(path))
            return new LayerEventConfig();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<LayerEventConfig>(json, Options)
                   ?? new LayerEventConfig();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = $"{Path.GetFileName(path)}: {ex.Message}";
            return new LayerEventConfig();
        }
    }

    /// <summary>Converts readable strings from JSON into typed rules; bad entries are skipped.</summary>
    public IReadOnlyList<LcdEventRule> BuildRules(out IReadOnlyList<string> errors)
    {
        var rules = new List<LcdEventRule>();
        var problems = new List<string>();

        foreach (var entry in Rules)
        {
            if (!entry.TryBuild(out var rule, out var error))
            {
                if (error is not null)
                    problems.Add(error);
                continue;
            }

            rules.Add(rule!);
        }

        errors = problems;
        return rules;
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <summary>JSON representation of one rule. Values are case-insensitive.</summary>
public sealed class LayerEventRuleEntry
{
    public string Event { get; set; } = "";

    public string Source { get; set; } = "";

    public string Action { get; set; } = "toggle";

    public string Scope { get; set; } = "global";

    public string Target { get; set; } = "";

    public string Card { get; set; } = "";

    public bool TryBuild(out LcdEventRule? rule, out string? error)
    {
        rule = null;
        error = null;

        if (string.IsNullOrWhiteSpace(Event) || string.IsNullOrWhiteSpace(Target))
        {
            error = Translator.T("Regel ohne Ereignis oder Ziel ignoriert.");
            return false;
        }

        if (!Enum.TryParse<LayerActionKind>(Action, ignoreCase: true, out var action)
            || !Enum.TryParse<LayerTargetScope>(Scope, ignoreCase: true, out var scope))
        {
            error = Translator.TFormat($"Regel '{Event}': Aktion oder Bereich unbekannt.");
            return false;
        }

        rule = new LcdEventRule(
            Event.Trim(),
            action,
            scope,
            Target.Trim(),
            string.IsNullOrWhiteSpace(Source) ? null : Source.Trim(),
            string.IsNullOrWhiteSpace(Card) ? null : Card.Trim());
        return true;
    }
}
