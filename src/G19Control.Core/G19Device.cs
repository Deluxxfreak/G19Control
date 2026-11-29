using G19Control.Core.Devices;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;
using G19Control.Core.Lighting;

namespace G19Control.Core;

/// <summary>
/// Facade over one attached G19: LCD, keyboard lighting and the G-/M-key event stream.
/// Every part is optional, so the object is still usable when, for example, LGS holds
/// the LCD node or the vendor collection cannot be opened.
/// </summary>
public sealed class G19Device : IDisposable
{
    private readonly HidDevice? _keyDevice;
    private readonly WinUsbKeyDevice? _winUsbKeys;
    private readonly G19KeyDecoder _decoder = new();
    private readonly LcdTransportKind _requestedLcdTransport;
    private LcdTransportKind _lcdTransport;
    private ILcdDevice? _lcd;
    private bool _disposed;

    private G19Device(
        ILcdDevice? lcd,
        KeyboardLighting? lighting,
        HidDevice? keyDevice,
        WinUsbKeyDevice? winUsbKeys,
        LcdTransportKind lcdTransport,
        LcdTransportKind requestedLcdTransport)
    {
        _lcd = lcd;
        _lcdTransport = lcdTransport;
        _requestedLcdTransport = requestedLcdTransport;
        Lighting = lighting;
        _keyDevice = keyDevice;
        _winUsbKeys = winUsbKeys;

        if (keyDevice is not null)
            keyDevice.Lost += _ => Lost?.Invoke();

        if (winUsbKeys is not null)
        {
            winUsbKeys.KeyChanged += keyEvent => KeyChanged?.Invoke(keyEvent);
            winUsbKeys.Lost += () => Lost?.Invoke();
        }

        if (lcd is LibusbKDevice libusbk)
            libusbk.Lost += () => Lost?.Invoke();
    }

    public ILcdDevice? Lcd => _lcd;

    /// <summary>Transport actually selected for the open LCD node.</summary>
    public LcdTransportKind LcdTransport => _lcdTransport;

    public KeyboardLighting? Lighting { get; }

    /// <summary>Onboard pattern tester on the shared write-capable HID handle, if available.</summary>
    public OnboardMemoryTester? Onboard => Lighting?.Onboard;

    /// <summary>Transport for the full 64 KiB onboard image, if the write-capable handle is open.</summary>
    public HidOnboardMemoryAccess? OnboardMemory => Lighting?.OnboardMemory;

    public bool HasLcd => _lcd is { IsOpen: true };

    public bool HasLighting => Lighting is not null;

    /// <summary>
    /// True when the libusbK display handle is open and can read the LCD navigation keys
    /// from interrupt-IN <c>0x81</c>. The LGPBTDD path does not expose that endpoint.
    /// </summary>
    public bool HasLcdNavKeys => _lcd is LibusbKDevice { IsOpen: true };

    public bool HasKeyInput => _keyDevice is not null || _winUsbKeys is not null || HasLcdNavKeys;

    /// <summary>True when at least one part of the keyboard could be opened.</summary>
    public bool HasAny => HasLcd || HasLighting || HasKeyInput;

    /// <summary>
    /// Raised on a background thread when the keyboard disappears (standby, unplug, driver
    /// restart). The owner has to throw this object away and open a new one.
    /// </summary>
    public event Action? Lost;

    /// <summary>Raised on the reader thread for every G-/M-key transition.</summary>
    public event Action<G19KeyEvent>? KeyChanged;

    /// <summary>True when any G19 interface node is currently present.</summary>
    public static bool IsPresent => IsPresentFor(LcdTransportKind.Auto);

    /// <summary>
    /// True when an interface node for the selected LCD transport or for the key device is
    /// present. Auto checks both display drivers; an explicit choice stays exclusive.
    /// </summary>
    public static bool IsPresentFor(LcdTransportKind lcdTransport) =>
        IsLcdPresent(lcdTransport)
        || HidEnumerator.EnumerateG19().Any(d => d.ProductId == DeviceIds.G19HubProductId);

    /// <summary>True when the selected LCD driver has a matching device node.</summary>
    public static bool IsLcdPresent(LcdTransportKind lcdTransport) => lcdTransport switch
    {
        LcdTransportKind.LibusbK => LibusbKDevice.IsPresent,
        LcdTransportKind.Auto => LcdDevice.IsPresent || LibusbKDevice.IsPresent,
        _ => LcdDevice.IsPresent,
    };

