using System.Runtime.InteropServices;

namespace G19Control.Core.Audio;

/// <summary>
/// Bounded ring buffer for interleaved signed 16-bit PCM samples. A producer (emulator core, Python
/// child process, decoder) only calls <see cref="Write"/>; the waveOut pump reads full device
/// blocks. Overflow drops the oldest samples, which keeps live audio latency bounded instead of
/// letting a stalled device grow an endless queue.
/// </summary>
public sealed class PcmRingBuffer
{
    private readonly short[] _samples;
    private readonly object _gate = new();
    private int _read;
    private int _write;
    private int _count;
    private long _dropped;

    public PcmRingBuffer(int capacitySamples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacitySamples, 1);
        _samples = new short[capacitySamples];
    }

    public int Capacity => _samples.Length;

    public int Available
    {
        get { lock (_gate) return _count; }
    }

    public long DroppedSamples => Interlocked.Read(ref _dropped);

    /// <summary>Copies samples into the ring, replacing older data on overflow.</summary>
    public void Write(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
            return;

        lock (_gate)
        {
            var incoming = samples.Length;
            if (incoming > _samples.Length)
            {
                Interlocked.Add(ref _dropped, incoming - _samples.Length);
                samples = samples[^_samples.Length..];
                incoming = samples.Length;
            }

            var overflow = _count + incoming - _samples.Length;
            if (overflow > 0)
            {
                Interlocked.Add(ref _dropped, overflow);
                _read = (_read + overflow) % _samples.Length;
                _count -= overflow;
            }

            var first = Math.Min(incoming, _samples.Length - _write);
            samples[..first].CopyTo(_samples.AsSpan(_write, first));
            samples[first..].CopyTo(_samples.AsSpan(0, incoming - first));
            _write = (_write + incoming) % _samples.Length;
            _count += incoming;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Convenience for C-style producers: raw little-endian 16-bit PCM bytes. An odd trailing byte
    /// is ignored. Windows targets are little-endian, so no per-sample conversion is needed.
    /// </summary>
    public void WriteBytes(ReadOnlySpan<byte> pcm16Le)
    {
        if (pcm16Le.Length < 2)
            return;

        var even = pcm16Le[..(pcm16Le.Length - pcm16Le.Length % 2)];
        Write(MemoryMarshal.Cast<byte, short>(even));
    }

    /// <summary>Reads up to <paramref name="destination"/> samples without waiting.</summary>
    public int Read(Span<short> destination)
    {
        if (destination.IsEmpty)
            return 0;

        lock (_gate)
        {
            var count = Math.Min(destination.Length, _count);
            if (count == 0)
                return 0;

            var first = Math.Min(count, _samples.Length - _read);
            _samples.AsSpan(_read, first).CopyTo(destination[..first]);
            _samples.AsSpan(0, count - first).CopyTo(destination[first..count]);
            _read = (_read + count) % _samples.Length;
            _count -= count;
            return count;
        }
    }

    /// <summary>Wait helper for consumers that prefer blocking over polling.</summary>
    public bool WaitForData(int timeoutMs)
    {
        lock (_gate)
        {
            if (_count > 0)
                return true;

            Monitor.Wait(_gate, timeoutMs);
            return _count > 0;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _read = 0;
            _write = 0;
            _count = 0;
        }
    }
}
