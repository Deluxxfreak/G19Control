using G19Control.Core.Lcd;

namespace G19Control.Core.Layers;

/// <summary>The colour and coverage of one automatic background candidate.</summary>
public readonly record struct BackgroundDetectionResult(
    bool Found, byte R, byte G, byte B, double CoveragePercent)
{
    public static BackgroundDetectionResult None => new(false, 0, 0, 0, 0);
}

/// <summary>
/// Host-side alpha keying for the separate compositing copy of the active frame. The source frame
/// is never modified.
/// </summary>
public static class BackgroundKeyer
{
    private const int BytesPerPixel = 4;
    private const int HistogramBits = 5;
    private const int HistogramLevels = 1 << HistogramBits;
    private const int MaxCandidates = 8;
    private const double OutlineCoverageThreshold = 0.5;

    /// <summary>
    /// Builds the pixel mask for regions that must stay opaque. A null mask means no restriction.
    /// </summary>
    public static bool[]? BuildProtectionMask(
        IReadOnlyList<BackgroundProtectionRegion>? regions, int width, int height)
    {
        if (regions is null || regions.Count == 0 || width <= 0 || height <= 0)
            return null;

        bool[]? mask = null;
        foreach (var region in regions)
        {
            if (region.Width <= 0 || region.Height <= 0)
                continue;

            var x0 = Math.Clamp((int)Math.Floor(region.X), 0, width);
            var y0 = Math.Clamp((int)Math.Floor(region.Y), 0, height);
            var x1 = Math.Clamp((int)Math.Ceiling(region.X + region.Width), 0, width);
            var y1 = Math.Clamp((int)Math.Ceiling(region.Y + region.Height), 0, height);
            if (x1 <= x0 || y1 <= y0)
                continue;

            mask ??= new bool[width * height];
            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                    mask[y * width + x] = true;
            }
        }

