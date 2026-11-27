namespace G19Control.Core.Layers;

/// <summary>
/// A rectangle of the active 320×240 frame whose pixels must stay fully opaque. Used to keep
/// unapproved video widget regions out of background detection without excluding the whole page.
/// </summary>
public readonly record struct BackgroundProtectionRegion(
    double X, double Y, double Width, double Height);
