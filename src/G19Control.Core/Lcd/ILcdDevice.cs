namespace G19Control.Core.Lcd;

/// <summary>Selects the LCD writer used by <see cref="G19Device"/> and the GUI.</summary>
public enum LcdTransportKind
{
    /// <summary>Prefer libusbK, fall back to the signed <see cref="LGPBTDD"/> driver.</summary>
    Auto,

    /// <summary>Fallback through the Logitech-signed <c>LGPBTDD</c> driver on <c>C229 MI_00</c>.</summary>
    LGPBTDD,

    /// <summary>Standard libusbK driver on <c>C229 MI_00</c>.</summary>
    LibusbK,
}

/// <summary>
/// Transport surface needed by the LCD frame pump and the brightness setting. Both the
/// libusbK standard writer and the LGPBTDD fallback writer implement it so the rest of the app
/// does not depend on a particular driver.
/// </summary>
public interface ILcdDevice : IDisposable
{
    /// <summary>Identity reported by or derived from the LCD interface.</summary>
    LcdInfo Info { get; }

    /// <summary>Native interface path of the open node, for diagnostics.</summary>
    string InterfacePath { get; }

    /// <summary>True while the native handle is usable.</summary>
    bool IsOpen { get; }

    /// <summary>Sends a complete 154112 byte frame in one transfer.</summary>
    void SendFrame(LcdFrame frame);

    /// <summary>Sends a complete 154112 byte frame in one transfer.</summary>
    void SendFrame(byte[] frame);

    /// <summary>Sends a complete 154112 byte frame in one transfer.</summary>
    void SendFrame(ReadOnlySpan<byte> frame);

    /// <summary>Sets the LCD backlight brightness, 0-100.</summary>
    bool SetBrightness(int percent);
}
