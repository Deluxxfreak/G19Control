namespace G19Control.Core.Devices;

/// <summary>
/// Splits the byte stream of the WinUSB interrupt-IN pipe 0x83 (C229 MI_01) into
/// report 0x02 payloads. The device sends 4-byte key reports (ID, low, high, 0x40)
/// between optional 0x03 marker reports; several reports can arrive in one read.
/// </summary>
public static class WinUsbKeyProtocol
{
    public const byte KeyReportId = 0x02;
    public const int KeyReportLength = 4;
    public const int KeyPayloadLength = KeyReportLength - 1;

    /// <summary>
    /// Consumes <paramref name="data"/>, keeping incomplete reports in <paramref name="pending"/>,
    /// and invokes <paramref name="onPayload"/> for every complete key report.
    /// </summary>
    public static void Process(
        ReadOnlySpan<byte> data,
        List<byte> pending,
        Action<byte[]> onPayload)
    {
        foreach (var value in data)
            pending.Add(value);

        // Guard against a desynchronised stream growing without bound.
        if (pending.Count > 64)
            pending.RemoveRange(0, pending.Count - 64);

        var offset = 0;
        while (offset < pending.Count)
        {
            if (pending[offset] != KeyReportId)
            {
                offset++;
                continue;
            }

            if (pending.Count - offset < KeyReportLength)
                break;

            onPayload(pending.GetRange(offset + 1, KeyPayloadLength).ToArray());
            offset += KeyReportLength;
        }

        if (offset > 0)
            pending.RemoveRange(0, offset);
    }
}
