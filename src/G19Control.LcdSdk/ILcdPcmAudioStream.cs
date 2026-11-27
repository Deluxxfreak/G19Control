namespace G19Control.LcdSdk;

/// <summary>Fixed format of one PCM stream: interleaved signed 16-bit samples.</summary>
/// <param name="SampleRate">Samples per second per channel (8000–192000).</param>
/// <param name="Channels">Interleaved channels (1–8).</param>
public sealed record PcmAudioFormat(int SampleRate, int Channels)
{
    public int BytesPerSample => 2;

    /// <summary>16-bit bytes per sample frame.</summary>
    public int BlockAlign => Channels * 2;

    public int BytesPerSecond => SampleRate * BlockAlign;
}

public enum PcmAudioStreamState
{
    Open,
    Running,
    Stopped,
    Failed,
}

/// <summary>
/// Low-latency sink for real-time PCM, e.g. an emulator core's audio callback. <see cref="Write"/>
/// only copies into a bounded ring buffer; it never waits for the device. When the producer outruns
/// the device the oldest samples are dropped, which is the correct behaviour for live audio.
/// Missing samples are played as silence, so the audio clock keeps running.
/// </summary>
/// <remarks>
/// The host owns the device. Every stream is stopped automatically when the plugin is reloaded or
/// the application exits. This is deliberately separate from the file-based <see cref="ILcdAudioHost"/>.
/// </remarks>
public interface ILcdPcmAudioStream : IDisposable
{
    PcmAudioFormat Format { get; }

    PcmAudioStreamState State { get; }

    /// <summary>Samples dropped because the bounded buffer overflowed.</summary>
    long DroppedSamples { get; }

    string? LastError { get; }

    /// <summary>Writes interleaved 16-bit samples from an emulator callback.</summary>
    void Write(ReadOnlySpan<short> interleavedSamples);

    /// <summary>Writes raw little-endian 16-bit PCM bytes, e.g. from a native buffer or a pipe.</summary>
    void WriteBytes(ReadOnlySpan<byte> interleavedPcm16Le);

    /// <summary>Stops and releases this stream. Calling it twice is harmless.</summary>
    void Stop();
}

/// <summary>
/// Optional host service for live PCM streams. Cast the host reference from
/// <see cref="ILcdPluginLifecycle.Initialize"/> to this interface; plugins that ignore it are unaffected.
/// </summary>
public interface ILcdPcmAudioHost
{
    /// <summary>
    /// Opens one stream on the Windows default output device and starts rendering silence until
    /// samples arrive. <paramref name="latencyMs"/> is clamped to 20–1000 ms and controls both the
    /// ring buffer and the device block size.
    /// </summary>
    /// <exception cref="ArgumentNullException">The format is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Rate or channel count is out of range.</exception>
    /// <exception cref="InvalidOperationException">No output device is available.</exception>
    ILcdPcmAudioStream OpenPcmStream(PcmAudioFormat format, int latencyMs = 80);
}
