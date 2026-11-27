using System.Text.Json;
using System.Text.Json.Serialization;

namespace G19Control.Core.Layers;

/// <summary>Any content that can be shown as a user-defined global layer.</summary>
public enum GlobalLayerSourceKind
{
    Text,
    Image,
    Plugin,
    Card,
    Applet,
}

/// <summary>Where the definition came from. An installer registration is user-owned afterwards.</summary>
public enum GlobalLayerOrigin
{
    User,
    PluginInstaller,
}

/// <summary>
/// Persisted user decision: which source becomes a global layer, when it is allowed and how it is
/// drawn. Plugins may register sources, but the user owns the definitions.
/// </summary>
public sealed class GlobalLayerDefinition
{
    public string Name { get; set; } = "";

    /// <summary>Readable source kind; invalid values fall back to <see cref="GlobalLayerSourceKind.Text"/>.</summary>
    public string SourceKind { get; set; } = nameof(GlobalLayerSourceKind.Text);

    /// <summary>Records that a plugin installer originally registered this definition.</summary>
    public GlobalLayerOrigin Origin { get; set; } = GlobalLayerOrigin.User;

    /// <summary>Image/GIF path, plugin ID, card title or applet display name. Empty for text layers.</summary>
    public string Source { get; set; } = "";

    public string Text { get; set; } = "";

    /// <summary>Extra user gate, e.g. <c>time:09:00-17:00 &amp;&amp; process:game.exe</c>.</summary>
    public string AllowWhen { get; set; } = "";

    public bool Enabled { get; set; } = true;

    public bool Visible { get; set; }

    /// <summary>Draws this layer behind the active frame instead of above it.</summary>
    public bool IsBackground { get; set; }

    /// <summary>Central detection settings used when this is the active background layer.</summary>
    public BackgroundDetectionConfig Detection { get; set; } = new();

    public double X { get; set; } = 8;
    public double Y { get; set; } = 8;
    public double Width { get; set; } = 180;
    public double Height { get; set; } = 36;
    public byte Opacity { get; set; } = 210;

    /// <summary>Optional crop inside the source frame. 0 width/height means the full frame.</summary>
    public int CropX { get; set; }
    public int CropY { get; set; }
    public int CropWidth { get; set; }
    public int CropHeight { get; set; }

    public int ZOrder { get; set; }
    public string Background { get; set; } = "#1B1F26";
    public string Foreground { get; set; } = "#F2F2F4";
    public double FontSize { get; set; } = 14;

    public GlobalLayerSourceKind Kind =>
        Enum.TryParse<GlobalLayerSourceKind>(SourceKind, ignoreCase: true, out var kind)
            ? kind
            : GlobalLayerSourceKind.Text;

    public GlobalLayer CreateLayer() => new()
    {
        Name = Name.Trim(),
        SourceKind = Kind,
        Source = Source.Trim(),
        AllowWhen = AllowWhen.Trim(),
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        Opacity = Opacity,
        CropX = CropX,
        CropY = CropY,
        CropWidth = CropWidth,
        CropHeight = CropHeight,
        ZOrder = ZOrder,
        IsBackground = IsBackground,
        Detection = (Detection ?? new()).Clone(),
        Background = Background,
        Foreground = Foreground,
        FontSize = FontSize,
        Visible = Visible && Enabled,
        Text = Text,
    };
}

/// <summary>JSON root for the user-owned layer catalog.</summary>
public sealed class GlobalLayerConfig
{
    public List<GlobalLayerDefinition> Layers { get; set; } = [];

    /// <summary>
    /// Sources the user explicitly removed. A later installer registration will not silently
    /// recreate a rejected definition.
    /// </summary>
    public List<string> RejectedPluginSources { get; set; } = [];

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control",
        "globallayers.json");

    /// <summary>Compares a definition's source with a plugin id or layer name.</summary>
    public static bool MatchesPluginSource(
        GlobalLayerDefinition definition, string pluginId, string layerName)
    {
        if (definition.Kind != GlobalLayerSourceKind.Plugin)
            return false;

        var source = definition.Source.Trim();
        return (!string.IsNullOrWhiteSpace(pluginId)
                && string.Equals(source, pluginId.Trim(), StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(layerName)
                && string.Equals(source, layerName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when the user removed this source before; registrations must stay ignored.</summary>
    public bool IsPluginSourceRejected(params string[] sources)
    {
        var rejected = RejectedPluginSources ??= [];
        return sources.Any(source => !string.IsNullOrWhiteSpace(source)
            && rejected.Contains(source.Trim(), StringComparer.OrdinalIgnoreCase));
    }

    public void RejectPluginSource(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return;

        var rejected = RejectedPluginSources ??= [];
        var key = source.Trim();
        if (!rejected.Contains(key, StringComparer.OrdinalIgnoreCase))
            rejected.Add(key);
    }

    public void AcceptPluginSource(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return;

        var rejected = RejectedPluginSources ??= [];
        rejected.RemoveAll(candidate =>
            string.Equals(candidate, source.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Applies a plugin installer's registration once. An existing or rejected definition always
    /// wins, so disabling or deleting the layer in the dialog is never undone by the installer.
    /// </summary>
    public GlobalLayerDefinition? AdoptPluginLayer(PluginLayerRegistration registration)
    {
        if (!registration.IsValid)
            return null;
        if (IsPluginSourceRejected(registration.PluginId, registration.LayerName))
            return null;
        if (Layers.Any(definition => MatchesPluginSource(
                definition, registration.PluginId, registration.LayerName)))
            return null;

        var adopted = registration.ToDefinition();
        var name = adopted.Name;
        var unique = name;
        var suffix = 2;
        while (Layers.Any(definition =>
                   string.Equals(definition.Name, unique, StringComparison.OrdinalIgnoreCase)))
            unique = $"{name} ({suffix++})";

        adopted.Name = unique;
        Layers.Add(adopted);
        return adopted;
    }

    public static GlobalLayerConfig Load(out string? warning) => Load(DefaultPath, out warning);

    public static GlobalLayerConfig Load(string? path, out string? warning)
    {
        path ??= DefaultPath;
        warning = null;

        if (!File.Exists(path))
            return new GlobalLayerConfig();

        try
        {
            return JsonSerializer.Deserialize<GlobalLayerConfig>(File.ReadAllText(path), Options)
                   ?? new GlobalLayerConfig();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = $"{Path.GetFileName(path)}: {ex.Message}";
            return new GlobalLayerConfig();
        }
    }

    public void Save(out string? error) => Save(null, out error);

    public void Save(string? path, out string? error)
    {
        error = null;
        path ??= DefaultPath;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"{Path.GetFileName(path)}: {ex.Message}";
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };
}
