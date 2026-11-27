namespace G19Control.LcdSdk;

/// <summary>
/// Optional opt-out for a plugin page: the host keeps global background layers from removing a
/// colour on this page. Implement it on the same class as <see cref="ILcdPlugin"/>; no host
/// configuration, layer dialog or debug build is needed. Plugins that do not implement it keep the
/// current behaviour and may still be keyed when a background layer is enabled.
/// </summary>
/// <remarks>
/// This is an additive contract. Existing plugins are unaffected, and the host reads the value on
/// every compositing pass so a plugin can react to its own settings at runtime.
/// </remarks>
public interface ILcdSuppressBackgroundRemoval
{
    /// <summary>
    /// <see langword="true"/> to protect this plugin's page from automatic background removal;
    /// <see langword="false"/> to allow the normal global-layer behaviour.
    /// </summary>
    bool SuppressBackgroundRemoval { get; }
}

/// <summary>Host-side evaluation of the optional background-removal opt-out.</summary>
public static class LcdPluginBackgroundPolicy
{
    /// <summary>
    /// Returns <see langword="true"/> only when <paramref name="plugin"/> explicitly opts out.
    /// A failing getter is treated as an opt-out so a broken policy cannot strip the plugin's frame.
    /// </summary>
    public static bool Suppresses(ILcdPlugin? plugin)
    {
        if (plugin is not ILcdSuppressBackgroundRemoval policy)
            return false;

        try
        {
            return policy.SuppressBackgroundRemoval;
        }
        catch
        {
            return true;
        }
    }
}
