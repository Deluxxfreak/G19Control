using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Audio;

/// <summary>
/// Real-time PCM push sink on the Windows default waveOut device. Producers only fill the bounded
/// <see cref="PcmRingBuffer"/>; a background pump feeds four reusable WAVEHDR buffers, filling any
/// shortage with silence so the audio clock never stalls. There is no file decoding, WASAPI or NuGet
/// dependency, and the WAVEHDR layout matches the verified layout in <c>Core/Video/HostAudioOutput</c>.
/// </summary>
public sealed class PcmStreamAudioOutput : IDisposable
{
    private const int BufferCount = 4;
    private const int MinLatencyMs = 20;
    private const int MaxLatencyMs = 1000;
    private const uint CallbackEvent = 0x00050000;
    private const uint WhdrDone = 0x00000001;
    private const ushort WaveFormatPcm = 1;
    private static readonly IntPtr WaveMapper = new(-1);

    private sealed class AudioBuffer : IDisposable
    {
        private readonly GCHandle _dataHandle;

        public AudioBuffer(int lengthBytes)
        {
            Data = new short[lengthBytes / 2];
            _dataHandle = GCHandle.Alloc(Data, GCHandleType.Pinned);
            Header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
            var header = new WaveHeader
            {
                lpData = Marshal.UnsafeAddrOfPinnedArrayElement(Data, 0),
                dwBufferLength = (uint)lengthBytes,
            };
            Marshal.StructureToPtr(header, Header, false);
        }

        public short[] Data { get; }

        public IntPtr Header { get; }

        public bool Prepared { get; set; }

        public bool InFlight { get; set; }

        public void Dispose()
        {
            if (Header != IntPtr.Zero)
                Marshal.FreeHGlobal(Header);

            if (_dataHandle.IsAllocated)
                _dataHandle.Free();
        }
    }

    private readonly PcmRingBuffer _ring;
    private readonly AudioBuffer[] _buffers;
    private readonly ManualResetEvent _bufferDone = new(false);
    private readonly object _gate = new();
    private readonly int _blockAlign;
    private IntPtr _waveOut;
    private Thread? _thread;
    private volatile bool _running;
    private bool _disposed;

    public PcmStreamAudioOutput(int sampleRate, int channels, int latencyMs = 80)
    {
        if (sampleRate is < 8000 or > 192000)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, Translator.T("8–192 kHz erlaubt."));
        if (channels is < 1 or > 8)
            throw new ArgumentOutOfRangeException(nameof(channels), channels, Translator.T("1–8 Kanäle erlaubt."));

        SampleRate = sampleRate;
        Channels = channels;
        LatencyMs = Math.Clamp(latencyMs, MinLatencyMs, MaxLatencyMs);
        _blockAlign = channels; // interleaved 16-bit samples per frame

        var ringSamples = Math.Max(_blockAlign * 16, SampleRate * _blockAlign * LatencyMs / 1000);
        _ring = new PcmRingBuffer(ringSamples);

