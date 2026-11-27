using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;
using G19Control.LcdSdk;

namespace G19Control.App.Rendering;

/// <summary>
/// Turns visible host and plugin global layers into two premultiplied BGRA32 overlays: one behind
/// the active frame and one above it. Refresh runs on the UI thread; Compose only blends immutable
/// snapshots and is safe from capture, video and applet worker threads.
/// </summary>
internal sealed class GlobalLayerCompositor
{
    private const int Stride = LcdFrame.Width * 4;
    private static readonly byte[] EmptyOverlay = new byte[Stride * LcdFrame.Height];

    private readonly DrawingVisual _visual = new();
    private readonly RenderTargetBitmap _bitmap = new(
        LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Pbgra32);
    private readonly byte[] _renderBuffer = new byte[Stride * LcdFrame.Height];
    private readonly byte[] _activeBuffer = new byte[Stride * LcdFrame.Height];
    private readonly object _composeGate = new();
    private byte[] _backgroundSnapshot = EmptyOverlay;
    private byte[] _foregroundSnapshot = EmptyOverlay;
    private DetectionSelection? _selection;
    private readonly BackgroundDetectionStabilizer _stabilizer = new();
    private string _lastDetectionStateKey = "";

    /// <summary>True while at least one visible layer belongs behind the active frame.</summary>
    public bool HasBackgroundLayers { get; private set; }

    /// <summary>Diagnostic state of the last keying pass.</summary>
    public bool LastCandidateFound { get; private set; }
    public bool LastAppliedFound { get; private set; }
    public string LastStateKey { get; private set; } = "";

