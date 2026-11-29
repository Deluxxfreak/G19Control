using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Devices;

/// <summary>
/// Writes known bit patterns into one onboard page and reads them back. This is a deliberate
/// diagnostic tool: it only touches the configured scratch page and never writes profile data.
/// All HID access runs on a dedicated background thread; the caller only reads snapshots.
/// </summary>
public sealed class OnboardMemoryTester
{
    public const int PageSize = 256;
    public const int PagesPerSector = 128;

    private const byte CommandFeatureId = 0x04;
    private const byte ReadFeatureId = 0x06;
    private const byte SubErase = 0x01;
    private const byte SubPointer = 0x02;
    private const byte SubCommit = 0x03;

    private static readonly OnboardPattern[] Patterns =
    [
        new("00", _ => 0x00),
        new("FF", _ => 0xFF),
        new("01", _ => 0x01),
        new("55", _ => 0x55),
        new("AA", _ => 0xAA),
        new("INC", index => (byte)index),
    ];

    private readonly HidDevice _device;
    private readonly object _sync;
    private OnboardTestState _state;
    private Thread? _thread;
    private int _running;

    public OnboardMemoryTester(HidDevice device, object sync, int page)
    {
        _device = device;
        _sync = sync;
        Page = page;
        Sector = page / PagesPerSector;
        Volatile.Write(ref _state, OnboardTestState.Initial(page, Sector, Patterns.Length));
    }

    /// <summary>Scratch page used by the test. It must be inside <see cref="Sector"/>.</summary>
    public int Page { get; }

    /// <summary>Measured 32 KiB erase half containing <see cref="Page"/>.</summary>
    public int Sector { get; }

    public OnboardTestState Snapshot => Volatile.Read(ref _state);

    public bool TryStart(out string error)
    {
        error = "";
        if (!_device.IsOpen)
        {
            error = Translator.T("HID-Collection ist nicht geöffnet.");
            return false;
        }

        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            error = Translator.T("Ein Test läuft bereits.");
            return false;
        }

        var rows = Patterns
            .Select(p => new OnboardTestRow(p.Name, Translator.T("Warten"), false, false, "", "", ""))
            .ToArray();

