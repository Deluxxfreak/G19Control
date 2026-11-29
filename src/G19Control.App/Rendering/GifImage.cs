using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace G19Control.App.Rendering;

/// <summary>
/// Decodes an animated GIF into fully composited 32-bit frames.
/// </summary>
/// <remarks>
/// <para>
/// WPF's <see cref="GifBitmapDecoder"/> gives back the individual image descriptors, but it does
/// not apply the GIF disposal rules, frame offsets or the transparent colour index. Drawing those
/// frames directly leaves holes that the renderer shows as black. This decoder therefore walks the
/// GIF block structure itself and composites every frame onto one logical-screen canvas:
/// </para>
/// <list type="bullet">
/// <item><description>transparent pixels keep the previous canvas,</description></item>
/// <item><description>disposal 2 clears the previous frame rectangle to transparent,</description></item>
/// <item><description>disposal 3 restores the canvas from before the previous frame,</description></item>
/// <item><description>interlaced images are put back into their row order.</description></item>
/// </list>
/// <para>
/// The result is a frozen <see cref="BitmapSource"/> per frame, so the UI thread only has to draw
/// an already finished picture. The decoder runs once when a file is first used.
/// </para>
/// </remarks>
internal sealed class GifImage
{
    private readonly BitmapSource[] _frames;
    private readonly int[] _delays;
    private readonly long _total;

    private GifImage(BitmapSource[] frames, int[] delays, long total)
    {
        _frames = frames;
        _delays = delays;
        _total = total;
    }

    /// <summary>Number of composited frames.</summary>
    public int FrameCount => _frames.Length;

    /// <summary>True when the file really contains more than one picture.</summary>
    public bool IsAnimated => _frames.Length > 1;

    /// <summary>The composited frames in file order (for diagnostics and tests).</summary>
    public IReadOnlyList<BitmapSource> Frames => _frames;

    /// <summary>Shortest delay in the file, used to pick an animation refresh rate.</summary>
    public int ShortestDelay => _delays.Length == 0 ? 100 : _delays.Min();

