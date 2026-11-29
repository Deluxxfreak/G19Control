using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.Core.Lcd;
using G19Control.LcdSdk;

namespace G19Control.App.Rendering;

/// <summary>One current frame of a host-decoded Python video clip, plus its target rectangle.</summary>
internal readonly record struct PythonVideoFrame(
    ImageSource? Image, double X, double Y, double Width, double Height);

/// <summary>
/// Draws host-decoded video frames over the latest BGRA frame published by a Python page. The
/// Python child only names the file and rectangle; the decoder stays in the host, exactly like
/// <see cref="ILcdCanvas.Video"/>. Call from the UI thread before the frame is submitted.
/// </summary>
internal sealed class PythonVideoCompositor
{
    private const int Stride = LcdFrame.Width * 4;

    private readonly DrawingVisual _visual = new();
    private readonly RenderTargetBitmap _bitmap = new(
        LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Pbgra32);
    private readonly byte[] _pixels = new byte[Stride * LcdFrame.Height];

    public void Compose(Span<byte> bgra32, IReadOnlyList<PythonVideoFrame> frames)
    {
        if (frames.Count == 0)
            return;

        var source = BitmapSource.Create(
            LcdFrame.Width, LcdFrame.Height, 96, 96,
            PixelFormats.Bgra32, null, bgra32.ToArray(), Stride);

        using (var dc = _visual.RenderOpen())
        {
            dc.DrawImage(source, new Rect(0, 0, LcdFrame.Width, LcdFrame.Height));
            var canvas = new WpfLcdCanvas(dc);
            foreach (var frame in frames)
                canvas.DrawVideoFrame(frame.Image, frame.X, frame.Y, frame.Width, frame.Height);
        }

        _bitmap.Render(_visual);
        _bitmap.CopyPixels(_pixels, Stride, 0);
        _pixels.CopyTo(bgra32);
    }
}
