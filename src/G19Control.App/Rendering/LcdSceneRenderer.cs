using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.Core.Lcd;

namespace G19Control.App.Rendering;

/// <summary>
/// Turns WPF drawing commands into the LCD's 320x240 RGB565 format. WPF renders BGRA32 on the
/// UI thread, <see cref="LcdFrame.BlitFromBgra32"/> converts that into the column-major layout.
/// </summary>
internal sealed class LcdSceneRenderer
{
    private readonly DrawingVisual _visual = new();
    private readonly RenderTargetBitmap _bitmap = new(
        LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Pbgra32);
    private readonly byte[] _pixels = new byte[LcdFrame.Width * LcdFrame.Height * 4];

    /// <summary>
    /// Prepares the reusable BGRA32 buffer for a direct <see cref="LcdSdk.ILcdFrameSource"/> frame.
    /// Clearing first prevents a plugin that leaves pixels untouched from reusing an old frame.
    /// </summary>
    public byte[] PrepareDirectFrame()
    {
        Array.Clear(_pixels);
        for (var i = 3; i < _pixels.Length; i += 4)
            _pixels[i] = 0xFF;
        return _pixels;
    }

    /// <summary>Renders a scene and returns its BGRA32 pixels.</summary>
    public byte[] Render(Action<DrawingContext> draw)
    {
        using (var dc = _visual.RenderOpen())
        {
            dc.DrawRectangle(LcdDraw.Background, null, new Rect(0, 0, LcdFrame.Width, LcdFrame.Height));
            dc.DrawRectangle(LcdDraw.Accent, null, new Rect(0, 0, LcdFrame.Width, 4));
            draw(dc);
        }

        _bitmap.Render(_visual);
        _bitmap.CopyPixels(_pixels, LcdFrame.Width * 4, 0);
        return _pixels;
    }
}
