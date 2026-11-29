namespace G19Control.LcdSdk;

/// <summary>A plugin that can provide a global layer. Registration never means "user enabled it".</summary>
public sealed record LcdGlobalLayerSource(
    object Owner, string PluginId, string LayerName, int ZOrder);

/// <summary>Host-owned registry of plugin-provided global layers, keyed by the owning plugin host.</summary>
public sealed class LcdGlobalLayerRegistry : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<object, ILcdGlobalLayer> _layers =
        new(ReferenceEqualityComparer.Instance);
    private bool _disposed;

    public int Count
    {
        get { lock (_gate) return _layers.Count; }
    }

    public void Register(object owner, ILcdGlobalLayer layer)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(layer);

        lock (_gate)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(LcdGlobalLayerRegistry));
            _layers[owner] = layer;
        }
    }

    public void Unregister(object owner)
    {
        lock (_gate)
            _layers.Remove(owner);
    }

    /// <summary>Gets the provider for a listed source without exposing it as enabled.</summary>
    public bool TryResolve(object owner, out ILcdGlobalLayer layer)
    {
        lock (_gate)
        {
            if (_layers.TryGetValue(owner, out var found))
            {
                layer = found;
                return true;
            }
        }

        layer = null!;
        return false;
    }

    /// <summary>All registered plugin sources, whether or not the user enabled them.</summary>
    public IReadOnlyList<LcdGlobalLayerSource> AvailableSources
    {
        get
        {
            lock (_gate)
                return _layers.Select(pair => new LcdGlobalLayerSource(
                    pair.Key,
                    pair.Key is ILcdPluginHost host ? host.PluginId : "",
                    pair.Value.LayerName,
                    pair.Value.LayerZOrder)).ToArray();
        }
    }

    /// <summary>Visible layers in draw order. The returned array is safe to use on a render thread.</summary>
    public IReadOnlyList<ILcdGlobalLayer> VisibleLayers
    {
        get
        {
            lock (_gate)
                return _layers.Values.Where(layer => layer.IsLayerVisible)
                    .OrderBy(layer => layer.LayerZOrder)
                    .ThenBy(layer => layer.LayerName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _layers.Clear();
        }
    }
}
