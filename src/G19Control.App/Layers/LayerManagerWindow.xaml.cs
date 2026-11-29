using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using G19Control.App.Localization;
using G19Control.Core.Capture;
using G19Control.Core.Layers;
using G19Control.LcdSdk;

namespace G19Control.App.Layers;

/// <summary>
/// User editor for the global canvas. Every content kind is available; only the user's definition
/// decides whether it becomes a layer and under which conditions.
/// </summary>
public sealed partial class LayerManagerWindow : Window
{
    private readonly GlobalLayerConfig _config;
    private readonly List<GlobalLayerDefinition> _definitions;
    private readonly IReadOnlyList<string> _cards;
    private readonly IReadOnlyList<string> _applets;
    private readonly IReadOnlyList<string> _pluginPages;
    private readonly IReadOnlyList<LcdGlobalLayerSource> _plugins;
    private readonly Action _save;
    private readonly List<MaskRegionRow> _maskRows = [];
    private GlobalLayerDefinition? _current;

    /// <summary>Optional link to the shared block editor set by the host window.</summary>
    public Action? OpenFlowEditor { get; init; }

    /// <summary>Notifies the host that the catalog changed so the overlay can refresh at once.</summary>
    public Action? Changed { get; init; }

    public LayerManagerWindow(
        GlobalLayerConfig config,
        IReadOnlyList<string> cards,
        IReadOnlyList<string> applets,
        IReadOnlyList<string> appletSourceKeys,
        IReadOnlyList<string> pluginPages,
        IReadOnlyList<LcdGlobalLayerSource> plugins,
        Action save)
    {
        InitializeComponent();
        _config = config;
        _definitions = config.Layers;
        _cards = cards;
        _applets = applets;
        _pluginPages = pluginPages;
        _plugins = plugins;
        _save = save;

        SourceKindBox.ItemsSource = Enum.GetNames<GlobalLayerSourceKind>();
        SourceKindBox.SelectionChanged += (_, _) =>
        {
            // A card/applet name is not a usable image path. Clear stale text when the user
            // switches an existing definition to an image source; loading a saved path keeps it.
            if (_current is not null
                && SourceKindBox.SelectedItem is string kind
                && kind == nameof(GlobalLayerSourceKind.Image)
                && _current.Kind != GlobalLayerSourceKind.Image)
                SourceBox.Text = "";

            RefreshSources();
        };
        DetectionModeBox.ItemsSource = Enum.GetNames<BackgroundDetectionMode>();
        MaskKindBox.ItemsSource = Enum.GetNames<BackgroundMaskRegionKind>();
        MaskKindBox.SelectedIndex = 0;
        MaskRegionsList.ItemsSource = _maskRows;
        LayerList.ItemsSource = _definitions;

#if DEBUG
        SetupDebugRemoveBg(appletSourceKeys);
#else
        DebugRemoveBgPanel.Visibility = Visibility.Collapsed;
#endif

        if (_definitions.Count > 0)
            LayerList.SelectedIndex = 0;
        else
            StatusText.Text = UiLanguage.T("Noch keine Layer definiert. Mit '+ Layer' beginnen.");
    }

    private void OnOpenFlowEditor(object sender, RoutedEventArgs e) => OpenFlowEditor?.Invoke();

#if DEBUG
    private void SetupDebugRemoveBg(IReadOnlyList<string> appletSourceKeys)
    {
        var keys = new List<string>();
        foreach (var card in _cards)
            keys.Add(BackgroundSourceInfo.ForScreen(card).Key);
        foreach (var page in _pluginPages)
            keys.Add(BackgroundSourceInfo.ForScreen(page).Key);

        // The composer reports the raw applet friendly name. Use the same identity here; the UI's
        // display name is only a layer-source label and may differ.
        foreach (var applet in appletSourceKeys)
            keys.Add(BackgroundSourceInfo.ForApplet(applet).Key);

        keys.Add(BackgroundSourceInfo.ForCapture(CaptureKind.Screen).Key);
        keys.Add(BackgroundSourceInfo.ForCapture(CaptureKind.Window).Key);
        keys.Add(BackgroundSourceInfo.ForVideo().Key);

        RemoveBgSourceBox.ItemsSource = keys
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        RemoveBgOverrideBox.ItemsSource = new[] { "Default", UiLanguage.T("Aus (0)"), "An (1)" };
        RemoveBgSourceBox.SelectedIndex = 0;
        RemoveBgOverrideBox.SelectedIndex = 0;
    }
#endif

