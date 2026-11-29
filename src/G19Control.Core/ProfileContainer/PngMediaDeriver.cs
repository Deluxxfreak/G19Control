using G19Control.Localization;
using System.Buffers.Binary;
using System.IO.Compression;
using G19Control.Core.Lcd;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Creates a derived, LCD-sized PNG from an embedded image using only the BCL. The source bytes are
/// never modified and no file is written. Unsupported or malformed images are reported, not guessed.
/// </summary>
public static class PngMediaDeriver
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Target size of the G19 LCD; see <see cref="LcdFrame.Width"/> and Height.</summary>
    public const int TargetWidth = LcdFrame.Width;
    public const int TargetHeight = LcdFrame.Height;

    /// <summary>
    /// Tries to derive a 320x240 PNG. Only 8-bit non-interlaced PNG (grayscale, RGB or RGBA) is
    /// decoded; JPEG/WebP/GIF stay untouched and are reported as unsupported by the exporter.
    /// </summary>
    public static bool TryDerive(
        ReadOnlySpan<byte> source, out byte[] derived, out string error)
    {
        derived = [];
        try
        {
            if (!source.StartsWith(Signature))
            {
                error = Translator.T("Keine PNG-Signatur");
                return false;
            }

            if (!TryDecode(source, out var pixels, out var width, out var height, out error))
                return false;

            var scaled = Scale(pixels, width, height, TargetWidth, TargetHeight);
            derived = Encode(scaled, TargetWidth, TargetHeight);
            error = "";
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException)
        {
            error = Translator.T("PNG-Ableitung fehlgeschlagen: ") + ex.Message;
            derived = [];
            return false;
        }
    }

    private static bool TryDecode(
        ReadOnlySpan<byte> source,
        out byte[] rgba,
        out int width,
        out int height,
        out string error)
    {
        rgba = [];
        width = 0;
        height = 0;
        error = "";

        var offset = Signature.Length;
        byte[]? compressed = null;
        byte[]? palette = null;
        byte[]? transparency = null;
        var colorType = 0;
        var bitDepth = 0;
        var interlace = 0;

        while (offset + 12 <= source.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(source.Slice(offset, 4));
            if (length < 0 || offset + 12L + length > source.Length)
            {
                error = Translator.T("Ungültige PNG-Chunk-Länge");
                return false;
            }

            var type = source.Slice(offset + 4, 4);
            var data = source.Slice(offset + 8, length);
            var crcOffset = offset + 8 + length;
            var expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(source.Slice(crcOffset, 4));
            var actualCrc = Crc32.Compute(source.Slice(offset + 4, 4 + length));
            if (expectedCrc != actualCrc)
            {
                error = Translator.T("PNG-CRC ungültig");
                return false;
            }

            if (type.SequenceEqual("IHDR"u8))
            {
                if (length != 13)
                {
                    error = Translator.T("Ungültiger IHDR");
                    return false;
                }

                width = (int)BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
                bitDepth = data[8];
                colorType = data[9];
                interlace = data[12];
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                if (compressed is null)
                    compressed = data.ToArray();
                else
                    compressed = [.. compressed, .. data];
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = data.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                transparency = data.ToArray();
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }

            offset += 12 + length;
        }

        if (width <= 0 || height <= 0 || width > 8192 || height > 8192)
        {
            error = Translator.T("Ungültige PNG-Größe");
            return false;
        }

        if (interlace != 0 || bitDepth != 8 || colorType is not (0 or 2 or 4 or 6) || compressed is null)
        {
            error = Translator.T("PNG-Format wird nicht unterstützt (nur 8 Bit, nicht interlaced)");
            return false;
        }

        var channels = colorType switch
        {
            0 => 1,
            2 => 3,
            4 => 2,
            _ => 4,
        };
        if (colorType == 3)
        {
            error = Translator.T("Indizierte PNGs werden nicht unterstützt");
            return false;
        }

        var stride = width * channels;
        byte[] raw;
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            raw = output.ToArray();
        }
        catch (InvalidDataException ex)
        {
            error = Translator.T("PNG-Daten ungültig: ") + ex.Message;
            return false;
        }

        if (raw.Length < (stride + 1) * height)
        {
            error = Translator.T("PNG-Daten unvollständig");
            return false;
        }

        rgba = new byte[width * height * 4];
        var previous = new byte[stride];
        var current = new byte[stride];
        var sourceOffset = 0;
        for (var y = 0; y < height; y++)
        {
            var filter = raw[sourceOffset++];
            Array.Copy(raw, sourceOffset, current, 0, stride);
            sourceOffset += stride;

            ApplyFilter(filter, current, previous, stride, channels);
            for (var x = 0; x < width; x++)
            {
                var src = x * channels;
                var dst = (y * width + x) * 4;
                switch (colorType)
                {
                    case 0:
                        rgba[dst] = current[src];
                        rgba[dst + 1] = current[src];
                        rgba[dst + 2] = current[src];
                        rgba[dst + 3] = transparency is not null && transparency.Length >= 2
                            && current[src] == transparency[1] ? (byte)0 : (byte)0xFF;
                        break;
                    case 2:
                        rgba[dst] = current[src];
                        rgba[dst + 1] = current[src + 1];
                        rgba[dst + 2] = current[src + 2];
                        rgba[dst + 3] = 0xFF;
                        break;
                    case 4:
                        rgba[dst] = current[src];
                        rgba[dst + 1] = current[src];
                        rgba[dst + 2] = current[src];
                        rgba[dst + 3] = current[src + 1];
                        break;
                    case 6:
                        rgba[dst] = current[src];
                        rgba[dst + 1] = current[src + 1];
                        rgba[dst + 2] = current[src + 2];
                        rgba[dst + 3] = current[src + 3];
                        break;
                }
            }

            (previous, current) = (current, previous);
        }

        _ = palette;
        return true;
    }

    private static void ApplyFilter(
        byte filter, byte[] current, byte[] previous, int stride, int channels)
    {
        switch (filter)
        {
            case 0:
                return;
            case 1:
                for (var i = channels; i < stride; i++)
                    current[i] = (byte)(current[i] + current[i - channels]);
                return;
            case 2:
                for (var i = 0; i < stride; i++)
                    current[i] = (byte)(current[i] + previous[i]);
                return;
            case 3:
                for (var i = 0; i < stride; i++)
                {
                    var left = i >= channels ? current[i - channels] : (byte)0;
                    current[i] = (byte)(current[i] + ((left + previous[i]) >> 1));
                }
                return;
            case 4:
                for (var i = 0; i < stride; i++)
                {
                    var left = i >= channels ? current[i - channels] : (byte)0;
                    var up = previous[i];
                    var upLeft = i >= channels ? previous[i - channels] : (byte)0;
                    var p = left + up - upLeft;
                    var pa = Math.Abs(p - left);
                    var pb = Math.Abs(p - up);
                    var pc = Math.Abs(p - upLeft);
                    var predictor = pa <= pb && pa <= pc ? left : pb <= pc ? up : upLeft;
                    current[i] = (byte)(current[i] + predictor);
                }
                return;
            default:
                throw new InvalidDataException(Translator.T("Unbekannter PNG-Filter ") + filter);
        }
    }

    /// <summary>Nearest-neighbour scaling keeps the deriver small and deterministic.</summary>
    private static byte[] Scale(byte[] rgba, int width, int height, int targetWidth, int targetHeight)
    {
        var result = new byte[targetWidth * targetHeight * 4];
        for (var y = 0; y < targetHeight; y++)
        {
            var sourceY = Math.Min(height - 1, y * height / targetHeight);
            for (var x = 0; x < targetWidth; x++)
            {
                var sourceX = Math.Min(width - 1, x * width / targetWidth);
                var source = (sourceY * width + sourceX) * 4;
                var target = (y * targetWidth + x) * 4;
                rgba.AsSpan(source, 4).CopyTo(result.AsSpan(target, 4));
            }
        }

        return result;
    }

    private static byte[] Encode(byte[] rgba, int width, int height)
    {
        var stride = width * 4;
        var raw = new byte[(stride + 1) * height];
        for (var y = 0; y < height; y++)
        {
            raw[y * (stride + 1)] = 0; // filter: none
            Array.Copy(rgba, y * stride, raw, y * (stride + 1) + 1, stride);
        }

        byte[] compressed;
        using (var output = new MemoryStream())
        {
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw);

            compressed = output.ToArray();
        }

        using var png = new MemoryStream();
        png.Write(Signature);
        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), (uint)height);
        header[8] = 8;  // bit depth
        header[9] = 6;  // RGBA
        header[10] = 0; // deflate
        header[11] = 0; // adaptive filtering
        header[12] = 0; // no interlace
        WriteChunk(png, "IHDR"u8, header, header.Length);
        WriteChunk(png, "IDAT"u8, compressed, compressed.Length);
        WriteChunk(png, "IEND"u8, [], 0);
        return png.ToArray();
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, byte[] data, int length)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)length);
        stream.Write(size);
        stream.Write(type);
        stream.Write(data, 0, length);

        Span<byte> crc = stackalloc byte[4];
        var crcData = new byte[4 + length];
        type.CopyTo(crcData);
        Array.Copy(data, 0, crcData, 4, length);
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.Compute(crcData));
        stream.Write(crc);
    }
}
