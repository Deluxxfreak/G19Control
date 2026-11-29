using G19Control.Localization;
using System.Text.Json;

namespace G19Control.Core.Macros;

/// <summary>
/// Reads and writes <c>%APPDATA%\G19Control\macros.json</c>. Like the profile store it never throws
/// on broken files: a corrupt file is moved aside and an empty library is returned.
/// </summary>
public static class MacroStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control",
        "macros.json");

    /// <summary>Loads the library, repairing ids and null lists.</summary>
    public static MacroLibrary Load(string? path, out string? warning)
    {
        path ??= DefaultPath;
        warning = null;

        try
        {
            if (!File.Exists(path))
                return new MacroLibrary();

            var json = File.ReadAllText(path);
            var library = JsonSerializer.Deserialize<MacroLibrary>(json, Options)
                ?? throw new JsonException("empty macro file");

            library.Normalize();
            return library;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            warning = Translator.TFormat($"Makros konnten nicht gelesen werden ({ex.Message}); Datei wurde gesichert.");

            try
            {
                if (File.Exists(path))
                    File.Move(path, path + ".bak", true);
            }
            catch (IOException)
            {
                // keep the original file, the app still works with an empty library
            }

            return new MacroLibrary();
        }
    }

    /// <summary>Saves the library; failures are reported instead of thrown.</summary>
    public static bool TrySave(MacroLibrary library, out string? error, string? path = null)
    {
        path ??= DefaultPath;
        error = null;

        try
        {
            library.Normalize();

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(library, Options);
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
