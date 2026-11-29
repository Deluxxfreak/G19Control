using G19Control.Localization;
using G19Control.Core.Devices;

namespace G19Control.Core.Compatibility;

/// <summary>
/// Device-free backend for shim tests. It models the capabilities of the supplied profile and
/// records every SDK translation; no driver, file or hardware is touched.
/// </summary>
public sealed class FakeLgsCompatBackend : ILgsCompatBackend, ILgsCompatInput
{
    private readonly object _gate = new();
    private int _buttonMask;
    private bool _disposed;

    public FakeLgsCompatBackend(DeviceCapabilities? capabilities = null)
    {
        Capabilities = capabilities ?? DeviceProfiles.G19;
    }

    public DeviceCapabilities Capabilities { get; }

    public bool IsConnected { get; private set; }

    public bool IsAppletActive { get; private set; }

    public string? FriendlyName { get; private set; }

    public int AppletGeneration { get; private set; }

    public int UpdateCount { get; private set; }

    /// <summary>Every translated call, in order. Used by the headless shim test.</summary>
    public List<string> Calls { get; } = [];

    public byte[]? LastColorBackground { get; private set; }

    public string? LastTitle { get; private set; }

    public Dictionary<int, string> TextLines { get; } = [];

    public (byte R, byte G, byte B)? LastBacklight { get; private set; }

    public bool[] ModeLeds { get; } = new bool[4];

    /// <summary>Injects one failing Update to test error propagation.</summary>
    public bool FailNextUpdate { get; set; }

    /// <summary>Injects one failing color-text call to test error propagation.</summary>
    public bool FailNextColorText { get; set; }

    public event Action<LcdButton, bool>? ButtonChanged;

    public event Action? ConnectionLost;

    public event Action<int, byte[]>? FrameArrived;

    public bool Initialize(string friendlyName, int lcdType, out string error)
    {
        lock (_gate)
        {
            Calls.Add($"init:{friendlyName}:{lcdType}");
            if (string.IsNullOrWhiteSpace(friendlyName))
            {
                error = Translator.T("Applet-Name leer");
                return false;
            }

            if (!Capabilities.Display.Present
                || Capabilities.Supports(CapabilityOperation.DisplayOutput) != OperationSupport.Supported)
            {
                error = Translator.T("Gerät hat kein nutzbares Display");
                return false;
            }

            if (!Capabilities.Display.IsColor && (lcdType & 2) != 0)
            {
                error = Translator.T("Gerät hat kein Farbdisplay");
                return false;
            }

            FriendlyName = friendlyName;
            IsConnected = true;
            IsAppletActive = true;
            AppletGeneration++;
            LastTitle = null;
            TextLines.Clear();
            _buttonMask = 0;
            error = "";
            return true;
        }
    }

    public void Shutdown()
    {
        lock (_gate)
        {
            Calls.Add("shutdown");
            if (!IsAppletActive)
                return;

            IsAppletActive = false;
            IsConnected = false;
            FriendlyName = null;
            AppletGeneration++;
            _buttonMask = 0;
        }
    }

    public bool SetMonoBackground(ReadOnlySpan<byte> bitmap, out string error)
    {
        Calls.Add("mono-background");
        error = Translator.T("Monochrom-Display wird von diesem Gerät nicht unterstützt");
        return false;
    }

    public bool SetMonoText(int line, string text, out string error)
    {
        Calls.Add("mono-text");
        error = Translator.T("Monochrom-Display wird von diesem Gerät nicht unterstützt");
        return false;
    }

    public bool SetColorBackground(ReadOnlySpan<byte> bitmap, out string error)
    {
        lock (_gate)
        {
            Calls.Add("color-background");
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            var required = Capabilities.Display.Width * Capabilities.Display.Height * 4;
            if (bitmap.Length < required)
            {
                error = Translator.TFormat($"Bitmap zu klein: {bitmap.Length} < {required}");
                return false;
            }

            LastColorBackground = bitmap[..required].ToArray();
            error = "";
            return true;
        }
    }

    public bool SetColorTitle(string title, byte red, byte green, byte blue, out string error)
    {
        lock (_gate)
        {
            Calls.Add("color-title");
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            LastTitle = title;
            error = "";
            return true;
        }
    }

    public bool SetColorText(int line, string text, byte red, byte green, byte blue, out string error)
    {
        lock (_gate)
        {
            Calls.Add("color-text");
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            if (FailNextColorText)
            {
                FailNextColorText = false;
                error = Translator.T("Simulierter Textfehler");
                return false;
            }

            TextLines[line] = text;
            error = "";
            return true;
        }
    }

    public bool Update(out string error)
    {
        byte[] snapshot;
        lock (_gate)
        {
            Calls.Add("update");
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            if (FailNextUpdate)
            {
                FailNextUpdate = false;
                error = Translator.T("Simulierter Übertragungsfehler");
                return false;
            }

            UpdateCount++;
            var required = Capabilities.Display.Width * Capabilities.Display.Height * 4;
            snapshot = LastColorBackground is { } source && source.Length >= required
                ? source[..required].ToArray()
                : new byte[required];
            error = "";
        }

        FrameArrived?.Invoke(AppletGeneration, snapshot);
        return true;
    }

    public bool IsButtonPressed(int sdkMask, out string error)
    {
        lock (_gate)
        {
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            var known = Capabilities.Display.Buttons
                .Any(b => b.SdkMask == sdkMask && b.HasSdkMask);
            if (!known)
            {
                error = Translator.TFormat($"Unbekannte SDK-Tastenmaske 0x{sdkMask:X6}");
                return false;
            }

            error = "";
            return (_buttonMask & sdkMask) != 0;
        }
    }

    public bool SetAsForegroundApp(bool foreground, out string error)
    {
        Calls.Add($"foreground:{foreground}");
        error = IsAppletActive ? "" : Translator.T("Kein aktives Applet");
        return IsAppletActive;
    }

    public bool SetBacklightColor(byte red, byte green, byte blue, out string error)
    {
        Calls.Add($"backlight:{red:X2}{green:X2}{blue:X2}");
        if (Capabilities.Supports(CapabilityOperation.BacklightColor) != OperationSupport.Supported
            || !Capabilities.Lighting.AllowsUserColor)
        {
            error = Translator.T("Keine frei wählbare RGB-Beleuchtung");
            return false;
        }

        LastBacklight = (red, green, blue);
        error = "";
        return true;
    }

    public bool SetModeLed(int index, bool on, out string error)
    {
        Calls.Add($"mode-led:{index}:{on}");
        if (index < 0 || index >= ModeLeds.Length
            || Capabilities.Supports(CapabilityOperation.ModeLeds) != OperationSupport.Supported)
        {
            error = Translator.T("M-LED nicht vorhanden");
            return false;
        }

        ModeLeds[index] = on;
        error = "";
        return true;
    }

    public void ReportButton(LcdButton button, bool down)
    {
        int mask;
        lock (_gate)
        {
            var definition = Capabilities.Display.Buttons.FirstOrDefault(b => b.Button == button);
            if (!definition.HasSdkMask)
                return;

            mask = definition.SdkMask!.Value;
            _buttonMask = down ? _buttonMask | mask : _buttonMask & ~mask;
        }

        ButtonChanged?.Invoke(button, down);
    }

    public void ReportConnectionLost()
    {
        lock (_gate)
        {
            IsConnected = false;
            IsAppletActive = false;
        }

        ConnectionLost?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Shutdown();
    }
}
