using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Video;

/// <summary>
/// Plays the audio of one video on the Windows host: Media Foundation decodes to 16-bit PCM and
/// <c>waveOut</c> renders it through the default device. There is no WASAPI or NuGet dependency.
/// Volume is applied to the samples, so it is per instance and never changes the system volume.
/// Zero volume is a real mute (silence is still written to keep the audio clock running).
/// </summary>
/// <remarks>
/// Exactly one instance belongs to the active LCD control target. The owner disposes it before
/// creating another one, which prevents orphaned or doubled playback. The video reader stays the
/// clock master; a small lip-sync offset is accepted by design.
/// </remarks>
public sealed class HostAudioOutput : IDisposable
{
    private const int BufferMilliseconds = 100;
    private const int BufferCount = 4;
    private static readonly IntPtr WaveMapper = new(-1);
    private const uint CallbackEvent = 0x00050000;
    private const uint WhdrPrepared = 0x00000002;
    private const uint WhdrDone = 0x00000001;
    private const ushort WaveFormatPcm = 1;

    private sealed class AudioBuffer : IDisposable
    {
        private readonly GCHandle _dataHandle;

        public AudioBuffer(int length)
        {
            Data = new byte[length];
            _dataHandle = GCHandle.Alloc(Data, GCHandleType.Pinned);
            Header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
            var header = new WaveHeader
            {
                lpData = Marshal.UnsafeAddrOfPinnedArrayElement(Data, 0),
                dwBufferLength = (uint)length,
            };
            Marshal.StructureToPtr(header, Header, false);
        }

        public byte[] Data { get; }

        public IntPtr Header { get; }

        public bool Prepared { get; set; }

        public bool InFlight { get; set; }

        public void MarkFree()
        {
            Prepared = false;
            InFlight = false;
        }

        public void Dispose()
        {
            if (Header != IntPtr.Zero)
                Marshal.FreeHGlobal(Header);

            if (_dataHandle.IsAllocated)
                _dataHandle.Free();
        }
    }

    private readonly string _path;
    private readonly bool _loop;
    private readonly ManualResetEvent _bufferDone = new(false);
    private readonly AudioBuffer[] _buffers;
    private readonly object _gate = new();

    private AudioSourceReader? _reader;
    private IntPtr _waveOut;
    private Thread? _thread;
    private volatile bool _running;
    private volatile bool _paused;
    private int _volume;

    public HostAudioOutput(string path, int volume, bool loop = true)
    {
        _path = path;
        _loop = loop;
        _volume = Math.Clamp(volume, 0, 100);
        _buffers = new AudioBuffer[BufferCount];
    }

    /// <summary>
    /// Size of the Win32 WAVEHDR used for the wave device. A wrong (oversized) structure can be
    /// rejected by the driver; exposed so the headless test can pin the exact layout.
    /// </summary>
    public static int WaveHeaderSize => Marshal.SizeOf<WaveHeader>();

    /// <summary>Whether the audio thread and device are alive.</summary>
    public bool IsRunning => _running;

    public string? LastError { get; private set; }

    /// <summary>
    /// Read-only diagnostic of the streams Media Foundation exposes for a file and of the audio
    /// selection result. Never opens a wave device and never touches the LCD.
    /// </summary>
    public static IReadOnlyList<string> Diagnose(string path)
    {
        var lines = new List<string>();
        var reader = IntPtr.Zero;

        try
        {
            MfNative.EnsureStarted();
            var created = MfNative.MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader);
            lines.Add($"SourceReader: HRESULT 0x{created:X8}, Handle {reader != IntPtr.Zero}");
            if (created < 0 || reader == IntPtr.Zero)
                return lines;

            for (uint i = 0; i < 8; i++)
            {
                var hr = MfNative.GetNativeMediaType(reader, i, out var type);
                if (hr < 0 || type == IntPtr.Zero)
                {
                    lines.Add($"Stream {i}: HRESULT 0x{hr:X8}");
                    continue;
                }

                try
                {
                    MfNative.GetGuid(type, MfNative.MajorType, out var major);
                    MfNative.GetGuid(type, MfNative.Subtype, out var subtype);
                    var channels = MfNative.GetUInt32(type, MfNative.AudioChannels, out var c) >= 0
                        ? c : 0;
                    var rate = MfNative.GetUInt32(type, MfNative.AudioSampleRate, out var r) >= 0
                        ? r : 0;
                    var kind = major == MfNative.AudioType ? "Audio" : major.ToString();
                    lines.Add(Translator.TFormat($"Stream {i}: {kind}, Subtyp {subtype}, {channels} Kanäle/{rate} Hz"));
                }
                finally
                {
                    Marshal.Release(type);
                }
            }

            var allOff = MfNative.SetStreamSelection(reader, MfNative.AllStreams, false);
            var firstOn = MfNative.SetStreamSelection(reader, MfNative.FirstAudioStream, true);
            lines.Add(Translator.TFormat($"Auswahl alle=aus: 0x{allOff:X8}; FIRST_AUDIO=an: 0x{firstOn:X8}"));

            var hrNative = MfNative.GetNativeMediaType(
                reader, MfNative.FirstAudioStream, out var nativeType);
            lines.Add($"FIRST_AUDIO Medientyp: 0x{hrNative:X8}");
            if (hrNative >= 0 && nativeType != IntPtr.Zero)
                Marshal.Release(nativeType);
        }
        catch (Exception ex)
        {
            lines.Add("Ausnahme: " + ex.Message);
        }
        finally
        {
            if (reader != IntPtr.Zero)
                Marshal.Release(reader);
        }

