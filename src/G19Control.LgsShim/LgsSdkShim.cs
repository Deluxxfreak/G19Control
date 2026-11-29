using G19Control.Localization;
using System.Runtime.InteropServices;
using G19Control.Core.Compatibility;
using G19Control.Core.Devices;

namespace G19Control.LgsShim;

/// <summary>
/// Managed compatibility layer for old Logitech LCD SDK applets. It translates SDK constants,
/// calls, return values and button state into <see cref="ILgsCompatBackend"/>. It has no driver,
/// HID, USB or file access and never opens a device.
/// </summary>
public sealed class LgsSdkShim : IDisposable
{
    private readonly ILgsCompatBackend _backend;
    private readonly List<string> _errors = [];
    private int _buttonMask;
    private bool _disposed;

    public LgsSdkShim(ILgsCompatBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _backend.ButtonChanged += OnBackendButtonChanged;
        _backend.ConnectionLost += OnBackendConnectionLost;
    }

    /// <summary>Capabilities reported by the connected device profile.</summary>
    public DeviceCapabilities Capabilities => _backend.Capabilities;

    public LgsSdkError LastErrorKind { get; private set; }

    public string LastError { get; private set; } = "";

    /// <summary>All failed calls in order; no error is silently dropped.</summary>
    public IReadOnlyList<string> ErrorLog => _errors;

    public bool IsInitialized { get; private set; }

    public int RequestedLcdType { get; private set; }

    /// <summary>Applet registration created by the last successful Init.</summary>
    public AppletSession? Applet { get; private set; }

    public event Action<AppletSession>? AppletStarted;

    public event Action<AppletSession>? AppletStopped;

    /// <summary>Raised when the SDK connect context supplies the real LGS applet identity.</summary>
    public event Action<AppletSession>? AppletIdentityChanged;

    public event Action<LcdButton, bool>? ButtonChanged;

    public event Action? ConnectionLost;

    public event Action<string>? UnsupportedCalled;

    /// <summary>
    /// Handles an applet's SetAsLCDForegroundApp request. The host owns the LCD, so the shim never
    /// changes backend state directly; it asks the host and reports the host's answer to the applet.
    /// </summary>
    public delegate bool ForegroundRequestHandler(bool foreground, out string error);

    public ForegroundRequestHandler? ForegroundRequest { get; set; }

    /// <summary>
    /// Registers an applet. The SDK accepts mono, colour or the combined value; the shim reports
    /// only the display types that the capability profile really has.
    /// </summary>
    public bool Initialize(string friendlyName, int lcdType)
    {
        if (lcdType is < LgsSdk.TypeMono or > (LgsSdk.TypeMono | LgsSdk.TypeColor))
            return Fail(LgsSdkError.InvalidArgument, Translator.TFormat($"Ungültiger LCD-Typ {lcdType}"));

        if (!_backend.Initialize(friendlyName, lcdType, out var error))
            return Fail(LgsSdkError.DeviceNotSupported, error);

        IsInitialized = true;
        RequestedLcdType = lcdType;
        _buttonMask = 0;
        Applet = new AppletSession(friendlyName, lcdType, _backend.AppletGeneration, DateTimeOffset.Now);
        ClearError();
        AppletStarted?.Invoke(Applet);
        return true;
    }

    /// <summary>
    /// Replaces the process-derived placeholder name with appFriendlyName from the SDK connect
    /// context. This is how LGS distinguishes two identities inside one executable, e.g. the
    /// performance monitor and the clock in LCDClock.exe.
    /// </summary>
    public bool SetAppletIdentity(string friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
            return Fail(LgsSdkError.InvalidArgument, Translator.T("Applet-Name aus Connect-Kontext ist leer"));

        if (!IsInitialized || Applet is null)
            return Fail(LgsSdkError.NotInitialized, Translator.T("Shim nicht initialisiert"));

        if (string.Equals(Applet.FriendlyName, friendlyName, StringComparison.Ordinal))
        {
            ClearError();
            return true;
        }

        Applet = Applet with { FriendlyName = friendlyName };
        ClearError();
        AppletIdentityChanged?.Invoke(Applet);
        return true;
    }

    /// <summary>Unregisters the applet and releases the state held for it.</summary>
    public void Shutdown()
    {
        if (!IsInitialized && Applet is null)
            return;

        _backend.Shutdown();
        var stopped = Applet;
        IsInitialized = false;
        RequestedLcdType = 0;
        _buttonMask = 0;
        Applet = null;
        if (stopped is not null)
            AppletStopped?.Invoke(stopped);
    }

