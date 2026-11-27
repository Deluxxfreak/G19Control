namespace G19Control.Core.Devices;

/// <summary>
/// Device-driven UI decisions. This is plain data so it can be tested without WPF; the shell
/// only applies the flags to controls. An absent capability hides a feature instead of showing
/// a dead control.
/// </summary>
public sealed record DeviceUiPolicy(
    bool ShowDisplay,
    int DisplayWidth,
    int DisplayHeight,
    bool IsColorDisplay,
    bool ShowLcdEditor,
    bool ShowLcdButtonsHint,
    bool ShowCapture,
    bool ShowOnboard,
    bool ShowLgsApplet,
    bool ShowBacklightCard,
    bool ShowDisplayBrightness,
    bool ShowKeyBrightness,
    bool ShowRgbPicker,
    bool ShowFixedBacklightHint,
    bool ShowModeKeys,
    int ModeKeyCount,
    bool ShowGKeys,
    int GKeyCount,
    string Summary)
{
    public static DeviceUiPolicy For(DeviceCapabilities capabilities)
    {
        var display = capabilities.Display;
        var keys = capabilities.Keys;
        var lighting = capabilities.Lighting;
        var showDisplay = display.Present
            && capabilities.Supports(CapabilityOperation.DisplayOutput) == OperationSupport.Supported;

        var showBacklight = lighting.HasLight
            || capabilities.Supports(CapabilityOperation.BacklightColor) == OperationSupport.Supported
            || capabilities.Supports(CapabilityOperation.ModeLeds) == OperationSupport.Supported;

        var showFixedHint = lighting.Backlight is LightingKind.Fixed or LightingKind.SingleColor;

        return new DeviceUiPolicy(
            ShowDisplay: showDisplay,
            DisplayWidth: showDisplay ? display.Width : 0,
            DisplayHeight: showDisplay ? display.Height : 0,
            IsColorDisplay: showDisplay && display.IsColor,
            ShowLcdEditor: showDisplay,
            ShowLcdButtonsHint: showDisplay && keys.HasLcdButtons,
            ShowCapture: showDisplay,
            ShowOnboard: capabilities.Supports(CapabilityOperation.OnboardMemory) == OperationSupport.Supported,
            // The shim only composes colour frames. Offer the applet target exclusively on a
            // device with a usable colour display; no model-name branching is involved.
            ShowLgsApplet: showDisplay && display.IsColor,
            ShowBacklightCard: showBacklight,
            ShowDisplayBrightness: showDisplay
                && capabilities.Supports(CapabilityOperation.DisplayBrightness) == OperationSupport.Supported,
            ShowKeyBrightness: lighting.AllowsUserColor
                && capabilities.Supports(CapabilityOperation.BacklightColor) == OperationSupport.Supported,
            ShowRgbPicker: lighting.AllowsUserColor
                && capabilities.Supports(CapabilityOperation.BacklightColor) == OperationSupport.Supported,
            ShowFixedBacklightHint: showFixedHint,
            ShowModeKeys: keys.ModeKeyCount > 0
                && capabilities.Supports(CapabilityOperation.ModeKeys) == OperationSupport.Supported,
            ModeKeyCount: keys.ModeKeyCount,
            ShowGKeys: keys.GKeyCount > 0
                && capabilities.Supports(CapabilityOperation.GKeys) == OperationSupport.Supported,
            GKeyCount: keys.GKeyCount,
            Summary: capabilities.Summary);
    }
}
