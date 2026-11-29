using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.App.Localization;
using G19Control.App.Rendering;
using G19Control.App.Screens;
using G19Control.Core.Lcd;
using G19Control.Core.Monitoring;
using Microsoft.Win32;

namespace G19Control.App.Lcd;

/// <summary>
/// Graphical editor for JSON LCD layouts: pick widgets on a 2× stage, drag them, edit their
/// properties and watch the real renderer in the preview. Every saved layout becomes an LCD page.
/// </summary>
public partial class LcdEditorWindow : Window
{
    private static readonly Brush AccentBrush = Freeze(Color.FromRgb(0x4F, 0xC3, 0xF7));
    private static readonly Brush ClearBrush = Brushes.Transparent;

    private readonly LcdSceneRenderer _scene = new();
    private readonly SystemMonitor _monitor = new();
    private readonly WriteableBitmap _preview =
        new(LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Pbgra32, null);
    private readonly byte[] _previewPixels = new byte[LcdFrame.Width * LcdFrame.Height * 4];
    private readonly List<LcdLayout> _layouts = [];
    private readonly System.Windows.Threading.DispatcherTimer _previewTimer =
        new() { Interval = TimeSpan.FromMilliseconds(100) };

    private LcdLayout? _layout;
    private LcdWidget? _selected;
    private LcdLayer? _selectedLayer;
    private Border? _dragFrame;
    private Point _dragStart;
    private double _dragX;
    private double _dragY;
    private bool _updating;
    private bool _dirty;

    /// <summary>Raised after layouts were saved, created or deleted.</summary>
    public event Action? LayoutsChanged;

    /// <summary>Raised when the user wants the app to show the edited layout right away.</summary>
    public event Action<LcdLayout>? ShowRequested;

    /// <summary>Optional link to the shared block editor set by the host window.</summary>
    public Action? OpenFlowEditor { get; init; }

    private void OnOpenFlowEditor(object sender, RoutedEventArgs e) => OpenFlowEditor?.Invoke();

    public LcdEditorWindow()
    {
        InitializeComponent();

        PreviewImage.Source = _preview;

        foreach (var kind in LcdWidgetKind.All)
            AddKind.Items.Add(kind);
        foreach (var source in LcdWidgetKind.Sources)
            SourceSelect.Items.Add(source);

        AddKind.SelectedIndex = 0;
        SourceSelect.SelectedIndex = 0;
        LayoutSelect.DisplayMemberPath = "Name";

        // Layouts may contain GIFs, videos, marquees and blinking text, so the preview has to keep
        // rendering instead of only refreshing when a property changes.
        _previewTimer.Tick += (_, _) => RenderPreview();
        _previewTimer.Start();

        LcdPluginLoader.EnsureFolder();
        RefreshPluginInfo();

        LoadLayouts(null);
    }

    private void RefreshPluginInfo()
    {
        var errors = new List<string>();
        var plugins = LcdPluginLoader.Load(errors);
        var names = plugins.Count == 0
            ? UiLanguage.T("noch keine Plugins geladen")
            : string.Join(", ", plugins.Select(p => p.Title));

        PluginInfo.Text = UiLanguage.TFormat($"{names}\nOrdner: {LcdPluginLoader.Folder}");
        if (errors.Count > 0)
            PluginInfo.Text += "\n" + string.Join("\n", errors.Take(3));
    }

