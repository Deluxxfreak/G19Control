namespace G19Control.LcdSdk;

/// <summary>
/// Drawing surface a plugin receives for one LCD frame. Coordinates are LCD pixels: the origin is
/// the top left corner, <see cref="Width"/> is 320 and <see cref="Height"/> is 240. Colours are
/// <c>#RRGGBB</c> strings; unknown values fall back to white.
/// </summary>
public interface ILcdCanvas
{
    int Width { get; }

    int Height { get; }

    /// <summary>Fills the whole surface.</summary>
    void Clear(string colorHex);

    void FillRect(double x, double y, double width, double height, string colorHex);

    void StrokeRect(double x, double y, double width, double height, double thickness, string colorHex);

    void Line(double x1, double y1, double x2, double y2, double thickness, string colorHex);

    void Text(string text, double x, double y, double size, string colorHex, bool bold = false);

    /// <summary>Draws text so that its right edge lands on <paramref name="right"/>.</summary>
    void TextRight(string text, double right, double y, double size, string colorHex, bool bold = false);

    /// <summary>Rounded progress bar; <paramref name="percent"/> is clamped to 0..100.</summary>
    void Bar(double x, double y, double width, double height, double percent, string colorHex);

    /// <summary>Draws an image file scaled into the given rectangle.</summary>
    void Image(string path, double x, double y, double width, double height);

    /// <summary>
    /// Draws the newest frame of a video file scaled into the rectangle. Decoding runs on a
    /// background thread, so the call only draws whatever frame is currently ready.
    /// </summary>
    void Video(string path, double x, double y, double width, double height, bool loop = true);

    /// <summary>Rounded progress bar whose fill fades from <paramref name="fromHex"/> to <paramref name="toHex"/>.</summary>
    void GradientBar(
        double x, double y, double width, double height, double percent, string fromHex, string toHex);

    /// <summary>Rounded rectangle filled with a left-to-right gradient.</summary>
    void GradientRect(double x, double y, double width, double height, string fromHex, string toHex);
}
