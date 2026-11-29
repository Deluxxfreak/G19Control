using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.App.Localization;
using G19Control.App.Rendering;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;
using G19Control.Core.Video;

namespace G19Control.App.Screens;

/// <summary>
/// An LCD page defined by a JSON layout (<see cref="LcdLayout"/>). Widgets are drawn in list
/// order, so later entries sit on top of earlier ones; widgets with a <see cref="LcdWidget.Layer"/>
/// are grouped into named layers that can carry their own background and be toggled at runtime.
/// </summary>
internal sealed class WidgetScreen : ILcdScreen
{
    private static readonly object BrushGate = new();
    private static readonly Dictionary<string, Brush> Brushes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Brush> Gradients = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex Placeholder = new(
        @"\{([a-zA-Z]+)(?::([^}]*))?\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly LcdLayout _layout;
    private readonly string _baseFolder;
    private readonly VideoPlaybackCoordinator? _coordinator;
    private int? _preferredFps;

    public WidgetScreen(
        LcdLayout layout, string? baseFolder = null, VideoPlaybackCoordinator? coordinator = null)
    {
        _layout = layout;
        _coordinator = coordinator;
        _baseFolder = baseFolder
            ?? (layout.FilePath is null
                ? LcdLayout.Folder
                : Path.GetDirectoryName(layout.FilePath) ?? LcdLayout.Folder);
    }

    public string Title => _layout.Name;

    public LcdLayout Layout => _layout;

    public IReadOnlyList<LcdLayer> Layers => _layout.Layers;

    /// <summary>
    /// Highest refresh rate this page needs, capped at the LCD target of 30 pictures per second.
    /// 0 means nothing on the page animates and the one-second tick is enough.
    /// </summary>
    public int PreferredFps => _preferredFps ??= CalculatePreferredFps();

    /// <summary>
    /// Shows, hides or toggles a layer of this page and returns a short status text. The change is
    /// runtime-only; saving the layout keeps <see cref="LcdLayer.Visible"/> exactly as stored.
    /// </summary>
    public string SetLayer(string target)
    {
        var separator = target.IndexOf(':');
        var operation = separator < 0 ? "toggle" : target[..separator].Trim().ToLowerInvariant();
        var name = separator < 0 ? target.Trim() : target[(separator + 1)..].Trim();

        if (name.Length == 0)
            return UiLanguage.T("Ebene ohne Namen – erwartet z. B. layer:toggle:Details");

        var layer = _layout.FindLayer(name);
        if (layer is null)
            return UiLanguage.T("Ebene") + UiLanguage.TFormat($" „{name}“ ") + UiLanguage.T("gibt es auf dieser Karte nicht.");

        layer.Visible = operation switch
        {
            "show" or "on" => true,
            "hide" or "off" => false,
            "toggle" => !layer.Visible,
            _ => layer.Visible,
        };

        // A newly visible layer may contain a video or GIF, so the page's rate has to be rechecked.
        _preferredFps = null;

        var state = layer.Visible ? UiLanguage.T("sichtbar") : UiLanguage.T("ausgeblendet");
        var condition = string.IsNullOrWhiteSpace(layer.ShowWhen)
            ? ""
            : " (" + UiLanguage.T("Bedingung") + ": " + layer.ShowWhen + ")";

        return UiLanguage.T("Ebene") + UiLanguage.TFormat($" „{layer.Name}“ {state}{condition}.");
    }

    public void Render(DrawingContext dc, DateTimeOffset now, LcdScreenData data)
    {
        if (_layout.Background.Length > 0)
            dc.DrawRectangle(Brush(_layout.Background), null, new Rect(0, 0, LcdDraw.Width, LcdDraw.Height));

        // Base widgets sit below every named layer.
        DrawWidgets(dc, "", now, data);

        var condition = new LcdConditionData(
            data.ProfileText,
            data.ProfileText,
            data.PageIndex,
            data.PageCount,
            data.LcdConnected);

        foreach (var layer in _layout.Layers)
        {
            if (!layer.Visible || !LcdCondition.IsSatisfied(layer.ShowWhen, condition))
                continue;

            DrawLayerBackground(dc, layer);

            if (layer.Name.Length > 0)
                DrawWidgets(dc, layer.Name, now, data);
        }

        DrawMediaOverlay(dc, now);
    }

    /// <summary>
    /// Video widgets of this page in layout order, ready for the coordinator. The live widget
    /// object is handed over so LCD volume changes update the exact instance that gets saved.
    /// </summary>
    public IReadOnlyList<VideoTargetDescriptor> BuildVideoTargets()
    {
        var targets = new List<VideoTargetDescriptor>();
        var index = 0;

        foreach (var widget in _layout.Widgets)
        {
            var current = index++;

            if (widget.Kind != LcdWidgetKind.Video || string.IsNullOrWhiteSpace(widget.ImagePath))
                continue;

            var path = Resolve(widget.ImagePath);
            targets.Add(new VideoTargetDescriptor
            {
                Key = PageKey + "#" + current,
                PageKey = PageKey,
                WidgetIndex = current,
                Widget = widget,
                ResolvedPath = path,
                Title = string.IsNullOrWhiteSpace(widget.Text)
                    ? Path.GetFileNameWithoutExtension(widget.ImagePath)
                    : widget.Text,
                SeekSeconds = _layout.SeekSeconds,
                Visible = IsLayerVisible(widget.Layer),
            });
        }

        return targets;
    }

    /// <summary>
    /// Video areas of this page that must stay opaque. Only an explicit <c>RemoveBg</c> on the
    /// widget or its layer background opts a video area into background detection.
    /// </summary>
    public IReadOnlyList<BackgroundProtectionRegion> RemoveBgProtectedRegions(
        DateTimeOffset now, LcdScreenData data)
    {
        var regions = new List<BackgroundProtectionRegion>();
        var condition = new LcdConditionData(
            data.ProfileText, data.ProfileText, data.PageIndex, data.PageCount, data.LcdConnected);

        foreach (var widget in _layout.Widgets)
        {
            if (widget.Kind != LcdWidgetKind.Video || widget.RemoveBg)
                continue;
            if (!IsBlinkOn(widget, now) || !IsLayerVisible(widget.Layer))
                continue;

            var layer = string.IsNullOrWhiteSpace(widget.Layer)
                ? null
                : _layout.FindLayer(widget.Layer);
            if (layer is not null && !LcdCondition.IsSatisfied(layer.ShowWhen, condition))
                continue;

            regions.Add(new BackgroundProtectionRegion(
                widget.X, widget.Y, widget.Width, widget.Height));
        }

        foreach (var layer in _layout.Layers)
        {
            if (string.IsNullOrWhiteSpace(layer.BackgroundVideo) || layer.RemoveBg)
                continue;
            if (!layer.Visible || !LcdCondition.IsSatisfied(layer.ShowWhen, condition))
                continue;

            regions.Add(new BackgroundProtectionRegion(
                0, 0, LcdDraw.Width, LcdDraw.Height));
        }

        return regions;
    }

    /// <summary>Stable identity of this page across layout reloads.</summary>
    public string PageKey => _layout.FilePath ?? _layout.Name;

    private string VideoKey(LcdWidget widget)
    {
        var index = _layout.Widgets.IndexOf(widget);
        return index < 0 ? "" : PageKey + "#" + index;
    }

    private void DrawLayerBackground(DrawingContext dc, LcdLayer layer)
    {
        var full = new Rect(0, 0, LcdDraw.Width, LcdDraw.Height);

        if (layer.BackgroundVideo.Length > 0)
        {
            var frame = MediaCache.Video(
                Resolve(layer.BackgroundVideo), loop: true, layer.BackgroundFps);

            if (frame is not null)
            {
                dc.DrawImage(frame, full);
                return;
            }
        }

        if (layer.BackgroundImage.Length > 0)
        {
            var image = MediaCache.Image(Resolve(layer.BackgroundImage));

            if (image is not null)
            {
                dc.DrawImage(image, full);
                return;
            }
        }

        if (layer.Background.Length > 0)
            dc.DrawRectangle(Brush(layer.Background), null, full);
    }

    private void DrawWidgets(DrawingContext dc, string layer, DateTimeOffset now, LcdScreenData data)
    {
        foreach (var widget in _layout.Widgets)
        {
            if (!string.Equals(widget.Layer, layer, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!IsBlinkOn(widget, now))
                continue;

            DrawWidget(dc, widget, now, data);
        }
    }

    private void DrawWidget(DrawingContext dc, LcdWidget widget, DateTimeOffset now, LcdScreenData data)
    {
        var box = new Rect(widget.X, widget.Y, widget.Width, widget.Height);
        var typeface = widget.Bold ? LcdDraw.Bold : LcdDraw.Regular;

        switch (widget.Kind)
        {
            case LcdWidgetKind.Rect:
                dc.DrawRoundedRectangle(WidgetBrush(widget, box), null, box, 3, 3);
                break;

            case LcdWidgetKind.Line:
                dc.DrawRectangle(WidgetBrush(widget, box), null,
                    new Rect(widget.X, widget.Y, widget.Width, Math.Clamp(widget.Height, 1, 12)));
                break;

            case LcdWidgetKind.Bar:
                LcdDraw.Bar(dc, box, MetricPercent(widget.Source, data), WidgetBrush(widget, box));
                break;

            case LcdWidgetKind.Image:
                DrawMedia(dc, widget, box, animated: true);
                break;

            case LcdWidgetKind.Gif:
                DrawMedia(dc, widget, box, animated: true);
                break;

            case LcdWidgetKind.Video:
                DrawMedia(dc, widget, box, animated: false);
                break;

            case LcdWidgetKind.Clock:
                DrawText(dc, widget, FormatTime(widget, now), typeface, now);
                break;

            case LcdWidgetKind.Date:
                DrawText(dc, widget, FormatDate(widget, now), typeface, now);
                break;

            case LcdWidgetKind.Value:
                DrawText(dc, widget, FormatValue(widget, now, data), typeface, now);
                break;

            default:
                DrawText(dc, widget, Expand(widget.Text, now, data), typeface, now);
                break;
        }
    }

    private void DrawMedia(DrawingContext dc, LcdWidget widget, Rect box, bool animated)
    {
        if (string.IsNullOrWhiteSpace(widget.ImagePath))
        {
            DrawPlaceholder(dc, widget, box, UiLanguage.T(animated ? "Bild?" : "Video?"));
            return;
        }

        var path = Resolve(widget.ImagePath);
        ImageSource? image;

        if (!animated && _coordinator is not null)
        {
            // Controlled video widgets use their own session. There is deliberately no fallback
            // to MediaCache here: that would start a second decoder for the same file.
            image = ControlledFrame(VideoKey(widget));
        }
        else
        {
            image = animated
                ? MediaCache.Image(path)
                : MediaCache.Video(path, widget.Loop, widget.Fps);
        }

        if (image is null)
        {
            DrawPlaceholder(dc, widget, box, UiLanguage.T(animated ? "Bild?" : "Video …"));
            return;
        }

        dc.DrawImage(image, box);
    }

    private readonly Dictionary<string, (long Version, ImageSource Image)> _controlledFrames =
        new(StringComparer.OrdinalIgnoreCase);

    private ImageSource? ControlledFrame(string key)
    {
        var frame = _coordinator!.FrameFor(key);
        if (frame is null)
            return null;

        // The session rotates stable buffers, so compare its version instead of the reference; a
        // reused array would otherwise leave the first picture on the LCD forever.
        var version = _coordinator.FrameVersionFor(key);
        if (_controlledFrames.TryGetValue(key, out var cached) && cached.Version == version)
            return cached.Image;

        var image = BitmapSource.Create(
            LcdFrame.Width, LcdFrame.Height, 96, 96,
            PixelFormats.Bgra32, null, frame, LcdFrame.Width * 4);
        image.Freeze();
        _controlledFrames[key] = (version, image);
        return image;
    }

    /// <summary>
    /// Draws a media action while it is active. An explicit layout geometry takes precedence over
    /// the global bottom strip, but once the feedback expires nothing is drawn at all.
    /// </summary>
    private void DrawMediaOverlay(DrawingContext dc, DateTimeOffset now)
    {
        if (_coordinator is null)
            return;

        var feedback = _coordinator.VisibleOverlay(now);
        if (feedback is null)
            return;

        var twoLines = feedback.SecondaryVolume is not null;
        var strip = _layout.HasCustomOverlay
            ? new Rect(_layout.OverlayX, _layout.OverlayY,
                _layout.OverlayWidth, _layout.OverlayHeight)
            : LcdMediaOverlayPainter.DefaultGeometry(twoLines);

        // A layout may define its own position, but the two-line source needs enough height for
        // both bars. Grow only the height and keep it inside the 320x240 display.
        if (twoLines && strip.Height < LcdMediaOverlayPainter.DefaultGeometry(true).Height)
        {
            var height = Math.Min(LcdMediaOverlayPainter.DefaultGeometry(true).Height,
                LcdDraw.Height - strip.Y);
            strip = new Rect(strip.X, strip.Y, strip.Width, Math.Max(strip.Height, height));
        }

        LcdMediaOverlayPainter.Draw(dc, feedback, strip);
    }

    private static void DrawPlaceholder(DrawingContext dc, LcdWidget widget, Rect box, string text) =>
        LcdDraw.Text(dc, text, box.X, box.Y, Math.Min(widget.FontSize, 14), LcdDraw.Dim);

    private void DrawText(
        DrawingContext dc, LcdWidget widget, string text, Typeface typeface, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var brush = Brush(widget.Color);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            widget.FontSize,
            brush,
            1.0);

        var box = new Rect(widget.X, widget.Y, widget.Width, widget.Height);

        if (widget.Wrap)
        {
            formatted.MaxTextWidth = Math.Max(1, box.Width);
            formatted.MaxTextHeight = Math.Max(1, box.Height);
            formatted.Trimming = TextTrimming.CharacterEllipsis;
        }

        if (widget.Scroll && formatted.Width > box.Width)
        {
            DrawMarquee(dc, widget, formatted, box, now);
            return;
        }

        var x = widget.Center
            ? box.X + Math.Max(0, (box.Width - formatted.Width) / 2)
            : widget.Right
                ? box.X + Math.Max(0, box.Width - formatted.Width)
                : box.X;

        dc.DrawText(formatted, new Point(x, box.Y));
    }

    /// <summary>
    /// Draws a scrolling text line (marquee): the text enters from the right, leaves on the left
    /// and starts over. Speed is <see cref="LcdWidget.ScrollSpeed"/> LCD pixels per second.
    /// </summary>
    private static void DrawMarquee(
        DrawingContext dc, LcdWidget widget, FormattedText formatted, Rect box, DateTimeOffset now)
    {
        var span = formatted.Width + box.Width;
        var speed = Math.Max(5, widget.ScrollSpeed);
        var travelled = now.ToUnixTimeMilliseconds() / 1000.0 * speed % span;
        var x = box.X + box.Width - travelled;

        dc.PushClip(new RectangleGeometry(box));
        dc.DrawText(formatted, new Point(x, box.Y));
        dc.Pop();
    }

    private static bool IsBlinkOn(LcdWidget widget, DateTimeOffset now)
    {
        if (!widget.Blink)
            return true;

        var half = Math.Max(50, widget.BlinkMs / 2);
        return now.ToUnixTimeMilliseconds() / half % 2 == 0;
    }

    private static string FormatTime(LcdWidget widget, DateTimeOffset now) =>
        Format(widget.Format, now, "HH:mm:ss");

    private static string FormatDate(LcdWidget widget, DateTimeOffset now) =>
        Format(widget.Format, now, "ddd dd.MM.yyyy");

    private static string Format(string format, DateTimeOffset now, string fallback)
    {
        if (string.IsNullOrWhiteSpace(format))
            return now.ToString(fallback, CultureInfo.CurrentCulture);

        try
        {
            return now.ToString(format, CultureInfo.CurrentCulture);
        }
        catch (FormatException)
        {
            return now.ToString(fallback, CultureInfo.CurrentCulture);
        }
    }

    private static string FormatValue(LcdWidget widget, DateTimeOffset now, LcdScreenData data)
    {
        var prefix = string.IsNullOrWhiteSpace(widget.Text) ? "" : Expand(widget.Text, now, data) + " ";
        var culture = CultureInfo.CurrentCulture;

        switch (widget.Source)
        {
            case "cpu":
                return prefix + Number(widget.Format, "{0:0} %", data.System.CpuPercent, culture);

            case "ram":
                return prefix + Number(widget.Format, "{0:0} %", data.System.UsedMemoryPercent, culture);

            case "freeram":
                return prefix + Number(widget.Format, "{0:0.0} GB",
                    data.System.AvailableMemory / 1024.0 / 1024.0 / 1024.0, culture);

            case "uptime":
                return prefix + Uptime(widget.Format, data.System.Uptime);

            case "profile":
                return prefix + data.ProfileText;

            case "lastkey":
                return prefix + data.LastKeyText;

            case "lcd":
                return prefix + data.LcdSummary;

            case "page":
                return prefix + $"{data.PageIndex}/{data.PageCount}";

            default:
                return Expand(widget.Text, now, data);
        }
    }

    /// <summary>
    /// Replaces <c>{time}</c>, <c>{time:HH:mm}</c>, <c>{date}</c>, <c>{cpu}</c>, <c>{ram}</c>,
    /// <c>{freeram}</c>, <c>{uptime}</c>, <c>{profile}</c>, <c>{lastkey}</c>, <c>{page}</c> and
    /// <c>{lcd}</c>. Unknown placeholders stay visible so a typo is easy to spot.
    /// </summary>
    private static string Expand(string text, DateTimeOffset now, LcdScreenData data)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('{'))
            return text;

