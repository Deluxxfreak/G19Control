using G19Control.Core.Events;

namespace G19Control.Core.Layers;

/// <summary>
/// Thread-safe registry for card-independent layers. Rules may address a name before it exists; the
/// layer is then created hidden on first use, so JSON rules stay independent of plugin load order.
/// </summary>
public sealed class GlobalLayerManager
{
    private readonly object _gate = new();
    private readonly Dictionary<string, GlobalLayer> _layers =
        new(StringComparer.OrdinalIgnoreCase);

    public int Count
    {
        get { lock (_gate) return _layers.Count; }
    }

    public GlobalLayer Ensure(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        lock (_gate)
        {
            if (!_layers.TryGetValue(name, out var layer))
            {
                layer = new GlobalLayer { Name = name };
                _layers.Add(name, layer);
            }

            return layer;
        }
    }

    public GlobalLayer? Find(string name)
    {
        lock (_gate)
            return _layers.TryGetValue(name, out var layer) ? layer : null;
    }

    /// <summary>Removes a runtime layer so a deleted definition stops being drawn immediately.</summary>
    public bool Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_gate)
            return _layers.Remove(name);
    }

    /// <summary>Visible layers in draw order. The returned array is an immutable snapshot.</summary>
    public IReadOnlyList<GlobalLayer> VisibleLayers
    {
        get
        {
            lock (_gate)
                return _layers.Values.Where(layer => layer.Visible)
                    .OrderBy(layer => layer.ZOrder)
                    .ThenBy(layer => layer.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
        }
    }

    public void Apply(LayerActionRequest request)
    {
        if (request.Scope != LayerTargetScope.Global)
            return;

        var layer = Ensure(request.Target);
        lock (_gate)
        {
            if (request.Payload is not null && request.Action != LayerActionKind.Hide)
                layer.Text = request.Payload;

            switch (request.Action)
            {
                case LayerActionKind.Show:
                    layer.Visible = true;
                    break;
                case LayerActionKind.Hide:
                    layer.Visible = false;
                    break;
                case LayerActionKind.Toggle:
                    layer.Visible = !layer.Visible;
                    break;
                case LayerActionKind.Update:
                    layer.Visible = true;
                    break;
            }
        }
    }

    public void HideAll()
    {
        lock (_gate)
        {
            foreach (var layer in _layers.Values)
                layer.Visible = false;
        }
    }
}