        Volatile.Write(ref _state, new OnboardTestState(
            true, true, false, false, Page, Sector, Translator.T("Start"), 0, Patterns.Length,
            "", Snapshot.Heartbeat + 1, rows));

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "onboard-pattern-test",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.Start();
        return true;
    }

    private void Run()
    {
        var rows = Patterns
            .Select(p => new OnboardTestRow(p.Name, Translator.T("Warten"), false, false, "", "", ""))
            .ToArray();

        try
        {
            for (var i = 0; i < Patterns.Length; i++)
            {
                var pattern = Patterns[i];
                var (passed, phase, expected, actual, detail) = RunPattern(pattern);
                rows[i] = new OnboardTestRow(
                    pattern.Name, phase, passed, !passed, expected, actual, detail);
                Publish(i + 1, phase, false, false, rows, "");
            }

            var allPassed = rows.All(r => r.Passed);
            var summary = allPassed
                ? ""
                : string.Join(" | ", rows.Where(r => r.Failed)
                    .Select(r => Translator.TFormat($"{r.Name}: {r.Phase} {r.Detail}").Trim())
                    .Take(3));
            Publish(Patterns.Length, allPassed ? Translator.T("Fertig") : Translator.T("Fehler"), true, allPassed, rows, summary);
        }
        catch (Exception ex)
        {
            Publish(Snapshot.CurrentIndex, Translator.T("Abgebrochen"), true, false, rows, ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private (bool Passed, string Phase, string Expected, string Actual, string Detail) RunPattern(
        OnboardPattern pattern)
    {
        var expected = BuildExpected(pattern);

        if (!SendCommand(SubErase, (byte)Sector, 0, "Erase"))
            return (false, Translator.T("Erase-Fehler"), expected, "", Translator.TFormat($"Erase Sektor {Sector} fehlgeschlagen"));

        if (!SetPointer(out var pointerError))
            return (false, Translator.T("Pointer-Fehler"), expected, "", pointerError);

        if (!TryReadPage(out var erasedPage, out var erasedData, out var eraseReadError))
            return (false, "Erase-Lesen", expected, "", eraseReadError);

        if (erasedPage != Page || erasedData.Any(b => b != 0xFF))
        {
            var first = Array.FindIndex(erasedData, b => b != 0xFF);
            return (false, Translator.T("Erase-Prüfung"), expected, FirstBytes(erasedData),
                Translator.TFormat($"Seite {erasedPage} statt {Page}, erstes abweichendes Byte {first}"));
        }

        if (!WritePage(pattern))
            return (false, Translator.T("Write-Fehler"), expected, "", Translator.TFormat($"Write Seite {Page} fehlgeschlagen"));

        if (!SendCommand(SubCommit, 0, 0, "Commit"))
            return (false, Translator.T("Commit-Fehler"), expected, "", Translator.TFormat($"Commit Seite {Page} fehlgeschlagen"));

        Thread.Sleep(30);

        if (!SetPointer(out pointerError))
            return (false, Translator.T("Pointer-Fehler"), expected, "", pointerError);

        if (!TryReadPage(out var readPage, out var readData, out var readError))
            return (false, Translator.T("Read-Fehler"), expected, "", readError);

        var actual = FirstBytes(readData);
        if (readPage != Page)
            return (false, Translator.T("Seitenfehler"), expected, actual, Translator.TFormat($"Gelesen: Seite {readPage}, erwartet {Page}"));

        var mismatch = -1;
        for (var i = 0; i < PageSize; i++)
        {
            if (readData[i] != pattern.ByteAt(i))
            {
                mismatch = i;
                break;
            }
        }

        if (mismatch >= 0)
            return (false, "FAIL", expected, actual, $"Byte {mismatch}: {readData[mismatch]:X2}");

        return (true, "PASS", expected, actual, "256/256 Bytes stimmen");
    }

    private bool WritePage(OnboardPattern pattern)
    {
        // Measured 2026-11-19: the page payload goes to feature 0x06 as <page> + 256 bytes.
        // Feature 0x04 only carries the erase/pointer/commit commands.
        var report = new byte[2 + PageSize];
        report[0] = ReadFeatureId;
        report[1] = (byte)Page;

        for (var i = 0; i < PageSize; i++)
            report[2 + i] = pattern.ByteAt(i);

        lock (_sync)
            return _device.SetFeature(report);
    }

    private bool SendCommand(byte subCommand, byte argument, byte pad, string label)
    {
        var report = new byte[Math.Max(_device.Info.FeatureReportByteLength, 4)];
        report[0] = CommandFeatureId;
        report[1] = subCommand;
        report[2] = argument;
        report[3] = pad;

        lock (_sync)
        {
            if (_device.SetFeature(report))
                return true;

            label = $"{label} err={Marshal.GetLastWin32Error()}";
            return false;
        }
    }

    private bool SetPointer(out string error)
    {
        if (SendCommand(SubPointer, (byte)Page, 0, "Pointer"))
        {
            error = "";
            return true;
        }

        error = Translator.TFormat($"Pointer Seite {Page} fehlgeschlagen");
        return false;
    }

    private bool TryReadPage(out int page, out byte[] data, out string error)
    {
        page = -1;
        data = [];
        error = "";

        byte[]? report;
        lock (_sync)
            report = _device.GetFeature(ReadFeatureId);

        if (report is null || report.Length < 2 + PageSize)
        {
            error = $"Feature 0x06 lieferte {report?.Length ?? 0} Bytes";
            return false;
        }

        page = report[1];
        data = report.AsSpan(2, PageSize).ToArray();
        return true;
    }

    private void Publish(int currentIndex, string phase, bool finished, bool passed,
        IReadOnlyList<OnboardTestRow> rows, string error)
    {
        var previous = Snapshot;
        Volatile.Write(ref _state, new OnboardTestState(
            true, !finished, finished, passed, Page, Sector, phase, currentIndex, Patterns.Length,
            error, previous.Heartbeat + 1, rows.ToArray()));
    }

    private static string BuildExpected(OnboardPattern pattern)
    {
        var bytes = Enumerable.Range(0, 12).Select(pattern.ByteAt).ToArray();
        return FirstBytes(bytes);
    }

    private static string FirstBytes(IReadOnlyList<byte> data) =>
        string.Join(' ', data.Take(12).Select(b => b.ToString("X2")));

    private sealed record OnboardPattern(string Name, Func<int, byte> ByteAt);
}
