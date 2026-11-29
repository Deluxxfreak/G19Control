using G19Control.Localization;
namespace G19Control.Core.Devices;

/// <summary>One pattern step of the onboard-memory test.</summary>
public sealed record OnboardTestRow(
    string Name,
    string Phase,
    bool Passed,
    bool Failed,
    string Expected,
    string Actual,
    string Detail);

/// <summary>Immutable snapshot published by <see cref="OnboardMemoryTester"/>.</summary>
public sealed record OnboardTestState(
    bool Available,
    bool Running,
    bool Finished,
    bool Passed,
    int Page,
    int Sector,
    string Phase,
    int CurrentIndex,
    int Total,
    string Error,
    long Heartbeat,
    IReadOnlyList<OnboardTestRow> Rows)
{
    public static OnboardTestState Unavailable() =>
        new(false, false, false, false, 0, 0, Translator.T("Kanal nicht verfügbar"), 0, 0, "", 0, []);

    public static OnboardTestState Initial(int page, int sector, int total) =>
        new(true, false, false, false, page, sector, Translator.T("Bereit"), 0, total, "", 0,
            Enumerable.Range(0, total)
                .Select(_ => new OnboardTestRow("", Translator.T("Warten"), false, false, "", "", ""))
                .ToArray());
}
