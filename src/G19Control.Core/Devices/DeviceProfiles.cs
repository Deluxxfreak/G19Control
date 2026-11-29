using G19Control.Localization;
namespace G19Control.Core.Devices;

/// <summary>
/// Central registry of device profiles. Only facts already documented in this repository are
/// encoded here. A profile never advertises a capability that has not been verified.
/// </summary>
public static class DeviceProfiles
{
    private static readonly LcdButtonDefinition[] G19LcdButtons =
    [
        new(LcdButton.Up, 0x001000, "SDK-Maske hardwaregemessen 2026-11-19"),
        new(LcdButton.Down, 0x002000, "SDK-Maske hardwaregemessen 2026-11-19"),
        new(LcdButton.Left, 0x000100, "SDK-Maske hardwaregemessen 2026-11-19"),
        new(LcdButton.Right, 0x000200, "SDK-Maske hardwaregemessen 2026-11-19"),
        new(LcdButton.Menu, 0x004000, "SDK-Maske hardwaregemessen 2026-11-19"),
        new(LcdButton.Back, 0x000800, "SDK-Maske hardwaregemessen 2026-11-19"),
        new(LcdButton.Ok, 0x000400, "SDK-Maske hardwaregemessen 2026-11-19"),
        new(LcdButton.Settings, null, Translator.T("Hardwaretaste 0x01 auf C229 MI_00; keine SDK-Maske")),
    ];

    /// <summary>The reference device: LCD, keys, lighting and onboard storage verified.</summary>
    public static DeviceCapabilities G19 { get; } = new(
        new DeviceIdentity(DeviceIds.LogitechVendorId, DeviceIds.G19HubProductId,
            "G19", Translator.T("G19 LCD- und Makro-Interface (C229)")),
        DeviceSupportLevel.KnownTested,
        new DisplayCapabilities
        {
            Present = true,
            Width = 320,
            Height = 240,
            ColorMode = DisplayColorMode.Rgb565,
            BitsPerPixel = 16,
            PixelByteCount = 320 * 240 * 2,
            HeaderByteCount = 512,
            TransferByteCount = 512 + 320 * 240 * 2,
            IsColumnMajor = true,
            Buttons = G19LcdButtons,
        },
        new KeyCapabilities
        {
            GKeyCount = 12,
            ModeKeyCount = 3,
            HasRecordModeLed = true,
            HasLcdButtons = true,
        },
        new LightingCapabilities
        {
            Backlight = LightingKind.Rgb,
            HasDisplayBrightness = true,
            ModeLedCount = 4, // M1, M2, M3, MR
        },
        new Dictionary<CapabilityOperation, OperationSupport>
        {
            [CapabilityOperation.DisplayOutput] = OperationSupport.Supported,
            [CapabilityOperation.DisplayBrightness] = OperationSupport.Supported,
            [CapabilityOperation.LcdButtons] = OperationSupport.Supported,
            [CapabilityOperation.GKeys] = OperationSupport.Supported,
            [CapabilityOperation.ModeKeys] = OperationSupport.Supported,
            [CapabilityOperation.BacklightColor] = OperationSupport.Supported,
            [CapabilityOperation.ModeLeds] = OperationSupport.Supported,
            [CapabilityOperation.OnboardMemory] = OperationSupport.Supported,
        },
        new Dictionary<string, string>
        {
            ["FrameBytes"] = "154112",
            ["HeaderBytes"] = "512",
            ["OnboardBytes"] = "65536",
            ["GKeys"] = "12",
            ["ModeKeys"] = "3",
        },
        Translator.T("G19s wird in Fremdquellen mit derselben ID geführt, wurde hier nicht separat getestet."));

    /// <summary>Keyboard part of the G19 composite; no LCD or G-key function is claimed here.</summary>
    public static DeviceCapabilities G19Keyboard { get; } = new(
        new DeviceIdentity(DeviceIds.LogitechVendorId, DeviceIds.G19KeyboardProductId,
            "G19 keyboard", Translator.T("Tastaturteil des G19 (C228)")),
        DeviceSupportLevel.DetectedPartial,
        DisplayCapabilities.None,
        KeyCapabilities.None,
        LightingCapabilities.None,
        new Dictionary<CapabilityOperation, OperationSupport>
        {
            [CapabilityOperation.GKeys] = OperationSupport.Unknown,
        },
        notes: Translator.T("Nur als Teil des Composite dokumentiert; keine eigenen LCD-/Beleuchtungsfunktionen belegt."));

