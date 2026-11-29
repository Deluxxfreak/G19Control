using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Devices;

/// <summary>
/// Minimal transport for the 256 onboard pages. Implementations must keep a full 64 KiB image
/// byte-exact; no profile format knowledge belongs here.
/// </summary>
public interface IOnboardMemoryAccess
{
    bool TryReadImage(out byte[] image, out string error);

    bool TryWritePage(int page, ReadOnlySpan<byte> data, out string error);

    bool TryEraseHalf(int half, out string error);

    bool TryCommit(out string error);
}

/// <summary>
/// HID implementation of the measured G19 onboard protocol:
/// <c>04 02 page</c> sets the read pointer, <c>06 page + 256 bytes</c> writes one page,
/// <c>04 01 half</c> erases 32 KiB and <c>04 03 00 00</c> commits.
/// </summary>
public sealed class HidOnboardMemoryAccess : IOnboardMemoryAccess
{
    private const byte CommandFeatureId = 0x04;
    private const byte DataFeatureId = 0x06;
    private const byte SubErase = 0x01;
    private const byte SubPointer = 0x02;
    private const byte SubCommit = 0x03;

    private const int PageSize = 256;
    private const int PageCount = 256;

    private readonly HidDevice _device;
    private readonly object _sync;

    public HidOnboardMemoryAccess(HidDevice device, object sync)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _sync = sync ?? throw new ArgumentNullException(nameof(sync));
    }

    public bool TryReadImage(out byte[] image, out string error)
    {
        image = [];
        if (!TrySend(SubPointer, 0, 0, "Pointer", out error))
            return false;

        var result = new byte[PageCount * PageSize];
        for (var page = 0; page < PageCount; page++)
        {
            byte[]? report;
            lock (_sync)
                report = _device.GetFeature(DataFeatureId);

            if (report is null || report.Length < 2 + PageSize)
            {
                error = Translator.TFormat($"Feature 0x06 lieferte für Seite {page} {report?.Length ?? 0} Bytes");
                return false;
            }

            if (report[1] != page)
            {
                error = Translator.TFormat($"Unerwartete Seitennummer {report[1]} beim Lesen von Seite {page}");
                return false;
            }

            report.AsSpan(2, PageSize).CopyTo(result.AsSpan(page * PageSize, PageSize));
        }

        image = result;
        error = "";
        return true;
    }

    public bool TryWritePage(int page, ReadOnlySpan<byte> data, out string error)
    {
        if (page is < 0 or >= PageCount)
        {
            error = Translator.TFormat($"Ungültige Seite {page}");
            return false;
        }

        if (data.Length != PageSize)
        {
            error = Translator.TFormat($"Eine Seite braucht genau {PageSize} Bytes, erhalten {data.Length}");
            return false;
        }

        var report = new byte[2 + PageSize];
        report[0] = DataFeatureId;
        report[1] = (byte)page;
        data.CopyTo(report.AsSpan(2));

        lock (_sync)
        {
            if (_device.SetFeature(report))
            {
                error = "";
                return true;
            }

            error = Translator.TFormat($"Schreiben von Seite {page} fehlgeschlagen (Win32 {Marshal.GetLastWin32Error()})");
            return false;
        }
    }

    public bool TryEraseHalf(int half, out string error)
    {
        if (half is not (0 or 1))
        {
            error = Translator.TFormat($"Ungültige Hälfte {half}");
            return false;
        }

        if (!TrySend(SubErase, (byte)half, 0, "Erase", out error))
            return false;

        // Give the display firmware time to finish the 32 KiB erase before a write follows.
        Thread.Sleep(30);
        return true;
    }

    public bool TryCommit(out string error)
    {
        if (!TrySend(SubCommit, 0, 0, "Commit", out error))
            return false;

        Thread.Sleep(30);
        return true;
    }

    private bool TrySend(byte subCommand, byte argument, byte pad, string label, out string error)
    {
        var report = new byte[Math.Max(_device.Info.FeatureReportByteLength, 4)];
        report[0] = CommandFeatureId;
        report[1] = subCommand;
        report[2] = argument;
        report[3] = pad;

        lock (_sync)
        {
            if (_device.SetFeature(report))
            {
                error = "";
                return true;
            }

            error = Translator.TFormat($"{label} fehlgeschlagen (Win32 {Marshal.GetLastWin32Error()})");
            return false;
        }
    }
}
