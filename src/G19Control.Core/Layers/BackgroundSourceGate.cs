namespace G19Control.Core.Layers;

/// <summary>
/// Resolves whether one source may take part in background detection. Release builds use only the
/// source metadata; Debug builds additionally allow a non-persistent per-source override.
/// </summary>
public static class BackgroundSourceGate
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, bool> DebugOverrides = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsEnabled(BackgroundSourceInfo? source)
    {
        if (source is null || source.IsHardExcluded)
            return false;

        var allowed = source.RemoveBg ?? true;
#if DEBUG
        lock (Gate)
        {
            if (DebugOverrides.TryGetValue(source.Key, out var debug))
                allowed = debug;
        }
#endif
        return allowed;
    }

    /// <summary>
    /// Sets a temporary per-source Debug override. <see langword="null"/> restores the source value.
    /// Hard-excluded sources can never be unlocked; the override is never persisted.
    /// </summary>
    public static void SetDebugOverride(string sourceKey, bool? removeBg)
    {
#if DEBUG
        if (string.IsNullOrWhiteSpace(sourceKey))
            return;

        var key = sourceKey.Trim();
        lock (Gate)
        {
            if (removeBg is null)
                DebugOverrides.Remove(key);
            else
                DebugOverrides[key] = removeBg.Value;
        }
#endif
    }

    /// <summary>Returns the active in-memory overrides for the Debug editor.</summary>
    public static IReadOnlyList<KeyValuePair<string, bool>> GetDebugOverrides()
    {
#if DEBUG
        lock (Gate)
            return DebugOverrides.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase).ToArray();
#else
        return [];
#endif
    }

    /// <summary>Clears the in-memory Debug overrides without changing any source configuration.</summary>
    public static void ResetDebugOverrides()
    {
#if DEBUG
        lock (Gate)
            DebugOverrides.Clear();
#endif
    }
}
