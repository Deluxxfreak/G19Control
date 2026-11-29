using System.Buffers.Binary;

namespace G19Control.Core.Lcd;

/// <summary>
/// A complete G19 LCD frame: the 512 byte transfer header followed by
/// 320x240 RGB565 pixels in column-major order (<c>offset = (x * 240 + y) * 2</c>,
/// low byte first), 154112 bytes in total.
/// </summary>
/// <remarks>
/// The header content is ignored by the device; the prologue below is the one used by
/// libg19/G19USB and is kept for compatibility. The pixels start at a fixed offset of
/// 512 bytes and the driver sends the whole buffer as one bulk transfer.
/// </remarks>
public sealed class LcdFrame
{
    public const int Width = 320;
    public const int Height = 240;
    public const int BytesPerPixel = 2;
    public const int PixelByteCount = Width * Height * BytesPerPixel;
    public const int HeaderByteCount = 512;
    public const int FrameByteCount = HeaderByteCount + PixelByteCount;

    private static readonly byte[] HeaderPrologue =
    [
        0x10, 0x0F, 0x00, 0x58, 0x02, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x3F, 0x01, 0xEF, 0x00, 0x0F,
    ];

    private readonly byte[] _buffer;

    public LcdFrame()
    {
        _buffer = new byte[FrameByteCount];
        HeaderPrologue.CopyTo(_buffer, 0);
        for (var i = HeaderPrologue.Length; i < HeaderByteCount; i++)
            _buffer[i] = (byte)(i & 0xFF);
    }

    /// <summary>The complete frame including the 512 byte header, ready to be sent.</summary>
    public ReadOnlySpan<byte> Buffer => _buffer;

    /// <summary>The raw pixel area (153600 bytes, column-major RGB565).</summary>
    public Span<byte> Pixels => _buffer.AsSpan(HeaderByteCount);

    /// <summary>Frame counter, optionally written into the header for diagnostics.</summary>
    public int Sequence { get; set; }

    public void Clear(ushort color = Rgb565.Black)
    {
        var low = (byte)(color & 0xFF);
        var high = (byte)(color >> 8);
        var pixels = Pixels;

        for (var i = 0; i < pixels.Length; i += 2)
        {
            pixels[i] = low;
            pixels[i + 1] = high;
        }
    }

    public void SetPixel(int x, int y, ushort color)
    {
        if ((uint)x >= Width || (uint)y >= Height)
            return;

        var offset = HeaderByteCount + (x * Height + y) * BytesPerPixel;
        _buffer[offset] = (byte)(color & 0xFF);
        _buffer[offset + 1] = (byte)(color >> 8);
    }

    public ushort GetPixel(int x, int y)
    {
        if ((uint)x >= Width || (uint)y >= Height)
            return 0;

        var offset = HeaderByteCount + (x * Height + y) * BytesPerPixel;
        return BinaryPrimitives.ReadUInt16LittleEndian(_buffer.AsSpan(offset, 2));
    }

    public void FillRectangle(int x, int y, int width, int height, ushort color)
    {
        var x0 = Math.Max(0, x);
        var y0 = Math.Max(0, y);
        var x1 = Math.Min(Width, x + width);
        var y1 = Math.Min(Height, y + height);

        for (var px = x0; px < x1; px++)
        {
            for (var py = y0; py < y1; py++)
            {
                var offset = HeaderByteCount + (px * Height + py) * BytesPerPixel;
                _buffer[offset] = (byte)(color & 0xFF);
                _buffer[offset + 1] = (byte)(color >> 8);
            }
        }
    }

    /// <summary>
    /// Blends a rectangle over the current frame. Alpha 255 is a plain fill, alpha 0 a no-op;
    /// translucent overlays keep the applet image visible underneath.
    /// </summary>
    public void FillRectangleBlended(int x, int y, int width, int height, ushort color, byte alpha)
    {
        if (alpha == 0)
            return;

        var x0 = Math.Max(0, x);
        var y0 = Math.Max(0, y);
        var x1 = Math.Min(Width, x + width);
        var y1 = Math.Min(Height, y + height);
        var (sourceRed, sourceGreen, sourceBlue) = Rgb565.ToRgb(color);

        for (var px = x0; px < x1; px++)
        {
            for (var py = y0; py < y1; py++)
            {
                if (alpha == 255)
                {
                    SetPixel(px, py, color);
                    continue;
                }

                var existing = GetPixel(px, py);
                var (targetRed, targetGreen, targetBlue) = Rgb565.ToRgb(existing);
                var red = Blend(targetRed, sourceRed, alpha);
                var green = Blend(targetGreen, sourceGreen, alpha);
                var blue = Blend(targetBlue, sourceBlue, alpha);
                SetPixel(px, py, Rgb565.FromRgb(red, green, blue));
            }
        }
    }

    private static byte Blend(byte target, byte source, byte alpha) =>
        (byte)((target * (255 - alpha) + source * alpha + 127) / 255);

    /// <summary>Copies a row-major RGB565 image into the column-major LCD layout.</summary>
    public void BlitFromRgb565(ReadOnlySpan<ushort> pixels)
    {
        if (pixels.Length < Width * Height)
            throw new ArgumentException("source image is smaller than 320x240", nameof(pixels));

        var target = Pixels;
        var index = 0;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++, index++)
            {
                var offset = (x * Height + y) * BytesPerPixel;
                BinaryPrimitives.WriteUInt16LittleEndian(target[offset..], pixels[index]);
            }
        }
    }

    /// <summary>
    /// Converts a BGRA32 image (as produced by WPF's RenderTargetBitmap) into the
    /// column-major RGB565 pixel area.
    /// </summary>
    public void BlitFromBgra32(ReadOnlySpan<byte> bgra, int stride)
    {
        if (stride < Width * 4 || bgra.Length < stride * Height)
            throw new ArgumentException("buffer is too small for 320x240 BGRA32", nameof(bgra));

        var target = Pixels;
        for (var y = 0; y < Height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < Width; x++)
            {
                var source = row + x * 4;
                var color = Rgb565.FromRgb(bgra[source + 2], bgra[source + 1], bgra[source]);
                var offset = (x * Height + y) * BytesPerPixel;
                target[offset] = (byte)(color & 0xFF);
                target[offset + 1] = (byte)(color >> 8);
            }
        }
    }

    /// <summary>Expands the frame into a BGRA32 buffer for previewing.</summary>
    public void CopyToBgra32(Span<byte> bgra, int stride)
    {
        if (stride < Width * 4 || bgra.Length < stride * Height)
            throw new ArgumentException("buffer is too small for 320x240 BGRA32", nameof(bgra));

        for (var y = 0; y < Height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < Width; x++)
            {
                var offset = HeaderByteCount + (x * Height + y) * BytesPerPixel;
                var color = BinaryPrimitives.ReadUInt16LittleEndian(_buffer.AsSpan(offset, 2));
                var (r, g, b) = Rgb565.ToRgb(color);
                var target = row + x * 4;
                bgra[target] = b;
                bgra[target + 1] = g;
                bgra[target + 2] = r;
                bgra[target + 3] = 0xFF;
            }
        }
    }

    /// <summary>Replaces the complete frame from a raw transfer buffer.</summary>
    public void Load(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != FrameByteCount)
            throw new ArgumentException("frame must be 154112 bytes", nameof(raw));

        raw.CopyTo(_buffer);
    }

    /// <summary>Returns a private copy of the complete frame.</summary>
    public byte[] ToArray() => (byte[])_buffer.Clone();
}
