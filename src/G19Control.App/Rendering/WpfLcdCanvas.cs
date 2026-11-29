using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.App.Localization;
using G19Control.Core.Lcd;
using G19Control.LcdSdk;

namespace G19Control.App.Rendering;

/// <summary>
/// Turns plugin and layout drawing calls into WPF drawing commands on the LCD surface. Brushes and
/// images are cached, because a page can draw several times per second.
/// </summary>
internal sealed class WpfLcdCanvas : ILcdCanvas
{
    private static readonly Dictionary<string, Brush> Brushes = new(StringComparer.OrdinalIgnoreCase);

    private readonly DrawingContext _dc;

    public WpfLcdCanvas(DrawingContext dc) => _dc = dc;

    public int Width => LcdFrame.Width;

    public int Height => LcdFrame.Height;

    public void Clear(string colorHex) => FillRect(0, 0, Width, Height, colorHex);

    /// <summary>
    /// Draws a raw BGRA32 image. Internal so the public plugin API keeps its exact method count;
    /// used by Python-provided global layers, which cannot call ILcdCanvas methods per pixel.
    /// </summary>
    internal void DrawBgra(ReadOnlySpan<byte> bgra32)
    {
        var needed = Width * Height * 4;
        if (bgra32.Length < needed)
            return;

        var pixels = bgra32[..needed].ToArray();
        var source = BitmapSource.Create(
            Width, Height, 96, 96, PixelFormats.Bgra32, null, pixels, Width * 4);
        _dc.DrawImage(source, new Rect(0, 0, Width, Height));
    }

    public void FillRect(double x, double y, double width, double height, string colorHex)
    {
        _dc.DrawRectangle(Brush(colorHex), null, new Rect(x, y, Math.Max(0, width), Math.Max(0, height)));
    }

    public void StrokeRect(double x, double y, double width, double height, double thickness, string colorHex)
    {
        var pen = new Pen(Brush(colorHex), Math.Max(1, thickness));
        pen.Freeze();
        _dc.DrawRectangle(null, pen, new Rect(x, y, Math.Max(0, width), Math.Max(0, height)));
    }

    public void Line(double x1, double y1, double x2, double y2, double thickness, string colorHex)
    {
        var pen = new Pen(Brush(colorHex), Math.Max(1, thickness));
        pen.Freeze();
        _dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
    }

    public void Text(string text, double x, double y, double size, string colorHex, bool bold = false) =>
        LcdDraw.Text(_dc, text, x, y, size, Brush(colorHex), bold ? LcdDraw.Bold : LcdDraw.Regular);

    public void TextRight(string text, double right, double y, double size, string colorHex, bool bold = false) =>
        LcdDraw.TextRight(_dc, text, right, y, size, Brush(colorHex), bold ? LcdDraw.Bold : LcdDraw.Regular);

    public void Bar(double x, double y, double width, double height, double percent, string colorHex) =>
        LcdDraw.Bar(_dc, new Rect(x, y, Math.Max(0, width), Math.Max(0, height)), percent, Brush(colorHex));

    /// <summary>Draws an image; animated GIFs are advanced by wall-clock time.</summary>
    public void Image(string path, double x, double y, double width, double height)
    {
        var image = MediaCache.Image(path);
        if (image is null)
        {
            Text(UiLanguage.T("Bild?"), x, y, 12, "#E84A5A");
            return;
        }

        _dc.DrawImage(image, new Rect(x, y, Math.Max(1, width), Math.Max(1, height)));
    }

    /// <summary>Draws the newest frame of a video file (background decoding).</summary>
    public void Video(string path, double x, double y, double width, double height, bool loop = true) =>
        DrawVideoFrame(MediaCache.Video(path, loop), x, y, width, height);

    /// <summary>
    /// Draws an already decoded video frame. Internal so the public plugin API keeps its exact
    /// method count; Python clips own their decoder and hand over only the current frame.
    /// </summary>
    internal void DrawVideoFrame(ImageSource? frame, double x, double y, double width, double height)
    {
        if (frame is null)
        {
            Text(UiLanguage.T("Video …"), x, y, 12, "#93939C");
            return;
        }

        _dc.DrawImage(frame, new Rect(x, y, Math.Max(1, width), Math.Max(1, height)));
    }

    /// <summary>A bar that fades from <paramref name="fromHex"/> to <paramref name="toHex"/>.</summary>
    public void GradientBar(
        double x, double y, double width, double height, double percent,
        string fromHex, string toHex)
    {
        var rect = new Rect(x, y, Math.Max(0, width), Math.Max(0, height));
        LcdDraw.Bar(_dc, rect, percent, Gradient(fromHex, toHex));
    }

    /// <summary>Fills a rounded rectangle with a left-to-right gradient.</summary>
    public void GradientRect(
        double x, double y, double width, double height, string fromHex, string toHex)
    {
        var rect = new Rect(x, y, Math.Max(0, width), Math.Max(0, height));
        _dc.DrawRoundedRectangle(Gradient(fromHex, toHex), null, rect, 3, 3);
    }

    private static Brush Gradient(string fromHex, string toHex)
    {
        var start = LcdColor.Parse(fromHex);
        var end = LcdColor.Parse(toHex);
        var brush = new LinearGradientBrush(
            Color.FromRgb(start.R, start.G, start.B),
            Color.FromRgb(end.R, end.G, end.B),
            new Point(0, 0.5),
            new Point(1, 0.5))
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };

        brush.Freeze();
        return brush;
    }

    private static Brush Brush(string colorHex)
    {
        var normalized = LcdColor.Normalize(colorHex, "#FFFFFF");
        lock (Brushes)
        {
            if (Brushes.TryGetValue(normalized, out var cached))
                return cached;

            var (r, g, b) = LcdColor.Parse(normalized);
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            Brushes[normalized] = brush;
            return brush;
        }
    }

    /// <summary>Drops the caches, e.g. when a layout or plugin was reloaded.</summary>
    public static void ClearCaches()
    {
        lock (Brushes)
            Brushes.Clear();

        MediaCache.Clear();
    }
}