    private void OnApplyRemoveBgOverride(object sender, RoutedEventArgs e)
    {
#if DEBUG
        if (RemoveBgSourceBox.SelectedItem is not string key)
            return;

        var removeBg = RemoveBgOverrideBox.SelectedIndex switch
        {
            1 => false,
            2 => true,
            _ => (bool?)null,
        };
        BackgroundSourceGate.SetDebugOverride(key, removeBg);
        StatusText.Text = removeBg is null
            ? UiLanguage.TFormat($"RemoveBg-Override für {key} entfernt.")
            : UiLanguage.TFormat($"RemoveBg für {key}: {(removeBg.Value ? "1" : "0")} (nur diese Sitzung).");
#endif
    }

    private void OnResetRemoveBgOverrides(object sender, RoutedEventArgs e)
    {
#if DEBUG
        BackgroundSourceGate.ResetDebugOverrides();
        StatusText.Text = UiLanguage.T("Alle RemoveBg-Overrides für diese Sitzung entfernt.");
#endif
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        Commit();
        var index = _definitions.Count + 1;
        var definition = new GlobalLayerDefinition { Name = $"Layer {index}" };
        _definitions.Add(definition);

        // Refreshing the view keeps the existing selection, and _current is set before the new
        // item becomes selected so the resulting SelectionChanged cannot commit the old layer back.
        LayerList.Items.Refresh();
        _current = definition;
        LayerList.SelectedItem = definition;
        Load(definition);
        Changed?.Invoke();
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;

        if (_current.Kind == GlobalLayerSourceKind.Plugin)
            RejectPluginSource(_current.Source);

        var removed = _current;
        _definitions.Remove(removed);
        _current = null;
        LayerList.Items.Refresh();
        LayerList.SelectedIndex = _definitions.Count > 0 ? 0 : -1;

        // SelectionChanged loads the neighbour. When the list became empty there is no event.
        if (_definitions.Count == 0)
            ClearFields();

        Changed?.Invoke();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var added = e.AddedItems.Count > 0 ? e.AddedItems[0] as GlobalLayerDefinition : null;
        if (ReferenceEquals(added, _current))
            return;

        // Commit only writes the edited fields. Rebinding the ListBox here moved the selection
        // back to the previous layer, so an added Layer 2 could never become the current layer.
        Commit(refreshName: false);
        _current = LayerList.SelectedItem as GlobalLayerDefinition;
        Load(_current);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        Commit();
        _save();
        StatusText.Text = UiLanguage.T("Layer-Definitionen gespeichert.");
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnAddMaskRegion(object sender, RoutedEventArgs e)
    {
        var kindText = MaskKindBox.SelectedItem as string;
        if (!Enum.TryParse<BackgroundMaskRegionKind>(kindText, out var kind))
            kind = BackgroundMaskRegionKind.Transparent;

        _maskRows.Add(new MaskRegionRow
        {
            Kind = kind,
            X = ParseInt(MaskXBox.Text, 0),
            Y = ParseInt(MaskYBox.Text, 0),
            Width = ParseInt(MaskWidthBox.Text, 0),
            Height = ParseInt(MaskHeightBox.Text, 0),
        });
        MaskRegionsList.Items.Refresh();
        MaskRegionsList.SelectedItem = _maskRows[^1];
    }

    private void OnRemoveMaskRegion(object sender, RoutedEventArgs e)
    {
        if (MaskRegionsList.SelectedItem is not MaskRegionRow row)
            return;

        _maskRows.Remove(row);
        MaskRegionsList.Items.Refresh();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        Commit();
        _save();
        base.OnClosing(e);
    }

    private void Load(GlobalLayerDefinition? definition)
    {
        if (definition is null)
        {
            ClearFields();
            return;
        }

        NameBox.Text = definition.Name;
        SourceKindBox.SelectedItem = definition.Kind.ToString();
        RefreshSources();
        SourceBox.Text = definition.Source;
        TextBox.Text = definition.Text;
        AllowWhenBox.Text = definition.AllowWhen;
        EnabledCheck.IsChecked = definition.Enabled;
        VisibleCheck.IsChecked = definition.Visible;
        BackgroundCheck.IsChecked = definition.IsBackground;

        var detection = definition.Detection ?? new BackgroundDetectionConfig();
        DetectionModeBox.SelectedItem = detection.Mode.ToString();
        KeyColorBox.Text = detection.KeyColor;
        ColorToleranceBox.Text = Number(detection.ColorTolerancePercent);
        MinCoverageBox.Text = Number(detection.MinCoveragePercent);
        OutlineColorBox.Text = detection.OutlineColor;
        OutlineToleranceBox.Text = Number(detection.OutlineTolerancePercent);
        ProtectEnclosedCheck.IsChecked = detection.ProtectEnclosed;
        _maskRows.Clear();
        foreach (var region in detection.MaskRegions ?? [])
            _maskRows.Add(MaskRegionRow.From(region));
        MaskRegionsList.Items.Refresh();

        XBox.Text = Number(definition.X);
        YBox.Text = Number(definition.Y);
        WidthBox.Text = Number(definition.Width);
        HeightBox.Text = Number(definition.Height);
        CropXBox.Text = definition.CropX.ToString(CultureInfo.InvariantCulture);
        CropYBox.Text = definition.CropY.ToString(CultureInfo.InvariantCulture);
        CropWidthBox.Text = definition.CropWidth.ToString(CultureInfo.InvariantCulture);
        CropHeightBox.Text = definition.CropHeight.ToString(CultureInfo.InvariantCulture);
        OpacityBox.Text = definition.Opacity.ToString(CultureInfo.InvariantCulture);
        ZBox.Text = definition.ZOrder.ToString(CultureInfo.InvariantCulture);
        FontSizeBox.Text = Number(definition.FontSize);
        BackgroundBox.Text = definition.Background;
        ForegroundBox.Text = definition.Foreground;
        StatusText.Text = definition.Origin == GlobalLayerOrigin.PluginInstaller
            ? UiLanguage.TFormat($"Plugin-Installation: {(definition.Enabled && definition.Visible ? "aktuell aktiv" : "aktuell ausgeblendet")}; abwählen oder löschen widerruft dauerhaft.")
            : "";
    }

    private void Commit(bool refreshName = true)
    {
        if (_current is null)
            return;

        var name = NameBox.Text.Trim();
        var nameChanged = !string.Equals(_current.Name, name, StringComparison.Ordinal);
        _current.Name = name;
        _current.SourceKind = (SourceKindBox.SelectedItem as string) ?? nameof(GlobalLayerSourceKind.Text);
        _current.Source = GlobalLayerSourceName.Normalize(SourceBox.Text, _current.Kind);
        if (_current.Kind == GlobalLayerSourceKind.Plugin)
            AcceptPluginSource(_current.Source);
        _current.Text = TextBox.Text;
        _current.AllowWhen = AllowWhenBox.Text.Trim();
        _current.Enabled = EnabledCheck.IsChecked == true;
        _current.Visible = VisibleCheck.IsChecked == true;
        _current.IsBackground = BackgroundCheck.IsChecked == true;

        var detection = _current.Detection = _current.Detection ?? new BackgroundDetectionConfig();
        detection.Mode = Enum.TryParse<BackgroundDetectionMode>(
            DetectionModeBox.SelectedItem as string, out var mode)
            ? mode
            : BackgroundDetectionMode.Off;
        detection.KeyColor = KeyColorBox.Text.Trim();
        detection.ColorTolerancePercent = Math.Clamp(Parse(
            ColorToleranceBox.Text, detection.ColorTolerancePercent), 0, 100);
        detection.MinCoveragePercent = Math.Clamp(Parse(
            MinCoverageBox.Text, detection.MinCoveragePercent), 0, 100);
        detection.OutlineColor = OutlineColorBox.Text.Trim();
        detection.OutlineTolerancePercent = Math.Clamp(Parse(
            OutlineToleranceBox.Text, detection.OutlineTolerancePercent), 0, 100);
        detection.ProtectEnclosed = ProtectEnclosedCheck.IsChecked == true;
        detection.MaskRegions = _maskRows.Select(row => row.ToRegion()).ToList();

        _current.X = Parse(XBox.Text, _current.X);
        _current.Y = Parse(YBox.Text, _current.Y);
        _current.Width = Parse(WidthBox.Text, _current.Width);
        _current.Height = Parse(HeightBox.Text, _current.Height);
        _current.CropX = ParseInt(CropXBox.Text, _current.CropX);
        _current.CropY = ParseInt(CropYBox.Text, _current.CropY);
        _current.CropWidth = ParseInt(CropWidthBox.Text, _current.CropWidth);
        _current.CropHeight = ParseInt(CropHeightBox.Text, _current.CropHeight);
        _current.Opacity = (byte)Math.Clamp((int)Parse(OpacityBox.Text, _current.Opacity), 0, 255);
        _current.ZOrder = (int)Parse(ZBox.Text, _current.ZOrder);
        _current.FontSize = Parse(FontSizeBox.Text, _current.FontSize);
        _current.Background = BackgroundBox.Text.Trim();
        _current.Foreground = ForegroundBox.Text.Trim();

        // A name is the only field shown in the list. Refresh that display without touching the
        // selection, otherwise selecting another layer immediately jumps back to the old one.
        if (nameChanged && refreshName)
            LayerList.Items.Refresh();
    }

    private void ClearFields()
    {
        foreach (var box in new[] { NameBox, TextBox, AllowWhenBox, XBox, YBox,
                     WidthBox, HeightBox, CropXBox, CropYBox, CropWidthBox, CropHeightBox,
                     OpacityBox, ZBox, FontSizeBox, BackgroundBox, ForegroundBox })
            box.Text = "";
        SourceBox.Text = "";

        EnabledCheck.IsChecked = false;
        VisibleCheck.IsChecked = false;
        BackgroundCheck.IsChecked = false;
        DetectionModeBox.SelectedItem = nameof(BackgroundDetectionMode.Off);
        KeyColorBox.Text = "#000000";
        ColorToleranceBox.Text = Number(12);
        MinCoverageBox.Text = Number(35);
        OutlineColorBox.Text = "#000000";
        OutlineToleranceBox.Text = Number(10);
        ProtectEnclosedCheck.IsChecked = true;
        _maskRows.Clear();
        MaskRegionsList.Items.Refresh();
    }

    private void OnBrowseImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiLanguage.T("Bild oder animiertes GIF auswählen"),
            Filter = UiLanguage.T("Bilder|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Alle Dateien|*.*"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true)
            return;

        SourceBox.Text = dialog.FileName;
        Commit();
        Changed?.Invoke();
    }

