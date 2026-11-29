using G19Control.Core.Events;

namespace G19Control.LcdSdk;

/// <summary>
/// Optional receiver for normalized host events. Implement it on the plugin class; delivery runs on
/// a host background thread, so keep the handler short and publish results by invalidating render.
/// </summary>
public interface ILcdHostEventReceiver
{
    void OnHostEvent(LcdHostEvent evt);
}

/// <summary>
/// Optional host service for plugins that trigger their own events. Cast the host reference from
/// <see cref="ILcdPluginLifecycle.Initialize"/> to this interface; plugins that ignore it are
/// unaffected.
/// </summary>
public interface ILcdEventHost
{
    /// <summary>Publishes a plugin event through the host bus.</summary>
    void PublishEvent(string name, string? payload = null);
}
