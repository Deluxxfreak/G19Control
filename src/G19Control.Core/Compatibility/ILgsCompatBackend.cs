using G19Control.Core.Devices;

namespace G19Control.Core.Compatibility;

/// <summary>
/// Internal API that the managed LGS SDK shim translates into. Implementations wrap an already
/// opened G19Control device; they never enumerate or open hardware themselves.
/// </summary>
/// <remarks>
/// Every operation returns an explicit error instead of throwing or silently succeeding. The
/// shim copies that text into <c>LastError</c> so an old applet can be diagnosed.
/// </remarks>
public interface ILgsCompatBackend : IDisposable
{
    DeviceCapabilities Capabilities { get; }

    bool IsConnected { get; }

    bool IsAppletActive { get; }

    string? FriendlyName { get; }

    /// <summary>Incremented on every applet start and stop.</summary>
    int AppletGeneration { get; }

    event Action<LcdButton, bool>? ButtonChanged;

    event Action? ConnectionLost;

    /// <summary>
    /// Raised once per composed applet frame so the host can mirror it in its own preview. The
    /// payload is a private BGRA32 snapshot and the generation of the applet that produced it;
    /// the backend never calls into the UI and never depends on a display being open.
    /// </summary>
    event Action<int, byte[]>? FrameArrived;

    bool Initialize(string friendlyName, int lcdType, out string error);

    void Shutdown();

    bool SetMonoBackground(ReadOnlySpan<byte> bitmap, out string error);

    bool SetMonoText(int line, string text, out string error);

    bool SetColorBackground(ReadOnlySpan<byte> bitmap, out string error);

    bool SetColorTitle(string title, byte red, byte green, byte blue, out string error);

    bool SetColorText(int line, string text, byte red, byte green, byte blue, out string error);

    bool Update(out string error);

    bool IsButtonPressed(int sdkMask, out string error);

    bool SetAsForegroundApp(bool foreground, out string error);

    /// <summary>G19Control extension, not an LGS SDK export.</summary>
    bool SetBacklightColor(byte red, byte green, byte blue, out string error);

    /// <summary>G19Control extension, not an LGS SDK export.</summary>
    bool SetModeLed(int index, bool on, out string error);
}

/// <summary>Host-side input bridge. The shim receives these events but must never raise them.</summary>
public interface ILgsCompatInput
{
    void ReportButton(LcdButton button, bool down);

    void ReportConnectionLost();
}