        var deviceMs = Math.Max(MinLatencyMs, LatencyMs / BufferCount);
        var bufferSamples = SampleRate * _blockAlign * deviceMs / 1000;
        bufferSamples -= bufferSamples % _blockAlign;
        _buffers = new AudioBuffer[BufferCount];
        for (var i = 0; i < BufferCount; i++)
            _buffers[i] = new AudioBuffer(Math.Max(_blockAlign, bufferSamples) * 2);
    }

    public int SampleRate { get; }

    public int Channels { get; }

    public int LatencyMs { get; }

    public bool IsRunning => _running;

    public long DroppedSamples => _ring.DroppedSamples;

    public string? LastError { get; private set; }

    /// <summary>Opens the default device and starts the pump. A failure is reported in <see cref="LastError"/>.</summary>
    public bool Start()
    {
        if (_running)
            return true;

        try
        {
            var format = new WaveFormatEx
            {
                wFormatTag = WaveFormatPcm,
                nChannels = (ushort)Channels,
                nSamplesPerSec = (uint)SampleRate,
                nBlockAlign = (ushort)(_blockAlign * 2),
                wBitsPerSample = 16,
            };
            format.nAvgBytesPerSec = format.nSamplesPerSec * format.nBlockAlign;

            var opened = waveOutOpen(
                out _waveOut, WaveMapper, ref format,
                _bufferDone.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);
            if (opened != 0 || _waveOut == IntPtr.Zero)
                throw new InvalidOperationException(Translator.TFormat($"Audioausgabe nicht verfügbar (MMSYSERR {opened})."));

            _running = true;
            _thread = new Thread(Pump) { IsBackground = true, Name = "g19-pcm-stream" };
            _thread.Start();
            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            CleanupDevice();
            return false;
        }
    }

    /// <summary>Copies interleaved 16-bit samples. Never waits for the audio device.</summary>
    public void Write(ReadOnlySpan<short> samples) => _ring.Write(samples);

    /// <summary>Raw little-endian 16-bit PCM bytes, for C-style and pipe producers.</summary>
    public void WriteBytes(ReadOnlySpan<byte> pcm16Le) => _ring.WriteBytes(pcm16Le);

    /// <summary>Stops the pump and releases the device; calling it twice is harmless.</summary>
    public void Stop()
    {
        if (_disposed && _thread is null && _waveOut == IntPtr.Zero)
            return;

        _running = false;
        _bufferDone.Set();

        if (_thread is not null && Thread.CurrentThread != _thread)
        {
            if (!_thread.Join(TimeSpan.FromSeconds(2)))
                LastError ??= Translator.T("PCM-Audio-Thread konnte nicht beendet werden.");
            _thread = null;
        }

        lock (_gate)
            CleanupDevice();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Stop();
        _bufferDone.Dispose();
    }

    private void Pump()
    {
        try
        {
            while (_running)
            {
                ReclaimBuffers();

                AudioBuffer? buffer = null;
                foreach (var candidate in _buffers)
                {
                    if (candidate is not null && !candidate.InFlight)
                    {
                        buffer = candidate;
                        break;
                    }
                }

                if (buffer is null)
                {
                    _bufferDone.Reset();
                    _bufferDone.WaitOne(25);
                    continue;
                }

                var read = _ring.Read(buffer.Data);
                if (read < buffer.Data.Length)
                    buffer.Data.AsSpan(read).Clear();
                WriteDeviceBuffer(buffer);
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _running = false;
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

    private void WriteDeviceBuffer(AudioBuffer buffer)
    {
        // The driver sets WHDR_PREPARED during prepare. Re-read the header afterwards so a stale
        // copy cannot clear the flag and make waveOutWrite fail with WAVERR_UNPREPARED.
        if (!buffer.Prepared)
        {
            var prepared = waveOutPrepareHeader(_waveOut, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
            if (prepared != 0)
            {
                LastError = Translator.TFormat($"PCM-Puffer konnte nicht vorbereitet werden (MMSYSERR {prepared}).");
                buffer.InFlight = false;
                return;
            }

            buffer.Prepared = true;
        }

        var header = Marshal.PtrToStructure<WaveHeader>(buffer.Header);
        header.dwBufferLength = (uint)(buffer.Data.Length * 2);
        Marshal.StructureToPtr(header, buffer.Header, false);

        var written = waveOutWrite(_waveOut, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
        if (written == 0)
        {
            buffer.InFlight = true;
            return;
        }

        LastError = Translator.TFormat($"PCM-Puffer fehlgeschlagen (MMSYSERR {written}).");
        buffer.InFlight = false;
    }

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
                buffer.Prepared = false;
                buffer.InFlight = false;
            }

            waveOutClose(_waveOut);
            _waveOut = IntPtr.Zero;
        }

        _ring.Clear();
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
    private static extern uint waveOutReset(IntPtr hwo);
}
