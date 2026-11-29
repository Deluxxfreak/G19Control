using G19Control.Localization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Root of the single JSON document that is compressed as one profile payload. Section nodes are
/// serialized from the existing G19Control models; no second configuration schema is introduced.
/// </summary>
public sealed class ProfileSuperJson
{
    [JsonPropertyName("schema")]
    public string Schema { get; set; } = ContainerConstants.SuperJsonSchema;

    [JsonPropertyName("version")]
    public int Version { get; set; } = ContainerConstants.SuperJsonVersion;

    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("settings")]
    public JsonObject Settings { get; set; } = [];

    [JsonPropertyName("macros")]
    public JsonObject Macros { get; set; } = [];

    [JsonPropertyName("keyAssignments")]
    public JsonObject KeyAssignments { get; set; } = [];

    [JsonPropertyName("lighting")]
    public JsonObject Lighting { get; set; } = [];

    [JsonPropertyName("lcd")]
    public JsonObject Lcd { get; set; } = [];

    [JsonPropertyName("plugins")]
    public JsonObject Plugins { get; set; } = [];

    [JsonPropertyName("resources")]
    public ResourceReferences Resources { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = false,
    };

    public byte[] ToUtf8() => JsonSerializer.SerializeToUtf8Bytes(this, Options);

    public static bool TryValidate(ReadOnlySpan<byte> utf8, out ProfileSuperJson? document, out string? error)
    {
        document = null;
        try
        {
            document = JsonSerializer.Deserialize<ProfileSuperJson>(utf8, Options);
        }
        catch (JsonException ex)
        {
            error = "Super-JSON is invalid: " + ex.Message;
            return false;
        }

        if (document is null)
        {
            error = "Super-JSON is empty";
            return false;
        }

        if (!string.Equals(document.Schema, ContainerConstants.SuperJsonSchema, StringComparison.Ordinal))
        {
            error = $"Unknown schema '{document.Schema}'";
            return false;
        }

        if (document.Version != ContainerConstants.SuperJsonVersion)
        {
            error = Translator.TFormat($"Unsupported profile version {document.Version}");
            return false;
        }

        if (!UuidUtil.TryParseCanonical(document.Id, out _, out error))
            return false;

        if (document.Resources is null)
        {
            error = "Resource references are missing";
            return false;
        }

        if (document.Resources.Images is null || document.Resources.Animations is null || document.Resources.Videos is null)
        {
            error = "Resource reference groups must not be null";
            return false;
        }

        foreach (var id in document.Resources.AllIds())
        {
            if (!UuidUtil.TryParseCanonical(id, out _, out error))
                return false;
        }

        error = null;
        return true;
    }
}

/// <summary>Logical resource references used by a profile. Keys are host-side widget names.</summary>
public sealed class ResourceReferences
{
    [JsonPropertyName("images")]
    public Dictionary<string, string> Images { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("animations")]
    public Dictionary<string, string> Animations { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("videos")]
    public Dictionary<string, string> Videos { get; set; } = new(StringComparer.Ordinal);

    public IEnumerable<string> AllIds()
    {
        foreach (var pair in Images)
            yield return pair.Value;
        foreach (var pair in Animations)
            yield return pair.Value;
        foreach (var pair in Videos)
            yield return pair.Value;
    }
}
