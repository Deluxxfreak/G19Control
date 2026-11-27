namespace G19Control.Core.Keys;

/// <summary>Physical keys of the G19 that are not part of the normal keyboard matrix.</summary>
public enum G19Key
{
    None = 0,
    G1, G2, G3, G4, G5, G6, G7, G8, G9, G10, G11, G12,
    M1, M2, M3,
    // LCD navigation keys: seven from the LGS SDK, all eight from MI_00/0x81.
    LcdUp, LcdDown, LcdLeft, LcdRight, LcdMenu, LcdBack, LcdOk, LcdSettings,
}

/// <summary>A press or release of a G-, M- or LCD navigation key.</summary>
public readonly record struct G19KeyEvent(G19Key Key, bool IsDown, DateTimeOffset Timestamp, ushort Mask)
{
    /// <summary>True for the LCD keys; their mask is not a HID report and has no M-bits.</summary>
    public bool IsLcdKey => Key is >= G19Key.LcdUp and <= G19Key.LcdSettings;

    /// <summary>M-keys held in this report: 1 = M1, 2 = M2, 4 = M3. Always zero for LCD keys.</summary>
    public int MKeyBits => IsLcdKey ? 0 : (Mask >> 12) & 0x7;

    public override string ToString() => $"{Key} {(IsDown ? "down" : "up")}";
}

/// <summary>
/// Decodes the vendor input report 0x02 of C229 MI_01/COL02.
/// Payload is a little-endian 16-bit key mask:
///   bits 0-11  G1, G2, G3, G4, G5, G6, G7, G8, G9, G10, G11, G12
///   bits 12-14 M1, M2, M3
///   bit 15     unused
/// A third byte (0x40) is always present and currently ignored.
/// </summary>
public static class G19KeyMap
{
    public const byte KeyReportId = 0x02;
    public const int MinimumPayloadLength = 2;

    public static ushort ToMask(ReadOnlySpan<byte> payload) =>
        payload.Length >= MinimumPayloadLength ? (ushort)(payload[0] | (payload[1] << 8)) : (ushort)0;

    public static G19Key FromBit(int bit) => bit switch
    {
        0 => G19Key.G1,
        1 => G19Key.G2,
        2 => G19Key.G3,
        3 => G19Key.G4,
        4 => G19Key.G5,
        5 => G19Key.G6,
        6 => G19Key.G7,
        7 => G19Key.G8,
        8 => G19Key.G9,
        9 => G19Key.G10,
        10 => G19Key.G11,
        11 => G19Key.G12,
        12 => G19Key.M1,
        13 => G19Key.M2,
        14 => G19Key.M3,
        _ => G19Key.None,
    };

    public static int ToBit(G19Key key) => key switch
    {
        G19Key.G1 => 0,
        G19Key.G2 => 1,
        G19Key.G3 => 2,
        G19Key.G4 => 3,
        G19Key.G5 => 4,
        G19Key.G6 => 5,
        G19Key.G7 => 6,
        G19Key.G8 => 7,
        G19Key.G9 => 8,
        G19Key.G10 => 9,
        G19Key.G11 => 10,
        G19Key.G12 => 11,
        G19Key.M1 => 12,
        G19Key.M2 => 13,
        G19Key.M3 => 14,
        _ => -1,
    };

    /// <summary>Base virtual-key code of F1; F12 is <c>0x7B</c>.</summary>
    public const int FirstFunctionKeyVirtualKey = 0x70;

    /// <summary>
    /// Virtual key of the F-key that the G19 keyboard collection sends in parallel with
    /// <paramref name="key"/>. Measured for G11/F11 and G12/F12, sequential for the rest.
    /// Returns 0 for M- and LCD keys.
    /// </summary>
    public static int ToFunctionKeyVirtualKey(G19Key key)
    {
        var bit = ToBit(key);
        return bit is >= 0 and <= 11 ? FirstFunctionKeyVirtualKey + bit : 0;
    }

    /// <summary>Reverse of <see cref="ToFunctionKeyVirtualKey"/>; G1..G12 only.</summary>
    public static G19Key FromFunctionKeyVirtualKey(int virtualKey) =>
        virtualKey is >= FirstFunctionKeyVirtualKey and <= FirstFunctionKeyVirtualKey + 11
            ? FromBit(virtualKey - FirstFunctionKeyVirtualKey)
            : G19Key.None;
}

/// <summary>Stateful decoder that turns successive key reports into press/release events.</summary>
public sealed class G19KeyDecoder
{
    private ushort _previousMask;

    public ushort CurrentMask => _previousMask;