    private void LoadLayouts(string? selectPath)
    {
        _layouts.Clear();
        var errors = new List<string>();

        foreach (var file in LcdLayout.EnumerateFiles())
        {
            try
            {
                _layouts.Add(LcdLayout.Load(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or System.Text.Json.JsonException or InvalidDataException)
            {
                errors.Add(UiLanguage.TFormat($"{Path.GetFileName(file)}: {ex.Message}"));
            }
        }

        if (_layouts.Count == 0)
        {
            var created = LcdLayout.CreateDefault("Standard");
            try
            {
                created.Save();
                _layouts.Add(created);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(ex.Message);
            }
        }

        RefreshLayoutCombo(selectPath);
        StatusText.Text = errors.Count > 0
            ? string.Join(" · ", errors)
            : UiLanguage.T("Layouts liegen in %APPDATA%\\G19Control\\lcd. Jede Datei wird eine eigene LCD-Karte.");
    }

    private void RefreshLayoutCombo(string? selectPath)
    {
        _updating = true;
        LayoutSelect.Items.Clear();
        foreach (var layout in _layouts)
            LayoutSelect.Items.Add(layout);

        var index = selectPath is null
            ? 0
            : _layouts.FindIndex(l => string.Equals(l.FilePath, selectPath, StringComparison.OrdinalIgnoreCase));

        LayoutSelect.SelectedIndex = Math.Max(0, index);
        _updating = false;

        OnLayoutSelected(LayoutSelect, null!);
    }

    private void OnLayoutSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating)
            return;

        _layout = LayoutSelect.SelectedItem as LcdLayout;
        _selected = null;
        _selectedLayer = _layout?.Layers.FirstOrDefault();
        _dirty = false;

        _updating = true;
        NameBox.Text = _layout?.Name ?? "";
        LayoutBackgroundBox.Text = _layout?.Background ?? "";
        SeekSecondsBox.Text = Num(_layout?.SeekSeconds ?? 10);
        var customOverlay = _layout?.HasCustomOverlay == true;
        OverlayXBox.Text = customOverlay ? Num(_layout!.OverlayX) : "";
        OverlayYBox.Text = customOverlay ? Num(_layout!.OverlayY) : "";
        OverlayWBox.Text = customOverlay ? Num(_layout!.OverlayWidth) : "";
        OverlayHBox.Text = customOverlay ? Num(_layout!.OverlayHeight) : "";
        _updating = false;

        RefreshLayerList();
        RefreshWidgetList();
        FillLayerProperties();
        FillProperties();
        RebuildStage();
        RenderPreview();
    }

    private void RefreshLayoutComboLabels()
    {
        var index = LayoutSelect.SelectedIndex;
        _updating = true;
        LayoutSelect.Items.Refresh();
        LayoutSelect.SelectedIndex = index;
        _updating = false;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating || _layout is null)
            return;

