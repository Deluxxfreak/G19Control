namespace G19Control.Core.Keys;

/// <summary>
/// Maps the Windows multimedia keys to the same media commands as the LCD navigation keys.
/// Only key-downs are routed; the caller stays responsible for letting Windows perform the key's
/// original function (system volume, media transport) instead of swallowing it.
/// </summary>
public static class MediaKeyRouter
{
    public const int VkVolumeMute = 0xAD;
    public const int VkVolumeDown = 0xAE;
    public const int VkVolumeUp = 0xAF;
    public const int VkMediaNext = 0xB0;
    public const int VkMediaPrevious = 0xB1;
    public const int VkMediaStop = 0xB2;
    public const int VkMediaPlayPause = 0xB3;

    /// <summary>Returns the media command for a virtual key, or <see cref="LcdMediaAction.None"/>.</summary>
    public static LcdMediaAction Route(int virtualKey) => virtualKey switch
    {
        VkVolumeUp => LcdMediaAction.VolumeUp,
        VkVolumeDown => LcdMediaAction.VolumeDown,
        VkVolumeMute => LcdMediaAction.Mute,
        VkMediaPlayPause => LcdMediaAction.PlayPause,
        VkMediaStop => LcdMediaAction.Stop,
        VkMediaPrevious => LcdMediaAction.Previous,
        VkMediaNext => LcdMediaAction.Next,
        _ => LcdMediaAction.None,
    };

    /// <summary>True when the key is one of the multimedia keys handled by the router.</summary>
    public static bool IsMediaKey(int virtualKey) => Route(virtualKey) != LcdMediaAction.None;

    // APPCOMMAND_* codes delivered in the high word of WM_APPCOMMAND's lParam. Many multimedia
    // keyboards report transport/volume keys this way instead of (or in addition to) a VK code.
    public const int AppCommandVolumeMute = 8;
    public const int AppCommandVolumeDown = 9;
    public const int AppCommandVolumeUp = 10;
    public const int AppCommandMediaNext = 11;
    public const int AppCommandMediaPrevious = 12;
    public const int AppCommandMediaStop = 13;
    public const int AppCommandMediaPlayPause = 14;

    /// <summary>Maps an APPCOMMAND_* code to the same command as the virtual key.</summary>
    public static LcdMediaAction RouteAppCommand(int appCommand) => appCommand switch
    {
        AppCommandVolumeUp => LcdMediaAction.VolumeUp,
        AppCommandVolumeDown => LcdMediaAction.VolumeDown,
        AppCommandVolumeMute => LcdMediaAction.Mute,
        AppCommandMediaPlayPause => LcdMediaAction.PlayPause,
        AppCommandMediaStop => LcdMediaAction.Stop,
        AppCommandMediaPrevious => LcdMediaAction.Previous,
        AppCommandMediaNext => LcdMediaAction.Next,
        _ => LcdMediaAction.None,
    };
}
