using G19Control.Localization;
using System.Text.Json;
using G19Control.Core.Plugins;

namespace G19Control.LcdSdk;

/// <summary>
/// Default host implementation of <see cref="IPluginStorage"/>. Plugins never construct this
/// themselves: the host creates one instance per plugin with a scoped root folder.
/// </summary>
public sealed class JsonPluginStorage : IPluginStorage
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly PluginDataStore _store;
    private readonly object _gate = new();
    private readonly Action<string>? _onError;

    /// <param name="rootPath">Host-owned root, normally <c>%APPDATA%\G19Control\plugin-data</c>.</param>
    /// <param name="pluginId">Stable ID produced by <see cref="PluginDataStore.StableId"/>.</param>
    /// <param name="onError">Diagnostic sink for unreadable or quarantined data.</param>
    public JsonPluginStorage(string rootPath, string pluginId, Action<string>? onError = null)
    {
        _store = new PluginDataStore(rootPath);
        PluginId = pluginId;
        _onError = onError;
    }

    public string PluginId { get; }

    public IReadOnlyList<string> Keys => _store.ListKeys(PluginId);

    public T? Read<T>(string key, T? defaultValue = default) =>
        TryRead<T>(key, out var value, out _) ? value ?? defaultValue : defaultValue;

    public bool TryRead<T>(string key, out T? value, out string? error)
    {
        lock (_gate)
        {
            if (!_store.TryRead(PluginId, key, out var json, out error))
            {
                value = default;
                Report(error ?? Translator.T("Speicher nicht lesbar."));
                return false;
            }

            if (json is null)
            {
                value = default;
                return true;
            }

            try
            {
                value = JsonSerializer.Deserialize<T>(json, Options);
                return true;
            }
            catch (JsonException ex)
            {
                value = default;
                error = Translator.TFormat($"{key}: beschädigte Daten ({ex.Message})");
                Report(error);
                _store.TryQuarantine(PluginId, key, out var quarantineError);
                if (quarantineError is not null)
                    Report(quarantineError);
                return false;
            }
        }
    }

    public bool TryWrite<T>(string key, T value, out string? error)
    {
        lock (_gate)
        {
            string json;
            try
            {
                json = JsonSerializer.Serialize(value, Options);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                error = ex.Message;
                Report(error);
                return false;
            }

            return _store.TryWrite(PluginId, key, json, out error);
        }
    }

    public bool TryUpdate<T>(string key, Func<T?, T> update, out T? result, out string? error)
    {
        ArgumentNullException.ThrowIfNull(update);

        lock (_gate)
        {
            if (!TryReadCore<T>(key, out var current, out error))
            {
                result = default;
                return false;
            }

            try
            {
                result = update(current);
            }
            catch (Exception ex)
            {
                result = default;
                error = ex.Message;
                Report(error);
                return false;
            }

            return TryWriteCore(key, result, out error);
        }
    }

    public bool TryDelete(string key, out string? error)
    {
        lock (_gate)
            return _store.TryDelete(PluginId, key, out error);
    }

    private bool TryReadCore<T>(string key, out T? value, out string? error)
    {
        if (!_store.TryRead(PluginId, key, out var json, out error))
        {
            value = default;
            return false;
        }

        if (json is null)
        {
            value = default;
            return true;
        }

        try
        {
            value = JsonSerializer.Deserialize<T>(json, Options);
            return true;
        }
        catch (JsonException ex)
        {
            value = default;
            error = Translator.TFormat($"{key}: beschädigte Daten ({ex.Message})");
            Report(error);
            _store.TryQuarantine(PluginId, key, out _);
            return false;
        }
    }

    private bool TryWriteCore<T>(string key, T value, out string? error)
    {
        string json;
        try
        {
            json = JsonSerializer.Serialize(value, Options);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }

        return _store.TryWrite(PluginId, key, json, out error);
    }

    private void Report(string message)
    {
        try
        {
            _onError?.Invoke(message);
        }
        catch (Exception)
        {
            // Diagnostics must never change the read/write result.
        }
    }
}
