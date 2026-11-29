namespace G19Control.LcdSdk;

/// <summary>
/// Optional card-independent layer supplied by a plugin. The host owns registration, ordering,
/// visibility and the final LCD write; the plugin only draws into the provided canvas.
/// </summary>
public interface ILcdGlobalLayer
{
    /// <summary>Stable name used by rules and diagnostics.</summary>
    string LayerName { get; }

    /// <summary>Lower values are drawn first. Ties are resolved by name.</summary>
    int LayerZOrder { get; }

    /// <summary>Hidden layers are not rendered and cause no per-frame work.</summary>
    bool IsLayerVisible { get; }

    /// <summary>Draws one frame. Exceptions are isolated by the host.</summary>
    void RenderLayer(ILcdCanvas canvas, LcdRenderContext context);
}