        _layout.Name = NameBox.Text;
        _dirty = true;
        RefreshLayoutComboLabels();
        RenderPreview();
    }

    // ---- layers -----------------------------------------------------------------------------

    private void RefreshLayerList()
    {
        _updating = true;

        try
        {
            LayerList.Items.Clear();

            if (_layout is not null)
            {
                foreach (var layer in _layout.Layers)
                    LayerList.Items.Add(layer);
            }

            LayerList.SelectedItem = _selectedLayer;
        }
        finally
        {
            _updating = false;
        }
    }

    private void FillLayerProperties()
    {
        _updating = true;

        try
        {
            var layer = _selectedLayer;
            LayerNameBox.IsEnabled = layer is not null;
            LayerVisibleCheck.IsEnabled = layer is not null;
            LayerBackgroundBox.IsEnabled = layer is not null;
            LayerImageBox.IsEnabled = layer is not null;
            LayerVideoBox.IsEnabled = layer is not null;
            LayerVideoFpsBox.IsEnabled = layer is not null;
            LayerRemoveBgCheck.IsEnabled = layer is not null;
            LayerConditionBox.IsEnabled = layer is not null;

            LayerNameBox.Text = layer?.Name ?? "";
            LayerVisibleCheck.IsChecked = layer?.Visible ?? false;
            LayerBackgroundBox.Text = layer?.Background ?? "";
            LayerImageBox.Text = layer?.BackgroundImage ?? "";
            LayerVideoBox.Text = layer?.BackgroundVideo ?? "";
            LayerVideoFpsBox.Text = Num(layer?.BackgroundFps ?? 30);
            LayerRemoveBgCheck.IsChecked = layer?.RemoveBg ?? false;
            LayerConditionBox.Text = layer?.ShowWhen ?? "";
        }
        finally
        {
            _updating = false;
        }
    }

    private void OnLayerSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating)
            return;

        _selectedLayer = LayerList.SelectedItem as LcdLayer;
        FillLayerProperties();
        RenderPreview();
    }

    private void OnAddLayer(object sender, RoutedEventArgs e)
    {
        if (_layout is null)
            return;

        _selectedLayer = _layout.AddLayer();
        _selectedLayer.Visible = true;
        _dirty = true;

        RefreshLayerList();
        FillLayerProperties();
        RenderPreview();
    }

    private void OnRemoveLayer(object sender, RoutedEventArgs e)
    {
        if (_layout is null || _selectedLayer is null)
            return;

        var name = _selectedLayer.Name;

        // Widgets stay in the layout; they fall back to the base layer instead of disappearing.
        foreach (var widget in _layout.Widgets)
        {
            if (string.Equals(widget.Layer, name, StringComparison.OrdinalIgnoreCase))
                widget.Layer = "";
        }

        _layout.Layers.Remove(_selectedLayer);
        _selectedLayer = _layout.Layers.FirstOrDefault();
        _dirty = true;

        RefreshLayerList();
        RefreshWidgetList();
        FillLayerProperties();
        RebuildStage();
        RenderPreview();
    }

    private void OnLayoutPropertyChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating || _layout is null)
            return;

        _layout.Background = LayoutBackgroundBox.Text.Trim();
        if (TryNumber(SeekSecondsBox, out var seek))
            _layout.SeekSeconds = (int)Math.Clamp(seek, 1, 60);

        // Empty fields stay at -1; the same NormalizeOverlay() used on load repairs partial or
        // out-of-range entries, so the editor and the renderer always agree.
        _layout.OverlayX = TryNumber(OverlayXBox, out var ox) ? ox : -1;
        _layout.OverlayY = TryNumber(OverlayYBox, out var oy) ? oy : -1;
        _layout.OverlayWidth = TryNumber(OverlayWBox, out var ow) ? ow : -1;
        _layout.OverlayHeight = TryNumber(OverlayHBox, out var oh) ? oh : -1;
        _layout.NormalizeOverlay();

        _dirty = true;
        RenderPreview();
    }

    private void OnLayerPropertyChanged(object sender, RoutedEventArgs e)
    {
        if (_updating || _layout is null || _selectedLayer is null)
            return;

        var layer = _selectedLayer;
        var name = LayerNameBox.Text.Trim();

        if (name.Length > 0)
        {
            // Renaming must follow the widgets that point at the old name.
            if (!string.Equals(layer.Name, name, StringComparison.Ordinal))
            {
                foreach (var widget in _layout.Widgets)
                {
                    if (string.Equals(widget.Layer, layer.Name, StringComparison.OrdinalIgnoreCase))
                        widget.Layer = name;
                }

                layer.Name = name;
            }
        }

        layer.Visible = LayerVisibleCheck.IsChecked == true;
        layer.Background = LayerBackgroundBox.Text.Trim();
        layer.BackgroundImage = LayerImageBox.Text.Trim();
        layer.BackgroundVideo = LayerVideoBox.Text.Trim();
        if (TryNumber(LayerVideoFpsBox, out var layerFps))
            layer.BackgroundFps = (int)Math.Clamp(layerFps, 1, 60);
        layer.RemoveBg = LayerRemoveBgCheck.IsChecked == true;
        layer.ShowWhen = LayerConditionBox.Text.Trim();

        _dirty = true;
        RefreshLayerList();
        RefreshWidgetList();
        RebuildStage();
        RenderPreview();
    }

    private void RefreshWidgetList()
    {
        _updating = true;
        WidgetList.Items.Clear();
        if (_layout is not null)
        {
            foreach (var widget in _layout.Widgets)
                WidgetList.Items.Add(Describe(widget));
        }

        WidgetList.SelectedIndex = _selected is null || _layout is null
            ? -1
            : _layout.Widgets.IndexOf(_selected);
        _updating = false;
    }

    private static string Describe(LcdWidget widget) =>
        $"{widget.Kind,-6} {(string.IsNullOrWhiteSpace(widget.Layer) ? "" : widget.Layer + " ")}" +
        $"{widget.X,4:0},{widget.Y,3:0}  {widget.Width:0}×{widget.Height:0}  " +
        UiLanguage.TFormat($"{(string.IsNullOrWhiteSpace(widget.Text) ? "" : widget.Text)}").TrimEnd();

    private void OnWidgetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || _layout is null)
            return;

        _selected = WidgetList.SelectedIndex >= 0 && WidgetList.SelectedIndex < _layout.Widgets.Count
            ? _layout.Widgets[WidgetList.SelectedIndex]
            : null;

        FillProperties();
        HighlightSelection();
        RenderPreview();
    }

    private void FillProperties()
    {
        _updating = true;
        var widget = _selected;

        XBox.Text = Num(widget?.X ?? 0);
        YBox.Text = Num(widget?.Y ?? 0);
        WBox.Text = Num(widget?.Width ?? 0);
        HBox.Text = Num(widget?.Height ?? 0);
        SizeBox.Text = Num(widget?.FontSize ?? 14);
        ColorBox.Text = widget?.Color ?? "#F2F2F4";
        GradientBox.Text = widget?.Gradient ?? "";
        TextValueBox.Text = widget?.Text ?? "";
        FormatBox.Text = widget?.Format ?? "";
        ImageBox.Text = widget?.ImagePath ?? "";
        BoldCheck.IsChecked = widget?.Bold ?? false;
        RightCheck.IsChecked = widget?.Right ?? false;
        CenterCheck.IsChecked = widget?.Center ?? false;
        WrapCheck.IsChecked = widget?.Wrap ?? false;
        ScrollCheck.IsChecked = widget?.Scroll ?? false;
        BlinkCheck.IsChecked = widget?.Blink ?? false;
        LoopCheck.IsChecked = widget?.Loop ?? true;
        FpsBox.Text = Num(widget?.Fps ?? 30);
        HostAudioCheck.IsChecked = widget?.HostAudioEnabled ?? false;
        WidgetRemoveBgCheck.IsChecked = widget?.RemoveBg ?? false;
        var volume = Math.Clamp(widget?.Volume ?? 70, 0, 100);
        VolumeSlider.Value = volume;
        VolumeLabel.Text = $"{volume} %" + (volume == 0 ? " · stumm" : "");
        ScrollSpeedBox.Text = Num(widget?.ScrollSpeed ?? 40);
        BlinkMsBox.Text = Num(widget?.BlinkMs ?? 600);
        SourceSelect.SelectedItem = widget?.Source ?? "cpu";

        WidgetLayerSelect.Items.Clear();
        WidgetLayerSelect.Items.Add("");

        if (_layout is not null)
        {
            foreach (var layer in _layout.Layers)
                WidgetLayerSelect.Items.Add(layer.Name);
        }

        WidgetLayerSelect.Text = widget?.Layer ?? "";

        _updating = false;
    }

    private static string Num(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    private void OnPropertyChanged(object sender, RoutedEventArgs e)
    {
        if (_updating || _selected is null)
            return;

        var widget = _selected;

        if (TryNumber(XBox, out var x)) widget.X = x;
        if (TryNumber(YBox, out var y)) widget.Y = y;
        if (TryNumber(WBox, out var w)) widget.Width = Math.Max(1, w);
        if (TryNumber(HBox, out var h)) widget.Height = Math.Max(1, h);
        if (TryNumber(SizeBox, out var size)) widget.FontSize = Math.Clamp(size, 5, 72);
        if (TryNumber(ScrollSpeedBox, out var speed)) widget.ScrollSpeed = Math.Clamp(speed, 5, 400);
        if (TryNumber(BlinkMsBox, out var blink)) widget.BlinkMs = (int)Math.Clamp(blink, 100, 5000);
        if (TryNumber(FpsBox, out var fps)) widget.Fps = (int)Math.Clamp(fps, 1, 60);

        widget.Text = TextValueBox.Text;
        widget.Color = LcdColor.Normalize(ColorBox.Text, "#F2F2F4");
        widget.Gradient = string.IsNullOrWhiteSpace(GradientBox.Text)
            ? ""
            : LcdColor.Normalize(GradientBox.Text, widget.Color);
        widget.Format = FormatBox.Text;
        widget.ImagePath = ImageBox.Text;
        widget.Bold = BoldCheck.IsChecked == true;
        widget.Right = RightCheck.IsChecked == true;
        widget.Center = CenterCheck.IsChecked == true;
        widget.Wrap = WrapCheck.IsChecked == true;
        widget.Scroll = ScrollCheck.IsChecked == true;
        widget.Blink = BlinkCheck.IsChecked == true;
        widget.Loop = LoopCheck.IsChecked == true;
        widget.HostAudioEnabled = HostAudioCheck.IsChecked == true;
        widget.RemoveBg = WidgetRemoveBgCheck.IsChecked == true;
        widget.Source = SourceSelect.SelectedItem as string ?? "cpu";

        if (widget.Right && widget.Center)
            widget.Center = false;

        if (_layout is not null)
            _layout.AssignLayer(widget, WidgetLayerSelect.Text);

        _dirty = true;

        _updating = true;
        RefreshLayerList();
        _updating = false;

        RebuildStage();
        RenderPreview();

        var index = WidgetList.SelectedIndex;
        if (index >= 0)
        {
            _updating = true;
            WidgetList.Items[index] = Describe(widget);
            _updating = false;
        }
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || _selected is null)
            return;

        var volume = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        _selected.Volume = volume;
        VolumeLabel.Text = $"{volume} %" + (volume == 0 ? " · stumm" : "");
        _dirty = true;
    }

    /// <summary>
    /// Mirrors an LCD-key volume change into the editor slider when the edited widget is the one
    /// that was changed. Called by the main window instead of reloading the whole page.
    /// </summary>
    public void UpdateVolumeFromLcd(string pageKey, int widgetIndex, int volume)
    {
        if (_layout is null || !string.Equals(_layout.FilePath, pageKey, StringComparison.OrdinalIgnoreCase))
            return;

        if (widgetIndex < 0 || widgetIndex >= _layout.Widgets.Count)
            return;

        var widget = _layout.Widgets[widgetIndex];
        widget.Volume = Math.Clamp(volume, 0, 100);

        if (!ReferenceEquals(_selected, widget))
            return;

        _updating = true;
        VolumeSlider.Value = widget.Volume;
        VolumeLabel.Text = $"{widget.Volume} %" + (widget.Volume == 0 ? " · stumm" : "");
        _updating = false;
        _dirty = true;
    }

    private static bool TryNumber(TextBox box, out double value) =>
        double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
        || double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// An editable ComboBox only commits typed text on focus loss; treat it like any other
    /// property change so the widget moves to the new layer without pressing Enter.
    /// </summary>
    private void OnWidgetLayerLostFocus(object sender, RoutedEventArgs e) => OnPropertyChanged(sender, e);

    private void RebuildStage()
    {
        WidgetLayer.Children.Clear();
        if (_layout is null)
            return;

        foreach (var widget in _layout.Widgets)
        {
            var frame = CreateFrame(widget);
            Canvas.SetLeft(frame, widget.X);
            Canvas.SetTop(frame, widget.Y);
            WidgetLayer.Children.Add(frame);
        }
    }

    private Border CreateFrame(LcdWidget widget)
    {
        var frame = new Border
        {
            Tag = widget,
            Width = widget.Width,
            Height = widget.Height,
            Background = ClearBrush,
            BorderBrush = widget == _selected ? AccentBrush : ClearBrush,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Cursor = Cursors.SizeAll,
        };

        var color = ToBrush(widget.Color);
        var typefaceWeight = widget.Bold ? FontWeights.SemiBold : FontWeights.Normal;

        switch (widget.Kind)
        {
            case LcdWidgetKind.Rect:
            case LcdWidgetKind.Line:
                frame.Background = color;
                break;

            case LcdWidgetKind.Bar:
                frame.Background = ToBrush("#26262E");
                frame.Child = new Border
                {
                    Background = color,
                    Width = Math.Max(2, widget.Width * 0.6),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                break;

            case LcdWidgetKind.Image:
            case LcdWidgetKind.Gif:
                var image = TryImage(widget);
                frame.Child = image is null
                    ? new TextBlock { Text = widget.Kind, Foreground = color, FontSize = 11 }
                    : new Image { Source = image, Stretch = Stretch.Fill };
                break;

            case LcdWidgetKind.Video:
                frame.Child = new TextBlock
                {
                    Text = UiLanguage.T("Video"),
                    Foreground = color,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                break;

            default:
                frame.Child = new TextBlock
                {
                    Text = DesignerText(widget),
                    Foreground = color,
                    FontSize = widget.FontSize,
                    FontWeight = typefaceWeight,
                    TextAlignment = widget.Right ? TextAlignment.Right : TextAlignment.Left,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                break;
        }

        frame.MouseLeftButtonDown += OnFrameMouseDown;
        return frame;
    }

    private static string DesignerText(LcdWidget widget) => widget.Kind switch
    {
        LcdWidgetKind.Clock => string.IsNullOrWhiteSpace(widget.Format) ? "HH:mm:ss" : widget.Format,
        LcdWidgetKind.Date => string.IsNullOrWhiteSpace(widget.Format) ? "dd.MM.yyyy" : widget.Format,
        LcdWidgetKind.Value => string.IsNullOrWhiteSpace(widget.Text)
            ? widget.Source
            : widget.Text + " …",
        _ => string.IsNullOrWhiteSpace(widget.Text) ? UiLanguage.T("Text") : widget.Text,
    };

    private static ImageSource? TryImage(LcdWidget widget)
    {
        if (string.IsNullOrWhiteSpace(widget.ImagePath))
            return null;

        var path = Path.IsPathRooted(widget.ImagePath)
            ? widget.ImagePath
            : Path.Combine(LcdLayout.Folder, widget.ImagePath);

        try
        {
            if (!File.Exists(path))
                return null;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(path));
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
        {
            return null;
        }
    }

    private void OnFrameMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border { Tag: LcdWidget widget } frame || _layout is null)
            return;

        _selected = widget;
        _updating = true;
        WidgetList.SelectedIndex = _layout.Widgets.IndexOf(widget);
        _updating = false;

        FillProperties();
        HighlightSelection();

        _dragFrame = frame;
        _dragStart = e.GetPosition(WidgetLayer);
        _dragX = widget.X;
        _dragY = widget.Y;
        frame.CaptureMouse();
        e.Handled = true;
    }

    private void OnStageMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragFrame?.Tag is not LcdWidget widget || e.LeftButton != MouseButtonState.Pressed)
            return;

        var delta = e.GetPosition(WidgetLayer) - _dragStart;
        widget.X = Math.Clamp(Math.Round(_dragX + delta.X), 0, LcdFrame.Width - 1);
        widget.Y = Math.Clamp(Math.Round(_dragY + delta.Y), 0, LcdFrame.Height - 1);

        Canvas.SetLeft(_dragFrame, widget.X);
        Canvas.SetTop(_dragFrame, widget.Y);

        _updating = true;
        XBox.Text = Num(widget.X);
        YBox.Text = Num(widget.Y);
        _updating = false;

        _dirty = true;
        RenderPreview();
    }

    private void OnStageMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragFrame is null)
            return;

        _dragFrame.ReleaseMouseCapture();

        var index = WidgetList.SelectedIndex;
        if (index >= 0 && _dragFrame.Tag is LcdWidget widget)
        {
            _updating = true;
            WidgetList.Items[index] = Describe(widget);
            _updating = false;
        }

        _dragFrame = null;
    }

    private void HighlightSelection()
    {
        foreach (var frame in WidgetLayer.Children.OfType<Border>())
            frame.BorderBrush = frame.Tag == _selected ? AccentBrush : ClearBrush;
    }

    private void RenderPreview()
    {
        if (_layout is null)
            return;

        var data = new LcdScreenData(
            UiLanguage.T("Profil 1/1 · Vorschau"),
            "#7E0015",
            true,
            UiLanguage.T("LCD verbunden"),
            "–",
            "–",
            _monitor.Sample(),
            default,
            0,
            1,
            1);

        var bgra = _scene.Render(dc =>
            new WidgetScreen(_layout, LcdLayout.Folder).Render(dc, DateTimeOffset.Now, data));

        Buffer.BlockCopy(bgra, 0, _previewPixels, 0, _previewPixels.Length);
        _preview.WritePixels(
            new Int32Rect(0, 0, LcdFrame.Width, LcdFrame.Height),
            _previewPixels,
            LcdFrame.Width * 4,
            0);
    }

    private void OnAddWidget(object sender, RoutedEventArgs e)
    {
        if (_layout is null)
            return;

        var kind = AddKind.SelectedItem as string ?? LcdWidgetKind.Text;
        var widget = new LcdWidget { Kind = kind, X = 24, Y = 24 };

        switch (kind)
        {
            case LcdWidgetKind.Rect:
                widget.Width = 100;
                widget.Height = 60;
                widget.Color = "#24495C";
                break;
            case LcdWidgetKind.Line:
                widget.Width = 240;
                widget.Height = 2;
                widget.Color = "#4FC3F7";
                break;
            case LcdWidgetKind.Bar:
                widget.Width = 240;
                widget.Height = 12;
                widget.Color = "#3DDC84";
                break;
            case LcdWidgetKind.Image:
            case LcdWidgetKind.Gif:
            case LcdWidgetKind.Video:
                widget.Width = 160;
                widget.Height = 120;
                break;
            case LcdWidgetKind.Clock:
                widget.Y = 80;
                widget.Width = 280;
                widget.Height = 56;
                widget.FontSize = 44;
                widget.Bold = true;
                widget.Color = "#3DDC84";
                break;
            case LcdWidgetKind.Value:
                widget.Width = 280;
                widget.Source = "cpu";
                widget.Format = "{0:0} %";
                break;
        }

        _layout.Widgets.Add(widget);
        _layout.AssignLayer(widget, _selectedLayer?.Name ?? "");
        _selected = widget;
        _dirty = true;

        RefreshWidgetList();
        FillProperties();
        RebuildStage();
        RenderPreview();
    }

    private void OnRemoveWidget(object sender, RoutedEventArgs e)
    {
        if (_layout is null || _selected is null)
            return;

        var index = _layout.Widgets.IndexOf(_selected);
        if (index < 0)
            return;

        _layout.Widgets.RemoveAt(index);
        _selected = _layout.Widgets.Count == 0
            ? null
            : _layout.Widgets[Math.Min(index, _layout.Widgets.Count - 1)];
        _dirty = true;

        RefreshWidgetList();
        FillProperties();
        RebuildStage();
        RenderPreview();
    }

    private void OnDuplicateWidget(object sender, RoutedEventArgs e)
    {
        if (_layout is null || _selected is null)
            return;

        var copy = _selected.Clone();
        copy.X = Math.Min(copy.X + 8, LcdFrame.Width - 1);
        copy.Y = Math.Min(copy.Y + 8, LcdFrame.Height - 1);

        _layout.Widgets.Insert(_layout.Widgets.IndexOf(_selected) + 1, copy);
        _selected = copy;
        _dirty = true;

        RefreshWidgetList();
        FillProperties();
        RebuildStage();
        RenderPreview();
    }

    private void OnMoveUp(object sender, RoutedEventArgs e) => MoveWidget(-1);

    private void OnMoveDown(object sender, RoutedEventArgs e) => MoveWidget(1);

    private void MoveWidget(int direction)
    {
        if (_layout is null || _selected is null)
            return;

        var index = _layout.Widgets.IndexOf(_selected);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= _layout.Widgets.Count)
            return;

        (_layout.Widgets[index], _layout.Widgets[target]) = (_layout.Widgets[target], _layout.Widgets[index]);
        _dirty = true;

        RefreshWidgetList();
        RebuildStage();
        RenderPreview();
    }

    private void OnSaveLayout(object sender, RoutedEventArgs e)
    {
        if (_layout is null)
            return;

        _layout.Name = NameBox.Text;

        try
        {
            var path = _layout.Save();
            StatusText.Text = UiLanguage.T("Gespeichert: ") + path;
            _dirty = false;
            LoadLayouts(path);
            LayoutsChanged?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = UiLanguage.T("Speichern fehlgeschlagen: ") + ex.Message;
        }
    }

    private void OnNewLayout(object sender, RoutedEventArgs e)
    {
        var layout = LcdLayout.CreateDefault("Layout " + (_layouts.Count + 1));
        _layouts.Add(layout);
        _selected = null;

        _updating = true;
        LayoutSelect.Items.Add(layout);
        LayoutSelect.SelectedItem = layout;
        _updating = false;

        OnLayoutSelected(LayoutSelect, null!);
        StatusText.Text = UiLanguage.T("Neues Layout – Namen vergeben und speichern.");
    }

    private void OnDeleteLayout(object sender, RoutedEventArgs e)
    {
        if (_layout is null)
            return;

        if (MessageBox.Show(this,
                string.Format(CultureInfo.CurrentCulture,
                    UiLanguage.T("Layout \"{0}\" löschen?"), _layout.Name),
                UiLanguage.T("LCD-Editor"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            if (_layout.FilePath is not null && File.Exists(_layout.FilePath))
                File.Delete(_layout.FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = UiLanguage.T("Löschen fehlgeschlagen: ") + ex.Message;
            return;
        }

        LoadLayouts(null);
        LayoutsChanged?.Invoke();
        StatusText.Text = UiLanguage.T("Layout gelöscht.");
    }

    private void OnShowPage(object sender, RoutedEventArgs e)
    {
        if (_layout is null)
            return;

        ShowRequested?.Invoke(_layout);
    }

    private void OnBrowseImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiLanguage.T("Bild oder Video für das Widget"),
            Filter = UiLanguage.T("Medien|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.mp4;*.avi;*.wmv;*.mov;*.m4v;*.mkv")
                + UiLanguage.T("|Bilder|*.png;*.jpg;*.jpeg;*.bmp;*.gif")
                + UiLanguage.T("|Videos|*.mp4;*.avi;*.wmv;*.mov;*.m4v;*.mkv")
                + UiLanguage.T("|Alle Dateien|*.*"),
        };

        if (dialog.ShowDialog(this) == true)
            ImageBox.Text = RelativePath(dialog.FileName);
    }

    private void OnBrowseLayerImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiLanguage.T("Hintergrundbild der Ebene"),
            Filter = UiLanguage.T("Bilder|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Alle Dateien|*.*"),
        };

        if (dialog.ShowDialog(this) == true)
            LayerImageBox.Text = RelativePath(dialog.FileName);
    }

    private void OnBrowseLayerVideo(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiLanguage.T("Hintergrundvideo der Ebene"),
            Filter = UiLanguage.T("Videos|*.mp4;*.avi;*.wmv;*.mov;*.m4v;*.mkv|Alle Dateien|*.*"),
        };

        if (dialog.ShowDialog(this) == true)
            LayerVideoBox.Text = RelativePath(dialog.FileName);
    }

    /// <summary>Paths inside the LCD folder are stored relative, so a layout folder stays portable.</summary>
    private static string RelativePath(string file)
    {
        var full = Path.GetFullPath(file);
        var folder = Path.GetFullPath(LcdLayout.Folder);
        var relative = full.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        return relative ? Path.GetRelativePath(folder, full) : full;
    }

    private void OnOpenPluginFolder(object sender, RoutedEventArgs e)
    {
        LcdPluginLoader.EnsureFolder();

        try
        {
            Process.Start(new ProcessStartInfo(LcdPluginLoader.Folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            StatusText.Text = UiLanguage.T("Ordner konnte nicht geöffnet werden: ") + ex.Message;
        }
    }

    private static Brush ToBrush(string hex)
    {
        var (r, g, b) = LcdColor.Parse(hex);
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _previewTimer.Stop();
        WpfLcdCanvas.ClearCaches();

        if (_dirty)
            LayoutsChanged?.Invoke();
    }
}
