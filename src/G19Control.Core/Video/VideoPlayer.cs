using G19Control.Localization;
using System.Runtime.InteropServices;
using G19Control.Core.Capture;

namespace G19Control.Core.Video;

/// <summary>
/// Decodes a video file to LCD-sized BGRA frames with Media Foundation (Windows' own decoder, so
/// no third-party library is needed).
/// </summary>
/// <remarks>
/// <para>
/// The source reader is asked for RGB32, which Windows converts from whatever the file contains
/// (H.264, HEVC, VP9, MPEG-2, ...) through its video processor. Row order and row pitch are taken
/// from <c>MF_MT_DEFAULT_STRIDE</c> (negative = bottom-up, larger than width*4 = padded) and
/// <c>MF_MT_VIDEO_ROTATION</c> is applied, so the picture is always top-down BGRA as the LCD wants.
/// </para>
/// <para>
/// Sound is not played: the LCD shows the picture only. Playback loops by rebuilding the reader
/// at the end of the stream, which is cheaper to get right than seeking with a PROPVARIANT.
/// </para>
/// <para>
/// Everything is declared with raw vtable calls: only the slot numbers matter, and the Media
/// Foundation is not available as a NuGet-free COM interop assembly.
/// </para>
/// </remarks>
public sealed class VideoPlayer : IDisposable
{
    private const uint FirstVideoStream = 0xFFFFFFFC;
    private const uint AllStreams = 0xFFFFFFFE;
    private const uint MediaSource = 0xFFFFFFFF;
    private const uint MfVersion = 0x00020070;
    private const uint SourceReaderfEndOfStream = 0x00000002;
    private const uint SourceReaderfNewStream = 0x00000004;