        return Placeholder.Replace(text, match =>
        {
            var name = match.Groups[1].Value.ToLowerInvariant();
            var format = match.Groups[2].Success ? match.Groups[2].Value : "";

            switch (name)
            {
                case "time":
                    return Format(format, now, "HH:mm:ss");
                case "date":
                    return Format(format, now, "ddd dd.MM.yyyy");
                case "cpu":
                    return Number(format, "{0:0} %", data.System.CpuPercent, CultureInfo.CurrentCulture);
                case "ram":
                    return Number(format, "{0:0} %", data.System.UsedMemoryPercent, CultureInfo.CurrentCulture);
                case "freeram":
                    return Number(format, "{0:0.0} GB",
                        data.System.AvailableMemory / 1024.0 / 1024.0 / 1024.0, CultureInfo.CurrentCulture);
                case "uptime":
                    return Uptime(format, data.System.Uptime);
                case "profile":
                    return data.ProfileText;
                case "lastkey":
                    return data.LastKeyText;
                case "lcd":
                    return data.LcdSummary;
                case "page":
                    return $"{data.PageIndex}/{data.PageCount}";
                default:
                    return match.Value;
            }
        });
    }

    /// <summary>
    /// Finds the fastest animation on the page. Video widgets use their own target rate; GIFs use
    /// their shortest frame delay. Scrolling and blinking text needs a much lower rate than video
    /// but still more than the one-second tick.
    /// </summary>
    private int CalculatePreferredFps()
    {
        var fps = 0;

        foreach (var widget in _layout.Widgets)
        {
            if (!IsLayerVisible(widget.Layer))
                continue;

            if (widget.Scroll)
                fps = Math.Max(fps, 20);

            if (widget.Blink)
                fps = Math.Max(fps, 1000 / Math.Max(50, widget.BlinkMs / 2));

            if (string.IsNullOrWhiteSpace(widget.ImagePath))
                continue;

            if (widget.Kind == LcdWidgetKind.Video)
            {
                fps = Math.Max(fps, widget.Fps);
            }
            else if (widget.Kind is LcdWidgetKind.Gif or LcdWidgetKind.Image)
            {
                fps = Math.Max(fps, MediaCache.ImageFrameRate(Resolve(widget.ImagePath)));
            }
        }

        foreach (var layer in _layout.Layers)
        {
            if (!layer.Visible)
                continue;

            if (layer.BackgroundVideo.Length > 0)
                fps = Math.Max(fps, layer.BackgroundFps);

            if (layer.BackgroundImage.Length > 0)
                fps = Math.Max(fps, MediaCache.ImageFrameRate(Resolve(layer.BackgroundImage)));
        }

        return Math.Clamp(fps, 0, 30);
    }

    private bool IsLayerVisible(string layer)
    {
        if (string.IsNullOrWhiteSpace(layer))
            return true;

        var named = _layout.FindLayer(layer);
        return named is null || named.Visible;
    }

    private string Resolve(string path) => Path.IsPathRooted(path)
        ? path
        : Path.Combine(_baseFolder, path);

    private static double MetricPercent(string source, LcdScreenData data) => source switch
    {
        "cpu" => data.System.CpuPercent,
        "ram" => data.System.UsedMemoryPercent,
        _ => 0,
    };

    private static string Number(string format, string fallback, double value, CultureInfo culture)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(format) && format.Contains("{0", StringComparison.Ordinal))
                return string.Format(culture, format, value);

            if (!string.IsNullOrWhiteSpace(format))
                return value.ToString(format, culture);

            return string.Format(culture, fallback, value);
        }
        catch (FormatException)
        {
            return string.Format(culture, fallback, value);
        }
    }

    private static string Uptime(string format, TimeSpan uptime)
    {
        if (!string.IsNullOrWhiteSpace(format))
        {
            try
            {
                return uptime.ToString(format, CultureInfo.CurrentCulture);
            }
            catch (FormatException)
            {
                // fall through to the default
            }
        }

        return $"{(int)uptime.TotalDays} d {uptime.Hours:00}:{uptime.Minutes:00}";
    }

    /// <summary>Solid or gradient brush of a widget, chosen by <see cref="LcdWidget.Gradient"/>.</summary>
    private static Brush WidgetBrush(LcdWidget widget, Rect box) =>
        string.IsNullOrWhiteSpace(widget.Gradient)
            ? Brush(widget.Color)
            : GradientBrush(widget.Color, widget.Gradient);

    private static Brush Brush(string hex)
    {
        var normalized = LcdColor.Normalize(hex, "#FFFFFF");

        lock (BrushGate)
        {
            if (Brushes.TryGetValue(normalized, out var cached))
                return cached;

            var (r, g, b) = LcdColor.Parse(normalized);
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            Brushes[normalized] = brush;
            return brush;
        }
    }

    /// <summary>
    /// A left-to-right gradient brush with relative mapping, so one cached brush covers any widget
    /// size. Bars therefore fade across their whole length instead of only across the filled part.
    /// </summary>
    private static Brush GradientBrush(string fromHex, string toHex)
    {
        var from = LcdColor.Normalize(fromHex, "#FFFFFF");
        var to = LcdColor.Normalize(toHex, from);
        var key = from + "|" + to;

        lock (BrushGate)
        {
            if (Gradients.TryGetValue(key, out var cached))
                return cached;

            var start = LcdColor.Parse(from);
            var end = LcdColor.Parse(to);
            var brush = new LinearGradientBrush(
                Color.FromRgb(start.R, start.G, start.B),
                Color.FromRgb(end.R, end.G, end.B),
                new Point(0, 0.5),
                new Point(1, 0.5))
            {
                MappingMode = BrushMappingMode.RelativeToBoundingBox,
            };

            brush.Freeze();
            Gradients[key] = brush;
            return brush;
        }
    }
}
