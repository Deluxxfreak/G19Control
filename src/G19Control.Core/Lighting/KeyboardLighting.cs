using G19Control.Core.Devices;

namespace G19Control.Core.Lighting;

/// <summary>One of the four M-states of the G19 (three profiles plus macro recording).</summary>
public enum MacroState
{
    M1,
    M2,
    M3,
    MR,
}

/// <summary>
/// Keyboard backlight colour and M-state LEDs. Both are plain HID feature reports on
/// <c>C229 MI_01/COL02</c>, so no driver change and no administrator rights are needed.
/// </summary>
public sealed class KeyboardLighting : IDisposable
{
    /// <summary>Feature report holding the current M-state RGB colour (3 bytes).</summary>
    public const byte ColorFeatureId = 0x07;

    /// <summary>Feature report holding the active M-state LED mask (1 byte).</summary>
    public const byte StateFeatureId = 0x05;

    private readonly HidDevice _device;
    private readonly object _sync = new();
    private bool _disposed;

    private KeyboardLighting(HidDevice device)
    {
        _device = device;
        Onboard = new OnboardMemoryTester(device, _sync, 254);
        OnboardMemory = new HidOnboardMemoryAccess(device, _sync);
    }

    public string Collection => _device.Info.ShortId;

    /// <summary>Shared feature-report lock and the write-capable handle for onboard diagnostics.</summary>
    internal object SyncRoot => _sync;

    /// <summary>Pattern read/write test for scratch page 254. Never writes profile data.</summary>
    public OnboardMemoryTester Onboard { get; }

    /// <summary>Full 64 KiB onboard transport used by the profile container sync service.</summary>
    public HidOnboardMemoryAccess OnboardMemory { get; }

    public static bool TryOpen(out KeyboardLighting? lighting)
    {
        lighting = null;

        var info = HidEnumerator.EnumerateG19()
            .Where(d => d.ProductId == DeviceIds.G19HubProductId)
            .Where(d => d.FeatureReportByteLength > 1)
            .OrderByDescending(d => d.FeatureReportByteLength)
            .FirstOrDefault();

        if (info is null || !HidDevice.TryOpen(info, out var device, writeAccess: true) || device is null)
            return false;

        lighting = new KeyboardLighting(device);
        return true;
    }

    public static byte MaskOf(MacroState state) => state switch
    {
        MacroState.M1 => 0x80,
        MacroState.M2 => 0x40,
        MacroState.M3 => 0x20,
        MacroState.MR => 0x10,
        _ => 0x00,
    };

    /// <summary>All four M-state LEDs (M1, M2, M3 and MR) at once.</summary>
    public const byte AllLedMask = 0xF0;

    /// <summary>
    /// LED mask for a profile number 0-15 in binary: bit 0 = M1, 1 = M2, 2 = M3, 3 = MR.
    /// </summary>
    public static byte MaskOfNumber(int number)
    {
        var value = Math.Clamp(number, 0, 15);

        return (byte)(
            ((value & 1) != 0 ? 0x80 : 0) |
            ((value & 2) != 0 ? 0x40 : 0) |
            ((value & 4) != 0 ? 0x20 : 0) |
            ((value & 8) != 0 ? 0x10 : 0));
    }

    /// <summary>
    /// LED mask for one decimal digit 0-9 in binary. Zero lights all four LEDs, because "all
    /// off" is already the pause between two digits; a real digit can never be 15, so the
    /// pattern stays unambiguous.
    /// </summary>
    public static byte MaskOfDigit(int digit) => digit == 0 ? AllLedMask : MaskOfNumber(digit);

    public bool SetBacklight(byte red, byte green, byte blue) =>
        WriteFeature(ColorFeatureId, red, green, blue);

    public bool SetBacklight(ushort rgb565) =>
        WriteFeature(ColorFeatureId, Rgb565Bytes(rgb565));

    public bool SetMacroState(MacroState state) => SetMacroMask(MaskOf(state));

    public bool SetMacroMask(byte mask) => WriteFeature(StateFeatureId, mask);

    public bool SetMacroLedsOff() => SetMacroMask(0x00);

    /// <summary>Reads the colour currently stored in the keyboard, or null if unavailable.</summary>
    public (byte R, byte G, byte B)? GetBacklight()
    {
        lock (_sync)
        {
            var report = _device.GetFeature(ColorFeatureId);
            return report is { Length: >= 3 } ? (report[1], report[2], report[3]) : null;
        }
    }

    /// <summary>Reads the active M-state LED mask, or null if unavailable.</summary>
    public byte? GetMacroMask()
    {
        lock (_sync)
        {
            var report = _device.GetFeature(StateFeatureId);
            return report is { Length: >= 2 } ? report[1] : null;
        }
    }

    private static byte[] Rgb565Bytes(ushort value)
    {
        var (r, g, b) = Lcd.Rgb565.ToRgb(value);
        return [r, g, b];
    }

    private bool WriteFeature(byte reportId, params byte[] payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var report = new byte[Math.Max(_device.Info.FeatureReportByteLength, payload.Length + 1)];
        report[0] = reportId;
        payload.CopyTo(report, 1);

        lock (_sync)
            return _device.SetFeature(report);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _device.Dispose();
    }
}
