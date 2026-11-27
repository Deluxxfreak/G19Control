namespace G19Control.Core.Layers;

/// <summary>
/// Card-independent display layer owned and rendered by the host. A plugin may update its text but
/// never obtains a device handle or directly writes to the LCD.
/// </summary>
public sealed class GlobalLayer
{
    public required string Name { get; init; }

    /// <summary>User-selected source kind. Text is the plain host-drawn layer.</summary>
    public GlobalLayerSourceKind SourceKind { get; set; } = GlobalLayerSourceKind.Text;

    /// <summary>Image/GIF path, plugin ID, card title or applet name; ignored for text layers.</summary>
    public string Source { get; set; } = "";

    /// <summary>User condition that gates this layer independently of event rules.</summary>
    public string AllowWhen { get; set; } = "";

    /// <summary>
    /// Optional captured BGRA32 source frame (card, applet). The host owns the buffer; plugins never
    /// receive it. A null value means the layer draws its text instead.
    /// </summary>
    public byte[]? Pixels { get; set; }

    public string Text { get; set; } = "";

    public double X { get; set; } = 8;

    public double Y { get; set; } = 8;

    public double Width { get; set; } = 180;

    public double Height { get; set; } = 36;

    /// <summary>0 = invisible, 255 = fully opaque. Geometry stays a separate concern.</summary>
    public byte Opacity { get; set; } = 210;

    /// <summary>Runtime-only crop inside the 320x240 source frame; zero width/height means full.</summary>
    public int CropX { get; set; }
    public int CropY { get; set; }
    public int CropWidth { get; set; }
    public int CropHeight { get; set; }

    /// <summary>Lower values are drawn first within the background or foreground group.</summary>
    public int ZOrder { get; set; }

    /// <summary>Draws this layer behind the active frame instead of above it.</summary>
    public bool IsBackground { get; set; }

    /// <summary>Central detection settings; a clone owned by the runtime layer.</summary>
    public BackgroundDetectionConfig Detection { get; set; } = new();

    public bool Visible { get; set; }

    public string Background { get; set; } = "#1B1F26";

    public string Foreground { get; set; } = "#F2F2F4";

    public double FontSize { get; set; } = 14;
}