    /// <summary>Rebuilds both overlay snapshots. Call from the UI thread before composing a frame.</summary>
    public void Refresh(
        IReadOnlyList<GlobalLayer> layers,
        IReadOnlyList<PluginLayerBinding> pluginLayers,
        LcdRenderContext context)
    {
        // A registered ILcdGlobalLayer paints itself through a binding below. Skipping its host
        // entry avoids drawing the same user rectangle twice; plugin page layers have no binding and
        // are drawn from their captured pixels like applets.
        var providerDrawnNames = pluginLayers
            .Select(binding => binding.State.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var hostLayers = layers
            .Where(layer => !providerDrawnNames.Contains(layer.Name))
            .ToArray();
        var bindings = pluginLayers
            .OrderBy(binding => binding.State.ZOrder)
            .ThenBy(binding => binding.State.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Both groups keep the ZOrder of the source collections. The empty defaults preserve the
        // existing foreground-only behaviour until a background layer is actually defined.
        var backgroundLayers = hostLayers.Where(layer => layer.IsBackground).ToArray();
        var backgroundBindings = bindings.Where(binding => binding.State.IsBackground).ToArray();
        var foregroundLayers = hostLayers.Where(layer => !layer.IsBackground).ToArray();
        var foregroundBindings = bindings.Where(binding => !binding.State.IsBackground).ToArray();

        HasBackgroundLayers = backgroundLayers.Length > 0 || backgroundBindings.Length > 0;
        var selection = HasBackgroundLayers ? ResolveDetection(layers, pluginLayers) : null;
        var previous = Volatile.Read(ref _selection);
        if (!string.Equals(previous?.Key, selection?.Key, StringComparison.Ordinal))
        {
            // A different source or changed settings must not inherit an old automatic key.
            if (previous is not null)
                _stabilizer.Reset(previous.Key);
            if (selection is not null)
                _stabilizer.Reset(selection.Key);
        }

        Volatile.Write(ref _selection, selection);

        if (hostLayers.Length == 0 && bindings.Length == 0)
        {
            Volatile.Write(ref _backgroundSnapshot, EmptyOverlay);
            Volatile.Write(ref _foregroundSnapshot, EmptyOverlay);
            return;
        }

        Volatile.Write(ref _backgroundSnapshot,
            RenderSnapshot(backgroundLayers, backgroundBindings, context));
        Volatile.Write(ref _foregroundSnapshot,
            RenderSnapshot(foregroundLayers, foregroundBindings, context));
    }

    private static DetectionSelection? ResolveDetection(
        IReadOnlyList<GlobalLayer> layers, IReadOnlyList<PluginLayerBinding> pluginLayers)
    {
        // The first visible background layer with an active mode owns the single keying pass. Host
        // layers include provider-drawn entries; plugin bindings are checked afterwards for clarity.
        var host = layers
            .Where(layer => layer.Visible && layer.IsBackground
                && layer.Detection is { Mode: not BackgroundDetectionMode.Off })
            .OrderBy(layer => layer.ZOrder)
            .ThenBy(layer => layer.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (host is not null)
            return CreateSelection(host, "host");

        var plugin = pluginLayers
            .Where(binding => binding.State.Visible && binding.State.IsBackground
                && binding.State.Detection is { Mode: not BackgroundDetectionMode.Off })
            .OrderBy(binding => binding.State.ZOrder)
            .ThenBy(binding => binding.State.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (plugin is null)
            return null;

        var provider = $"plugin:{plugin.Provider.LayerName}:{plugin.Provider.GetType().FullName}";
        return CreateSelection(plugin.State, provider);
    }

    private static DetectionSelection CreateSelection(GlobalLayer layer, string sourceKey)
    {
        var detection = layer.Detection ?? new BackgroundDetectionConfig();
        var regions = (detection.MaskRegions ?? [])
            .OrderBy(region => region.Kind)
            .ThenBy(region => region.X)
            .ThenBy(region => region.Y)
            .ThenBy(region => region.Width)
            .ThenBy(region => region.Height)
            .Select(region => $"{(int)region.Kind}:{region.X}:{region.Y}:{region.Width}:{region.Height}");

        var key = string.Join('|',
            sourceKey,
            layer.Name,
            layer.SourceKind,
            layer.Source,
            detection.Mode,
            Number(detection.MinCoveragePercent),
            detection.KeyColor,
            Number(detection.ColorTolerancePercent),
            detection.OutlineColor,
            Number(detection.OutlineTolerancePercent),
            detection.ProtectEnclosed,
            string.Join(',', regions));

        return new DetectionSelection(detection.Clone(), key);
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>
    /// Blends the background overlay onto a final BGRA32 frame. Use <see cref="ComposeAll"/> for the
    /// full background/active/foreground order; this method only applies the overlay itself.
    /// </summary>
    public void ComposeBackground(byte[] target)
    {
        var overlay = Volatile.Read(ref _backgroundSnapshot);
        if (!ReferenceEquals(overlay, EmptyOverlay))
            LcdOverlayCompositor.Apply(target, overlay);
    }

    /// <summary>Blends the foreground overlay onto a final BGRA32 frame. Safe on any thread.</summary>
    public void Compose(byte[] target)
    {
        var overlay = Volatile.Read(ref _foregroundSnapshot);
        if (!ReferenceEquals(overlay, EmptyOverlay))
            LcdOverlayCompositor.Apply(target, overlay);
    }

    /// <summary>
    /// Blends background, active frame and foreground into the caller's compositing copy. The caller
    /// must not pass a reusable source buffer: mirror, video and applet paths already pass a copy,
    /// and RenderScreen clones its scene buffer when background layers are active. With no background
    /// layer this is exactly <see cref="Compose"/>, so existing output paths stay byte-identical.
    /// </summary>
    public void ComposeAll(byte[] target) =>
        ComposeAll(target, BackgroundSourceInfo.ForInternal("legacy"), []);

    /// <summary>
    /// Same blend order as <see cref="ComposeAll(byte[])"/> with the current source's
    /// <c>RemoveBg</c> decision. A denied or hard-excluded source keeps its frame fully opaque,
    /// while the background and foreground overlays are still applied.
    /// </summary>
    public void ComposeAll(byte[] target, BackgroundSourceInfo source) =>
        ComposeAll(target, source, []);

    /// <summary>
    /// Adds per-frame regions that must stay opaque, e.g. video widgets without an explicit
    /// <c>RemoveBg</c> opt-in. The regions supplement the source gate; they cannot be unlocked by
    /// its Debug override.
    /// </summary>
    public void ComposeAll(
        byte[] target,
        BackgroundSourceInfo source,
        IReadOnlyList<BackgroundProtectionRegion> protectedRegions)
    {
        LastCandidateFound = false;
        LastAppliedFound = false;
        LastStateKey = "";

        var background = Volatile.Read(ref _backgroundSnapshot);
        if (ReferenceEquals(background, EmptyOverlay))
        {
            Compose(target);
            return;
        }

        var foreground = Volatile.Read(ref _foregroundSnapshot);
        var selection = Volatile.Read(ref _selection);
        var stateKey = selection is null
            ? ""
            : selection.Key + "|" + source.Key + "|" + ProtectionSignature(protectedRegions);
        var detectionAllowed = selection is not null && BackgroundSourceGate.IsEnabled(source);
        LastStateKey = stateKey;

        // A changed geometry must not inherit the automatic key learned for the old regions.
        if (!string.Equals(stateKey, _lastDetectionStateKey, StringComparison.Ordinal))
        {
            if (_lastDetectionStateKey.Length > 0)
                _stabilizer.Reset(_lastDetectionStateKey);
            if (selection is not null && detectionAllowed)
                _stabilizer.Reset(stateKey);
            _lastDetectionStateKey = stateKey;
        }

        if (selection is not null && !detectionAllowed)
            _stabilizer.Reset(stateKey);

        var protectedPixels = BackgroundKeyer.BuildProtectionMask(
            protectedRegions, LcdFrame.Width, LcdFrame.Height);

        lock (_composeGate)
        {
            Buffer.BlockCopy(
                target, 0, _activeBuffer, 0, Math.Min(target.Length, _activeBuffer.Length));
            if (selection is not null && detectionAllowed)
            {
                var config = selection.Config;
                if (config.Mode == BackgroundDetectionMode.Automatic)
                {
                    var candidate = BackgroundKeyer.DetectAutomatic(
                        _activeBuffer, config, LcdFrame.Width, LcdFrame.Height, protectedPixels);
                    var held = _stabilizer.Update(stateKey, candidate, Environment.TickCount64);
                    LastCandidateFound = candidate.Found;
                    LastAppliedFound = held.Found;
                    BackgroundKeyer.ApplyAutomatic(
                        _activeBuffer, config, held, LcdFrame.Width, LcdFrame.Height, protectedPixels);
                }
                else
                {
                    BackgroundKeyer.Apply(
                        _activeBuffer, config, LcdFrame.Width, LcdFrame.Height, protectedPixels);
                }
            }

            ClearOpaque(target);
            LcdOverlayCompositor.Apply(target, background);
            LcdOverlayCompositor.ApplyStraight(target, _activeBuffer);
            LcdOverlayCompositor.Apply(target, foreground);
        }
    }

    private static string ProtectionSignature(IReadOnlyList<BackgroundProtectionRegion> regions)
    {
        if (regions.Count == 0)
            return "-";

        return string.Join(",", regions
            .OrderBy(region => region.X)
            .ThenBy(region => region.Y)
            .ThenBy(region => region.Width)
            .ThenBy(region => region.Height)
            .Select(region => string.Join(':',
                Number(region.X), Number(region.Y), Number(region.Width), Number(region.Height))));
    }

    private static void ClearOpaque(byte[] target)
    {
        for (var i = 0; i < target.Length; i += 4)
        {
            target[i] = 0;
            target[i + 1] = 0;
            target[i + 2] = 0;
            target[i + 3] = 0xFF;
        }
    }

    private byte[] RenderSnapshot(
        IReadOnlyList<GlobalLayer> hostLayers,
        IReadOnlyList<PluginLayerBinding> pluginLayers,
        LcdRenderContext context)
    {
        if (hostLayers.Count == 0 && pluginLayers.Count == 0)
            return EmptyOverlay;

        using (var dc = _visual.RenderOpen())
        {
            foreach (var layer in hostLayers)
                DrawHostLayer(dc, layer);

            foreach (var binding in pluginLayers)
                DrawPluginLayer(dc, binding, context);
        }

        _bitmap.Clear();
        _bitmap.Render(_visual);
        _bitmap.CopyPixels(_renderBuffer, Stride, 0);
        return (byte[])_renderBuffer.Clone();
    }

    private static void DrawPluginLayer(
        DrawingContext dc, PluginLayerBinding binding, LcdRenderContext context)
    {
        var rect = new Rect(
            binding.State.X, binding.State.Y,
            Math.Max(1, binding.State.Width), Math.Max(1, binding.State.Height));
        var transform = new MatrixTransform(
            rect.Width / LcdFrame.Width, 0, 0, rect.Height / LcdFrame.Height,
            rect.X, rect.Y);
        transform.Freeze();
        var clip = new RectangleGeometry(new Rect(0, 0, LcdFrame.Width, LcdFrame.Height));
        clip.Freeze();

        // The user owns the frame; the plugin only paints inside it. Clear() therefore fills the
        // frame instead of the whole overlay, and opacity/z-order apply uniformly.
        dc.PushOpacity(binding.State.Opacity / 255.0);
        dc.PushTransform(transform);
        dc.PushClip(clip);
        try
        {
            binding.Provider.RenderLayer(new WpfLcdCanvas(dc), context);
        }
        catch (Exception)
        {
            // One broken layer must not hide the card or the other layers.
        }
        finally
        {
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }
    }

    private static void DrawHostLayer(DrawingContext dc, GlobalLayer layer)
    {
        // A registered plugin layer has no captured pixels; its ILcdGlobalLayer provider draws it.
        // A plugin page layer does have pixels and stays fully user-transformable like an applet.
        if (layer.SourceKind == GlobalLayerSourceKind.Plugin && layer.Pixels is null)
            return;

        var pixels = layer.Pixels is { Length: >= Stride * LcdFrame.Height }
            ? layer.Pixels
            : null;

        // Image layers keep their current GIF frame in MediaCache instead of a captured pixel
        // buffer, so the same crop/rect transform applies to an animated source without a copy.
        var image = layer.SourceKind == GlobalLayerSourceKind.Image
            ? MediaCache.Image(layer.Source)
            : null;
        if (layer.SourceKind == GlobalLayerSourceKind.Image && image is null)
            return;

        var rect = new Rect(
            layer.X, layer.Y, Math.Max(1, layer.Width), Math.Max(1, layer.Height));
        var background = Brush(layer.Background);
        var foreground = Brush(layer.Foreground);

        dc.PushOpacity(layer.Opacity / 255.0);
        try
        {
            dc.DrawRoundedRectangle(background, null, rect, 4, 4);

            if (image is not null)
                DrawImageSource(dc, image, layer, rect);
            else if (pixels is not null)
                DrawCroppedImage(dc, pixels, layer, rect);

            if (layer.Text.Length > 0)
                LcdDraw.Text(
                    dc, layer.Text, layer.X + 6, layer.Y + 5, layer.FontSize, foreground);
        }
        finally
        {
            dc.Pop();
        }
    }

    private static void DrawImageSource(
        DrawingContext dc, ImageSource image, GlobalLayer layer, Rect rect)
    {
        if (image.Width <= 0 || image.Height <= 0
            || !double.IsFinite(image.Width) || !double.IsFinite(image.Height))
            return;

        var crop = LayerFrameCrop.From(
            layer.CropX, layer.CropY, layer.CropWidth, layer.CropHeight,
            LcdFrame.Width, LcdFrame.Height);
        var sourceX = crop.X / (double)LcdFrame.Width * image.Width;
        var sourceY = crop.Y / (double)LcdFrame.Height * image.Height;
        var sourceWidth = crop.Width / (double)LcdFrame.Width * image.Width;
        var sourceHeight = crop.Height / (double)LcdFrame.Height * image.Height;
        if (sourceWidth <= 0 || sourceHeight <= 0)
            return;

        var scaleX = rect.Width / sourceWidth;
        var scaleY = rect.Height / sourceHeight;
        var transform = new MatrixTransform(
            scaleX, 0, 0, scaleY,
            rect.X - sourceX * scaleX, rect.Y - sourceY * scaleY);
        transform.Freeze();
        var clip = new RectangleGeometry(rect);
        clip.Freeze();

        dc.PushClip(clip);
        dc.PushTransform(transform);
        try
        {
            dc.DrawImage(image, new Rect(0, 0, image.Width, image.Height));
        }
        finally
        {
            dc.Pop();
            dc.Pop();
        }
    }

    private static void DrawCroppedImage(
        DrawingContext dc, byte[] pixels, GlobalLayer layer, Rect rect)
    {
        var crop = LayerFrameCrop.From(
            layer.CropX, layer.CropY, layer.CropWidth, layer.CropHeight,
            LcdFrame.Width, LcdFrame.Height);
        if (crop.Width <= 0 || crop.Height <= 0)
            return;

        // An empty crop would hide the real source behind the layer's background. Fall back to the
        // complete image whenever the selected rectangle is blank but the source has content.
        var fullFrame = LayerFrameCrop.From(0, 0, 0, 0, LcdFrame.Width, LcdFrame.Height);
        if (crop.IsBlank(pixels, LcdFrame.Width, LcdFrame.Height)
            && !fullFrame.IsBlank(pixels, LcdFrame.Width, LcdFrame.Height))
        {
            crop = fullFrame;
        }

        // The whole source (default) or the selected part is scaled into the user's layer rectangle.
        var cropped = crop.Apply(pixels, LcdFrame.Width, LcdFrame.Height);
        var image = BitmapSource.Create(
            crop.Width, crop.Height, 96, 96,
            PixelFormats.Bgra32, null, cropped, crop.Width * 4);
        image.Freeze();
        dc.DrawImage(image, rect);
    }

    private static Brush Brush(string colorHex)
    {
        var normalized = LcdColor.Normalize(colorHex, "#FFFFFF");
        var (r, g, b) = LcdColor.Parse(normalized);
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private sealed record DetectionSelection(BackgroundDetectionConfig Config, string Key);
}
