using G19Control.Localization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace G19Control.Core.Plugins.Python;

/// <summary>
/// Declaration of a plugin global layer. The user still decides whether the layer is enabled in the
/// layer dialog; <see cref="Visible"/> only controls the provider's own readiness flag.
/// </summary>
/// <param name="Name">Stable layer name used by rules and diagnostics.</param>
/// <param name="ZOrder">Lower values are drawn first.</param>
/// <param name="Visible">Provider readiness; defaults to <see langword="true"/>.</param>
public sealed record PythonLayerConfig(string Name, int ZOrder, bool Visible);

/// <summary>
/// Description of one Python LCD page. A page is a <c>*.py</c> file in the plugin folder; the
/// optional sibling manifest is named <c>&lt;file&gt;.py.json</c>.
/// </summary>
/// <param name="Title">Page title shown in the app.</param>
/// <param name="ScriptPath">Absolute path of the Python script.</param>
/// <param name="PythonExecutable">Optional explicit interpreter path.</param>
/// <param name="Arguments">Additional arguments passed after the script path.</param>
/// <param name="IntervalMs">Requested redraw interval, clamped to 50–200 ms.</param>
/// <param name="SuppressBackground">Opt out of automatic background removal for this page.</param>
/// <param name="Layer">Optional card-independent global layer supplied by this script.</param>
public sealed record PythonPluginManifest(
    string Title,
    string ScriptPath,
    string? PythonExecutable,
    IReadOnlyList<string> Arguments,
    int IntervalMs,
    bool SuppressBackground,
    PythonLayerConfig? Layer = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads a script and its optional manifest; returns null with an error on bad input.</summary>
    public static PythonPluginManifest? TryLoad(string scriptPath, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
        {
            error = Translator.TFormat($"Python-Skript fehlt: {scriptPath}");
            return null;
        }

        var manifestPath = scriptPath + ".json";
        ManifestDto? dto = null;
        if (File.Exists(manifestPath))
        {
            try
            {
                dto = JsonSerializer.Deserialize<ManifestDto>(
                    File.ReadAllText(manifestPath), JsonOptions);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or JsonException)
            {
                error = $"{Path.GetFileName(manifestPath)}: {ex.Message}";
                return null;
            }
        }

        var script = scriptPath;
        if (!string.IsNullOrWhiteSpace(dto?.Script))
        {
            script = Path.IsPathRooted(dto.Script)
                ? dto.Script
                : Path.GetFullPath(Path.Combine(
                    Path.GetDirectoryName(manifestPath) ?? Environment.CurrentDirectory, dto.Script));
        }

        if (!File.Exists(script))
        {
            error = Translator.TFormat($"Python-Skript fehlt: {script}");
            return null;
        }

        var title = string.IsNullOrWhiteSpace(dto?.Title)
            ? Path.GetFileNameWithoutExtension(script)
            : dto.Title.Trim();
        var interval = dto?.IntervalMs is > 0 ? dto.IntervalMs.Value : 100;
        interval = Math.Clamp(interval, 50, 200);

        return new PythonPluginManifest(
            title,
            Path.GetFullPath(script),
            string.IsNullOrWhiteSpace(dto?.Python) ? null : dto.Python.Trim(),
            dto?.Arguments ?? [],
            interval,
            dto?.SuppressBackground ?? false,
            ParseLayer(dto?.Layer));
    }

    private static PythonLayerConfig? ParseLayer(LayerDto? dto)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.Name))
            return null;

        return new PythonLayerConfig(dto.Name.Trim(), dto.ZOrder ?? 0, dto.Visible ?? true);
    }

    private sealed class ManifestDto
    {
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("script")]
        public string? Script { get; set; }

        [JsonPropertyName("python")]
        public string? Python { get; set; }

        [JsonPropertyName("args")]
        public string[]? Arguments { get; set; }

        [JsonPropertyName("intervalMs")]
        public int? IntervalMs { get; set; }

        [JsonPropertyName("suppressBackground")]
        public bool? SuppressBackground { get; set; }

        [JsonPropertyName("layer")]
        public LayerDto? Layer { get; set; }
    }

    private sealed class LayerDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("zOrder")]
        public int? ZOrder { get; set; }

        [JsonPropertyName("visible")]
        public bool? Visible { get; set; }
    }
}
