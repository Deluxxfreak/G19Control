namespace G19Control.Core.Devices;

/// <summary>
/// How well a device profile is backed by evidence. Never use a higher level than the data
/// in this repository supports.
/// </summary>
public enum DeviceSupportLevel
{
    /// <summary>No usable information.</summary>
    Unknown,

    /// <summary>Protocol notes exist, but nothing was validated on the real device.</summary>
    ProtocolUnderstood,

    /// <summary>The device was detected, but only part of its interface is implemented.</summary>
    DetectedPartial,

    /// <summary>Implemented and validated on the real device.</summary>
    KnownTested,
}

/// <summary>Pixel format exposed by the display.</summary>
public enum DisplayColorMode
{
    None,
    Monochrome,
    Rgb565,
    Rgb888,
}

/// <summary>How much control the host has over keyboard illumination.</summary>
public enum LightingKind
{
    None,
    Fixed,
    SingleColor,
    Rgb,
}

/// <summary>Operations an application can ask for through the compatibility layer.</summary>
public enum CapabilityOperation
{
    DisplayOutput,
    DisplayBrightness,
    LcdButtons,
    GKeys,
    ModeKeys,
    BacklightColor,
    ModeLeds,
    OnboardMemory,
}

/// <summary>Result of querying one operation on a device profile.</summary>
public enum OperationSupport
{
    Unsupported,
    Unknown,
    Supported,
}

/// <summary>Navigation buttons of an LCD, independent of any SDK bit values.</summary>
public enum LcdButton
{
    Up,
    Down,
    Left,
    Right,
    Menu,
    Back,
    Ok,
    Settings,
}

/// <summary>Stable hardware identity of one USB function.</summary>
public readonly record struct DeviceIdentity(ushort VendorId, ushort ProductId, string Model, string Description)
{
    public string HardwareId => $"VID_{VendorId:X4}&PID_{ProductId:X4}";

    public override string ToString() => $"{Model} ({HardwareId})";
}

/// <summary>
/// One LCD button. <see cref="SdkMask"/> is the historic Logitech LCD SDK bit where one was
/// measured; a null value means the button exists in hardware but has no SDK bit.
/// </summary>
public readonly record struct LcdButtonDefinition(LcdButton Button, int? SdkMask, string Source)
{
    public bool HasSdkMask => SdkMask is > 0;
}

/// <summary>What the display of a device can actually do.</summary>
public sealed class DisplayCapabilities
{
    public bool Present { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public DisplayColorMode ColorMode { get; init; } = DisplayColorMode.None;

    public int BitsPerPixel { get; init; }

    /// <summary>Pixel area size in bytes, excluding any transport header.</summary>
    public int PixelByteCount { get; init; }

    /// <summary>Device transfer header in front of the pixels.</summary>
    public int HeaderByteCount { get; init; }

    /// <summary>Total byte count of one frame handed to the hardware abstraction.</summary>
    public int TransferByteCount { get; init; }

    /// <summary>True for the column-major layout used by the G19 display.</summary>
    public bool IsColumnMajor { get; init; }

    public IReadOnlyList<LcdButtonDefinition> Buttons { get; init; } = [];

    public bool IsColor => ColorMode is DisplayColorMode.Rgb565 or DisplayColorMode.Rgb888;

    public bool HasButtons => Buttons.Count > 0;

    public static DisplayCapabilities None { get; } = new();
}

/// <summary>G- and mode-key properties.</summary>
public sealed class KeyCapabilities
{
    public int GKeyCount { get; init; }

    public int ModeKeyCount { get; init; }

    /// <summary>True when a separate macro-record LED exists (MR on the G19).</summary>
    public bool HasRecordModeLed { get; init; }

    public bool HasLcdButtons { get; init; }

    public static KeyCapabilities None { get; } = new();
}

/// <summary>Illumination properties of the keyboard.</summary>
public sealed class LightingCapabilities
{
    public LightingKind Backlight { get; init; } = LightingKind.None;

    /// <summary>Separate LCD backlight brightness control.</summary>
    public bool HasDisplayBrightness { get; init; }

    public int ModeLedCount { get; init; }

    /// <summary>True only for freely selectable RGB colour.</summary>
    public bool AllowsUserColor => Backlight == LightingKind.Rgb;

    /// <summary>True when the hardware has any illuminated element.</summary>
    public bool HasLight => Backlight != LightingKind.None || ModeLedCount > 0;

    public static LightingCapabilities None { get; } = new();
}

/// <summary>
/// Complete, immutable description of one device. UI and compatibility code read this object;
/// they must not branch on model names.
/// </summary>
public sealed class DeviceCapabilities
{
    public DeviceCapabilities(
        DeviceIdentity identity,
        DeviceSupportLevel supportLevel,
        DisplayCapabilities display,
        KeyCapabilities keys,
        LightingCapabilities lighting,
        IReadOnlyDictionary<CapabilityOperation, OperationSupport> operations,
        IReadOnlyDictionary<string, string>? limits = null,
        string notes = "")
    {
        Identity = identity;
        SupportLevel = supportLevel;
        Display = display;
        Keys = keys;
        Lighting = lighting;
        Operations = operations;
        Limits = limits ?? new Dictionary<string, string>();
        Notes = notes;
    }

    public DeviceIdentity Identity { get; }

    public DeviceSupportLevel SupportLevel { get; }

    public DisplayCapabilities Display { get; }

    public KeyCapabilities Keys { get; }

    public LightingCapabilities Lighting { get; }

    public IReadOnlyDictionary<CapabilityOperation, OperationSupport> Operations { get; }

    /// <summary>Numeric or structural boundaries, e.g. the onboard image size.</summary>
    public IReadOnlyDictionary<string, string> Limits { get; }

    public string Notes { get; }

    public OperationSupport Supports(CapabilityOperation operation) =>
        Operations.TryGetValue(operation, out var support) ? support : OperationSupport.Unsupported;

    public string Summary => $"{Identity.Model} · {SupportLevel} · " +
        $"LCD {(Display.Present ? $"{Display.Width}x{Display.Height} {Display.ColorMode}" : "nein")} · " +
        $"G{Keys.GKeyCount}/M{Keys.ModeKeyCount} · Licht {Lighting.Backlight}";

    public override string ToString() => Summary;
}