    public static G19Device Open(LcdTransportKind lcdTransport = LcdTransportKind.Auto)
    {
        var lcd = OpenLcd(lcdTransport, out var actualTransport);
        KeyboardLighting.TryOpen(out var lighting);

        HidDevice? keys = null;
        var keyInfo = HidEnumerator.EnumerateG19()
            .Where(d => d.ProductId == DeviceIds.G19HubProductId)
            .FirstOrDefault(d => d.InputReportIds.Contains(G19KeyMap.KeyReportId));

        if (keyInfo is not null && HidDevice.TryOpen(keyInfo, out var device))
            keys = device;

        // With WinUSB bound to MI_01 the HID vendor collection is gone. Read the
        // same report 0x02 directly from interrupt-IN endpoint 0x83 instead.
        WinUsbKeyDevice? winUsbKeys = null;
        if (keys is null)
            winUsbKeys = WinUsbKeyDevice.TryOpen(out _);

        return new G19Device(lcd, lighting, keys, winUsbKeys, actualTransport, lcdTransport);
    }

    /// <summary>
    /// Opens the LCD node on an existing object, for the case where it was held by another
    /// program at startup (LGS) and has been released since.
    /// </summary>
    public bool TryAttachLcd()
    {
        if (HasLcd)
            return false;

        _lcd?.Dispose();
        _lcd = null;

        var lcd = OpenLcd(_requestedLcdTransport, out var actualTransport);
        if (lcd is null)
            return false;

        _lcd = lcd;
        _lcdTransport = actualTransport;
        return true;
    }

    /// <summary>
    /// Opens the requested transport. Auto prefers libusbK and only tries the signed LGPBTDD
    /// driver when no usable libusbK display is available.
    /// </summary>
    private static ILcdDevice? OpenLcd(LcdTransportKind requested, out LcdTransportKind actual)
    {
        if (requested != LcdTransportKind.Auto)
        {
            actual = requested;
            return OpenSingle(actual);
        }

        var libusbKPresent = LibusbKDevice.IsPresent;
        if (libusbKPresent)
        {
            var standardDevice = OpenSingle(LcdTransportKind.LibusbK);
            if (standardDevice is not null)
            {
                actual = LcdTransportKind.LibusbK;
                return standardDevice;
            }
        }

        if (LcdDevice.IsPresent)
        {
            var fallbackDevice = OpenSingle(LcdTransportKind.LGPBTDD);
            if (fallbackDevice is not null)
            {
                actual = LcdTransportKind.LGPBTDD;
                return fallbackDevice;
            }
        }

        actual = libusbKPresent ? LcdTransportKind.LibusbK : LcdTransportKind.LGPBTDD;
        return null;
    }

    private static ILcdDevice? OpenSingle(LcdTransportKind transport)
    {
        if (transport == LcdTransportKind.LGPBTDD)
        {
            LcdDevice.TryOpen(out var device);
            return device;
        }

        try
        {
            return LibusbKDevice.Open();
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts decoding report 0x02 into <see cref="KeyChanged"/> events. When the display uses
    /// libusbK, the seven LCD navigation keys are read from endpoint 0x81 as well; pass
    /// <see langword="false"/> when the Logitech LCD SDK already delivers those keys.
    /// </summary>
    public void StartKeyMonitor(bool includeLcdNavKeys = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _keyDevice?.StartReading(OnReport);
        _winUsbKeys?.StartReading();

        if (includeLcdNavKeys)
            StartLcdNavKeyMonitor();
    }

    /// <summary>
    /// Starts only the LCD navigation reader for a display that was attached after
    /// <see cref="StartKeyMonitor"/> had already run. The keyboard readers stay untouched because
    /// they are already active; the reader itself is idempotent, so a second call is harmless.
    /// </summary>
    public void StartLcdNavKeyMonitor()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_lcd is LibusbKDevice libusbk)
            libusbk.StartNavKeyMonitor(keyEvent => KeyChanged?.Invoke(keyEvent));
    }

    private void OnReport(HidReport report)
    {
        if (report.ReportId != G19KeyMap.KeyReportId)
            return;

        foreach (var keyEvent in _decoder.Decode(report.Data, report.Timestamp))
            KeyChanged?.Invoke(keyEvent);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _keyDevice?.Dispose();
        _winUsbKeys?.Dispose();
        Lighting?.Dispose();
        _lcd?.Dispose();
    }
}