    /// <summary>Loads and composites a GIF. Returns false for unsupported or broken files.</summary>
    public static bool TryLoad(string path, out GifImage? image)
    {
        image = null;

        try
        {
            var data = File.ReadAllBytes(path);

            if (data.Length < 14
                || data[0] != (byte)'G' || data[1] != (byte)'I' || data[2] != (byte)'F')
            {
                return false;
            }

            var width = ReadUInt16(data, 6);
            var height = ReadUInt16(data, 8);

            if (width <= 0 || height <= 0)
                return false;

            var packed = data[10];

            // Logical screen background is deliberately transparent: the widget sits on a page
            // background, and a black GIF background would look like the old artefacts.
            var canvas = new byte[checked(width * height * 4)];
            byte[]? globalTable = null;
            var offset = 13;

            if ((packed & 0x80) != 0)
                globalTable = ReadColorTable(data, offset, 2 << (packed & 0x07), out offset);
            var frames = new List<BitmapSource>();
            var delays = new List<int>();

            var transparentIndex = -1;
            var disposal = 0;
            var delay = 100;

            var previousDisposal = 0;
            var previousRect = (Left: 0, Top: 0, Width: 0, Height: 0);
            byte[]? restoreCanvas = null;

            while (offset < data.Length)
            {
                var block = data[offset++];

                if (block == 0x3B) // trailer
                    break;

                if (block == 0x21) // extension
                {
                    if (offset >= data.Length)
                        break;

                    var kind = data[offset++];

                    if (kind == 0xF9) // graphic control extension
                    {
                        if (offset >= data.Length)
                            break;

                        var size = data[offset++];

                        if (size >= 4 && offset + size <= data.Length)
                        {
                            var flags = data[offset];
                            disposal = (flags >> 2) & 0x07;
                            transparentIndex = (flags & 0x01) != 0 ? data[offset + 3] : -1;
                            delay = Math.Max(2, data[offset + 1] | (data[offset + 2] << 8)) * 10;
                        }

                        offset += size;
                        offset = SkipSubBlocks(data, offset);
                    }
                    else
                    {
                        // Application, comment and plain-text extensions are not needed.
                        offset = SkipSubBlocks(data, offset);
                    }

                    continue;
                }

                if (block != 0x2C) // not an image descriptor: skip one sub-block chain
                {
                    offset = SkipSubBlocks(data, offset);
                    continue;
                }

                if (offset + 9 > data.Length)
                    break;

                var left = ReadUInt16(data, offset);
                var top = ReadUInt16(data, offset + 2);
                var frameWidth = ReadUInt16(data, offset + 4);
                var frameHeight = ReadUInt16(data, offset + 6);
                var imagePacked = data[offset + 8];
                offset += 9;

                byte[]? localTable = null;

                if ((imagePacked & 0x80) != 0)
                {
                    localTable = ReadColorTable(data, offset, 2 << (imagePacked & 0x07), out var localEnd);
                    offset = localEnd;
                }

                if (offset >= data.Length)
                    break;

                var minimumCodeSize = data[offset++];
                var compressed = ReadSubBlocks(data, ref offset, out var compressedLength);

                if (compressedLength == 0 || frameWidth == 0 || frameHeight == 0)
                    continue;

                var indices = DecodeLzw(compressed, minimumCodeSize, frameWidth * frameHeight);
                var table = localTable ?? globalTable;

                if (table is null || indices.Length < frameWidth * frameHeight)
                    continue;

                // Disposal of the previous frame has to happen before this frame is drawn.
                if (previousDisposal == 2)
                    ClearRectangle(canvas, width, height, previousRect.Left, previousRect.Top,
                        previousRect.Width, previousRect.Height);
                else if (previousDisposal == 3 && restoreCanvas is not null)
                    canvas = restoreCanvas;

                var currentRestore = disposal == 3 ? (byte[])canvas.Clone() : null;

                DrawFrame(
                    canvas, width, height, indices, table,
                    left, top, frameWidth, frameHeight,
                    (imagePacked & 0x40) != 0, transparentIndex);

                frames.Add(CreateBitmap(canvas, width, height));
                delays.Add(delay);

                restoreCanvas = currentRestore;
                previousDisposal = disposal;
                previousRect = (left, top, frameWidth, frameHeight);

                // Every image starts with a fresh graphic control extension (or defaults).
                transparentIndex = -1;
                disposal = 0;
                delay = 100;
            }

            if (frames.Count == 0)
                return false;

            var total = delays.Sum(value => (long)value);
            image = new GifImage(frames.ToArray(), delays.ToArray(), Math.Max(1, total));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or OverflowException
                                       or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The composited frame that is visible at the given system timestamp.</summary>
    public ImageSource? FrameAt(long timestamp, long started)
    {
        if (_frames.Length == 0)
            return null;

        if (_frames.Length == 1)
            return _frames[0];

        var elapsed = (long)Stopwatch.GetElapsedTime(started, timestamp).TotalMilliseconds % _total;
        var frame = 0;

        while (frame < _delays.Length - 1 && elapsed >= _delays[frame])
        {
            elapsed -= _delays[frame];
            frame++;
        }

        return _frames[Math.Min(frame, _frames.Length - 1)];
    }

    private static BitmapSource CreateBitmap(byte[] canvas, int width, int height)
    {
        // BitmapSource.Create keeps the managed array; a copy is required because the same canvas
        // is reused for the next frame.
        var pixels = (byte[])canvas.Clone();
        var bitmap = BitmapSource.Create(
            width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);

        bitmap.Freeze();
        return bitmap;
    }

    private static void DrawFrame(
        byte[] canvas, int canvasWidth, int canvasHeight,
        byte[] indices, byte[] palette,
        int left, int top, int frameWidth, int frameHeight,
        bool interlaced, int transparentIndex)
    {
        var rowOrder = interlaced ? InterlacedRows(frameHeight) : null;

        for (var sourceRow = 0; sourceRow < frameHeight; sourceRow++)
        {
            var targetRow = rowOrder is null ? sourceRow : rowOrder[sourceRow];
            var y = top + targetRow;

            if (y < 0 || y >= canvasHeight)
                continue;

            for (var x = 0; x < frameWidth; x++)
            {
                var targetX = left + x;

                if (targetX < 0 || targetX >= canvasWidth)
                    continue;

                var index = indices[sourceRow * frameWidth + x];

                if (index == transparentIndex || index * 3 + 2 >= palette.Length)
                    continue;

                var target = (y * canvasWidth + targetX) * 4;
                var source = index * 3;

                canvas[target] = palette[source + 2];     // B
                canvas[target + 1] = palette[source + 1]; // G
                canvas[target + 2] = palette[source];     // R
                canvas[target + 3] = 255;                 // A
            }
        }
    }

    private static int[] InterlacedRows(int height)
    {
        var rows = new int[height];
        var index = 0;

        foreach (var (start, step) in new[] { (0, 8), (4, 8), (2, 4), (1, 2) })
        {
            for (var y = start; y < height; y += step)
                rows[index++] = y;
        }

        return rows;
    }

    private static void ClearRectangle(
        byte[] canvas, int canvasWidth, int canvasHeight,
        int left, int top, int width, int height)
    {
        var x0 = Math.Max(0, left);
        var y0 = Math.Max(0, top);
        var x1 = Math.Min(canvasWidth, left + width);
        var y1 = Math.Min(canvasHeight, top + height);

        if (x1 <= x0 || y1 <= y0)
            return;

        var rowLength = (x1 - x0) * 4;

        for (var y = y0; y < y1; y++)
            Array.Clear(canvas, (y * canvasWidth + x0) * 4, rowLength);
    }

    private static byte[] DecodeLzw(byte[] data, int minimumCodeSize, int pixelCount)
    {
        var output = new byte[Math.Max(0, pixelCount)];

        if (minimumCodeSize is < 2 or > 11 || output.Length == 0)
            return output;

        var clearCode = 1 << minimumCodeSize;
        var endCode = clearCode + 1;
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var stack = new byte[4096];

        var codeSize = minimumCodeSize + 1;
        var nextCode = endCode + 1;
        var oldCode = -1;
        var firstChar = 0;
        var bitBuffer = 0;
        var bitsInBuffer = 0;
        var input = 0;
        var written = 0;

        while (written < output.Length)
        {
            while (bitsInBuffer < codeSize)
            {
                if (input >= data.Length)
                    return output;

                bitBuffer |= data[input++] << bitsInBuffer;
                bitsInBuffer += 8;
            }

            var code = bitBuffer & ((1 << codeSize) - 1);
            bitBuffer >>= codeSize;
            bitsInBuffer -= codeSize;

            if (code == clearCode)
            {
                codeSize = minimumCodeSize + 1;
                nextCode = endCode + 1;
                oldCode = -1;
                continue;
            }

            if (code == endCode)
                break;

            var inCode = code;
            var stackSize = 0;

            if (code >= nextCode)
            {
                if (oldCode < 0)
                    break;

                // KwKwK: the code refers to the string that is being built right now.
                stack[stackSize++] = (byte)firstChar;
                code = oldCode;
            }

            while (code >= clearCode && stackSize < stack.Length)
            {
                stack[stackSize++] = suffix[code];
                code = prefix[code];
            }

            if (code < 0 || code >= clearCode)
                break;

            firstChar = code;
            stack[stackSize++] = (byte)firstChar;

            while (stackSize > 0 && written < output.Length)
                output[written++] = stack[--stackSize];

            if (oldCode >= 0 && nextCode < prefix.Length)
            {
                prefix[nextCode] = oldCode;
                suffix[nextCode] = (byte)firstChar;
                nextCode++;

                if (nextCode == 1 << codeSize && codeSize < 12)
                    codeSize++;
            }

            oldCode = inCode;
        }

        return output;
    }

    private static byte[] ReadSubBlocks(byte[] data, ref int offset, out int length)
    {
        var start = offset;
        var total = 0;

        while (offset < data.Length)
        {
            var size = data[offset++];

            if (size == 0)
                break;

            offset += size;
            total += size;
        }

        offset = Math.Min(offset, data.Length);
        length = total;

        var blockLength = Math.Min(total, Math.Max(0, offset - start));
        var result = new byte[blockLength];
        var read = 0;
        var cursor = start;

        while (read < blockLength && cursor < data.Length)
        {
            var size = data[cursor++];

            if (size == 0)
                break;

            var available = Math.Min(size, blockLength - read);
            Array.Copy(data, cursor, result, read, available);
            read += available;
            cursor += size;
        }

        return result;
    }

    private static int SkipSubBlocks(byte[] data, int offset)
    {
        while (offset < data.Length)
        {
            var size = data[offset++];

            if (size == 0)
                return offset;

            offset += size;
        }

        return Math.Min(offset, data.Length);
    }

    private static byte[] ReadColorTable(byte[] data, int offset, int entries, out int end)
    {
        var length = Math.Min(entries, (data.Length - offset) / 3);
        var table = new byte[Math.Max(0, length * 3)];

        if (length > 0)
            Array.Copy(data, offset, table, 0, table.Length);

        end = offset + length * 3;
        return table;
    }

    private static int ReadUInt16(byte[] data, int offset) =>
        offset + 1 < data.Length ? data[offset] | (data[offset + 1] << 8) : 0;
}
