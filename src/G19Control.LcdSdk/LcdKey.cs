namespace G19Control.LcdSdk;

/// <summary>
/// Physical keys exposed to plugins. The numeric values are part of the public contract and must
/// stay stable across versions; the host maps its device enum onto these values.
/// </summary>
public enum LcdKey
{
    None = 0,

    G1 = 1, G2 = 2, G3 = 3, G4 = 4, G5 = 5, G6 = 6,
    G7 = 7, G8 = 8, G9 = 9, G10 = 10, G11 = 11, G12 = 12,

    M1 = 13, M2 = 14, M3 = 15,

    LcdUp = 16, LcdDown = 17, LcdLeft = 18, LcdRight = 19,
    LcdOk = 20, LcdMenu = 21, LcdBack = 22, LcdSettings = 23,
}

/// <summary>The meaning of one <see cref="LcdKeyEvent"/>.</summary>
public enum LcdKeyEventKind
{
    /// <summary>A physical key went down. Emitted exactly once per press.</summary>
    Press = 0,

    /// <summary>A physical key went up. Carries the total held duration.</summary>
    Release = 1,

    /// <summary>
    /// The host's single longpress threshold was reached while the key was still down. This is a
    /// semantic event in addition to <see cref="Press"/> and <see cref="Release"/>, never a
    /// replacement for either one.
    /// </summary>
    LongPress = 2,
}
