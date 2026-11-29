using System.Runtime.InteropServices;

namespace G19Control.Core.Audio;

/// <summary>
/// Reads the master volume and mute state of the default Windows playback device through Core
/// Audio. Pure read-only COM interop: no NuGet package, no configuration change, no system volume
/// writes. Used by the always-on LCD OSD so it can follow changes made by other applications and
/// by the multimedia keys.
/// </summary>
public sealed class SystemAudioVolume : IDisposable
{
    private static readonly Guid AudioEndpointVolumeId =
        new("5CDF2C82-841E-4546-9722-0CF74078229A");

    private readonly object _gate = new();
    private object? _enumerator;
    private object? _device;
    private object? _endpoint;

    /// <summary>
    /// Reads the current volume (0–100) and mute flag. Returns false when no audio endpoint is
    /// available; the caller can then keep showing the last known state.
    /// </summary>
    public bool TryRead(out int volume, out bool muted)
    {
        lock (_gate)
        {
            try
            {
                var endpoint = (IAudioEndpointVolume)EnsureEndpoint();
                var hr = endpoint.GetMasterVolumeLevelScalar(out var level);
                if (hr < 0)
                    throw new COMException("Master volume not available.", hr);

                hr = endpoint.GetMute(out var mute);
                if (hr < 0)
                    throw new COMException("Mute state not available.", hr);

                volume = (int)Math.Round(Math.Clamp(level, 0f, 1f) * 100);
                muted = mute != 0;
                return true;
            }
            catch (Exception)
            {
                // The default device can change at any time (headphones, Bluetooth, RDP), and a
                // missing or unknown audio stack must never take down the whole app just because
                // the OSD wants to read a number. Drop the cached objects so the next call resolves
                // the current endpoint; the caller keeps showing its last known state.
                ReleaseAll();
                volume = 0;
                muted = false;
                return false;
            }
        }
    }

    private object EnsureEndpoint()
    {
        if (_endpoint is not null)
            return _endpoint;

        var enumeratorType = Type.GetTypeFromCLSID(
            new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
        if (enumeratorType is null)
            throw new COMException("MMDeviceEnumerator not registered.");

        _enumerator = Activator.CreateInstance(enumeratorType)
            ?? throw new COMException("MMDeviceEnumerator could not be created.");

        var hr = ((IMMDeviceEnumerator)_enumerator).GetDefaultAudioEndpoint(
            0, 0, out var device); // eRender, eConsole
        if (hr < 0 || device is null)
            throw new COMException("No default render endpoint.", hr);
        _device = device;

        var iid = AudioEndpointVolumeId;
        hr = ((IMMDevice)_device).Activate(ref iid, 1, IntPtr.Zero, out var endpoint);
        if (hr < 0 || endpoint is null)
            throw new COMException("IAudioEndpointVolume not available.", hr);
        _endpoint = endpoint;
        return _endpoint;
    }

    private void ReleaseAll()
    {
        Release(ref _endpoint);
        Release(ref _device);
        Release(ref _enumerator);
    }

    private static void Release(ref object? comObject)
    {
        if (comObject is null)
            return;

        Marshal.ReleaseComObject(comObject);
        comObject = null;
    }

    public void Dispose()
    {
        lock (_gate)
            ReleaseAll();
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);

        int GetDevice(
            [MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);

        int RegisterEndpointNotificationCallback(IntPtr client);

        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(
            ref Guid interfaceId, int context, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object? instance);

        int OpenPropertyStore(int access, out IntPtr store);

        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr client);

        int UnregisterControlChangeNotify(IntPtr client);

        int GetChannelCount(out int count);

        int SetMasterVolumeLevel(float level, ref Guid context);

        int SetMasterVolumeLevelScalar(float level, ref Guid context);

        int GetMasterVolumeLevel(out float level);

        int GetMasterVolumeLevelScalar(out float level);

        int SetChannelVolumeLevel(int channel, float level, ref Guid context);

        int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);

        int GetChannelVolumeLevel(int channel, out float level);

        int GetChannelVolumeLevelScalar(int channel, out float level);

        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);

        int GetMute(out int mute);
    }
}
