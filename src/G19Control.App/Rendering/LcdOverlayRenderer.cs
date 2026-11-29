using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;

namespace G19Control.App.Rendering;

/// <summary>
/// Renders only the status overlay into a transparent BGRA32 buffer so it can be composited onto a
/// video frame. Rendering happens on the UI thread; the video thread only reads the finished bytes.
/// </summary>
internal sealed class LcdOverlayRenderer
{
    private readonly DrawingVisual _visual = new();
    private readonly RenderTargetBitmap _bitmap = new(
        LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Pbgra32);
    private readonly byte[] _pixels = new byte[LcdFrame.Width * LcdFrame.Height * 4];

    /// <summary>Returns a fully transparent buffer for the period between two feedbacks.</summary>
    public byte[] Clear()
    {
        Array.Clear(_pixels);
        return _pixels;
    }

    /// <summary>Renders the overlay and returns premultiplied BGRA32 pixels (transparent outside).</summary>
    public byte[] Render(LcdMediaFeedback feedback, Rect geometry)
    {
        using (var dc = _visual.RenderOpen())
            LcdMediaOverlayPainter.Draw(dc, feedback, geometry);

        _bitmap.Clear();
        _bitmap.Render(_visual);
        _bitmap.CopyPixels(_pixels, LcdFrame.Width * 4, 0);
        return _pixels;
    }
}
