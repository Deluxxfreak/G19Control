using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Video;

/// <summary>
/// Shared Media Foundation vtable helpers for the audio reader and for seeking. Media Foundation
/// has no NuGet-free COM interop assembly, so only the vtable slot numbers matter here. The video
/// decoding helpers in <see cref="VideoPlayer"/> stay untouched; this file adds the audio side and
/// absolute positioning without changing the proven picture path.
/// </summary>
internal static class MfNative
{
    internal const uint AllStreams = 0xFFFFFFFE;
    internal const uint FirstAudioStream = 0xFFFFFFFB;
    internal const uint SourceReaderfEndOfStream = 0x00000002;
    internal const uint SourceReaderfNewStream = 0x00000004;
    internal const uint MfVersion = 0x00020070;
    internal const ushort VariantI8 = 20;
    internal const ushort VariantUi8 = 21;

    internal static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    internal static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    internal static readonly Guid AudioType = new("73647561-0000-0010-8000-00AA00389B71");
    internal static readonly Guid PcmSubtype = new("00000001-0000-0010-8000-00AA00389B71");
    internal static readonly Guid AudioChannels = new("37e48ff4-bb60-4f07-95e4-3095ad51b1a4");
    internal static readonly Guid AudioSampleRate = new("5faeeae7-0290-4c31-9e8a-c6f4b073223b");
    internal static readonly Guid AudioBitsPerSample = new("f2fdeb84-5916-4b1e-a5b3-6342f2595a54");
    internal static readonly Guid AudioBlockAlignment = new("3221d08b-392b-4a6d-9f38-6dfa84b25b3a");
    internal static readonly Guid AudioAvgBytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    internal static readonly Guid AllSamplesIndependent = new("d16a22a2-d27d-43b3-9a45-c47e4dc7d02d");
    internal static readonly Guid PresentationDuration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

    private static readonly object StartupGate = new();
    private static bool _started;

    /// <summary>PROPVARIANT holding an VT_I8 value; 100 ns units are used for positions.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(8)] internal long Integer;
    }

    internal static void EnsureStarted()
    {
        lock (StartupGate)
        {
            if (_started)
                return;

            var result = MFStartup(MfVersion, 0);
            if (result < 0)
                throw new VideoPlayer.VideoException(Translator.TFormat($"Media Foundation nicht verfügbar (HRESULT 0x{result:X8})."));

            _started = true;
        }
    }

    internal static unsafe IntPtr Vtbl(IntPtr instance, int slot) =>
        Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);

    internal static unsafe int SetStreamSelection(IntPtr reader, uint stream, bool selected)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)Vtbl(reader, 4);
        return fn(reader, stream, selected ? 1 : 0);
    }

    internal static unsafe int GetNativeMediaType(IntPtr reader, uint stream, out IntPtr mediaType)
    {
        mediaType = IntPtr.Zero;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, int>)Vtbl(reader, 5);
        fixed (IntPtr* output = &mediaType)
            return fn(reader, stream, 0, output);
    }

    internal static unsafe int GetCurrentMediaType(IntPtr reader, uint stream, out IntPtr mediaType)
    {
        mediaType = IntPtr.Zero;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vtbl(reader, 6);
        fixed (IntPtr* output = &mediaType)
            return fn(reader, stream, output);
    }

    internal static unsafe int SetCurrentMediaType(IntPtr reader, uint stream, IntPtr mediaType)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Vtbl(reader, 7);
        return fn(reader, stream, IntPtr.Zero, mediaType);
    }

    /// <summary>Drops samples queued before a seek so the first frame belongs to the new position.</summary>
    internal static unsafe int Flush(IntPtr reader)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Vtbl(reader, 10);
        return fn(reader, AllStreams);
    }

    internal static unsafe int SetCurrentPosition(IntPtr reader, TimeSpan position)
    {
        var timeFormat = Guid.Empty; // 100 ns units
        var value = new PropVariant { Type = VariantI8, Integer = position.Ticks };
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, PropVariant*, int>)Vtbl(reader, 8);
        Guid* format = &timeFormat;
        PropVariant* variant = &value;
        return fn(reader, format, variant);
    }

    /// <summary>
    /// Same vtable shape as the proven video reader: IMFSourceReader.ReadSample has one actual-
    /// flags and one stream-flags out parameter in this codebase's calling convention.
    /// </summary>
    internal static unsafe int ReadSample(
        IntPtr reader, uint stream, out uint actualStream, out uint flags,
        out long timestamp, out IntPtr sample)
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

    internal static unsafe int GetPresentationAttribute(
        IntPtr reader, uint stream, in Guid key, out long value,
        out int hresult, out ushort variantType)
    {
        value = 0;
        hresult = 0;
        variantType = 0;
        var variant = new PropVariant();
        var keyCopy = key;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, PropVariant*, int>)Vtbl(reader, 12);

        // Stack locals, so no pinning is needed; taking their addresses directly also keeps the
        // result variable in scope after the call.
        Guid* guid = &keyCopy;
        PropVariant* output = &variant;
        var result = fn(reader, stream, guid, output);
        hresult = result;
        variantType = variant.Type;

        // MF_PD_DURATION is a UINT64 (VT_UI8); other presentation values may be VT_I8.
        if (result >= 0 && variant.Type is VariantI8 or VariantUi8)
            value = variant.Integer;

        return result;
    }

    internal static unsafe int GetGuid(IntPtr attributes, in Guid key, out Guid value)
    {
        value = Guid.Empty;
        fixed (Guid* guid = &key)
        fixed (Guid* output = &value)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vtbl(attributes, 10);
            return fn(attributes, guid, output);
        }
    }

    internal static unsafe int GetUInt32(IntPtr attributes, in Guid key, out uint value)
    {
        value = 0;
        fixed (Guid* guid = &key)
        fixed (uint* output = &value)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)Vtbl(attributes, 7);
            return fn(attributes, guid, output);
        }
    }

    internal static unsafe int SetGuid(IntPtr attributes, in Guid key, in Guid value)
    {
        fixed (Guid* guid = &key)
        fixed (Guid* data = &value)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vtbl(attributes, 24);
            return fn(attributes, guid, data);
        }
    }

    internal static unsafe int SetUInt32(IntPtr attributes, in Guid key, uint value)
    {
        fixed (Guid* guid = &key)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Vtbl(attributes, 21);
            return fn(attributes, guid, value);
        }
    }

    /// <summary>IMFSample.ConvertToContiguousBuffer starts after the 30 IMFAttributes slots.</summary>
    internal static unsafe int ConvertToContiguousBuffer(IntPtr sample, out IntPtr buffer)
    {
        buffer = IntPtr.Zero;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vtbl(sample, 41);
        fixed (IntPtr* output = &buffer)
            return fn(sample, output);
    }

    internal static unsafe int LockBuffer(
        IntPtr buffer, out IntPtr bits, out int currentLength)
    {
        bits = IntPtr.Zero;
        currentLength = 0;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int*, int*, int>)Vtbl(buffer, 3);

        fixed (IntPtr* pointer = &bits)
        fixed (int* length = &currentLength)
            return fn(buffer, pointer, null, length);
    }

    internal static unsafe void UnlockBuffer(IntPtr buffer)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(buffer, 4);
        fn(buffer);
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    internal static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    internal static extern int MFCreateMediaType(out IntPtr mediaType);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int MFCreateSourceReaderFromURL(
        string url, IntPtr attributes, out IntPtr reader);
}
