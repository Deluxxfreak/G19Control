using G19Control.Localization;
using System.Text.Json;
using G19Control.Core.Lcd;

namespace G19Control.Core.Layers;

/// <summary>
/// Installation-time layer registration. A plugin's own installer writes one of these files into
/// the plugin folder; G19Control adopts it once into the user-owned catalog. The file is never a
/// permission by itself: a saved user decision or an explicit rejection always wins.
/// </summary>
public sealed class PluginLayerRegistration
{
    /// <summary>Stable plugin id of the layer provider.</summary>
    public string PluginId { get; set; } = "";

    /// <summary>Readable layer name; also used as the catalog name when present.</summary>
    public string LayerName { get; set; } = "";

    /// <summary>User's choice from the plugin installation.</summary>
    public bool Enabled { get; set; } = true;

    public bool Visible { get; set; } = true;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = LcdFrame.Width;
    public double Height { get; set; } = LcdFrame.Height;
    public byte Opacity { get; set; } = 255;
    public int ZOrder { get; set; }
    public string AllowWhen { get; set; } = "";
    public string Background { get; set; } = "#1B1F26";
    public string Foreground { get; set; } = "#F2F2F4";
    public double FontSize { get; set; } = 14;

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(PluginId) || !string.IsNullOrWhiteSpace(LayerName);

    /// <summary>Same folder the host loads plugin DLLs from.</summary>
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control", "plugins");

    /// <summary>Reads all <c>*.layer.json</c> files; invalid files are reported and skipped.</summary>
    public static IReadOnlyList<PluginLayerRegistration> Load(
        string? folder, out string? warning)
    {
        folder ??= DefaultFolder;
        var warnings = new List<string>();
        var registrations = new List<PluginLayerRegistration>();

        string[] files;
        try
        {
            files = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.layer.json")
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warning = $"Plugin-Ordner: {ex.Message}";
            return [];
        }

        foreach (var file in files)
        {
            try
            {
                var registration = JsonSerializer.Deserialize<PluginLayerRegistration>(
                    File.ReadAllText(file), Options);
                if (registration is null || !registration.IsValid)
                {
                    warnings.Add(Translator.TFormat($"{Path.GetFileName(file)}: PluginId oder LayerName fehlt"));
                    continue;
                }

                registrations.Add(registration);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                warnings.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        warning = warnings.Count == 0 ? null : string.Join("; ", warnings);
        return registrations
            .GroupBy(registration =>
                $"{registration.PluginId.Trim()}\u001F{registration.LayerName.Trim()}",
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(registration => registration.PluginId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Creates the user-owned definition that the Layer dialog can edit or remove.</summary>
    public GlobalLayerDefinition ToDefinition() => new()
    {
        Name = string.IsNullOrWhiteSpace(LayerName) ? PluginId.Trim() : LayerName.Trim(),
        SourceKind = nameof(GlobalLayerSourceKind.Plugin),
        Origin = GlobalLayerOrigin.PluginInstaller,
        Source = PluginId.Trim(),
        AllowWhen = AllowWhen.Trim(),
        Enabled = Enabled,
        Visible = Visible,
        X = X,
        Y = Y,
        Width = Math.Max(1, Width),
        Height = Math.Max(1, Height),
        Opacity = Opacity,
        ZOrder = ZOrder,
        Background = Background.Trim(),
        Foreground = Foreground.Trim(),
        FontSize = Math.Max(6, FontSize),
    };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };
}