    private static readonly Guid MfMediaTypeVideo = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid MfVideoFormatRgb32 = new("00000016-0000-0010-8000-00AA00389B71");
    private static readonly Guid MfVideoFormatArgb32 = new("00000015-0000-0010-8000-00AA00389B71");
    private static readonly Guid MfVideoFormatNv12 = new("3231564e-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatYv12 = new("32315659-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatI420 = new("30323449-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatYuy2 = new("32595559-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatUyvy = new("59555956-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatYvyu = new("55595659-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfMtMajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MfMtSubtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MfMtFrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MfMtFrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MfMtInterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid MfMtDefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MfMtVideoRotation = new("c380465d-2271-428a-9b83-ec1c3b6a26b1");
    private static readonly Guid MfReaderEnableAdvancedProcessing =
        new("0f81da2c-b537-4672-a8b2-a681b17307a3");

    private static readonly Guid MfReaderEnableVideoProcessing =
        new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");

    private static readonly object StartupGate = new();
    private static bool _started;

    private readonly DesktopCapture _scaler = new();
    private readonly string _path;

    private IntPtr _reader;
    private int _stream = -1;
    private int _width;
    private int _height;
    private bool _endOfStream;
    private Guid _subtype = MfVideoFormatRgb32;
    private int _defaultStride;
    private int _rotation;
    private long _duration;

    public VideoPlayer(string path)
    {
        _path = path;
    }

    /// <summary>Picture size of the decoded stream.</summary>
    public (int Width, int Height) Size => (_width, _height);

    /// <summary>Frames per second of the file (fallback: 15).</summary>
    public double FrameRate { get; private set; } = 15;

    /// <summary>
    /// Stride the decoder announced for RGB32 frames. Negative means the rows are stored
    /// bottom-up; zero means the attribute was not present (treated as top-down).
    /// </summary>
    public int DefaultStride => _defaultStride;

    /// <summary>Rotation in degrees the file wants applied clockwise (0, 90, 180, 270).</summary>
    public int Rotation => _rotation;

    /// <summary>
    /// Presentation time of the last decoded picture in 100 ns units, as delivered by the source
    /// reader. Playback uses it to keep the real duration and to drop frames deterministically.
    /// </summary>
    public long LastTimestamp { get; private set; }

    /// <summary>File duration as reported by the presentation descriptor; zero if unknown.</summary>
    public TimeSpan Duration => TimeSpan.FromTicks(_duration);

    /// <summary>Diagnostic: HRESULT and PROPVARIANT type of the duration attribute read.</summary>
    public (int HResult, ushort VariantType) DurationRead { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Opens the file and prepares the decoder. Returns false and sets <see cref="LastError"/>.</summary>
    public bool Open()
    {
        EnsureStarted();
        CloseReader();

        var reader = IntPtr.Zero;

        try
        {
            // The video processor is what makes "give me RGB32" work for compressed formats; the
            // plain variant is the older switch that also inserts the colour converter.
            var attributes = IntPtr.Zero;
            var created = MFCreateAttributes(out attributes, 1);

            if (created >= 0 && attributes != IntPtr.Zero)
            {
                var advanced = MfReaderEnableAdvancedProcessing;
                SetUInt32(attributes, in advanced, 1);
            }

            created = MFCreateSourceReaderFromURL(_path, attributes, out reader);

            if (attributes != IntPtr.Zero)
                Marshal.Release(attributes);

            if (created < 0 || reader == IntPtr.Zero)
                throw new VideoException(Translator.TFormat($"Datei nicht lesbar (HRESULT 0x{created:X8})."));

            // Only the picture: the audio stream would just cost decoding time.
            _stream = FindVideoStream(reader);

            if (_stream < 0)
                throw new VideoException(Translator.T("Keine Videospur gefunden."));

            SetStreamSelection(reader, AllStreams, false);
            SetStreamSelection(reader, (uint)_stream, true);

            if (!SelectRgb32(reader, _stream))
                throw new VideoException(
                    Translator.T("Format nicht unterstützt (weder RGB32 noch ein bekanntes Rohformat)."));

            ReadSize(reader, _stream);

            if (_width <= 0 || _height <= 0)
                throw new VideoException(Translator.T("Bildgröße nicht lesbar."));

            _duration = 0;
            MfNative.GetPresentationAttribute(
                reader, MediaSource, MfNative.PresentationDuration, out _duration,
                out var durationResult, out var durationType);
            DurationRead = (durationResult, durationType);

            _reader = reader;
            _endOfStream = false;
            LastTimestamp = 0;
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is VideoException or COMException)
        {
            LastError = ex.Message;
            _reader = IntPtr.Zero;

            if (reader != IntPtr.Zero)
                Marshal.Release(reader);

            return false;
        }
    }

    /// <summary>
    /// Decodes the next picture into an LCD-sized BGRA frame. Returns <c>false</c> at the end of
    /// the stream (call <see cref="Rewind"/> to start over) or when decoding fails.
    /// </summary>
    public bool TryReadFrame(out byte[]? lcd)
    {
        lcd = null;

        if (!TryReadFullFrame(out var bgra, out var width, out var height))
            return false;

        // A stream change or an empty sample produces no picture in this tick, but is not the end.
        if (bgra.Length == 0)
            return true;

        lcd = _scaler.ScaleRegion(bgra, width, height, 0, 0, width, height, out var scaled)
            ? scaled
            : null;

        return lcd is not null;
    }

    /// <summary>
    /// Decodes the next picture at its native size as top-down BGRA after applying stride and
    /// rotation. Used for full-quality video widgets and for diagnostics; an empty frame means
    /// "no picture in this tick", not an error.
    /// </summary>
    public bool TryReadFullFrame(out byte[] bgra, out int width, out int height)
    {
        bgra = [];
        width = _width;
        height = _height;

        if (_reader == IntPtr.Zero && !Open())
            return false;

        var sample = IntPtr.Zero;

        try
        {
            var read = ReadSample(
                _reader, (uint)_stream, out _, out var flags, out var timestamp, out sample);

            if (read < 0)
            {
                LastError = Translator.TFormat($"Lesefehler (HRESULT 0x{read:X8}).");
                return false;
            }

            if ((flags & SourceReaderfEndOfStream) != 0)
            {
                _endOfStream = true;
                return false;
            }

            if ((flags & SourceReaderfNewStream) != 0 || sample == IntPtr.Zero)
                return true; // no picture in this tick, but not the end either

            if (!CopySample(sample, out bgra))
                return false;

            LastTimestamp = timestamp;
            width = _width;
            height = _height;

            if (_rotation is 90 or 180 or 270)
                bgra = Rotate(bgra, width, height, _rotation, out width, out height);

            return true;
        }
        finally
        {
            if (sample != IntPtr.Zero)
                Marshal.Release(sample);
        }
    }

    /// <summary>Starts the file again (used for looping).</summary>
    public bool Rewind() => Open();

    /// <summary>
    /// Jumps to an absolute position. Callers reset their frame pacer afterwards because the next
    /// timestamp no longer continues the previous one.
    /// </summary>
    public bool Seek(TimeSpan position)
    {
        if (_reader == IntPtr.Zero)
            return false;

        var limit = TimeSpan.FromTicks(Math.Max(0, _duration));
        var target = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, limit.Ticks));
        // Samples already queued would otherwise show the old position once after the jump.
        _ = MfNative.Flush(_reader);
        var result = MfNative.SetCurrentPosition(_reader, target);

        if (result < 0)
        {
            LastError = Translator.TFormat($"Sprung fehlgeschlagen (HRESULT 0x{result:X8}).");
            return false;
        }

        LastTimestamp = target.Ticks;
        _endOfStream = false;
        LastError = null;
        return true;
    }

    /// <summary>
    /// Advances to <paramref name="target"/> by reading and discarding raw samples, without
    /// flushing the reader. A held seek key uses this for forward motion: the decoder keeps
    /// producing pictures and the position advances even in files whose seek index is coarse or
    /// stops working after a while. No pixels are copied, so this is much faster than playback.
    /// </summary>
    /// <param name="target">Presentation time to reach.</param>
    /// <param name="onFrame">Called once per discarded sample to feed the caller's seek gate.</param>
    /// <returns>False when the stream ends or the reader fails before the target is reached.</returns>
    public bool SkipTo(TimeSpan target, Action? onFrame = null)
    {
        const int MaxSkippedFrames = 5000;

        for (var skipped = 0; skipped < MaxSkippedFrames && LastTimestamp < target.Ticks; skipped++)
        {
            var sample = IntPtr.Zero;

            try
            {
                var read = ReadSample(
                    _reader, (uint)_stream, out _, out var flags, out var timestamp, out sample);

                if (read < 0)
                {
                    LastError = Translator.TFormat($"Lesefehler beim Suchen (HRESULT 0x{read:X8}).");
                    return false;
                }

                if ((flags & SourceReaderfEndOfStream) != 0)
                {
                    _endOfStream = true;
                    return false;
                }

                if ((flags & SourceReaderfNewStream) != 0 || sample == IntPtr.Zero)
                    continue;

                LastTimestamp = timestamp;
                onFrame?.Invoke();
            }
            finally
            {
                if (sample != IntPtr.Zero)
                    Marshal.Release(sample);
            }
        }

        return LastTimestamp >= target.Ticks || !EndOfStream;
    }

    private bool CopySample(IntPtr sample, out byte[] bgra)
    {
        bgra = [];

        var buffer = IntPtr.Zero;

        try
        {
            var contiguous = ConvertToContiguousBuffer(sample, out buffer);

            if (contiguous < 0 || buffer == IntPtr.Zero)
            {
                LastError = Translator.TFormat($"Sample nicht lesbar (HRESULT 0x{contiguous:X8}, ")
                    + $"Zeiger 0x{sample.ToInt64():X}).";
                return false;
            }

            var locked = LockBuffer(buffer, out var bits, out _, out var currentLength);

            if (locked < 0 || bits == IntPtr.Zero)
            {
                LastError = Translator.TFormat($"Puffer nicht gesperrt (HRESULT 0x{locked:X8}).");
                return false;
            }

            try
            {
                // One copy into managed memory: converting straight out of the COM buffer would
                // mean one Marshal call per pixel.
                var raw = new byte[Math.Max(0, currentLength)];
                Marshal.Copy(bits, raw, 0, raw.Length);

                return TryConvert(raw, out bgra);
            }
            finally
            {
                UnlockBuffer(buffer);
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.Release(buffer);
        }
    }

    /// <summary>
    /// Turns whatever the decoder produced into top-down BGRA. Planar and packed YUV formats are
    /// converted here (BT.601 for SD, BT.709 for HD) so the player also works with files where
    /// Media Foundation refuses the RGB32 request.
    /// </summary>
    private bool TryConvert(byte[] raw, out byte[] bgra)
    {
        var width = _width;
        var height = _height;
        var needed = width * height * 4;
        bgra = new byte[needed];

        if (_subtype == MfVideoFormatRgb32 || _subtype == MfVideoFormatArgb32)
        {
            // RGB32 is not necessarily tightly packed and not necessarily top-down. Media
            // Foundation announces both through MF_MT_DEFAULT_STRIDE: a negative value means the
            // rows are stored bottom-up, the absolute value is the row pitch (which is wider than
            // width*4 when the decoder aligns rows). Ignoring the sign was the reason videos were
            // shown upside down; ignoring a pad would skew every row.
            var stride = Math.Abs(_defaultStride) >= width * 4 ? Math.Abs(_defaultStride) : width * 4;
            var bottomUp = _defaultStride < 0;
            var rowBytes = width * 4;

            if (raw.Length < stride * height)
                return Fail(Translator.T("Frame ist kleiner als erwartet."));

            for (var y = 0; y < height; y++)
            {
                var sourceRow = bottomUp ? height - 1 - y : y;
                Buffer.BlockCopy(raw, sourceRow * stride, bgra, y * rowBytes, rowBytes);
            }

            for (var i = 3; i < bgra.Length; i += 4)
                bgra[i] = 255;

            return true;
        }

        var lumaSize = width * height;

        if (_subtype == MfVideoFormatNv12)
        {
            if (raw.Length < lumaSize + lumaSize / 2)
                return Fail(Translator.T("Frame ist kleiner als erwartet (NV12)."));

            for (var y = 0; y < height; y++)
            {
                var lumaRow = y * width;
                var chromaRow = lumaSize + (y / 2) * width;

                for (var x = 0; x < width; x += 2)
                {
                    var uv = chromaRow + (x & ~1);
                    var u = raw[uv];
                    var v = raw[uv + 1];

                    Write(raw[lumaRow + x], u, v, bgra, (lumaRow + x) * 4);
                    Write(raw[lumaRow + x + 1], u, v, bgra, (lumaRow + x + 1) * 4);
                }
            }

            return true;
        }

        if (_subtype == MfVideoFormatYv12 || _subtype == MfVideoFormatI420)
        {
            if (raw.Length < lumaSize + lumaSize / 2)
                return Fail(Translator.T("Frame ist kleiner als erwartet (YV12/I420)."));

            var halfWidth = width / 2;
            var halfHeight = height / 2;
            var chromaSize = halfWidth * halfHeight;

            // YV12 stores V before U, I420 stores U before V.
            var uPlane = _subtype == MfVideoFormatI420 ? lumaSize : lumaSize + chromaSize;
            var vPlane = _subtype == MfVideoFormatI420 ? lumaSize + chromaSize : lumaSize;

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var chroma = (y / 2) * halfWidth + x / 2;

                    Write(raw[y * width + x], raw[uPlane + chroma], raw[vPlane + chroma],
                        bgra, (y * width + x) * 4);
                }
            }

            return true;
        }

        if (_subtype == MfVideoFormatYuy2 || _subtype == MfVideoFormatUyvy
            || _subtype == MfVideoFormatYvyu)
        {
            if (raw.Length < width * height * 2)
                return Fail(Translator.T("Frame ist kleiner als erwartet (YUY2)."));

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x += 2)
                {
                    var at = (y * width + x) * 2;
                    int y0, y1, u, v;

                    switch (_subtype)
                    {
                        case var s when s == MfVideoFormatYuy2:
                            y0 = raw[at]; u = raw[at + 1]; y1 = raw[at + 2]; v = raw[at + 3];
                            break;
                        case var s when s == MfVideoFormatYvyu:
                            y0 = raw[at]; v = raw[at + 1]; y1 = raw[at + 2]; u = raw[at + 3];
                            break;
                        default: // UYVY
                            u = raw[at]; y0 = raw[at + 1]; v = raw[at + 2]; y1 = raw[at + 3];
                            break;
                    }

                    Write((byte)y0, (byte)u, (byte)v, bgra, (y * width + x) * 4);
                    Write((byte)y1, (byte)u, (byte)v, bgra, (y * width + x + 1) * 4);
                }
            }

            return true;
        }