    /// <summary>
    /// Reports whether the connected display of <paramref name="lcdType"/> exists. A combined
    /// query is false when one of the two display types is absent, matching the measured G19.
    /// </summary>
    public bool IsConnected(int lcdType)
    {
        if (!IsInitialized)
            return Fail(LgsSdkError.NotInitialized, Translator.T("Shim nicht initialisiert"));

        var wantsMono = (lcdType & LgsSdk.TypeMono) != 0;
        var wantsColor = (lcdType & LgsSdk.TypeColor) != 0;
        if (!wantsMono && !wantsColor)
            return Fail(LgsSdkError.InvalidArgument, Translator.T("Kein LCD-Typ angegeben"));

        var hasMono = Capabilities.Display.ColorMode == DisplayColorMode.Monochrome;
        var hasColor = Capabilities.Display.IsColor;
        if ((wantsMono && !hasMono) || (wantsColor && !hasColor))
        {
            UnsupportedCalled?.Invoke($"IsConnected({lcdType}):.Displaytyp");
            return Fail(LgsSdkError.DeviceNotSupported,
                Translator.TFormat($"Displaytyp {lcdType} ist auf {Capabilities.Identity.Model} nicht vorhanden"));
        }

        ClearError();
        return true;
    }

    /// <summary>SDK button state. Unknown masks are reported as errors, never as "not pressed".</summary>
    public bool IsButtonPressed(int button)
    {
        if (!IsInitialized)
            return Fail(LgsSdkError.NotInitialized, Translator.T("Shim nicht initialisiert"));

        if (!LgsSdk.IsKnownButtonMask(button))
        {
            UnsupportedCalled?.Invoke(Translator.TFormat($"IsButtonPressed(0x{button:X6})"));
            return Fail(LgsSdkError.InvalidArgument, Translator.TFormat($"Unbekannte SDK-Tastenmaske 0x{button:X6}"));
        }

        var pressed = _backend.IsButtonPressed(button, out var error);
        if (error.Length > 0)
            return Fail(LgsSdkError.CallFailed, error);

        ClearError();
        return pressed;
    }

    /// <summary>Current combined SDK button mask as seen by the applet.</summary>
    public int ButtonMask => _buttonMask;

    public bool SetMonoBackground(IntPtr bitmap)
    {
        UnsupportedCalled?.Invoke(nameof(SetMonoBackground));
        return Fail(LgsSdkError.UnsupportedOperation,
            Translator.T("Monochrome SDK-Ausgabe ist für die bekannten Geräte nicht implementiert"));
    }

    public bool SetMonoText(int line, string text)
    {
        UnsupportedCalled?.Invoke(nameof(SetMonoText));
        return Fail(LgsSdkError.UnsupportedOperation,
            Translator.T("Monochrome SDK-Ausgabe ist für die bekannten Geräte nicht implementiert"));
    }

    /// <summary>Copies a 320x240 BGRA32 bitmap and stores it for the next Update.</summary>
    public bool SetColorBackground(IntPtr bitmap)
    {
        if (bitmap == IntPtr.Zero)
            return Fail(LgsSdkError.InvalidArgument, Translator.T("Bitmap-Zeiger ist null"));

        var buffer = new byte[LgsSdk.BgraByteCount];
        Marshal.Copy(bitmap, buffer, 0, buffer.Length);
        return SetColorBackground(buffer);
    }

    /// <summary>Testable overload with the same semantics as the pointer variant.</summary>
    public bool SetColorBackground(ReadOnlySpan<byte> bitmap)
    {
        if (!IsInitialized)
            return Fail(LgsSdkError.NotInitialized, Translator.T("Shim nicht initialisiert"));

        if (!Capabilities.Display.IsColor)
        {
            UnsupportedCalled?.Invoke(nameof(SetColorBackground));
            return Fail(LgsSdkError.DeviceNotSupported, Translator.T("Gerät hat kein Farbdisplay"));
        }

        if (bitmap.Length < LgsSdk.BgraByteCount)
            return Fail(LgsSdkError.InvalidArgument,
                Translator.TFormat($"Bitmap zu klein: {bitmap.Length} < {LgsSdk.BgraByteCount}"));

        if (!_backend.SetColorBackground(bitmap, out var error))
            return Fail(LgsSdkError.CallFailed, error);

        ClearError();
        return true;
    }

    public bool SetColorTitle(string title, int red, int green, int blue) =>
        SetColorText(-1, title, red, green, blue);

