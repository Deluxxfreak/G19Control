using G19Control.Localization;
using System.Security.Cryptography;
using System.Text;

namespace G19Control.Core.Plugins;

/// <summary>
/// Host-owned, isolated file storage for plugin state. Each plugin gets one folder below the root;
/// keys are validated file names, so no plugin can address another plugin's folder or escape the
/// root. Writes go through a temporary file and an atomic replace.
/// </summary>
public sealed class PluginDataStore
{
    public PluginDataStore(string? rootPath = null)
    {
        RootPath = rootPath ?? DefaultRoot;
    }

    /// <summary>Default location: <c>%APPDATA%\G19Control\plugin-data</c>.</summary>
    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control", "plugin-data");

    public string RootPath { get; }

    /// <summary>
    /// Derives a stable, file-system-safe plugin ID from its assembly and type name. Renaming either
    /// creates a new data area; a normal restart of the same plugin does not.
    /// </summary>
    public static string StableId(string assemblyName, string typeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);

        var bytes = Encoding.UTF8.GetBytes(assemblyName + "\u001F" + typeName);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
    }

    public string GetPluginFolder(string pluginId)
    {
        ValidateSegment(pluginId, nameof(pluginId));
        return Path.Combine(RootPath, pluginId);
    }

    public bool TryRead(string pluginId, string key, out string? json, out string? error)
    {
        json = null;
        error = null;

        try
        {
            var path = GetValuePath(pluginId, key);
            if (!File.Exists(path))
                return true;

            json = File.ReadAllText(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryWrite(string pluginId, string key, string json, out string? error)
    {
        error = null;

        string folder;
        string path;
        string temp;
        try
        {
            folder = GetPluginFolder(pluginId);
            path = GetValuePath(pluginId, key);
            temp = Path.Combine(folder, key + ".tmp-" + Guid.NewGuid().ToString("N"));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }

        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteFile(temp);
            error = ex.Message;
            return false;
        }
    }

    public bool TryDelete(string pluginId, string key, out string? error)
    {
        error = null;

        try
        {
            var path = GetValuePath(pluginId, key);
            if (!File.Exists(path))
                return true;

            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Moves an unreadable value file aside so the next write starts clean without silently losing
    /// the original bytes. Quarantined files are not returned by <see cref="ListKeys"/>.
    /// </summary>
    public bool TryQuarantine(string pluginId, string key, out string? error)
    {
        error = null;

        try
        {
            var path = GetValuePath(pluginId, key);
            if (!File.Exists(path))
                return true;

            var folder = GetPluginFolder(pluginId);
            var target = Path.Combine(
                folder, key + ".corrupt-" + DateTimeOffset.UtcNow.Ticks);
            File.Move(path, target, overwrite: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    public IReadOnlyList<string> ListKeys(string pluginId)
    {
        try
        {
            var folder = GetPluginFolder(pluginId);
            if (!Directory.Exists(folder))
                return [];

            return Directory.GetFiles(folder, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => name is not null)
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }

    private string GetValuePath(string pluginId, string key)
    {
        ValidateSegment(pluginId, nameof(pluginId));
        ValidateKey(key);
        return Path.Combine(GetPluginFolder(pluginId), key + ".json");
    }

    private static void ValidateSegment(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 64)
            throw new ArgumentException(Translator.T("Ungueltiger Plugin-Bezeichner."), name);

        foreach (var c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
                throw new ArgumentException(Translator.T("Ungueltiger Plugin-Bezeichner."), name);
        }
    }

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 1 or > 64
            || !char.IsAsciiLetterOrDigit(key[0]) || key[^1] == '.')
        {
            throw new ArgumentException(Translator.T("Ungueltiger Speicher-Schluessel."), nameof(key));
        }

        var previous = '\0';
        foreach (var c in key)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')
                || c == '.' && previous == '.')
            {
                throw new ArgumentException(Translator.T("Ungueltiger Speicher-Schluessel."), nameof(key));
            }

            previous = c;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
            // Keep the original write error as the reported cause.
        }
    }
}