    public IReadOnlyList<G19KeyEvent> Decode(ReadOnlySpan<byte> payload, DateTimeOffset timestamp)
    {
        if (payload.Length < G19KeyMap.MinimumPayloadLength)
            return [];

        var mask = G19KeyMap.ToMask(payload);
        var changed = (ushort)(mask ^ _previousMask);
        if (changed == 0)
            return [];

        var events = new List<G19KeyEvent>(4);
        for (var bit = 0; bit < 16; bit++)
        {
            if ((changed & (1 << bit)) == 0)
                continue;

            var key = G19KeyMap.FromBit(bit);
            if (key == G19Key.None)
                continue;

            events.Add(new G19KeyEvent(key, (mask & (1 << bit)) != 0, timestamp, mask));
        }

        _previousMask = mask;
        return events;
    }
}

/// <summary>
/// Decodes the 2-byte interrupt-IN report that the seven LCD navigation keys send on
/// <c>C229 MI_00</c> endpoint <c>0x81</c>.
/// </summary>
/// <remarks>
/// <para>
/// Verified on hardware 2026-11-19; every value below comes from a recorded press/release,
/// not from an SDK mask. Bytes are in the order returned by <c>UsbK_ReadPipe</c>:
/// </para>
/// <list type="table">
///   <listheader><term>byte 0</term><description>active-high key bit</description></listheader>
///   <item><term>0x80</term><description>LcdUp</description></item>
///   <item><term>0x40</term><description>LcdDown</description></item>
///   <item><term>0x20</term><description>LcdLeft</description></item>
///   <item><term>0x10</term><description>LcdRight</description></item>
///   <item><term>0x08</term><description>LcdOk</description></item>
///   <item><term>0x04</term><description>LcdMenu</description></item>
///   <item><term>0x02</term><description>LcdBack</description></item>
///   <item><term>0x01</term><description>LcdSettings (measured 2026-11-19)</description></item>
///   <item><term>0x00</term><description>all keys released</description></item>
/// </list>
/// <para>
/// Byte 1 is a constant <c>0x80</c>. Read as a little-endian u16 that marker occupies
/// bit 15 and drops out of the XOR of two successive reports, leaving the key bits 0-7.
/// </para>
/// <para>
/// <see cref="G19KeyEvent.Mask"/> carries this raw 2-byte report (little-endian u16),
/// which is a different numbering from the Logitech LCD SDK masks.
/// </para>
/// </remarks>
public static class LcdNavKeyMap
{
    public const int ReportLength = 2;
    public const byte Marker = 0x80;

    /// <summary>Reads the 2-byte report as a little-endian u16.</summary>
    public static ushort ToMask(ReadOnlySpan<byte> report) =>
        report.Length >= ReportLength ? (ushort)(report[0] | (report[1] << 8)) : (ushort)0;

    /// <summary>True when byte 1 matches the constant observed in every recorded report.</summary>
    public static bool HasMarker(ReadOnlySpan<byte> report) =>
        report.Length >= ReportLength && report[1] == Marker;

    /// <summary>Maps a bit of the little-endian report to a navigation key.</summary>
    public static G19Key FromBit(int bit) => bit switch
    {
        7 => G19Key.LcdUp,
        6 => G19Key.LcdDown,
        5 => G19Key.LcdLeft,
        4 => G19Key.LcdRight,
        3 => G19Key.LcdOk,
        2 => G19Key.LcdMenu,
        1 => G19Key.LcdBack,
        0 => G19Key.LcdSettings,
        _ => G19Key.None,
    };

    /// <summary>Returns the report bit belonging to <paramref name="key"/>, or -1.</summary>
    public static int ToBit(G19Key key) => key switch
    {
        G19Key.LcdUp => 7,
        G19Key.LcdDown => 6,
        G19Key.LcdLeft => 5,
        G19Key.LcdRight => 4,
        G19Key.LcdOk => 3,
        G19Key.LcdMenu => 2,
        G19Key.LcdBack => 1,
        G19Key.LcdSettings => 0,
        _ => -1,
    };
}

/// <summary>Turns successive <c>0x81</c> reports into LCD navigation key events.</summary>
public sealed class LcdNavKeyDecoder
{
    private ushort _previous;

    public ushort CurrentMask => _previous;

    public IReadOnlyList<G19KeyEvent> Decode(ReadOnlySpan<byte> report, DateTimeOffset timestamp)
    {
        if (report.Length < LcdNavKeyMap.ReportLength)
            return [];

        var mask = LcdNavKeyMap.ToMask(report);
        var changed = (ushort)(mask ^ _previous);
        if (changed == 0)
            return [];

        var events = new List<G19KeyEvent>(2);
        for (var bit = 0; bit <= 7; bit++)
        {
            if ((changed & (1 << bit)) == 0)
                continue;

            var key = LcdNavKeyMap.FromBit(bit);
            if (key == G19Key.None)
                continue;

            events.Add(new G19KeyEvent(key, (mask & (1 << bit)) != 0, timestamp, mask));
        }

        _previous = mask;
        return events;
    }
}
