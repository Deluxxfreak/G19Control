namespace G19Control.Core.Devices;

/// <summary>One input report read from a HID collection.</summary>
public sealed record HidReport(
    DateTimeOffset Timestamp,
    string Device,
    byte ReportId,
    byte[] Data,
    int RawLength)
{
    public string ToHex() => string.Join(' ', Data.Select(b => b.ToString("X2")));

    public override string ToString() =>
        $"{Timestamp:HH:mm:ss.fff}  {Device,-22} RID {ReportId:X2}  {ToHex()}";
}
