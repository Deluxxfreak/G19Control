using G19Control.LgsShim;

namespace G19Control.LgsIpc;

// Wire format shared with tests/native/lgs-applet-bridge/lgLcdApi.c. Keep the values in sync.
/// <summary>Request codes of the local LgLcdApi compatibility transport.</summary>
public enum LgsIpcCode : uint
{
    Init = 1,
    DeInit = 2,
    Connect = 3,
    Open = 4,
    Close = 5,
    Disconnect = 6,
    ReadButtons = 7,
    UpdateBitmap = 8,
    SetForeground = 9,
    Diagnostics = 10,
    /// <summary>Applet reported that it registered the SDK OnConfigure callback.</summary>
    ConfigureAvailable = 11,
}

/// <summary>Fixed wire constants; the native client uses the same magic and sizes.</summary>
public static class LgsIpcProtocol
{
    public const uint Magic = 0x4731394C; // 'G19L'
    public const int HeaderSize = 12;
    public const int ResponseHeaderSize = 20;
    public const int MaxPayload = 320 * 240 * 4 + 16;

    /// <summary>
    /// High bit of the request code. Keyed requests carry a 4-byte applet session key in front of
    /// their payload; unkeyed requests keep the original wire format for legacy callers and tests.
    /// </summary>
    public const uint KeyedFlag = 0x8000_0000u;

    /// <summary>
    /// Bits in the value of a successful UpdateBitmap response. Applets do not poll SDK buttons,
    /// so the frame response is the only reliable host-to-applet event channel that invents neither
    /// an SDK button nor a second transport. Both events can be delivered in the same frame.
    /// </summary>
    public const int ConfigureRequestedFlag = unchecked((int)0x8000_0000);
    public const int ButtonMaskFlag = 0x4000_0000;
    public const int ButtonMaskBits = 0x0000_FFFF;

    /// <summary>Encodes one optional configure request and one optional SDK button snapshot.</summary>
    public static int EncodeEventValue(bool configureRequested, int? buttonMask) =>
        (configureRequested ? ConfigureRequestedFlag : 0)
        | (buttonMask is { } mask ? ButtonMaskFlag | (mask & ButtonMaskBits) : 0);

    /// <summary>Reads the SDK button snapshot from an UpdateBitmap response value.</summary>
    public static bool TryGetButtonMask(int value, out int mask)
    {
        var present = (value & ButtonMaskFlag) != 0;
        mask = present ? value & ButtonMaskBits : 0;
        return present;
    }

    // Historic Win32 errors used by the Logitech LCD SDK. They are returned to the applet instead
    // of a managed exception, and the detailed message stays in the shim's error log.
    public const int Success = 0;
    public const int ErrorInvalidParameter = 87;
    public const int ErrorServiceNotActive = 1062;
    public const int ErrorDeviceNotConnected = 1167;
    public const int ErrorAlreadyInitialized = 1247;

    public static string DefaultPipeName => @"G19Control.LgsApplet";

    /// <summary>
    /// Stable identity of one LGS applet registration inside a process. LGS can register several
    /// applets from one EXE (LCDClock.exe contains both the clock and the performance monitor),
    /// so the process id alone cannot identify an applet.
    /// </summary>
    public static uint ComputeSessionKey(string friendlyName)
    {
        uint hash = 2166136261u;
        foreach (var value in System.Text.Encoding.UTF8.GetBytes(friendlyName))
        {
            hash ^= value;
            hash *= 16777619u;
        }

        return hash == 0 ? 1u : hash;
    }

    /// <summary>Maps a shim error kind to the SDK error the applet can understand.</summary>
    public static int ToSdkError(LgsSdkError kind) => kind switch
    {
        LgsSdkError.None => Success,
        LgsSdkError.NotInitialized => ErrorServiceNotActive,
        LgsSdkError.DeviceNotSupported => ErrorDeviceNotConnected,
        LgsSdkError.InvalidArgument => ErrorInvalidParameter,
        LgsSdkError.UnsupportedOperation => ErrorInvalidParameter,
        LgsSdkError.CallFailed => ErrorDeviceNotConnected,
        LgsSdkError.ConnectionLost => ErrorDeviceNotConnected,
        _ => ErrorDeviceNotConnected,
    };
}
