namespace G19Control.Core.Lcd;

/// <summary>
/// Colour helpers for the G19 LCD, which stores 16 bit RGB565 values.
/// The wire format of a pixel is two bytes, low byte first.
/// </summary>
public static class Rgb565
{
    public const ushort Black = 0x0000;
    public const ushort White = 0xFFFF;
    public const ushort Red = 0xF800;
    public const ushort Green = 0x07E0;
    public const ushort Blue = 0x001F;
    public const ushort Yellow = 0xFFE0;
    public const ushort Magenta = 0xF81F;
    public const ushort Cyan = 0x07FF;

    public static ushort FromRgb(byte r, byte g, byte b) =>
        (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));

    public static (byte R, byte G, byte B) ToRgb(ushort value) => (
        (byte)(((value >> 11) & 0x1F) * 255 / 31),
        (byte)(((value >> 5) & 0x3F) * 255 / 63),
        (byte)((value & 0x1F) * 255 / 31));

    /// <summary>Parses <c>RRGGBB</c> (with optional leading '#').</summary>
    public static ushort FromHex(string hex)
    {
        var text = hex.Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var value))
            throw new FormatException($"'{hex}' is not a 6 digit RGB colour.");

        return FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    public static string ToHex(ushort value)
    {
        var (r, g, b) = ToRgb(value);
        return $"{r:X2}{g:X2}{b:X2}";
    }
}
