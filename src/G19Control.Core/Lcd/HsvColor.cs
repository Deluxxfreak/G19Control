namespace G19Control.Core.Lcd;

/// <summary>Hue/saturation/value triplet used by the backlight colour wheel.</summary>
/// <param name="Hue">Degrees in [0, 360).</param>
/// <param name="Saturation">Fraction in [0, 1].</param>
/// <param name="Value">Fraction in [0, 1].</param>
public readonly record struct Hsv(double Hue, double Saturation, double Value);

/// <summary>
/// Lossless-enough HSV conversion for interactive colour selection. The caller quantises the
/// resulting 8 bit RGB to the device's RGB565 format.
/// </summary>
public static class HsvColor
{
    public static Hsv FromRgb(byte r, byte g, byte b)
    {
        var max = Math.Max(r, Math.Max(g, b)) / 255.0;
        var min = Math.Min(r, Math.Min(g, b)) / 255.0;
        var delta = max - min;

        double hue;
        if (delta <= 0)
            hue = 0;
        else if (max == r / 255.0)
            hue = (60 * ((g - b) / 255.0 / delta) + 360) % 360;
        else if (max == g / 255.0)
            hue = 60 * ((b - r) / 255.0 / delta) + 120;
        else
            hue = 60 * ((r - g) / 255.0 / delta) + 240;

        return new Hsv(hue, max <= 0 ? 0 : delta / max, max);
    }

    /// <summary>
    /// Packs RGB into the int buffer of a <c>Bgra32</c> WriteableBitmap. The int reads as
    /// <c>0xAARRGGBB</c>; in little-endian memory the channels are B,G,R,A. Swapping R and B here
    /// paints the wheel in mirrored colours even though the selector and the swatch are correct.
    /// </summary>
    public static uint ToBgra32(byte r, byte g, byte b) =>
        0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;

    public static (byte R, byte G, byte B) ToRgb(Hsv hsv) => ToRgb(hsv.Hue, hsv.Saturation, hsv.Value);

    public static (byte R, byte G, byte B) ToRgb(double hue, double saturation, double value)
    {
        var h = ((hue % 360) + 360) % 360;
        var s = Math.Clamp(saturation, 0, 1);
        var v = Math.Clamp(value, 0, 1);

        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;

        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        return (
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}
