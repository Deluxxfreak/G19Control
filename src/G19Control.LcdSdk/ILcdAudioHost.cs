namespace G19Control.LcdSdk;

/// <summary>
/// Optional host service for playing a media file's audio through the Windows default output
/// device. Cast the host reference from <see cref="ILcdPluginLifecycle.Initialize"/> to this
/// interface; plugins that ignore it are unaffected.
/// </summary>
/// <remarks>
/// The host owns the underlying audio device per plugin. Every playback is stopped automatically
/// when the plugin is reloaded or the application exits, so a plugin cannot leak sound.
/// </remarks>
public interface ILcdAudioHost
{
    /// <summary>
    /// Starts playback of <paramref name="path"/> (any format Media Foundation can decode) and
    /// returns a handle the plugin can control. <paramref name="volume"/> is 0–100 and applies only
    /// to this playback; the system volume is never changed.
    /// </summary>
    /// <exception cref="ArgumentNullException">The path is empty.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidOperationException">No audio track or no output device is available.</exception>
    ILcdAudioPlayback Play(string path, int volume = 70, bool loop = false);

    /// <summary>Stops every playback owned by this plugin.</summary>
    void StopAll();
}

/// <summary>One playback handle returned by <see cref="ILcdAudioHost.Play"/>.</summary>
public interface ILcdAudioPlayback : IDisposable
{
    /// <summary>True while the audio thread and output device are alive.</summary>
    bool IsPlaying { get; }

    /// <summary>Suspends rendering without releasing the device.</summary>
    void Pause();

    /// <summary>Continues a paused playback.</summary>
    void Resume();

    /// <summary>Sets this playback's volume, clamped to 0–100.</summary>
    void SetVolume(int volume);

    /// <summary>Stops and releases this playback. Calling it twice is harmless.</summary>
    void Stop();
}
