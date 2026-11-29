namespace G19Control.Core.Devices;

/// <summary>Known identifiers of the G19 hardware stack.</summary>
public static class DeviceIds
{
    public const ushort LogitechVendorId = 0x046D;

    /// <summary>G19 "hub" composite device: LCD (MI_00), G-keys/M-keys (MI_01).</summary>
    public const ushort G19HubProductId = 0xC229;

    /// <summary>G19 keyboard part: boot keyboard and consumer control.</summary>
    public const ushort G19KeyboardProductId = 0xC228;

    /// <summary>Logitech virtual keyboard used by LGS (and G HUB, different driver).</summary>
    public const ushort VirtualKeyboardProductId = 0xC232;

    /// <summary>Device interface GUID exposed by LGPBTDD for the LCD (C229 MI_00).</summary>
    public static readonly Guid LcdInterfaceClass = new("2bec5c5f-b819-4701-b40f-a3ad987e21de");
}
