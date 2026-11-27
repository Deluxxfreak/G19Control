using System.Text.Json;

namespace G19Control.Core.Plugins.Python;

/// <summary>
/// Transport-neutral input snapshot for a Python child process. The App maps the SDK snapshot onto
/// these plain records so Core keeps no dependency on <c>G19Control.LcdSdk</c>.
/// </summary>
/// <param name="Events">Edge and longpress notifications in this batch, in chronological order.</param>
/// <param name="PressedKeys">All keys held at snapshot time.</param>
/// <param name="Held">Details for every held key, including hold duration.</param>
/// <param name="ProfileName">Name of the active profile, or an empty string.</param>
/// <param name="PageTitle">Title of the active LCD page.</param>
/// <param name="PageIndex">1-based index of the active page.</param>
/// <param name="PageCount">Total number of LCD pages.</param>
/// <param name="LcdConnected">Whether an LCD output is attached.</param>
/// <param name="IsActivePage">Whether the receiving plugin owns the visible page.</param>
/// <param name="LongPressThresholdMs">Host-wide longpress threshold in milliseconds.</param>
public sealed record PythonInputState(
    IReadOnlyList<PythonInputEvent> Events,
    IReadOnlyList<string> PressedKeys,
    IReadOnlyList<PythonKeyState> Held,
    string ProfileName,
    string PageTitle,
    int PageIndex,
    int PageCount,
    bool LcdConnected,
    bool IsActivePage,
    double LongPressThresholdMs);

/// <summary>One normalized input notification.</summary>
/// <param name="Key">Stable SDK key name, e.g. <c>LcdUp</c>.</param>
/// <param name="Kind"><c>Press</c>, <c>Release</c> or <c>LongPress</c>.</param>
/// <param name="Timestamp">UTC time of the notification, ISO 8601 round-trip.</param>
/// <param name="PressTimestamp">UTC time of the matching press.</param>
/// <param name="HeldMs">Milliseconds between press and notification.</param>
/// <param name="HardwareMask">Raw device mask of the causing report.</param>
public sealed record PythonInputEvent(
    string Key,
    string Kind,
    string Timestamp,
    string PressTimestamp,
    double HeldMs,
    ushort HardwareMask);

/// <summary>Current state of one held key.</summary>
/// <param name="Key">Stable SDK key name.</param>
/// <param name="HeldMs">Milliseconds the key has been held at snapshot time.</param>
/// <param name="IsLongPress">Whether the host threshold has been reached.</param>
/// <param name="HardwareMask">Raw mask of the press report.</param>
public sealed record PythonKeyState(
    string Key,
    double HeldMs,
    bool IsLongPress,
    ushort HardwareMask);

/// <summary>Serializes an input snapshot for the Python <c>g19_lcd.py</c> helper.</summary>
public static class PythonInputSerializer
{
    /// <summary>Protocol version of the input frame; increment on incompatible changes.</summary>
    public const int Version = 2;

    /// <summary>Writes one JSON payload for <see cref="PythonFrameProtocol.Input"/>.</summary>
    public static byte[] Serialize(PythonInputState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("protocol", Version);
            writer.WriteString("kind", "input");
            writer.WriteBoolean("active", state.IsActivePage);
            writer.WriteString("profile", state.ProfileName);
            writer.WriteString("page", state.PageTitle);
            writer.WriteNumber("pageIndex", state.PageIndex);
            writer.WriteNumber("pageCount", state.PageCount);
            writer.WriteBoolean("lcdConnected", state.LcdConnected);
            writer.WriteNumber("longPressThresholdMs", state.LongPressThresholdMs);

            writer.WriteStartArray("events");
            foreach (var evt in state.Events)
            {
                writer.WriteStartObject();
                writer.WriteString("key", evt.Key);
                writer.WriteString("kind", evt.Kind);
                writer.WriteString("timestamp", evt.Timestamp);
                writer.WriteString("pressTimestamp", evt.PressTimestamp);
                writer.WriteNumber("heldMs", evt.HeldMs);
                writer.WriteNumber("mask", evt.HardwareMask);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("pressedKeys");
            foreach (var key in state.PressedKeys)
                writer.WriteStringValue(key);
            writer.WriteEndArray();

            writer.WriteStartArray("held");
            foreach (var key in state.Held)
            {
                writer.WriteStartObject();
                writer.WriteString("key", key.Key);
                writer.WriteBoolean("down", true);
                writer.WriteNumber("heldMs", key.HeldMs);
                writer.WriteBoolean("longPress", key.IsLongPress);
                writer.WriteNumber("mask", key.HardwareMask);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        return stream.ToArray();
    }
}
