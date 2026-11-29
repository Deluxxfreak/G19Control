using G19Control.Core.Lcd;
using G19Control.App.Screens;
using G19Control.LcdSdk;

namespace G19Control.App.Rendering;

/// <summary>
/// Renders an existing card into an off-screen BGRA32 buffer so the user can place that card on the
/// global canvas. This never touches the active display or the device.
/// </summary>
internal sealed class LayerSourceCapture
{
    private readonly LcdSceneRenderer _renderer = new();

    public byte[] RenderCard(ILcdScreen screen, DateTimeOffset now, LcdScreenData data)
    {
        if (screen is PluginScreen plugin)
        {
            var buffer = _renderer.PrepareDirectFrame();
            var frame = new LcdFrameBuffer(buffer, LcdFrame.Width, LcdFrame.Height);
            if (plugin.TryRenderFrame(frame, now, data, out _))
                return (byte[])buffer.Clone();
        }

        return (byte[])_renderer.Render(dc => screen.Render(dc, now, data)).Clone();
    }
}