    public bool SetColorText(int line, string text, int red, int green, int blue)
    {
        if (!IsInitialized)
            return Fail(LgsSdkError.NotInitialized, Translator.T("Shim nicht initialisiert"));

        if (text is null || red is < 0 or > 255 || green is < 0 or > 255 || blue is < 0 or > 255)
            return Fail(LgsSdkError.InvalidArgument, Translator.T("Ungültiger Text oder RGB-Wert"));

        if (line < 0)
        {
            var ok = _backend.SetColorTitle(text, (byte)red, (byte)green, (byte)blue, out var titleError);
            return Sink(titleError, ok);
        }

        var lineOk = _backend.SetColorText(line, text, (byte)red, (byte)green, (byte)blue, out var lineError);
        return Sink(lineError, lineOk);
    }

    /// <summary>
    /// Publishes the stored frame. The real SDK export returns void; failures are kept in
    /// <see cref="LastError"/> instead of being silently ignored.
    /// </summary>
    public void Update()
    {
        _ = TryUpdate(out _);
    }

    public bool TryUpdate(out string error)
    {
        if (!IsInitialized)
            return Fail(LgsSdkError.NotInitialized, Translator.T("Shim nicht initialisiert"), out error);

        if (!_backend.Update(out var backendError))
            return Fail(LgsSdkError.CallFailed, backendError, out error);

        error = "";
        return true;
    }

    public bool SetAsLCDForegroundApp(bool foreground)
    {
        if (!IsInitialized)
            return Fail(LgsSdkError.NotInitialized, Translator.T("Shim nicht initialisiert"));

        if (ForegroundRequest is null)
            return Fail(LgsSdkError.UnsupportedOperation, Translator.T("Vordergrundauswahl wird vom Host verwaltet"));

        if (!ForegroundRequest(foreground, out var error))
            return Fail(LgsSdkError.CallFailed, error);

        ClearError();
        return true;
    }

    /// <summary>G19Control extension for hosts, not an LGS SDK export.</summary>
    public bool SetBacklightColor(byte red, byte green, byte blue)
    {
        if (!_backend.SetBacklightColor(red, green, blue, out var error))
            return Fail(LgsSdkError.UnsupportedOperation, error);

        ClearError();
        return true;
    }

    /// <summary>G19Control extension for hosts, not an LGS SDK export.</summary>
    public bool SetModeLed(int index, bool on)
    {
        if (!_backend.SetModeLed(index, on, out var error))
            return Fail(LgsSdkError.UnsupportedOperation, error);

        ClearError();
        return true;
    }

    /// <summary>Device information as a diagnostic string; not an LGS SDK export.</summary>
    public string DeviceInfo => $"{Capabilities.Identity.HardwareId} · {Capabilities.SupportLevel} · " +
        $"{Capabilities.Display.Width}x{Capabilities.Display.Height} " +
        $"{Capabilities.Display.ColorMode} · G{Capabilities.Keys.GKeyCount} M{Capabilities.Keys.ModeKeyCount}";

    private bool Sink(string error, bool ok)
    {
        if (ok && string.IsNullOrEmpty(error))
        {
            ClearError();
            return true;
        }

        return Fail(LgsSdkError.CallFailed, string.IsNullOrEmpty(error) ? Translator.T("SDK-Aufruf fehlgeschlagen") : error);
    }

    private void OnBackendButtonChanged(LcdButton button, bool down)
    {
        var mask = LgsSdk.MaskOf(button);
        if (mask is > 0)
            _buttonMask = down ? _buttonMask | mask.Value : _buttonMask & ~mask.Value;

        ButtonChanged?.Invoke(button, down);
    }

    private void OnBackendConnectionLost()
    {
        IsInitialized = false;
        Applet = null;
        ConnectionLost?.Invoke();
    }

    private bool Fail(LgsSdkError kind, string message)
    {
        LastErrorKind = kind;
        LastError = message;
        _errors.Add($"{kind}: {message}");
        return false;
    }

    private bool Fail(LgsSdkError kind, string message, out string error)
    {
        var result = Fail(kind, message);
        error = message;
        return result;
    }

    private void ClearError()
    {
        LastErrorKind = LgsSdkError.None;
        LastError = "";
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _backend.ButtonChanged -= OnBackendButtonChanged;
        _backend.ConnectionLost -= OnBackendConnectionLost;
        Shutdown();
    }
}

/// <summary>One applet registration lifetime.</summary>
public sealed record AppletSession(
    string FriendlyName,
    int LcdType,
    int Generation,
    DateTimeOffset StartedAt);
