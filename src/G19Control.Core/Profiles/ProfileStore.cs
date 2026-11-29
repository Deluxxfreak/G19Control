using G19Control.Localization;
using System.Text.Json;

namespace G19Control.Core.Profiles;

/// <summary>
/// Reads and writes the profile file. No settings are stored in the registry; everything lives in
/// <c>%APPDATA%\G19Control\profiles.json</c> so the app stays portable and uninstallable by hand.
/// </summary>
public static class ProfileStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control",
        "profiles.json");

    /// <summary>
    /// Loads the profiles. A missing file yields the defaults, a corrupt file is moved aside to
    /// <c>profiles.json.bak</c> and also yields the defaults, so the app never fails to start.
    /// <paramref name="enforceFixedOsd"/> is set by Release builds to override any saved OSD
    /// selection with Video/3 s; Debug builds leave the selection intact for testing.
    /// </summary>
    public static ProfileSettings Load(
        string? path, out string? warning, bool enforceFixedOsd = false)
    {
        path ??= DefaultPath;
        warning = null;

        try
        {
            if (!File.Exists(path))
                return ProfileSettings.CreateDefault();

            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<ProfileSettings>(json, Options);
            if (settings is null)
                throw new JsonException(Translator.T("empty profile file"));

            settings.Normalize(enforceFixedOsd);
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            warning = Translator.TFormat($"Profile konnten nicht gelesen werden ({ex.Message}); Standardwerte aktiv.");

            try
            {
                if (File.Exists(path))
                    File.Move(path, path + ".bak", true);
            }
            catch (IOException)
            {
                // keep the original file, the app still works with defaults
            }

            return ProfileSettings.CreateDefault();
        }
    }

    /// <summary>Saves the profiles; failures are reported instead of thrown.</summary>
    public static bool TrySave(ProfileSettings settings, out string? error, string? path = null)
    {
        path ??= DefaultPath;
        error = null;

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(settings, Options);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, json);
            File.Move(temporary, path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }
}