        return Fail(Translator.TFormat($"Bildformat nicht unterstützt ({_subtype})."));
    }

    /// <summary>Rotates a top-down BGRA frame clockwise by 90, 180 or 270 degrees.</summary>
    private static unsafe byte[] Rotate(
        byte[] source, int width, int height, int degrees, out int outWidth, out int outHeight)
    {
        var swap = degrees is 90 or 270;
        outWidth = swap ? height : width;
        outHeight = swap ? width : height;

        var target = new byte[outWidth * outHeight * 4];

        fixed (byte* input = source)
        fixed (byte* output = target)
        {
            var sourcePixels = (uint*)input;
            var targetPixels = (uint*)output;

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    int dx, dy;

                    switch (degrees)
                    {
                        case 90:
                            dx = height - 1 - y;
                            dy = x;
                            break;
                        case 270:
                            dx = y;
                            dy = width - 1 - x;
                            break;
                        default: // 180
                            dx = width - 1 - x;
                            dy = height - 1 - y;
                            break;
                    }

                    targetPixels[dy * outWidth + dx] = sourcePixels[y * width + x];
                }
            }
        }

        return target;
    }

    /// <summary>YUV to BGRA for one pixel, limited range, BT.601 for SD and BT.709 above.</summary>
    private void Write(byte luma, byte u8, byte v8, byte[] bgra, int at)
    {
        var y = (luma - 16) * 1.164f;
        var u = u8 - 128;
        var v = v8 - 128;

        float r, g, b;

        if (_height >= 720)
        {
            r = y + 1.7927f * v;
            g = y - 0.2132f * u - 0.5329f * v;
            b = y + 2.1124f * u;
        }
        else
        {
            r = y + 1.5960f * v;
            g = y - 0.3918f * u - 0.8130f * v;
            b = y + 2.0172f * u;
        }

        bgra[at] = Clamp(b);
        bgra[at + 1] = Clamp(g);
        bgra[at + 2] = Clamp(r);
        bgra[at + 3] = 255;
    }

    private static byte Clamp(float value) =>
        value <= 0 ? (byte)0 : value >= 255 ? (byte)255 : (byte)(value + 0.5f);

    private bool Fail(string message)
    {
        LastError = message;
        return false;
    }

    private bool SelectRgb32(IntPtr reader, int stream)
    {
        var mediaType = IntPtr.Zero;

        try
        {
            if (MFCreateMediaType(out mediaType) < 0 || mediaType == IntPtr.Zero)
                return false;

            var major = MfMtMajorType;
            var subtype = MfMtSubtype;

            var majorResult = SetGuid(mediaType, in major, in MfMediaTypeVideo);
            var subtypeResult = SetGuid(mediaType, in subtype, in MfVideoFormatRgb32);

            if (majorResult < 0 || subtypeResult < 0)
                return false;

            // A decoder wants to know the picture size it should produce; without it the type
            // is incomplete and refused with MF_E_INVALIDMEDIATYPE.
            if (ReadNativeFrameSize(reader, stream, out var packed))
            {
                var size = MfMtFrameSize;
                SetUInt64(mediaType, in size, packed);

                var interlace = MfMtInterlaceMode;
                SetUInt32(mediaType, in interlace, 2); // progressive
            }

            // Slot 7 = SetCurrentMediaType(streamIndex, reserved, mediaType).
            var set = SetCurrentMediaType(reader, (uint)stream, mediaType);

            if (set >= 0)
            {
                _subtype = MfVideoFormatRgb32;
                return true;
            }

            // Not every file has a video processor in the chain (old codecs, some HEVC
            // configurations). Then the decoder's own output format is taken and converted by
            // hand - that always works because it is exactly what the decoder wants to produce.
            return SelectNative(reader, stream);
        }
        finally
        {
            if (mediaType != IntPtr.Zero)
                Marshal.Release(mediaType);
        }
    }

    private bool SelectNative(IntPtr reader, int stream)
    {
        if (GetNativeMediaType(reader, (uint)stream, out var native) < 0 || native == IntPtr.Zero)
            return false;

        try
        {
            // The frame size belongs in there even when copying the native type, otherwise the
            // reader sometimes rejects it for streams with a clean aperture.
            if (ReadNativeFrameSize(reader, stream, out var packed))
            {
                var size = MfMtFrameSize;
                SetUInt64(native, in size, packed);
            }

            var set = SetCurrentMediaType(reader, (uint)stream, native);

            if (set < 0)
                return false;

            var subtype = MfMtSubtype;
            _subtype = GetGuid(native, in subtype, out var value) >= 0 ? value : Guid.Empty;

            return true;
        }
        finally
        {
            Marshal.Release(native);
        }
    }

    private static bool ReadNativeFrameSize(IntPtr reader, int stream, out ulong packed)
    {
        packed = 0;

        if (GetNativeMediaType(reader, (uint)stream, out var native) < 0 || native == IntPtr.Zero)
            return false;

        try
        {
            var size = MfMtFrameSize;
            return GetUInt64(native, in size, out packed) >= 0 && packed != 0;
        }
        finally
        {
            Marshal.Release(native);
        }
    }

    /// <summary>Index of the first video stream, or -1.</summary>
    private static int FindVideoStream(IntPtr reader)
    {
        for (var index = 0; index < 32; index++)
        {
            if (GetNativeMediaType(reader, (uint)index, out var mediaType) < 0
                || mediaType == IntPtr.Zero)
                return -1;

            try
            {
                var major = MfMtMajorType;

                if (GetGuid(mediaType, in major, out var value) >= 0 && value == MfMediaTypeVideo)
                    return index;
            }
            finally
            {
                Marshal.Release(mediaType);
            }
        }

        return -1;
    }

    private void ReadSize(IntPtr reader, int stream)
    {
        _defaultStride = 0;
        _rotation = 0;

        if (GetCurrentMediaType(reader, (uint)stream, out var mediaType) < 0
            || mediaType == IntPtr.Zero)
            return;

        try
        {
            var frameSize = MfMtFrameSize;

            if (GetUInt64(mediaType, in frameSize, out var packed) >= 0)
            {
                _width = (int)(packed >> 32);
                _height = (int)(packed & 0xFFFFFFFF);
            }

            var frameRate = MfMtFrameRate;

            if (GetUInt64(mediaType, in frameRate, out var rate) >= 0)
            {
                var numerator = rate >> 32;
                var denominator = rate & 0xFFFFFFFF;

                if (numerator > 0 && denominator > 0)
                    FrameRate = Math.Clamp(numerator / (double)denominator, 1, 60);
            }

            var strideKey = MfMtDefaultStride;

            if (GetUInt32(mediaType, in strideKey, out var stride) >= 0)
                _defaultStride = unchecked((int)stride);

            var rotationKey = MfMtVideoRotation;

            if (GetUInt32(mediaType, in rotationKey, out var rotation) >= 0)
            {
                _rotation = (int)(rotation % 360);
                if (_rotation is not (0 or 90 or 180 or 270))
                    _rotation = 0;
            }
        }
        finally
        {
            Marshal.Release(mediaType);
        }
    }

    public bool EndOfStream => _endOfStream;

    private void CloseReader()
    {
        if (_reader == IntPtr.Zero)
            return;

        Marshal.Release(_reader);
        _reader = IntPtr.Zero;
    }

    public void Dispose()
    {
        CloseReader();
        _scaler.Dispose();
    }

    private static void EnsureStarted()
    {
        lock (StartupGate)
        {
            if (_started)
                return;

            var result = MFStartup(MfVersion, 0);

            if (result < 0)
                throw new VideoException(Translator.TFormat($"Media Foundation nicht verfügbar (HRESULT 0x{result:X8})."));

            _started = true;
        }
    }

    // ---- Raw vtable calls ------------------------------------------------------------------
    // Media Foundation has no official COM interop assembly, so the few methods needed are
    // called through their vtable slots. IUnknown: 0-2, then the interface's own methods.

    private static unsafe IntPtr Vtbl(IntPtr instance, int slot) =>
        Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);

    private static unsafe int SetStreamSelection(IntPtr reader, uint stream, bool selected)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)Vtbl(reader, 4);
        return fn(reader, stream, selected ? 1 : 0);
    }

    private static unsafe int GetCurrentMediaType(IntPtr reader, uint stream, out IntPtr mediaType)
    {
        mediaType = IntPtr.Zero;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vtbl(reader, 6);
        fixed (IntPtr* output = &mediaType)
            return fn(reader, stream, output);
    }

    private static unsafe int GetNativeMediaType(IntPtr reader, uint stream, out IntPtr mediaType)
    {
        mediaType = IntPtr.Zero;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, int>)Vtbl(reader, 5);
        fixed (IntPtr* output = &mediaType)
            return fn(reader, stream, 0, output);
    }

    private static unsafe int ReadSample(
        IntPtr reader, uint stream, out uint actualStream, out uint flags, out long timestamp,
        out IntPtr sample)
    {
        actualStream = flags = 0;
        timestamp = 0;
        sample = IntPtr.Zero;

        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)
            Vtbl(reader, 9);

        fixed (uint* actual = &actualStream)
        fixed (uint* streamFlags = &flags)
        fixed (long* time = &timestamp)
        fixed (IntPtr* samplePointer = &sample)
            return fn(reader, stream, 0, actual, streamFlags, time, samplePointer);
    }

    private static unsafe int SetGuid(IntPtr attributes, in Guid key, in Guid value)
    {
        fixed (Guid* keyPointer = &key)
        fixed (Guid* valuePointer = &value)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vtbl(attributes, 24);
            return fn(attributes, keyPointer, valuePointer);
        }
    }

    /// <summary>Slot 22 of IMFAttributes: SetUINT64.</summary>
    private static unsafe int SetUInt64(IntPtr attributes, in Guid key, ulong value)
    {
        fixed (Guid* keyPointer = &key)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Vtbl(attributes, 22);
            return fn(attributes, keyPointer, value);
        }
    }

    private static unsafe int GetUInt64(IntPtr attributes, in Guid key, out ulong value)
    {
        value = 0;
        fixed (Guid* keyPointer = &key)
        fixed (ulong* output = &value)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong*, int>)Vtbl(attributes, 8);
            return fn(attributes, keyPointer, output);
        }
    }

    /// <summary>Slot 7 of IMFAttributes: GetUINT32.</summary>
    private static unsafe int GetUInt32(IntPtr attributes, in Guid key, out uint value)
    {
        value = 0;
        fixed (Guid* keyPointer = &key)
        fixed (uint* output = &value)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)Vtbl(attributes, 7);
            return fn(attributes, keyPointer, output);
        }
    }

    private static unsafe int GetGuid(IntPtr attributes, in Guid key, out Guid value)
    {
        value = Guid.Empty;

        fixed (Guid* keyPointer = &key)
        fixed (Guid* output = &value)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vtbl(attributes, 10);
            return fn(attributes, keyPointer, output);
        }
    }

    private static unsafe int SetUInt32(IntPtr attributes, in Guid key, uint value)
    {
        fixed (Guid* keyPointer = &key)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Vtbl(attributes, 21);
            return fn(attributes, keyPointer, value);
        }
    }

    /// <summary>
    /// Slot 41 = IMFSample.ConvertToContiguousBuffer. IMFSample derives from IMFAttributes, so
    /// its own methods only start after the 30 attribute methods (slot 33) - a common trap.
    /// </summary>
    private static unsafe int ConvertToContiguousBuffer(IntPtr sample, out IntPtr buffer)
    {
        buffer = IntPtr.Zero;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vtbl(sample, 41);
        fixed (IntPtr* output = &buffer)
            return fn(sample, output);
    }

    private static unsafe int LockBuffer(
        IntPtr buffer, out IntPtr bits, out int maxLength, out int currentLength)
    {
        bits = IntPtr.Zero;
        maxLength = currentLength = 0;

        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int*, int*, int>)Vtbl(buffer, 3);

        fixed (IntPtr* pointer = &bits)
        fixed (int* max = &maxLength)
        fixed (int* current = &currentLength)
            return fn(buffer, pointer, max, current);
    }

    private static unsafe void UnlockBuffer(IntPtr buffer)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(buffer, 4);
        fn(buffer);
    }

    /// <summary>Slot 7 of the source reader: SetCurrentMediaType(stream, reserved, mediaType).</summary>
    private static unsafe int SetCurrentMediaType(IntPtr reader, uint stream, IntPtr mediaType)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Vtbl(reader, 7);
        return fn(reader, stream, IntPtr.Zero, mediaType);
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IntPtr mediaType);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MFCreateSourceReaderFromURL(
        string url, IntPtr attributes, out IntPtr reader);

    public sealed class VideoException(string message) : Exception(message);
}
