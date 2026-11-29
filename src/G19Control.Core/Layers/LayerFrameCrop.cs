using G19Control.Localization;
using G19Control.Core.Lcd;

namespace G19Control.Core.Layers;

/// <summary>
/// Clamped rectangle inside a full BGRA32 LCD frame. Crop values live in the user definition; the
/// host applies them to raw source pixels before a layer is drawn. A zero width or height means the
/// whole source, so older definitions without crop fields keep their previous appearance.
/// </summary>
public readonly record struct LayerFrameCrop(int X, int Y, int Width, int Height)
{
    public static LayerFrameCrop From(
        int x, int y, int width, int height,
        int sourceWidth = LcdFrame.Width, int sourceHeight = LcdFrame.Height)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
            return new LayerFrameCrop(0, 0, 0, 0);

        var left = Math.Clamp(x, 0, sourceWidth - 1);
        var top = Math.Clamp(y, 0, sourceHeight - 1);
        var cropWidth = Math.Clamp(width > 0 ? width : sourceWidth, 1, sourceWidth - left);
        var cropHeight = Math.Clamp(height > 0 ? height : sourceHeight, 1, sourceHeight - top);
        return new LayerFrameCrop(left, top, cropWidth, cropHeight);
    }

    /// <summary>
    /// True when the selected rectangle has no usable brightness variation. An empty source crop
    /// would otherwise cover the real image with a solid black layer rectangle.
    /// </summary>
    public bool IsBlank(byte[] bgra, int sourceWidth, int sourceHeight, int tolerance = 8)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        if (sourceWidth <= 0 || sourceHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceWidth));

        var required = sourceWidth * sourceHeight * 4;
        if (bgra.Length < required)
            throw new ArgumentException(Translator.TFormat($"Frame zu klein: {bgra.Length} < {required}"), nameof(bgra));
        if (Width <= 0 || Height <= 0)
            return false;

        var stride = sourceWidth * 4;
        var minimum = 255;
        var maximum = 0;
        for (var row = Y; row < Y + Height; row++)
        {
            for (var column = X; column < X + Width; column++)
            {
                var offset = row * stride + column * 4;
                var luminance = (bgra[offset] * 77 + bgra[offset + 1] * 150 + bgra[offset + 2] * 29)
                    / 256;
                minimum = Math.Min(minimum, luminance);
                maximum = Math.Max(maximum, luminance);
                if (maximum - minimum > tolerance)
                    return false;
            }
        }

        return true;
    }

    /// <summary>Copies the selected rows into a tightly packed BGRA32 buffer.</summary>
    public byte[] Apply(byte[] bgra, int sourceWidth, int sourceHeight)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        if (sourceWidth <= 0 || sourceHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceWidth));

        var required = sourceWidth * sourceHeight * 4;
        if (bgra.Length < required)
            throw new ArgumentException(Translator.TFormat($"Frame zu klein: {bgra.Length} < {required}"), nameof(bgra));

        if (Width <= 0 || Height <= 0)
            return bgra;
        if (X == 0 && Y == 0 && Width == sourceWidth && Height == sourceHeight)
            return bgra;

        var result = new byte[Width * Height * 4];
        var sourceStride = sourceWidth * 4;
        var targetStride = Width * 4;
        for (var row = 0; row < Height; row++)
            Buffer.BlockCopy(
                bgra, (Y + row) * sourceStride + X * 4,
                result, row * targetStride, targetStride);
        return result;
    }
}
