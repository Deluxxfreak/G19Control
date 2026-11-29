using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Video;

/// <summary>
/// Decodes only the audio stream of a file to interleaved 16-bit PCM. The picture reader in
/// <see cref="VideoPlayer"/> stays single-purpose; this class is the host-audio half and is used
/// exclusively by <see cref="HostAudioOutput"/>.
/// </summary>
internal sealed class AudioSourceReader : IDisposable
{
    private readonly string _path;
    private IntPtr _reader;
    private uint _stream = MfNative.FirstAudioStream;
    private bool _endOfStream;

    public AudioSourceReader(string path) => _path = path;

    public int Channels { get; private set; } = 2;

    public int SampleRate { get; private set; } = 48000;

    public int BitsPerSample { get; private set; } = 16;

    public int BlockAlign => Channels * (BitsPerSample / 8);

    public bool EndOfStream => _endOfStream;

    public string? LastError { get; private set; }

    public bool Open()
    {
        MfNative.EnsureStarted();
        CloseReader();

        var reader = IntPtr.Zero;

        try
        {
            var created = MfNative.MFCreateSourceReaderFromURL(_path, IntPtr.Zero, out reader);
            if (created < 0 || reader == IntPtr.Zero)
                throw new VideoPlayer.VideoException(Translator.TFormat($"Audiodatei nicht lesbar (HRESULT 0x{created:X8})."));

            var selected = MfNative.SetStreamSelection(reader, MfNative.AllStreams, false);
            if (selected < 0)
                throw new VideoPlayer.VideoException(Translator.T("Audiospur konnte nicht ausgewählt werden."));

            selected = MfNative.SetStreamSelection(reader, MfNative.FirstAudioStream, true);
            if (selected < 0)
            {
                // Some AVI files expose an audio stream but do not answer to the MF shortcut
                // MF_SOURCE_READER_FIRST_AUDIO_STREAM (MF_E_INVALIDSTREAMNUMBER 0xC00D36B3).
                // Find the stream by its numeric index instead of claiming there is no audio.
                var index = FindAudioStream(reader);
                if (index == uint.MaxValue)
                    throw new VideoPlayer.VideoException(Translator.T("Datei hat keine Audiospur."));

                selected = MfNative.SetStreamSelection(reader, index, true);
                if (selected < 0)
                    throw new VideoPlayer.VideoException(Translator.T("Audiospur konnte nicht aktiviert werden."));
                _stream = index;
            }
            else
            {
                _stream = MfNative.FirstAudioStream;
            }

            if (MfNative.GetNativeMediaType(reader, _stream, out var native) >= 0
                && native != IntPtr.Zero)
            {
                try
                {
                    if (MfNative.GetUInt32(native, MfNative.AudioChannels, out var channels) >= 0)
                        Channels = Math.Clamp((int)channels, 1, 8);
                    if (MfNative.GetUInt32(native, MfNative.AudioSampleRate, out var rate) >= 0)
                        SampleRate = Math.Clamp((int)rate, 8000, 192000);
                    // waveOut with plain WAVEFORMATEX handles 8/16-bit PCM; 16 is the safe target
                    // and Media Foundation resamples higher bit depths for us.
                }
                finally
                {
                    Marshal.Release(native);
                }
            }

            // Request PCM explicitly: waveOut cannot play compressed samples.
            var type = IntPtr.Zero;
            created = MfNative.MFCreateMediaType(out type);
            if (created < 0 || type == IntPtr.Zero)
                throw new VideoPlayer.VideoException(Translator.T("PCM-Medientyp nicht erstellbar."));

            try
            {
                MfNative.SetGuid(type, MfNative.MajorType, MfNative.AudioType);
                MfNative.SetGuid(type, MfNative.Subtype, MfNative.PcmSubtype);
                MfNative.SetUInt32(type, MfNative.AudioChannels, (uint)Channels);
                MfNative.SetUInt32(type, MfNative.AudioSampleRate, (uint)SampleRate);
                MfNative.SetUInt32(type, MfNative.AudioBitsPerSample, (uint)BitsPerSample);
                MfNative.SetUInt32(type, MfNative.AudioBlockAlignment, (uint)BlockAlign);
                MfNative.SetUInt32(type, MfNative.AudioAvgBytesPerSecond,
                    (uint)(SampleRate * BlockAlign));
                MfNative.SetUInt32(type, MfNative.AllSamplesIndependent, 1);

                var set = MfNative.SetCurrentMediaType(reader, _stream, type);
                if (set < 0)
                    throw new VideoPlayer.VideoException(Translator.T("PCM 16-Bit wird vom Decoder nicht angeboten."));
            }
            finally
            {
                Marshal.Release(type);
            }

            _reader = reader;
            _endOfStream = false;
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is VideoPlayer.VideoException or COMException)
        {
            LastError = ex.Message;
            if (reader != IntPtr.Zero)
                Marshal.Release(reader);
            return false;
        }
    }

    /// <summary>Reads the next PCM block. An empty block means "no audio in this tick".</summary>
    public bool TryRead(out byte[] pcm, out long timestamp)
    {
        pcm = [];
        timestamp = 0;

        if (_reader == IntPtr.Zero && !Open())
            return false;

        var sample = IntPtr.Zero;

        try
        {
            var read = MfNative.ReadSample(
                _reader, _stream,
                out _, out var flags, out timestamp, out sample);

            if (read < 0)
            {
                LastError = Translator.TFormat($"Audio-Lesefehler (HRESULT 0x{read:X8}).");
                return false;
            }

            if ((flags & MfNative.SourceReaderfEndOfStream) != 0)
            {
                _endOfStream = true;
                return false;
            }

            if ((flags & MfNative.SourceReaderfNewStream) != 0 || sample == IntPtr.Zero)
                return true;

            var buffer = IntPtr.Zero;
            try
            {
                if (MfNative.ConvertToContiguousBuffer(sample, out buffer) < 0 || buffer == IntPtr.Zero)
                    return false;

                if (MfNative.LockBuffer(buffer, out var bits, out var length) < 0 || bits == IntPtr.Zero)
                    return false;

                try
                {
                    pcm = new byte[length];
                    Marshal.Copy(bits, pcm, 0, length);
                }
                finally
                {
                    MfNative.UnlockBuffer(buffer);
                }
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                    Marshal.Release(buffer);
            }

            return true;
        }
        finally
        {
            if (sample != IntPtr.Zero)
                Marshal.Release(sample);
        }
    }

    public bool Seek(TimeSpan position)
    {
        if (_reader == IntPtr.Zero)
            return false;

        var result = MfNative.SetCurrentPosition(_reader, position);
        if (result < 0)
            return false;

        _endOfStream = false;
        return true;
    }

    /// <summary>
    /// Scans the numeric source-reader streams for an audio media type. Media Foundation's
    /// FIRST_AUDIO_STREAM shortcut does not cover every AVI/MP3 combination.
    /// </summary>
    private static uint FindAudioStream(IntPtr reader)
    {
        for (uint i = 0; i < 16; i++)
        {
            var hr = MfNative.GetNativeMediaType(reader, i, out var type);
            if (hr < 0 || type == IntPtr.Zero)
                continue;

            try
            {
                if (MfNative.GetGuid(type, MfNative.MajorType, out var major) >= 0
                    && major == MfNative.AudioType)
                    return i;
            }
            finally
            {
                Marshal.Release(type);
            }
        }

        return uint.MaxValue;
    }

    private void CloseReader()
    {
        if (_reader == IntPtr.Zero)
            return;

        Marshal.Release(_reader);
        _reader = IntPtr.Zero;
    }

    public void Dispose() => CloseReader();
}