        return mask;
    }

    public static bool Apply(
        byte[] frame, BackgroundDetectionConfig? config, int width, int height,
        bool[]? protectedPixels = null)
    {
        if (config is null || width <= 0 || height <= 0
            || frame.Length < width * height * BytesPerPixel)
            return false;

        return config.Mode switch
        {
            BackgroundDetectionMode.ColorKey => ApplyColorKey(
                frame, config, width, height, protectedPixels),
            BackgroundDetectionMode.ManualMask => ApplyManualMask(
                frame, config, width, height, protectedPixels),
            BackgroundDetectionMode.Automatic => ApplyAutomatic(
                frame, config,
                DetectAutomatic(frame, config, width, height, protectedPixels),
                width, height, protectedPixels),
            _ => false,
        };
    }

    /// <summary>Finds the largest border-connected colour component without changing the frame.</summary>
    public static BackgroundDetectionResult DetectAutomatic(
        byte[] frame, BackgroundDetectionConfig config, int width, int height,
        bool[]? protectedPixels = null)
    {
        if (width <= 0 || height <= 0 || frame.Length < width * height * BytesPerPixel)
            return BackgroundDetectionResult.None;

        var candidate = new BackgroundHistogramCandidate[HistogramLevels * HistogramLevels * HistogramLevels];
        for (var pixel = 0; pixel < width * height; pixel++)
        {
            if (protectedPixels?[pixel] == true)
                continue;

            var offset = pixel * BytesPerPixel;
            var r = frame[offset];
            var g = frame[offset + 1];
            var b = frame[offset + 2];
            var qr = r >> (8 - HistogramBits);
            var qg = g >> (8 - HistogramBits);
            var qb = b >> (8 - HistogramBits);
            var index = (qr << (2 * HistogramBits)) | (qg << HistogramBits) | qb;
            var entry = candidate[index] with
            {
                Count = candidate[index].Count + 1,
                SumR = candidate[index].SumR + r,
                SumG = candidate[index].SumG + g,
                SumB = candidate[index].SumB + b,
            };
            candidate[index] = entry;
        }

        var ordered = candidate
            .Select((entry, index) => (entry, index))
            .Where(item => item.entry.Count > 0)
            .OrderByDescending(item => item.entry.Count)
            .Take(MaxCandidates);

        BackgroundDetectionResult best = BackgroundDetectionResult.None;
        foreach (var (entry, _) in ordered)
        {
            var count = Math.Max(1, entry.Count);
            var key = (
                (byte)(entry.SumR / count),
                (byte)(entry.SumG / count),
                (byte)(entry.SumB / count));
            var analysis = AnalyzeColor(
                frame, width, height, key, config, useRepresentative: true, protectedPixels);
            if (analysis.CoveragePercent >= Math.Clamp(config.MinCoveragePercent, 0, 100)
                && analysis.CoveragePercent > best.CoveragePercent)
            {
                best = new BackgroundDetectionResult(
                    true, analysis.R, analysis.G, analysis.B, analysis.CoveragePercent);
            }
        }

        return best;
    }

    /// <summary>Applies a detected or temporally held key colour to the compositing copy.</summary>
    public static bool ApplyAutomatic(
        byte[] frame,
        BackgroundDetectionConfig config,
        BackgroundDetectionResult detection,
        int width,
        int height,
        bool[]? protectedPixels = null)
    {
        if (!detection.Found || width <= 0 || height <= 0
            || frame.Length < width * height * BytesPerPixel)
            return false;

        var analysis = AnalyzeColor(
            frame, width, height, (detection.R, detection.G, detection.B), config,
            useRepresentative: false, protectedPixels);
        var changed = ApplyComponent(
            frame, analysis, (detection.R, detection.G, detection.B), config, protectedPixels);
        RestoreProtected(frame, protectedPixels);
        return changed;
    }

    private static bool ApplyColorKey(
        byte[] frame, BackgroundDetectionConfig config, int width, int height,
        bool[]? protectedPixels)
    {
        var (r, g, b) = LcdColor.Parse(config.KeyColor, "#000000");
        var analysis = AnalyzeColor(
            frame, width, height, (r, g, b), config, useRepresentative: false, protectedPixels);
        var changed = ApplyComponent(frame, analysis, (r, g, b), config, protectedPixels);
        RestoreProtected(frame, protectedPixels);
        return changed;
    }

    private static ColorAnalysis AnalyzeColor(
        byte[] frame,
        int width,
        int height,
        (byte R, byte G, byte B) key,
        BackgroundDetectionConfig config,
        bool useRepresentative,
        bool[]? protectedPixels)
    {
        var pixelCount = width * height;
        var outer = Math.Clamp(config.ColorTolerancePercent, 0, 100);
        var candidate = new byte[pixelCount];
        for (var pixel = 0; pixel < pixelCount; pixel++)
        {
            if (protectedPixels?[pixel] == true)
                continue;
            if (ColorDistance(frame, pixel, key) <= outer)
                candidate[pixel] = 1;
        }

        var componentId = new int[pixelCount];
        var components = new List<List<int>>();

        for (var start = 0; start < pixelCount; start++)
        {
            if (candidate[start] == 0 || componentId[start] != 0)
                continue;

            var id = components.Count + 1;
            var pixels = new List<int>();
            var queue = new Queue<int>();
            componentId[start] = id;
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                var pixel = queue.Dequeue();
                pixels.Add(pixel);
                var x = pixel % width;
                var y = pixel / width;

                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0)
                            continue;

                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                            continue;

                        var neighbour = ny * width + nx;
                        if (candidate[neighbour] == 1 && componentId[neighbour] == 0)
                        {
                            componentId[neighbour] = id;
                            queue.Enqueue(neighbour);
                        }
                    }
                }
            }

            components.Add(pixels);
        }

        var border = components
            .Where(component => component.Any(pixel =>
            {
                var x = pixel % width;
                var y = pixel / width;
                return x == 0 || y == 0 || x == width - 1 || y == height - 1;
            }))
            .OrderByDescending(component => component.Count)
            .FirstOrDefault();

        if (border is null)
            return ColorAnalysis.Empty;

        var keyPixels = new byte[pixelCount];
        foreach (var pixel in border)
            keyPixels[pixel] = 1;

        // Default behaviour keeps every enclosed island opaque. When the user disables that
        // protection, an outline-coloured boundary still keeps enclosed content intact.
        if (!config.ProtectEnclosed)
        {
            foreach (var component in components)
            {
                if (ReferenceEquals(component, border) || HasOutlineProtection(
                        frame, width, height, component, componentId, config, protectedPixels))
                    continue;

                foreach (var pixel in component)
                    keyPixels[pixel] = 1;
            }
        }

        var representative = useRepresentative
            ? AverageColor(frame, border, protectedPixels)
            : key;

        return new ColorAnalysis(
            true,
            keyPixels,
            representative.R,
            representative.G,
            representative.B,
            border.Count * 100.0 / pixelCount);
    }

    private static bool HasOutlineProtection(
        byte[] frame,
        int width,
        int height,
        List<int> component,
        int[] componentId,
        BackgroundDetectionConfig config,
        bool[]? protectedPixels)
    {
        var (r, g, b) = LcdColor.Parse(config.OutlineColor, "#000000");
        var tolerance = Math.Clamp(config.OutlineTolerancePercent, 0, 100);
        var id = componentId[component[0]];
        var adjacent = 0;

        foreach (var pixel in component)
        {
            var x = pixel % width;
            var y = pixel / width;
            var outlined = false;

            for (var dy = -1; dy <= 1 && !outlined; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;

                    var nx = x + dx;
                    var ny = y + dy;
                    if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                        continue;

                    var neighbour = ny * width + nx;
                    if (componentId[neighbour] == id || protectedPixels?[neighbour] == true)
                        continue;

                    if (ColorDistance(frame, neighbour, (r, g, b)) <= tolerance)
                    {
                        outlined = true;
                        break;
                    }
                }
            }

            if (outlined)
                adjacent++;
        }

        return adjacent >= component.Count * OutlineCoverageThreshold;
    }

    private static (byte R, byte G, byte B) AverageColor(
        byte[] frame, List<int> pixels, bool[]? protectedPixels)
    {
        long r = 0;
        long g = 0;
        long b = 0;
        var count = 0;
        foreach (var pixel in pixels)
        {
            if (protectedPixels?[pixel] == true)
                continue;

            var offset = pixel * BytesPerPixel;
            r += frame[offset];
            g += frame[offset + 1];
            b += frame[offset + 2];
            count++;
        }

        if (count == 0)
            return (0, 0, 0);

        return (
            (byte)(r / count),
            (byte)(g / count),
            (byte)(b / count));
    }

    private static bool ApplyComponent(
        byte[] frame, ColorAnalysis analysis, (byte R, byte G, byte B) color,
        BackgroundDetectionConfig config, bool[]? protectedPixels)
    {
        if (!analysis.Found || analysis.KeyPixels is null)
            return false;

        var outer = Math.Clamp(config.ColorTolerancePercent, 0, 100);
        var inner = outer / 2.0;
        var any = false;

        for (var pixel = 0; pixel < analysis.KeyPixels.Length; pixel++)
        {
            if (protectedPixels?[pixel] == true)
                continue;
            if (analysis.KeyPixels[pixel] == 1)
                any |= SetAlpha(frame, pixel, AlphaFor(ColorDistance(frame, pixel, color), inner, outer));
        }

        return any;
    }

    private static bool ApplyManualMask(
        byte[] frame, BackgroundDetectionConfig config, int width, int height,
        bool[]? protectedPixels)
    {
        var regions = config.MaskRegions ?? [];
        var any = false;

        // Transparent regions are applied first so a protected region wins where they overlap.
        foreach (var region in regions.Where(region => region.Kind == BackgroundMaskRegionKind.Transparent))
            any |= ApplyRegion(frame, region, width, height, (byte)0);

        foreach (var region in regions.Where(region => region.Kind == BackgroundMaskRegionKind.Protected))
            any |= ApplyRegion(frame, region, width, height, (byte)255);

        RestoreProtected(frame, protectedPixels);
        return any;
    }

    private static void RestoreProtected(byte[] frame, bool[]? protectedPixels)
    {
        if (protectedPixels is null)
            return;

        for (var pixel = 0; pixel < protectedPixels.Length; pixel++)
        {
            if (protectedPixels[pixel])
                SetAlpha(frame, pixel, 255);
        }
    }

    private static bool ApplyRegion(
        byte[] frame, BackgroundMaskRegion region, int width, int height, byte alpha)
    {
        if (region.Width <= 0 || region.Height <= 0)
            return false;

        var x0 = Math.Max(0, region.X);
        var y0 = Math.Max(0, region.Y);
        var x1 = Math.Min(width, region.X + region.Width);
        var y1 = Math.Min(height, region.Y + region.Height);
        var any = false;

        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
                any |= SetAlpha(frame, y * width + x, alpha);
        }

        return any;
    }

    private static bool SetAlpha(byte[] frame, int pixel, byte alpha)
    {
        var offset = pixel * BytesPerPixel + 3;
        if (frame[offset] == alpha)
            return false;

        frame[offset] = alpha;
        return true;
    }

    private static double ColorDistance(byte[] frame, int pixel, (byte R, byte G, byte B) color)
    {
        var offset = pixel * BytesPerPixel;
        var dr = Math.Abs(frame[offset] - color.R);
        var dg = Math.Abs(frame[offset + 1] - color.G);
        var db = Math.Abs(frame[offset + 2] - color.B);
        return Math.Max(dr, Math.Max(dg, db)) * 100.0 / 255.0;
    }

    private static byte AlphaFor(double distance, double inner, double outer)
    {
        if (outer <= 0)
            return 0;
        if (distance <= inner)
            return 0;
        if (distance >= outer)
            return 255;

        return (byte)Math.Clamp(
            (int)Math.Round((distance - inner) * 255.0 / (outer - inner)), 0, 255);
    }

    private readonly record struct BackgroundHistogramCandidate(
        int Count, long SumR, long SumG, long SumB);

    private readonly record struct ColorAnalysis(
        bool Found, byte[]? KeyPixels, byte R, byte G, byte B, double CoveragePercent)
    {
        public static ColorAnalysis Empty => new(false, null, 0, 0, 0, 0);
    }
}
