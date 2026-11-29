using G19Control.Localization;
using G19Control.Core.Capture;

namespace G19Control.Core.Layers;

/// <summary>Where the active frame came from. Only this classification may unlock keying.</summary>
public enum BackgroundSourceCategory
{
    Internal,
    Applet,
    ScreenMirror,
    ProgramCapture,
    Video,
}

/// <summary>
/// Immutable source metadata for one compositing pass. A missing <see cref="RemoveBg"/> value means
/// the source is allowed; hard-excluded external pipelines always carry an explicit denial.
/// </summary>
public sealed record BackgroundSourceInfo(
    string Key, BackgroundSourceCategory Category, bool? RemoveBg = null)
{
    public bool IsHardExcluded => Category is BackgroundSourceCategory.ScreenMirror
        or BackgroundSourceCategory.ProgramCapture
        or BackgroundSourceCategory.Video;

    public static BackgroundSourceInfo ForInternal(string key, bool? removeBg = null) =>
        new("internal:" + Normalize(key), BackgroundSourceCategory.Internal, removeBg);

    public static BackgroundSourceInfo ForScreen(string title, bool? removeBg = null) =>
        new("screen:" + Normalize(title), BackgroundSourceCategory.Internal, removeBg);

    public static BackgroundSourceInfo ForApplet(string name, bool? removeBg = null) =>
        new("applet:" + Normalize(name), BackgroundSourceCategory.Applet, removeBg);

    public static BackgroundSourceInfo ForCapture(CaptureKind kind) => kind == CaptureKind.Window
        ? new BackgroundSourceInfo("capture:window", BackgroundSourceCategory.ProgramCapture, false)
        : new BackgroundSourceInfo("capture:screen", BackgroundSourceCategory.ScreenMirror, false);

    public static BackgroundSourceInfo ForVideo() =>
        new("video", BackgroundSourceCategory.Video, false);

    private static string Normalize(string? text) =>
        string.IsNullOrWhiteSpace(text) ? Translator.T("unbekannt") : text.Trim();
}

/// <summary>Composes the final layers for one source frame without touching its original buffer.</summary>
public delegate void BackgroundFrameComposer(byte[] frame, BackgroundSourceInfo source);
