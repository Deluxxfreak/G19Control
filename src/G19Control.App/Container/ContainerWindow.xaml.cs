using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using G19Control.App.Localization;
using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;
using G19Control.Core.ProfileContainer;
using Microsoft.Win32;

namespace G19Control.App.Container;

/// <summary>
/// Host-only window around the versioned profile container. It can inspect a container image,
/// preview imports and export the current models, but deliberately has no device access and no
/// sync button: writing the G19 onboard flash stays locked behind a separate, explicit step.
/// </summary>
public partial class ContainerWindow : Window
{
    private readonly ProfileSettings _profiles;
    private readonly MacroLibrary _macros;

    private byte[]? _image;
    private string? _imagePath;
    private ContainerLoadResult? _loadResult;
    private LoadedContainer? _selected;
    private ContainerImportResult? _lastImport;
    private string? _previewDirectory;

    public ContainerWindow(ProfileSettings profiles, MacroLibrary macros)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _macros = macros ?? throw new ArgumentNullException(nameof(macros));

        InitializeComponent();

        RefreshDiagnostics();
        RefreshExportInfo();
    }

    private void OnRefreshDiagnostics(object sender, RoutedEventArgs e) => RefreshDiagnostics();

    private void RefreshDiagnostics()
    {
        var history = ContainerDiagnosticLog.Load(null, out var loadWarning);
        var summary = ContainerDiagnosticLog.Evaluate(history);

        var text = new StringBuilder();
        text.AppendLine(UiLanguage.TFormat($"Vorgänge gesamt: {summary.TotalOperations} · Relokalisierungen gesamt: {summary.TotalRelocations}"));
        text.AppendLine(UiLanguage.TFormat($"Letzte {summary.WindowOperations} Vorgänge: {summary.RecentRelocations} Relokalisierungen (Schwelle {summary.Threshold})."));
        text.AppendLine(summary.Warning
            ? summary.Message
            : UiLanguage.T("Kein Warnschwellwert erreicht. Die Diagnose beeinflusst weder Gültigkeit noch Slot-Auswahl."));
        if (loadWarning is not null)
            text.AppendLine(loadWarning);
        DiagnosticSummary.Text = text.ToString();

        DiagnosticEvents.Items.Clear();
        var events = history.Operations
            .OrderByDescending(operation => operation.Number)
            .Take(80)
            .SelectMany(operation => operation.Events
                .Select(item => $"{operation.Number:0000} · {item.DetectedAt:yyyy-MM-dd HH:mm:ss} · {item.Message}"))
            .ToList();

        if (events.Count == 0)
            DiagnosticEvents.Items.Add(UiLanguage.T("Noch keine Ereignisse protokolliert."));
        else
            foreach (var item in events)
                DiagnosticEvents.Items.Add(item);

        StatusText.Text = loadWarning ?? UiLanguage.T("Diagnosehistorie gelesen (rein hostseitig).");
    }

    private void OnOpenImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiLanguage.T("Container-Abbild öffnen"),
            Filter = UiLanguage.T("Container-Abbild (*.bin;*.img)|*.bin;*.img|Alle Dateien (*.*)|*.*"),
        };
        if (dialog.ShowDialog(this) != true)
            return;

        _image = null;
        _imagePath = null;
        _loadResult = null;
        _selected = null;
        _lastImport = null;
        ContainerInfo.Text = UiLanguage.T("Noch kein Abbild geöffnet.");
        ImportResult.Text = "";

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError(UiLanguage.TFormat($"Die Datei konnte nicht gelesen werden: {ex.Message}"));
            return;
        }

        if (bytes.Length != ContainerConstants.TotalSize)
        {
            ShowError(UiLanguage.TFormat($"Ein Container-Abbild muss genau {ContainerConstants.TotalSize} Bytes (64 KiB) haben; ")
                      + UiLanguage.TFormat($"die Datei hat {bytes.Length} Bytes."));
            return;
        }

        if (!ProfileContainerLoader.TryLoad(bytes, out var result, out var error) || result?.Selected is null)
        {
            ShowError(UiLanguage.T("Das Abbild ist kein gültiger Container v1: ") + (error ?? UiLanguage.T("unbekannter Fehler")));
            return;
        }

        _image = bytes;
        _imagePath = dialog.FileName;
        _loadResult = result;
        _selected = result.Selected;

        var text = new StringBuilder();
        var header = result.Selected.Header;
        var mode = header.Mode == ContainerConstants.ModeAB ? "A/B" : "Single";
        text.AppendLine(UiLanguage.TFormat($"Datei: {dialog.FileName}"));
        text.AppendLine(UiLanguage.TFormat($"Modus: {mode} · Generation {header.Generation} · logischer Slot {header.SlotIndex} ")
                        + UiLanguage.TFormat($"· physische Startseite {result.Selected.PhysicalStartPage}"));
        text.AppendLine(UiLanguage.TFormat($"Container-UUID: {UuidUtil.ToCanonical(header.ContainerUuid)} · ")
                        + UiLanguage.TFormat($"Geräte-ID: {UuidUtil.ToCanonical(header.DeviceId)}"));
        text.AppendLine(UiLanguage.TFormat($"Profile: {result.Selected.Profiles.Count} · Ressourcen: {result.Selected.Resources.Count}"));
        foreach (var profile in result.Selected.Profiles)
            text.AppendLine(UiLanguage.TFormat($"  {(profile.Entry.IsActive ? "ACTIVE" : "      ")} {profile.Entry.Name} ")
                            + UiLanguage.TFormat($"→ {profile.Document.Name}"));
        foreach (var slot in result.Slots)
        {
            var state = slot.IsValid ? UiLanguage.T("gültig") : UiLanguage.T("ungültig");
            var errors = slot.Errors.Count == 0 ? "" : " — " + string.Join("; ", slot.Errors);
            text.AppendLine(UiLanguage.TFormat($"Slot ab Seite {slot.PhysicalStartPage}: {state}{errors}"));
        }
        if (result.Diagnostics.Count > 0)
            text.AppendLine(UiLanguage.TFormat($"{result.Diagnostics.Count} Slot-Relokalisierung(en) als Diagnose erkannt; ")
                            + UiLanguage.T("Auswahl und Gültigkeit bleiben unverändert."));
        ContainerInfo.Text = text.ToString();

        StatusText.Text = UiLanguage.T("Container-Abbild geladen und validiert. Kein Gerätezugriff.");
    }

    private void OnPreviewImport(object sender, RoutedEventArgs e) => RunImport(copyMedia: false);

    private void OnExtractMedia(object sender, RoutedEventArgs e) => RunImport(copyMedia: true);

    private void RunImport(bool copyMedia)
    {
        if (_selected is null || _image is null)
        {
            ShowError(UiLanguage.T("Bitte zuerst ein gültiges Container-Abbild öffnen."));
            return;
        }

        if (!copyMedia)
        {
            try
            {
                Directory.CreateDirectory(PreviewDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError(UiLanguage.TFormat($"Das temporäre Prüfverzeichnis konnte nicht erstellt werden: {ex.Message}"));
                return;
            }
        }
        else if (_lastImport is null)
        {
            ShowError(UiLanguage.T("Bitte zuerst „Import in Modelle prüfen“ ausführen."));
            return;
        }

        if (copyMedia)
        {
            CopyExtractedMedia();
            return;
        }

        ContainerImportResult result;
        try
        {
            result = ProfileContainerImporter.Import(new ContainerImportRequest
            {
                Container = _selected,
                ResourceDirectory = PreviewDirectory,
                ExistingProfiles = _profiles,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or JsonException or InvalidDataException or InvalidOperationException)
        {
            ShowError(UiLanguage.TFormat($"Der Import konnte nicht geprüft werden: {ex.Message}"));
            return;
        }

        _lastImport = result;
        if (!result.Success)
        {
            ShowError("Import abgelehnt: " + (result.Error ?? UiLanguage.T("unbekannter Fehler")));
            return;
        }

        var text = new StringBuilder();
        text.AppendLine(UiLanguage.TFormat($"Geprüft: {result.Profiles?.Profiles.Count ?? 0} Profile, ")
                        + UiLanguage.TFormat($"{result.Macros?.Macros.Count ?? 0} Makros, ")
                        + UiLanguage.TFormat($"{result.ImportedProfiles.Sum(item => item.Layouts.Count)} Layouts, ")
                        + UiLanguage.TFormat($"{result.ExtractedResources.Count} extrahierte Medien."));
        foreach (var profile in result.ImportedProfiles)
            text.AppendLine(UiLanguage.TFormat($"  {(profile.Active ? "ACTIVE" : "      ")} {profile.Profile.Name} ")
                            + UiLanguage.TFormat($"({profile.Macros.Macros.Count} Makros, {profile.Layouts.Count} Layouts)"));
        foreach (var warning in result.Warnings)
            text.AppendLine(UiLanguage.T("Warnung: ") + warning);
        text.AppendLine(UiLanguage.T("profiles.json und macros.json wurden nicht verändert."));
        ImportResult.Text = text.ToString();
        StatusText.Text = UiLanguage.T("Import geprüft. Extracted media liegen nur im temporären Verzeichnis.");
    }

    private void CopyExtractedMedia()
    {
        var import = _lastImport!;
        if (import.ExtractedResources.Count == 0)
        {
            ShowInfo(UiLanguage.T("Der Container enthält keine extrahierbaren Medien."));
            return;
        }

        string targetDirectory;
        try
        {
            targetDirectory = ProfileContainerImporter.DefaultResourceDirectory;
            Directory.CreateDirectory(targetDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError(UiLanguage.TFormat($"Das Zielverzeichnis konnte nicht erstellt werden: {ex.Message}"));
            return;
        }

        var copied = 0;
        var kept = 0;
        var failures = new List<string>();
        foreach (var pair in import.ExtractedResources)
        {
            var source = pair.Value;
            if (!File.Exists(source))
            {
                failures.Add(UiLanguage.TFormat($"{pair.Key}: Quelldatei fehlt"));
                continue;
            }

            var target = Path.Combine(targetDirectory, Path.GetFileName(source));
            if (File.Exists(target))
            {
                kept++;
                continue;
            }

            try
            {
                File.Copy(source, target, overwrite: false);
                copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add($"{pair.Key}: {ex.Message}");
            }
        }

        var text = new StringBuilder();
        text.AppendLine(UiLanguage.TFormat($"{copied} Medien übernommen, {kept} vorhandene Dateien behalten."));
        foreach (var failure in failures)
            text.AppendLine(UiLanguage.T("Fehler: ") + failure);
        text.AppendLine(UiLanguage.T("profiles.json, macros.json und Layout-Dateien bleiben unverändert."));
        ImportResult.Text = text.ToString();
        StatusText.Text = failures.Count == 0
            ? UiLanguage.T("Medienübernahme abgeschlossen. Kein Gerätezugriff.")
            : UiLanguage.T("Medienübernahme mit Fehlern abgeschlossen. Kein Gerätezugriff.");
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        if (_profiles.Profiles.Count == 0)
        {
            ShowError(UiLanguage.T("Es sind keine Profile für einen Export vorhanden."));
            return;
        }

        var layouts = BuildLayouts(out var layoutErrors);
        var dialog = new SaveFileDialog
        {
            Title = UiLanguage.T("Container-Abbild speichern"),
            Filter = UiLanguage.T("Container-Abbild (*.bin)|*.bin"),
            FileName = "g19-profile-container.bin",
            AddExtension = true,
        };
        if (dialog.ShowDialog(this) != true)
            return;

        var target = Path.GetFullPath(dialog.FileName);
        if (!IsSafeTarget(target))
        {
            ShowError(UiLanguage.T("Dieser Pfad gehört zu einer Quelldatei oder einem Layout und darf nicht überschrieben werden."));
            return;
        }

        ContainerExportResult result;
        try
        {
            result = ProfileContainerExporter.Export(new ContainerExportRequest
            {
                Profiles = _profiles,
                Macros = _macros,
                Layouts = layouts,
                CompressResources = CompressResourcesCheck.IsChecked == true,
                EmbedVideos = EmbedVideosCheck.IsChecked == true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or JsonException or InvalidDataException or InvalidOperationException)
        {
            ShowError(UiLanguage.TFormat($"Der Export konnte nicht erstellt werden: {ex.Message}"));
            return;
        }

        if (!result.Success || result.Image is null)
        {
            ShowError("Export abgelehnt: " + (result.Error ?? UiLanguage.T("unbekannter Fehler")));
            return;
        }

        try
        {
            File.WriteAllBytes(target, result.Image);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError(UiLanguage.TFormat($"Das Abbild konnte nicht gespeichert werden: {ex.Message}"));
            return;
        }

        var text = new StringBuilder();
        text.AppendLine(UiLanguage.TFormat($"Gespeichert: {target}"));
        text.AppendLine($"Modus: {(result.Mode == ContainerMode.AB ? "A/B" : "Single")} · "
                        + $"{result.Image.Length} Bytes · {result.Resources.Count} Ressourcen");
        foreach (var resource in result.Resources)
            text.AppendLine(UiLanguage.TFormat($"  {(resource.Embedded ? (resource.Derived ? "abgeleitet" : "eingebettet") : "extern")}")
                            + $" · {resource.SourcePath}");
        foreach (var warning in layoutErrors.Concat(result.Warnings))
            text.AppendLine(UiLanguage.T("Warnung: ") + warning);
        ExportResult.Text = text.ToString();
        StatusText.Text = UiLanguage.T("Export abgeschlossen. Originaldateien und Gerät blieben unverändert.");
    }

    private bool IsSafeTarget(string target)
    {
        if (_imagePath is not null && PathsEqual(target, _imagePath))
            return false;
        if (target.EndsWith("profiles.json", StringComparison.OrdinalIgnoreCase)
            || target.EndsWith("macros.json", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var path in LcdLayout.EnumerateFiles().Concat(
                     _lastImport?.ExtractedResources.Values ?? []))
        {
            if (PathsEqual(target, path))
                return false;
        }
        return true;
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private void RefreshExportInfo()
    {
        var layouts = BuildLayouts(out var errors);
        var layoutCount = layouts.Values.Count > 0
            ? layouts.Values.First().Count
            : 0;

        var text = new StringBuilder();
        text.AppendLine(UiLanguage.TFormat($"{_profiles.Profiles.Count} Profile · {_macros.Macros.Count} Makros · {layoutCount} globale Layouts"));
        text.AppendLine(UiLanguage.T("Layouts sind appweit und werden deshalb jedem Profil zugeordnet; Medien werden nur gelesen."));
        foreach (var error in errors)
            text.AppendLine(UiLanguage.T("Warnung: ") + error);
        ExportInputInfo.Text = text.ToString();
    }

    /// <summary>
    /// Loads all host layouts once and maps the shared set onto every profile. The export consumes
    /// reference keys from these layouts; no layout file is modified here.
    /// </summary>
    private Dictionary<string, IReadOnlyDictionary<string, LcdLayout>> BuildLayouts(out IReadOnlyList<string> errors)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, LcdLayout>>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        var shared = new Dictionary<string, LcdLayout>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in LcdLayout.EnumerateFiles())
        {
            try
            {
                var layout = LcdLayout.Load(path);
                var key = Path.GetFileNameWithoutExtension(path);
                shared[key] = layout;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or JsonException or InvalidDataException)
            {
                warnings.Add(UiLanguage.TFormat($"{Path.GetFileName(path)}: {ex.Message}"));
            }
        }

        if (shared.Count > 0)
        {
            IReadOnlyDictionary<string, LcdLayout> snapshot =
                new Dictionary<string, LcdLayout>(shared, StringComparer.OrdinalIgnoreCase);
            foreach (var profile in _profiles.Profiles)
            {
                if (!string.IsNullOrWhiteSpace(profile.Id))
                    result[profile.Id] = snapshot;
            }
        }

        errors = warnings;
        return result;
    }

    private string PreviewDirectory => _previewDirectory ??= Path.Combine(
        Path.GetTempPath(), "G19Control", "container-preview-" + Guid.NewGuid().ToString("N"));

    private void ShowError(string message)
    {
        StatusText.Text = message;
        MessageBox.Show(this, UiLanguage.T(message), "Container v1", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void ShowInfo(string message)
    {
        StatusText.Text = message;
        MessageBox.Show(this, UiLanguage.T(message), "Container v1", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_previewDirectory is not null && Directory.Exists(_previewDirectory))
        {
            try
            {
                Directory.Delete(_previewDirectory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A leftover temp directory is harmless; never fail window shutdown over it.
            }
        }

        base.OnClosed(e);
    }
}
