namespace G19Control.Core.Events;

/// <summary>
/// Normalized event published by a host source. Payloads are plain strings so sources never need to
/// know how a card layer, a global layer or a plugin is implemented.
/// </summary>
public readonly record struct LcdHostEvent(
    string Source,
    string Name,
    DateTimeOffset Timestamp,
    string? Payload = null)
{
    /// <summary>Creates an event stamped with the current UTC time.</summary>
    public static LcdHostEvent Create(string source, string name, string? payload = null) =>
        new(source, name, DateTimeOffset.UtcNow, payload);
}
