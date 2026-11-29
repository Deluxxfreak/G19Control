namespace G19Control.App.Rendering;

/// <summary>
/// Alpha-blends the premultiplied BGRA32 status overlay onto a captured or decoded frame. Used by
/// both the screen mirror and the direct video player so the OSD is visible in every LCD mode.
/// </summary>
internal static class LcdOverlayCompositor
{
    public static void Apply(byte[] target, byte[]? overlay)
    {
        if (overlay is null || overlay.Length < target.Length)
            return;

        // WPF returns premultiplied BGRA: dst = src + (1 - alpha) * dst.
        for (var i = 0; i < target.Length; i += 4)
        {
            var alpha = overlay[i + 3];
            if (alpha == 0)
                continue;

            if (alpha == 255)
            {
                target[i] = overlay[i];
                target[i + 1] = overlay[i + 1];
                target[i + 2] = overlay[i + 2];
            }
            else
            {
                // Pbgra32 is already premultiplied by alpha. Add the remaining background instead of
                // dividing the premultiplied source again, which made every translucent layer black.
                var inverse = 255 - alpha;
                target[i] = (byte)Math.Min(255, overlay[i] + (target[i] * inverse + 127) / 255);
                target[i + 1] = (byte)Math.Min(255, overlay[i + 1] + (target[i + 1] * inverse + 127) / 255);
                target[i + 2] = (byte)Math.Min(255, overlay[i + 2] + (target[i + 2] * inverse + 127) / 255);
            }
        }
    }

    /// <summary>
    /// Alpha-blends a straight-alpha BGRA source onto an opaque target. The active frame keeps its
    /// own alpha channel until compositing, so background detection can later make parts transparent
    /// without forcing the detection pass to premultiply the whole frame.
    /// </summary>
    public static void ApplyStraight(byte[] target, byte[] source)
    {
        if (source.Length < target.Length)
            return;

        for (var i = 0; i < target.Length; i += 4)
        {
            var alpha = source[i + 3];
            if (alpha == 0)
                continue;

            if (alpha == 255)
            {
                target[i] = source[i];
                target[i + 1] = source[i + 1];
                target[i + 2] = source[i + 2];
                continue;
            }

            var inverse = 255 - alpha;
            target[i] = (byte)Math.Min(255, (source[i] * alpha + target[i] * inverse + 127) / 255);
            target[i + 1] = (byte)Math.Min(255, (source[i + 1] * alpha + target[i + 1] * inverse + 127) / 255);
            target[i + 2] = (byte)Math.Min(255, (source[i + 2] * alpha + target[i + 2] * inverse + 127) / 255);
        }
    }
}
