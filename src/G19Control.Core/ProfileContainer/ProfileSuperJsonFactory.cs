using System.Text.Json;
using System.Text.Json.Nodes;
using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Fills the super-JSON sections from the models that already exist in Core. The container format
/// does not define a second profile configuration schema.
/// </summary>
public static class ProfileSuperJsonFactory
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
    };

    public static ProfileSuperJson Create(
        Profile profile,
        MacroLibrary macros,
        IReadOnlyDictionary<string, LcdLayout> lcdLayouts,
        byte[] profileId,
        IReadOnlyDictionary<string, string>? resourceIds = null,
        ResourceReferences? references = null)
    {
        var document = new ProfileSuperJson
        {
            Id = UuidUtil.ToCanonical(profileId),
            Name = profile.Name,
            Settings = Node(new
            {
                profile.Backlight,
                profile.Brightness,
                profile.KeyBrightness,
                profileSettingsVersion = ProfileSettings.CurrentVersion,
            }),
            Macros = MacroJsonCompact.ToNode(macros),
            KeyAssignments = Node(new { actions = profile.Actions, bindings = profile.MacroBindings }),
            Lighting = Node(new { profile.Backlight, profile.Brightness, profile.KeyBrightness }),
            Lcd = Node(new { layouts = lcdLayouts }),
            Plugins = [],
            Resources = new ResourceReferences(),
        };

        if (references is not null)
        {
            foreach (var pair in references.Images)
                document.Resources.Images[pair.Key] = pair.Value;
            foreach (var pair in references.Animations)
                document.Resources.Animations[pair.Key] = pair.Value;
            foreach (var pair in references.Videos)
                document.Resources.Videos[pair.Key] = pair.Value;
        }
        else if (resourceIds is not null)
        {
            foreach (var pair in resourceIds)
                document.Resources.Images[pair.Key] = pair.Value;
        }

        return document;
    }

    private static JsonObject Node(object value) =>
        JsonSerializer.SerializeToNode(value, Options) as JsonObject ?? [];
}
