using G19Control.Core.Devices;

namespace G19Control.LgsShim;

/// <summary>
/// Constants of the last frozen Logitech Gaming LCD SDK as observed in this repository. Values
/// are taken from the measured masks in <c>docs/research/lgs-lcd-channel-re.md</c> and the
/// P/Invoke signatures used by <c>g19hid lcdkeys</c> and <c>LgsLcdOutput</c>.
/// </summary>
public static class LgsSdk
{
    public const int TypeMono = 0x00000001;
    public const int TypeColor = 0x00000002;

    public const int ButtonLeft = 0x00000100;
    public const int ButtonRight = 0x00000200;
    public const int ButtonOk = 0x00000400;
    public const int ButtonCancel = 0x00000800;
    public const int ButtonUp = 0x00001000;
    public const int ButtonDown = 0x00002000;
    public const int ButtonMenu = 0x00004000;

    public const int BgraWidth = 320;
    public const int BgraHeight = 240;
    public const int BgraStride = BgraWidth * 4;
    public const int BgraByteCount = BgraStride * BgraHeight;

    // No monochrome bitmap geometry is claimed: no mono device is documented in this repository.

    public static int? MaskOf(LcdButton button) => button switch
    {
        LcdButton.Left => ButtonLeft,
        LcdButton.Right => ButtonRight,
        LcdButton.Ok => ButtonOk,
        LcdButton.Back => ButtonCancel,
        LcdButton.Up => ButtonUp,
        LcdButton.Down => ButtonDown,
        LcdButton.Menu => ButtonMenu,
        // Settings exists in hardware but the SDK never exposed a bit for it.
        _ => null,
    };

    public static bool IsKnownButtonMask(int mask) => mask is
        ButtonLeft or ButtonRight or ButtonOk or ButtonCancel or
        ButtonUp or ButtonDown or ButtonMenu;
}

/// <summary>
/// Reported cause of a failed shim call. The SDK itself mostly returns bool, so this value is
/// exposed to hosts and tests; it is not an invented SDK status code.
/// </summary>
public enum LgsSdkError
{
    None,
    InvalidArgument,
    NotInitialized,
    DeviceNotSupported,
    UnsupportedOperation,
    CallFailed,
    ConnectionLost,
}

/// <summary>One entry of the documented SDK export surface.</summary>
public readonly record struct SdkExportDefinition(string Name, string Signature, bool Implemented);
