namespace G19Control.LcdSdk;

/// <summary>
/// Private persistent key/value storage for one plugin. Values are serialized as JSON; the host owns
/// the directory, the atomic write and the error handling. Keys and plugin IDs cannot address
/// another plugin's data.
/// </summary>
public interface IPluginStorage
{
    /// <summary>Stable ID of the owning plugin.</summary>
    string PluginId { get; }

    /// <summary>All keys currently stored for this plugin.</summary>
    IReadOnlyList<string> Keys { get; }

    /// <summary>Reads a value, returning <paramref name="defaultValue"/> when absent or unreadable.</summary>
    T? Read<T>(string key, T? defaultValue = default);

    bool TryRead<T>(string key, out T? value, out string? error);

    bool TryWrite<T>(string key, T value, out string? error);

    /// <summary>Atomically reads, transforms and writes a value under one lock.</summary>
    bool TryUpdate<T>(string key, Func<T?, T> update, out T? result, out string? error);

    bool TryDelete(string key, out string? error);
}
