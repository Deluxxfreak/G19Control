using G19Control.Core.Lcd;

namespace G19Control.Core.Video;

/// <summary>
/// A video widget as a stable LCD control target. Built by the App from a layout page; the
/// coordinator keeps the live <see cref="Widget"/> so volume edits are immediately visible.
/// </summary>
public sealed class VideoTargetDescriptor
{
    /// <summary>Stable identity across layout reloads: page key plus widget index.</summary>
    public required string Key { get; init; }

    /// <summary>Identity of the owning page (layout file path).</summary>
    public required string PageKey { get; init; }

    public required int WidgetIndex { get; init; }

    public required LcdWidget Widget { get; init; }

    public required string ResolvedPath { get; init; }

    public required string Title { get; init; }

    /// <summary>Seek step of the owning layout in seconds (1–60).</summary>
    public required int SeekSeconds { get; init; }

    /// <summary>Whether the widget's layer is currently visible; hidden widgets cannot be targets.</summary>
    public required bool Visible { get; init; }
}