    private void RefreshSources()
    {
        var kind = (SourceKindBox.SelectedItem as string) ?? nameof(GlobalLayerSourceKind.Text);
        var isImage = kind == nameof(GlobalLayerSourceKind.Image);
        SourceLabel.Text = isImage ? UiLanguage.T("Bild / GIF (Pfad)") : UiLanguage.T("Quellname / Plugin-ID");
        BrowseImageButton.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed;

        var values = kind switch
        {
            nameof(GlobalLayerSourceKind.Plugin) => _plugins
                .Select(plugin => UiLanguage.TFormat($"{plugin.PluginId} ({plugin.LayerName})"))
                .Concat(_pluginPages.Select(GlobalLayerSourceName.PluginPageAlias))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            nameof(GlobalLayerSourceKind.Card) => _cards.ToArray(),
            nameof(GlobalLayerSourceKind.Applet) => _applets.ToArray(),
            _ => [],
        };

        SourceBox.ItemsSource = values;
    }

    // A plugin is addressed by id or layer name. Both aliases must follow the same decision so a
    // manual re-enable cannot be blocked by the alias that was not shown in the edited field.
    private void RejectPluginSource(string source)
    {
        // A plugin page is a user layer, not an installer registration. Rejecting it must not
        // permanently block a registered global layer with the same name.
        if (GlobalLayerSourceName.TryGetPluginPageTitle(source, out _))
            return;

        _config.RejectPluginSource(source);

        foreach (var plugin in MatchingPlugins(source))
        {
            _config.RejectPluginSource(plugin.PluginId);
            _config.RejectPluginSource(plugin.LayerName);
        }
    }

