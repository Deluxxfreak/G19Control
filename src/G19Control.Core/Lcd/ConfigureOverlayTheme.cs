namespace G19Control.Core.Lcd;

/// <summary>
/// Look of the G19Control LGS settings overlay. The values are data, not drawing code: a future
/// theme engine can replace them without touching the compatibility backend or the IPC shim.
/// Colours are RGB565 because that is the native pixel format of the LCD.
/// </summary>
public sealed record ConfigureOverlayTheme
{
    /// <summary>Matching default used when no theme engine is present: dark grey, translucent.</summary>
    public static ConfigureOverlayTheme Default { get; } = new();

    public int PanelX { get; init; } = 22;
    public int PanelY { get; init; } = 58;
    public int PanelWidth { get; init; } = 276;
    public int PanelHeight { get; init; } = 122;

    public ushort PanelColor { get; init; } = Rgb565.FromHex("26262E");
    public byte PanelAlpha { get; init; } = 216;

    public ushort BorderColor { get; init; } = Rgb565.FromHex("7E0015");
    public byte BorderAlpha { get; init; } = 255;

    public ushort TitleColor { get; init; } = Rgb565.FromHex("E84A5A");
    public ushort TextColor { get; init; } = Rgb565.FromHex("E84A5A");
    public ushort SelectedTextColor { get; init; } = Rgb565.FromHex("FF6B7A");
    public ushort SelectionBarColor { get; init; } = Rgb565.FromHex("E84A5A");
}
