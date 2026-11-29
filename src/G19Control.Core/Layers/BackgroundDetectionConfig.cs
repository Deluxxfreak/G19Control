namespace G19Control.Core.Layers;

/// <summary>Central host-side background detection mode for the active frame.</summary>
public enum BackgroundDetectionMode
{
    Off,
    Automatic,
    ColorKey,
    ManualMask,
}

/// <summary>How a manually defined rectangle changes the active frame's alpha.</summary>
public enum BackgroundMaskRegionKind
{
    Transparent,
    Protected,
}

/// <summary>A user-defined rectangle in source-frame pixel coordinates.</summary>
public sealed class BackgroundMaskRegion
{
    public BackgroundMaskRegionKind Kind { get; set; }

    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public BackgroundMaskRegion Clone() => new()
    {
        Kind = Kind,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
    };
}

/// <summary>
/// Detection settings of a background layer. Only the first background layer with a mode other
/// than Off contributes the mask for the active frame; the other layers are still drawn.
/// </summary>
public sealed class BackgroundDetectionConfig
{
    public BackgroundDetectionMode Mode { get; set; }

    public double MinCoveragePercent { get; set; } = 35;

    public string KeyColor { get; set; } = "#000000";

    public double ColorTolerancePercent { get; set; } = 12;

    public string OutlineColor { get; set; } = "#000000";

    public double OutlineTolerancePercent { get; set; } = 10;

    public bool ProtectEnclosed { get; set; } = true;

    public List<BackgroundMaskRegion> MaskRegions { get; set; } = [];

    /// <summary>Returns an immutable-for-the-compositor copy of this configuration.</summary>
    public BackgroundDetectionConfig Clone() => new()
    {
        Mode = Mode,
        MinCoveragePercent = MinCoveragePercent,
        KeyColor = KeyColor,
        ColorTolerancePercent = ColorTolerancePercent,
        OutlineColor = OutlineColor,
        OutlineTolerancePercent = OutlineTolerancePercent,
        ProtectEnclosed = ProtectEnclosed,
        MaskRegions = (MaskRegions ?? []).Select(region => region.Clone()).ToList(),
    };
}