    private void AcceptPluginSource(string source)
    {
        if (GlobalLayerSourceName.TryGetPluginPageTitle(source, out _))
            return;

        _config.AcceptPluginSource(source);

        foreach (var plugin in MatchingPlugins(source))
        {
            _config.AcceptPluginSource(plugin.PluginId);
            _config.AcceptPluginSource(plugin.LayerName);
        }
    }

    private IEnumerable<LcdGlobalLayerSource> MatchingPlugins(string source) =>
        _plugins.Where(plugin =>
            string.Equals(plugin.PluginId, source, StringComparison.OrdinalIgnoreCase)
            || string.Equals(plugin.LayerName, source, StringComparison.OrdinalIgnoreCase));

    private static double Parse(string text, double fallback) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed class MaskRegionRow
    {
        public BackgroundMaskRegionKind Kind { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public string Display => $"{Kind} {X},{Y} {Width}x{Height}";

        public static MaskRegionRow From(BackgroundMaskRegion region) => new()
        {
            Kind = region.Kind,
            X = region.X,
            Y = region.Y,
            Width = region.Width,
            Height = region.Height,
        };

        public BackgroundMaskRegion ToRegion() => new()
        {
            Kind = Kind,
            X = X,
            Y = Y,
            Width = Width,
            Height = Height,
        };
    }
}