        return lines;
    }

    /// <summary>Opens only the decoder (never a wave device) to verify the PCM output path.</summary>
    public static string CheckDecoder(string path)
    {
        using var reader = new AudioSourceReader(path);
        return reader.Open()
            ? Translator.TFormat($"PCM-Decoder OK: {reader.Channels} Kanäle, {reader.SampleRate} Hz, ")
                + $"{reader.BitsPerSample} Bit"
            : "PCM-Decoder: " + (reader.LastError ?? Translator.T("unbekannt"));
    }

    /// <summary>
    /// End-to-end read-only diagnostic: decodes real samples and walks one buffer through the
    /// wave device without touching the LCD. Reports each HRESULT so a silent output can be
    /// traced to the decoder, the device open, or a buffer step.
    /// </summary>
    public static IReadOnlyList<string> DiagnosePlayback(string path)
    {
        var lines = new List<string>();

        using (var probe = new AudioSourceReader(path))
        {
            if (!probe.Open())
            {
                lines.Add("Decoder: " + (probe.LastError ?? Translator.T("unbekannt")));
                return lines;
            }

            lines.Add(Translator.TFormat($"Decoder: {probe.Channels} Kanäle, {probe.SampleRate} Hz, ")
                + $"{probe.BitsPerSample} Bit, BlockAlign {probe.BlockAlign}");

            var total = 0;
            for (var i = 0; i < 5; i++)
            {
                if (!probe.TryRead(out var pcm, out var timestamp))
                {
                    lines.Add(Translator.TFormat($"Sample {i}: Lesefehler {(probe.LastError ?? "Ende")}"));
                    break;
                }

                total += pcm.Length;
                lines.Add($"Sample {i}: {pcm.Length} Bytes, Zeit {timestamp}");
            }

            lines.Add(Translator.TFormat($"Gelesen: {total} PCM-Bytes"));
            if (total == 0)
                return lines;
        }

        var format = new WaveFormatEx
        {
            wFormatTag = WaveFormatPcm,
            nChannels = 2,
            nSamplesPerSec = 48000,
            nBlockAlign = 4,
            wBitsPerSample = 16,
        };
        format.nAvgBytesPerSec = format.nSamplesPerSec * format.nBlockAlign;

        using var done = new ManualResetEvent(false);
        var opened = waveOutOpen(
            out var wave, WaveMapper, ref format,
            done.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);
        lines.Add($"waveOutOpen: 0x{opened:X8}, Handle {wave != IntPtr.Zero}");
        if (opened != 0 || wave == IntPtr.Zero)
            return lines;

        var data = new byte[4800];
        var dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
        var header = IntPtr.Zero;
        try
        {
            header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
            var info = new WaveHeader
            {
                lpData = Marshal.UnsafeAddrOfPinnedArrayElement(data, 0),
                dwBufferLength = (uint)data.Length,
            };
            Marshal.StructureToPtr(info, header, false);

            lines.Add(Translator.TFormat($"WAVEHDR-Größe: {Marshal.SizeOf<WaveHeader>()} Bytes"));
            var prepared = waveOutPrepareHeader(wave, header, (uint)Marshal.SizeOf<WaveHeader>());
            if (prepared != 0)
            {
                lines.Add($"waveOutPrepareHeader: 0x{prepared:X8}");
                return lines;
            }

            // Same order as the fixed Write(): re-read after prepare and keep WHDR_PREPARED.
            var afterPrepare = Marshal.PtrToStructure<WaveHeader>(header);
            lines.Add($"waveOutPrepareHeader: 0x{prepared:X8}, dwFlags 0x{afterPrepare.dwFlags:X8}");
            Marshal.StructureToPtr(afterPrepare, header, false);

            var written = waveOutWrite(wave, header, (uint)Marshal.SizeOf<WaveHeader>());
            lines.Add($"waveOutWrite: 0x{written:X8} "
                + $"({(written == 0 ? "Ausgabe bereit" : "FEHLER: kein hörbarer Output")})");

            if (written == 0)
            {
                var signalled = done.WaitOne(TimeSpan.FromSeconds(2));
                var afterWrite = Marshal.PtrToStructure<WaveHeader>(header);
                lines.Add(Translator.TFormat($"Puffer fertig: {signalled}, dwFlags 0x{afterWrite.dwFlags:X8} ")
                    + $"(0x00000001 = WHDR_DONE)");
            }
        }
        finally
        {
            if (header != IntPtr.Zero)
            {
                waveOutUnprepareHeader(wave, header, (uint)Marshal.SizeOf<WaveHeader>());
                Marshal.FreeHGlobal(header);
            }
            dataHandle.Free();
            waveOutClose(wave);
        }

        return lines;
    }

    /// <summary>Opens the decoder and the default wave device and starts rendering.</summary>
    public bool Start()
    {
        if (_running)
            return true;

        try
        {
            _reader = new AudioSourceReader(_path);
            if (!_reader.Open())
            {
                LastError = _reader.LastError ?? Translator.T("Audiospur nicht verfügbar.");
                _reader.Dispose();
                _reader = null;
                return false;
            }

            var format = new WaveFormatEx
            {
                wFormatTag = WaveFormatPcm,
                nChannels = (ushort)_reader.Channels,
                nSamplesPerSec = (uint)_reader.SampleRate,
                nBlockAlign = (ushort)_reader.BlockAlign,
                wBitsPerSample = (ushort)_reader.BitsPerSample,
            };
            format.nAvgBytesPerSec = (uint)(format.nSamplesPerSec * format.nBlockAlign);

            var opened = waveOutOpen(
                out _waveOut, WaveMapper, ref format,
                _bufferDone.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);

            if (opened != 0 || _waveOut == IntPtr.Zero)
                throw new VideoPlayer.VideoException(Translator.TFormat($"Audioausgabe nicht verfügbar (MMSYSERR {opened})."));

            var length = Math.Max(
                _reader.BlockAlign * 2,
                _reader.SampleRate * _reader.BlockAlign * BufferMilliseconds / 1000);
            length -= length % _reader.BlockAlign;

            for (var i = 0; i < _buffers.Length; i++)
                _buffers[i] = new AudioBuffer(length);

            _paused = false;
            _running = true;
            _thread = new Thread(Pump) { IsBackground = true, Name = "g19-audio" };
            _thread.Start();
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is VideoPlayer.VideoException or COMException)
        {
            LastError = ex.Message;
            CleanupDevice();
            return false;
        }
    }

    /// <summary>Pauses rendering without giving up the device or the decoder.</summary>
    public void Pause()
    {
        if (!_running || _paused)
            return;

        _paused = true;
        waveOutPause(_waveOut);
    }

    public void Resume()
    {
        if (!_running || !_paused)
            return;

        _paused = false;
        waveOutRestart(_waveOut);
    }

    /// <summary>
    /// Jumps to a position. Queued buffers are dropped so no samples from the old position are
    /// heard afterwards.
    /// </summary>
    public void Seek(TimeSpan position)
    {
        if (!_running || _reader is null)
            return;

        lock (_gate)
        {
            _reader.Seek(position);
            waveOutReset(_waveOut);
        }
    }

    /// <summary>Updates the per-widget volume; the next buffer already uses the new value.</summary>
    public void SetVolume(int volume) => Volatile.Write(ref _volume, Math.Clamp(volume, 0, 100));

    private void Pump()
    {
        try
        {
            while (_running)
            {
                if (_paused)
                {
                    Thread.Sleep(20);
                    continue;
                }

                ReclaimBuffers();

                var buffer = _buffers.FirstOrDefault(b => b is not null && !b.InFlight);
                if (buffer is null || _reader is null)
                {
                    _bufferDone.Reset();
                    _bufferDone.WaitOne(50);
                    continue;
                }

                if (!_reader.TryRead(out var pcm, out _))
                {
                    if (_reader.EndOfStream && _loop)
                    {
                        lock (_gate)
                            _reader.Seek(TimeSpan.Zero);
                        continue;
                    }

                    Thread.Sleep(10);
                    continue;
                }

                var length = pcm.Length - pcm.Length % _reader.BlockAlign;
                if (length == 0)
                {
                    Thread.Sleep(5);
                    continue;
                }

                ApplyVolume(pcm, length);
                Array.Copy(pcm, buffer.Data, length);
                Write(buffer, length);
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    private void ReclaimBuffers()
    {
        foreach (var buffer in _buffers)
        {
            if (buffer is null || !buffer.InFlight)
                continue;

            var header = Marshal.PtrToStructure<WaveHeader>(buffer.Header);
            if ((header.dwFlags & WhdrDone) == 0)
                continue;

            if (buffer.Prepared)
            {
                waveOutUnprepareHeader(_waveOut, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
                buffer.Prepared = false;
            }

            buffer.InFlight = false;
        }
    }

    private void Write(AudioBuffer buffer, int length)
    {
        // Prepare first: waveOutPrepareHeader sets WHDR_PREPARED in the driver's header. Reading the
        // header before that call and writing it back afterwards clears the flag again, and
        // waveOutWrite then fails with WAVERR_UNPREPARED - the decoder runs but nothing is audible.
        if (!buffer.Prepared)
        {
            var prepared = waveOutPrepareHeader(
                _waveOut, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
            if (prepared != 0)
            {
                LastError = Translator.TFormat($"Audio-Puffer konnte nicht vorbereitet werden (MMSYSERR {prepared}).");
                buffer.InFlight = false;
                return;
            }

            buffer.Prepared = true;
        }

        // Re-read after prepare so the driver-owned WHDR_PREPARED bit survives. On reuse the
        // reclaim path has unprepared the buffer, so this is a fresh header each time.
        var header = Marshal.PtrToStructure<WaveHeader>(buffer.Header);
        header.dwBufferLength = (uint)length;
        Marshal.StructureToPtr(header, buffer.Header, false);

        var written = waveOutWrite(_waveOut, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
        if (written == 0)
        {
            buffer.InFlight = true;
            return;
        }

        LastError = Translator.TFormat($"Audio-Puffer fehlgeschlagen (MMSYSERR {written}).");
        buffer.InFlight = false;
    }

    private void ApplyVolume(byte[] samples, int length)
    {
        var volume = Volatile.Read(ref _volume);

        if (volume >= 100 || BitsPerSampleIsNot16())
            return;

        for (var i = 0; i + 1 < length; i += 2)
        {
            var sample = samples[i] | (samples[i + 1] << 8);
            if (sample >= 0x8000)
                sample -= 0x10000;

            sample = sample * volume / 100;
            samples[i] = (byte)(sample & 0xFF);
            samples[i + 1] = (byte)((sample >> 8) & 0xFF);
        }
    }

    private bool BitsPerSampleIsNot16() => _reader?.BitsPerSample != 16;

    private void CleanupDevice()
    {
        if (_waveOut != IntPtr.Zero)
        {
            waveOutReset(_waveOut);

            foreach (var buffer in _buffers)
            {
                if (buffer is null || !buffer.Prepared)
                    continue;

                waveOutUnprepareHeader(_waveOut, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
                buffer.MarkFree();
            }

            waveOutClose(_waveOut);
            _waveOut = IntPtr.Zero;
        }

        foreach (var buffer in _buffers)
        {
            buffer?.Dispose();
        }

        Array.Clear(_buffers);

        _reader?.Dispose();
        _reader = null;
    }

    public void Dispose()
    {
        _running = false;
        _bufferDone.Set();

        if (_thread is not null && Thread.CurrentThread != _thread)
        {
            if (!_thread.Join(TimeSpan.FromSeconds(2)))
                LastError ??= Translator.T("Audio-Thread konnte nicht beendet werden.");
            _thread = null;
        }

        lock (_gate)
            CleanupDevice();

        _bufferDone.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        // Exactly the Win32 WAVEHDR (48 bytes on x64). Extra trailing fields make Marshal.SizeOf
        // larger than the structure Windows expects and can be rejected by audio drivers.
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutOpen(
        out IntPtr hwo, IntPtr device, ref WaveFormatEx format,
        IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutClose(IntPtr hwo);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr header, uint size);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr header, uint size);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutWrite(IntPtr hwo, IntPtr header, uint size);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutPause(IntPtr hwo);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutRestart(IntPtr hwo);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutReset(IntPtr hwo);
}
