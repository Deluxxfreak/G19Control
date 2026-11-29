using G19Control.Core.Layers;
using G19Control.LcdSdk;

namespace G19Control.App.Rendering;

/// <summary>
/// A plugin provider paired with the user's definition. The definition owns visibility, geometry,
/// opacity and draw order; the provider only paints inside that frame.
/// </summary>
internal sealed record PluginLayerBinding(GlobalLayer State, ILcdGlobalLayer Provider);