    /// <summary>Virtual keyboard created by LGS; not used as a display or input source.</summary>
    public static DeviceCapabilities VirtualKeyboard { get; } = new(
        new DeviceIdentity(DeviceIds.LogitechVendorId, DeviceIds.VirtualKeyboardProductId,
            "Logitech virtual keyboard", Translator.T("Virtuelle Tastatur von LGS/G HUB (C232)")),
        DeviceSupportLevel.DetectedPartial,
        DisplayCapabilities.None,
        KeyCapabilities.None,
        LightingCapabilities.None,
        new Dictionary<CapabilityOperation, OperationSupport>(),
        notes: Translator.T("Erkannt, aber keine nutzbaren Funktionen für G19Control."));

    /// <summary>
    /// The wheel found in LCore analysis. Kept in the registry so it is never mistaken for a G19.
    /// </summary>
    public static DeviceCapabilities G29Wheel { get; } = new(
        new DeviceIdentity(DeviceIds.LogitechVendorId, 0xC24F,
            "G29", Translator.T("G29 Driving Force (C24F), kein LCD-Gerät")),
        DeviceSupportLevel.ProtocolUnderstood,
        DisplayCapabilities.None,
        KeyCapabilities.None,
        LightingCapabilities.None,
        new Dictionary<CapabilityOperation, OperationSupport>(),
        notes: Translator.T("13-Byte-HID-Report aus LCore-Statikanalyse; nicht am Gerät geprüft, kein LCD."));

    private static readonly Dictionary<(ushort VendorId, ushort ProductId), DeviceCapabilities> ById = new()
    {
        [(DeviceIds.LogitechVendorId, DeviceIds.G19HubProductId)] = G19,
        [(DeviceIds.LogitechVendorId, DeviceIds.G19KeyboardProductId)] = G19Keyboard,
        [(DeviceIds.LogitechVendorId, DeviceIds.VirtualKeyboardProductId)] = VirtualKeyboard,
        [(DeviceIds.LogitechVendorId, 0xC24F)] = G29Wheel,
    };

    /// <summary>All profiles with a hardware ID.</summary>
    public static IReadOnlyList<DeviceCapabilities> All => ById.Values.ToArray();

    /// <summary>
    /// Models mentioned only in external sources. They carry no ID and no capability, so they
    /// cannot be activated by accident.
    /// </summary>
    public static IReadOnlyList<string> UnverifiedModels { get; } =
    [
        Translator.T("G15 – nur Fremdquellen, keine eigenen IDs oder Messungen"),
        Translator.T("G510 – nur Fremdquellen, keine eigenen IDs oder Messungen"),
        Translator.T("G13 – nur Fremdquellen, keine eigenen IDs oder Messungen"),
        Translator.T("G19s – Fremdquellen nennen dieselbe ID wie G19, nicht separat geprüft"),
    ];

    public static bool TryResolve(ushort vendorId, ushort productId, out DeviceCapabilities profile)
    {
        if (ById.TryGetValue((vendorId, productId), out var found))
        {
            profile = found;
            return true;
        }

        // Always return a non-null, capability-free profile so callers cannot accidentally
        // dereference null after a failed lookup.
        profile = Resolve(vendorId, productId);
        return false;
    }

    /// <summary>Returns an explicit unknown profile instead of guessing capabilities.</summary>
    public static DeviceCapabilities Resolve(ushort vendorId, ushort productId) =>
        ById.TryGetValue((vendorId, productId), out var known)
            ? known
            : new DeviceCapabilities(
                new DeviceIdentity(vendorId, productId, Translator.T("Unbekannt"), Translator.T("Nicht in der Profilregistry")),
                DeviceSupportLevel.Unknown,
                DisplayCapabilities.None,
                KeyCapabilities.None,
                LightingCapabilities.None,
                new Dictionary<CapabilityOperation, OperationSupport>(),
                notes: Translator.T("Keine Fähigkeiten freigeschaltet."));
}
