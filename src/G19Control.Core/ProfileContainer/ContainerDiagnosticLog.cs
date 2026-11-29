using G19Control.Localization;
using System.Text.Json;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Host-side diagnostic history. Events and counters live in a JSON file under %APPDATA% so
/// relocations can be correlated across restarts. This class never touches the device, the
/// container format, validation or slot selection; it only records and warns.
/// </summary>
public static class ContainerDiagnosticLog
{
    private const int HistoryVersion = 1;
    private const int MinRetainedOperations = 256;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control",
        "diagnostics.json");

    /// <summary>
    /// Loads the history. A missing file yields an empty history; a corrupt file is moved aside to
    /// <c>diagnostics.json.bak</c> and also yields an empty history, so the app never fails to start.
    /// </summary>
    public static ContainerDiagnosticHistory Load(string? path, out string? warning)
    {
        path ??= DefaultPath;
        warning = null;
        try
        {
            if (!File.Exists(path))
                return new ContainerDiagnosticHistory();

            var history = JsonSerializer.Deserialize<ContainerDiagnosticHistory>(
                File.ReadAllText(path), Options);
            if (history is null)
                throw new JsonException("empty diagnostics file");

            history.Normalize();
            return history;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            warning = Translator.TFormat($"Diagnosehistorie konnte nicht gelesen werden ({ex.Message}); Zähler wurden zurückgesetzt.");
            try
            {
                if (File.Exists(path))
                    File.Move(path, path + ".bak", true);
            }
            catch (IOException)
            {
                // Keep the original file; the in-memory history is still usable.
            }

            return new ContainerDiagnosticHistory();
        }
    }

    /// <summary>Atomically saves the history; failures are reported instead of thrown.</summary>
    public static bool TrySave(
        ContainerDiagnosticHistory history, out string error, string? path = null)
    {
        path ??= DefaultPath;
        error = "";
        if (history is null)
        {
            error = Translator.T("Keine Diagnosehistorie vorhanden");
            return false;
        }

        history.Normalize();
        string? temporary = null;
        try
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
            {
                error = Translator.T("Ungültiger Diagnosepfad");
                return false;
            }

            Directory.CreateDirectory(directory);
            temporary = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(history, Options));
            File.Move(temporary, fullPath, true);
            temporary = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = Translator.T("Diagnosehistorie konnte nicht gespeichert werden: ") + ex.Message;
            return false;
        }
        finally
        {
            if (temporary is not null && File.Exists(temporary))
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                    // A leftover temp file is harmless; the published history is complete.
                }
            }
        }
    }

    /// <summary>
    /// Records one read/write operation. Each call counts as exactly one operation, regardless of
    /// how many events it carries, which is what the documented 3-in-10 rule refers to.
    /// </summary>
    public static ContainerDiagnosticOperation Record(
        ContainerDiagnosticHistory history,
        IReadOnlyList<ContainerDiagnosticEvent> events,
        string source,
        DateTimeOffset performedAt)
    {
        ArgumentNullException.ThrowIfNull(history);
        history.Normalize();

        var operation = new ContainerDiagnosticOperation
        {
            Number = ++history.TotalOperations,
            PerformedAt = performedAt,
            Source = source ?? "",
            Events = events.ToList(),
        };
        history.Operations.Add(operation);

        foreach (var item in operation.Events)
        {
            if (item.Kind == ContainerDiagnosticKind.SlotRelocationDetected)
                history.TotalRelocations++;
        }

        var retain = Math.Max(MinRetainedOperations, history.Thresholds.WindowOperations * 2);
        if (history.Operations.Count > retain)
            history.Operations.RemoveRange(0, history.Operations.Count - retain);

        return operation;
    }

    /// <summary>Evaluates the warning rule without changing the container or its selection.</summary>
    public static ContainerDiagnosticSummary Evaluate(ContainerDiagnosticHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        history.Normalize();

        var window = history.Thresholds.WindowOperations;
        var recent = history.Operations
            .OrderByDescending(operation => operation.Number)
            .Take(window)
            .SelectMany(operation => operation.Events)
            .Count(item => item.Kind == ContainerDiagnosticKind.SlotRelocationDetected);

        var threshold = history.Thresholds.RelocationWarningCount;
        var warning = recent >= threshold;
        var message = warning
            ? Translator.TFormat($"Warnung: {recent} Slot-Relokalisierungen in den letzten {window} Schreib-/Lesevorgängen ")
                + Translator.TFormat($"(Schwelle {threshold}). Bitte Onboard-Speicher und Übertragung prüfen; ")
                + Translator.T("Gültigkeit und Slot-Auswahl bleiben unverändert.")
            : null;

        return new ContainerDiagnosticSummary(
            warning,
            recent,
            window,
            threshold,
            history.TotalOperations,
            history.TotalRelocations,
            message);
    }

    /// <summary>
    /// Records the diagnostics of one container load. Relocations never change validity or the
    /// selected slot; they are only counted here and surfaced as a warning through the summary.
    /// </summary>
    public static IReadOnlyList<ContainerDiagnosticEvent> FromLoad(
        ContainerLoadResult? load, DateTimeOffset detectedAt)
    {
        if (load is null)
            return [];

        return load.Diagnostics
            .Select(item => ContainerDiagnosticEvent.FromRelocation(item))
            .ToList();
    }

    /// <summary>Convenience for hosts: record a pure read/load operation and evaluate.</summary>
    public static ContainerDiagnosticSummary RecordLoadAndSave(
        ContainerLoadResult? load,
        DateTimeOffset performedAt,
        string? path,
        out string? warning,
        out string? saveError) =>
        RecordAndSave(FromLoad(load, performedAt), "load", performedAt, path, out warning, out saveError);

    /// <summary>Convenience for hosts: load, record, save and evaluate in one call.</summary>
    public static ContainerDiagnosticSummary RecordAndSave(
        IReadOnlyList<ContainerDiagnosticEvent> events,
        string source,
        DateTimeOffset performedAt,
        string? path,
        out string? warning,
        out string? saveError)
    {
        var history = Load(path, out warning);
        Record(history, events, source, performedAt);
        if (!TrySave(history, out var error, path))
            saveError = error;
        else
            saveError = null;

        return Evaluate(history);
    }

    /// <summary>
    /// Records one complete sync as a single operation. The sync result already carries the
    /// relocation diagnostics from its initial and final read-back, so they are not added twice.
    /// </summary>
    public static ContainerDiagnosticSummary RecordSyncAndSave(
        ContainerSyncResult sync,
        DateTimeOffset performedAt,
        string? path,
        out string? warning,
        out string? saveError) =>
        RecordAndSave(sync.Diagnostics, "sync", performedAt, path, out warning, out saveError);
}
