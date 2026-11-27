namespace G19Control.LgsShim;

/// <summary>
/// Export surface of the Logitech LCD SDK that is actually documented in this repository: the
/// six names used by G19Control plus color title/text from <c>g19hid lcdkeys</c>. Other exports
/// of the original DLL are intentionally absent; no ABI is invented.
/// </summary>
public static class SdkExportTable
{
    public static IReadOnlyList<SdkExportDefinition> Exports { get; } =
    [
        new("LogiLcdInit", "bool (wchar_t* friendlyName, int lcdType)", true),
        new("LogiLcdIsConnected", "bool (int lcdType)", true),
        new("LogiLcdIsButtonPressed", "bool (int button)", true),
        new("LogiLcdColorSetBackground", "bool (void* bitmap)", true),
        new("LogiLcdColorSetTitle", "bool (wchar_t* text, int red, int green, int blue)", true),
        new("LogiLcdColorSetText", "bool (int line, wchar_t* text, int red, int green, int blue)", true),
        new("LogiLcdUpdate", "void ()", true),
        new("LogiLcdShutdown", "void ()", true),
    ];

    /// <summary>
    /// Returns a managed delegate for one documented export, bound to one shim instance. Callers
    /// can publish these delegates through their own host mechanism; the shim itself never loads
    /// a DLL or registers a native export.
    /// </summary>
    public static bool TryGetDelegate(LgsSdkShim shim, string exportName, out Delegate? target)
    {
        ArgumentNullException.ThrowIfNull(shim);
        target = exportName switch
        {
            "LogiLcdInit" => new LogiLcdInitDelegate(shim.Initialize),
            "LogiLcdIsConnected" => new LogiLcdIsConnectedDelegate(shim.IsConnected),
            "LogiLcdIsButtonPressed" => new LogiLcdIsButtonPressedDelegate(shim.IsButtonPressed),
            "LogiLcdColorSetBackground" => new LogiLcdSetBackgroundDelegate(shim.SetColorBackground),
            "LogiLcdColorSetTitle" => new LogiLcdColorSetTitleDelegate(shim.SetColorTitle),
            "LogiLcdColorSetText" => new LogiLcdColorSetTextDelegate(shim.SetColorText),
            "LogiLcdUpdate" => new LogiLcdUpdateDelegate(shim.Update),
            "LogiLcdShutdown" => new LogiLcdShutdownDelegate(shim.Shutdown),
            _ => null,
        };
        return target is not null;
    }

    public static bool IsDocumented(string exportName) => Exports.Any(e => e.Name == exportName);
}
