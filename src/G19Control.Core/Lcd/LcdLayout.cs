using G19Control.Localization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace G19Control.Core.Lcd;

/// <summary>Widget kinds of the JSON LCD layouts (<see cref="LcdLayout"/>).</summary>
public static class LcdWidgetKind
{
    public const string Text = "Text";
    public const string Clock = "Clock";
    public const string Date = "Date";
    public const string Value = "Value";
    public const string Bar = "Bar";
    public const string Rect = "Rect";
    public const string Line = "Line";
    public const string Image = "Image";
    public const string Gif = "Gif";
    public const string Video = "Video";

    public static readonly string[] All =
        [Text, Clock, Date, Value, Bar, Rect, Line, Image, Gif, Video];

    /// <summary>Sources a <see cref="Value"/> or <see cref="Bar"/> widget may read.</summary>
    public static readonly string[] Sources =
        ["cpu", "ram", "freeram", "uptime", "profile", "lastkey", "lcd", "page"];
}

/// <summary>
/// One element of a JSON LCD layout. All coordinates are 320×240 LCD pixels. Widgets are drawn in
/// list order, so later entries sit on top of earlier ones.
/// </summary>
public sealed class LcdWidget
{
    public string Kind { get; set; } = LcdWidgetKind.Text;

    /// <summary>Optional layer name; empty = base layer drawn before all named layers.</summary>
    public string Layer { get; set; } = "";

    public double X { get; set; } = 20;

    public double Y { get; set; } = 20;

    public double Width { get; set; } = 160;

    public double Height { get; set; } = 22;

    /// <summary>
    /// Literal text for <c>Text</c>; also usable as prefix elsewhere. Placeholders are expanded:
    /// <c>{time}</c>, <c>{time:HH:mm}</c>, <c>{date}</c>, <c>{cpu}</c>, <c>{ram}</c>,
    /// <c>{freeram}</c>, <c>{uptime}</c>, <c>{profile}</c>, <c>{lastkey}</c>, <c>{page}</c>,
    /// <c>{lcd}</c>.
    /// </summary>
    public string Text { get; set; } = "";

    /// <summary>Metric name for <c>Value</c>/<c>Bar</c>, see <see cref="LcdWidgetKind.Sources"/>.</summary>
    public string Source { get; set; } = "cpu";

    /// <summary>Optional .NET format string, e.g. <c>{0:0} %</c> or <c>HH:mm</c>.</summary>
    public string Format { get; set; } = "";

    public double FontSize { get; set; } = 14;

    public string Color { get; set; } = "#F2F2F4";

    /// <summary>Optional second colour; bars and rectangles fade from <see cref="Color"/> to this.</summary>
    public string Gradient { get; set; } = "";

    public bool Bold { get; set; }

    public bool Right { get; set; }

    /// <summary>Centres the text horizontally inside the widget box.</summary>
    public bool Center { get; set; }

    /// <summary>Wraps text inside the widget box (line breaks in <see cref="Text"/> always work).</summary>
    public bool Wrap { get; set; }

    /// <summary>Scrolls the text from right to left (marquee) when it is wider than the box.</summary>
    public bool Scroll { get; set; }

    /// <summary>Marquee speed in LCD pixels per second.</summary>
    public double ScrollSpeed { get; set; } = 40;

    /// <summary>Hides the widget for half of <see cref="BlinkMs"/>.</summary>
    public bool Blink { get; set; }

    /// <summary>One blink cycle in milliseconds (on + off).</summary>
    public int BlinkMs { get; set; } = 600;

    /// <summary>
    /// Image, GIF or video file for <c>Image</c>, <c>Gif</c> and <c>Video</c>; relative paths are
    /// resolved against the layout folder.
    /// </summary>
    public string ImagePath { get; set; } = "";

    /// <summary>Loop a <c>Video</c> widget (default on).</summary>
    public bool Loop { get; set; } = true;

    /// <summary>
    /// Target playback rate for a <c>Video</c> widget in pictures per second (1–60, default 30).
    /// Higher file rates are thinned out, lower rates keep their own duration.
    /// </summary>
    public int Fps { get; set; } = 30;

    /// <summary>
    /// Plays this video's sound on the Windows host. Off by default; only the active LCD control
    /// target ever opens an audio output, so several widgets with this flag stay silent except one.
    /// </summary>
    public bool HostAudioEnabled { get; set; }

    /// <summary>
    /// Host playback volume of this video widget in percent (0–100, 0 = mute). Independent of
    /// <see cref="HostAudioEnabled"/>, so it can be prepared before sound is switched on.
    /// </summary>
    public int Volume { get; set; } = 70;

    /// <summary>
    /// Explicitly allows background detection on this video widget. Off by default, so video
    /// pixels stay opaque while other widgets of the same page may still be keyed.
    /// </summary>
    public bool RemoveBg { get; set; }

    public LcdWidget Clone() => (LcdWidget)MemberwiseClone();

    public LcdWidget Normalized()
    {
        var clone = Clone();
        clone.Width = Math.Max(1, clone.Width);
        clone.Height = Math.Max(1, clone.Height);
        clone.FontSize = Math.Clamp(clone.FontSize, 5, 72);
        clone.Kind = LcdWidgetKind.All.Contains(clone.Kind) ? clone.Kind : LcdWidgetKind.Text;
        clone.Color = LcdColor.Normalize(clone.Color, "#F2F2F4");
        clone.Gradient = string.IsNullOrWhiteSpace(clone.Gradient)
            ? ""
            : LcdColor.Normalize(clone.Gradient, clone.Color);
        clone.ScrollSpeed = Math.Clamp(clone.ScrollSpeed, 5, 400);
        clone.BlinkMs = Math.Clamp(clone.BlinkMs, 100, 5000);
        clone.Fps = Math.Clamp(clone.Fps, 1, 60);
        clone.Volume = Math.Clamp(clone.Volume, 0, 100);
        clone.Layer = (clone.Layer ?? "").Trim();
        if (clone.Right && clone.Center)
            clone.Right = false;
        if (!LcdWidgetKind.Sources.Contains(clone.Source))
            clone.Source = "cpu";
        return clone;
    }
}

/// <summary>
/// A named layer of a layout: its own background (colour, image or video) and a condition that
/// decides whether it is shown. Widgets reference a layer through <see cref="LcdWidget.Layer"/>.
/// </summary>
public sealed class LcdLayer
{
    public string Name { get; set; } = Translator.T("Ebene");

    /// <summary>Initial visibility; a G-key action (<c>layer:toggle:Name</c>) can change it.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Fill colour behind the widgets of this layer (empty = transparent).</summary>
    public string Background { get; set; } = "";

    /// <summary>Full-size background image, relative to the layout folder.</summary>
    public string BackgroundImage { get; set; } = "";

    /// <summary>Full-size looping background video, relative to the layout folder.</summary>
    public string BackgroundVideo { get; set; } = "";

    /// <summary>Playback rate of <see cref="BackgroundVideo"/> in pictures per second (1–60, default 30).</summary>
    public int BackgroundFps { get; set; } = 30;

    /// <summary>
    /// Explicitly allows background detection on <see cref="BackgroundVideo"/>. Off by default;
    /// a full-frame video otherwise protects the whole page from keying.
    /// </summary>
    public bool RemoveBg { get; set; }

    /// <summary>
    /// Condition for showing the layer, e.g. <c>lcd</c>, <c>!lcd</c>, <c>profile:Gaming</c>,
    /// <c>page:2</c>, <c>time:18:00-06:00</c> or <c>process:game.exe</c>. Empty = always.
    /// Several conditions can be combined with <c>&amp;&amp;</c>.
    /// </summary>
    public string ShowWhen { get; set; } = "";

    public LcdLayer Clone() => (LcdLayer)MemberwiseClone();

    public override string ToString() =>
        $"{(Visible ? "●" : "○")} {Name}"
        + (string.IsNullOrWhiteSpace(BackgroundVideo) ? "" : " · Video")
        + (string.IsNullOrWhiteSpace(BackgroundImage) ? "" : " · Bild")
        + (string.IsNullOrWhiteSpace(ShowWhen) ? "" : " · " + ShowWhen);

    public LcdLayer Normalized()
    {
        var clone = Clone();
        clone.Name = string.IsNullOrWhiteSpace(clone.Name) ? Translator.T("Ebene") : clone.Name.Trim();
        clone.Background = string.IsNullOrWhiteSpace(clone.Background)
            ? ""
            : LcdColor.Normalize(clone.Background, "#000000");
        clone.BackgroundImage = (clone.BackgroundImage ?? "").Trim();
        clone.BackgroundVideo = (clone.BackgroundVideo ?? "").Trim();
        clone.BackgroundFps = Math.Clamp(clone.BackgroundFps, 1, 60);
        clone.ShowWhen = (clone.ShowWhen ?? "").Trim();
        return clone;
    }
}

/// <summary>A page made of <see cref="LcdWidget"/>s, stored as JSON in <c>%APPDATA%\G19Control\lcd</c>.</summary>
public sealed class LcdLayout
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Name { get; set; } = "Layout";

    /// <summary>Optional base background behind everything (empty = the app's dark background).</summary>
    public string Background { get; set; } = "";

    /// <summary>
    /// Seek step of this page's LCD video controls in seconds (1–60, default 10). Used by the
    /// left/right keys while the seek mode is active.
    /// </summary>
    public int SeekSeconds { get; set; } = 10;

    /// <summary>
    /// Absolute geometry of the temporary media overlay in 320×240 LCD pixels. All four values
    /// must be set together; -1 (the default) means automatic placement at the bottom of the
    /// active video widget. Custom values are clamped to the LCD and stored globally per layout.
    /// </summary>
    public double OverlayX { get; set; } = -1;

    /// <summary>See <see cref="OverlayX"/>.</summary>
    public double OverlayY { get; set; } = -1;

    /// <summary>See <see cref="OverlayX"/>.</summary>
    public double OverlayWidth { get; set; } = -1;

    /// <summary>See <see cref="OverlayX"/>.</summary>
    public double OverlayHeight { get; set; } = -1;

    /// <summary>
    /// True when at least one overlay value was configured. Automatic placement is only the exact
    /// all-four -1 default; every other value (including a partial entry) is clamped and used.
    /// </summary>
    [JsonIgnore]
    public bool HasCustomOverlay =>
        OverlayX != -1 || OverlayY != -1 || OverlayWidth != -1 || OverlayHeight != -1;

    /// <summary>Named layers, drawn in list order above the base widgets.</summary>
    public List<LcdLayer> Layers { get; set; } = [];

    public List<LcdWidget> Widgets { get; set; } = [];

    [JsonIgnore]
    public string? FilePath { get; set; }

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control", "lcd");

    public static string DirectoryForImages => Path.Combine(Folder, "images");

    public static IReadOnlyList<string> EnumerateFiles()
    {
        try
        {
            return Directory.Exists(Folder)
                ? Directory.GetFiles(Folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                : [];
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static LcdLayout Load(string path)
    {
        var layout = JsonSerializer.Deserialize<LcdLayout>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException(Translator.T("Layout ist leer."));

        layout.FilePath = path;
        layout.Normalize();

        if (string.IsNullOrWhiteSpace(layout.Name))
            layout.Name = Path.GetFileNameWithoutExtension(path);

        return layout;
    }

    /// <summary>Repairs loaded data and makes sure every referenced layer exists.</summary>
    public void Normalize()
    {
        Widgets = (Widgets ?? []).Where(w => w is not null).Select(w => w.Normalized()).ToList();
        Layers = (Layers ?? []).Where(l => l is not null).Select(l => l.Normalized()).ToList();
        Background = string.IsNullOrWhiteSpace(Background)
            ? ""
            : LcdColor.Normalize(Background, "#0E0E12");
        SeekSeconds = Math.Clamp(SeekSeconds, 1, 60);

        NormalizeOverlay();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = Layers.Count - 1; i >= 0; i--)
        {
            if (!seen.Add(Layers[i].Name))
                Layers.RemoveAt(i);
        }

        foreach (var name in Widgets.Select(w => w.Layer)
                     .Where(n => n.Length > 0)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (seen.Add(name))
                Layers.Add(new LcdLayer { Name = name });
        }
    }

    /// <summary>
    /// Repairs the overlay rectangle: only the untouched all-four -1 default means automatic.
    /// A partial or out-of-range entry becomes a usable rectangle inside the 320×240 display.
    /// </summary>
    public void NormalizeOverlay()
    {
        if (!HasCustomOverlay)
        {
            OverlayX = OverlayY = OverlayWidth = OverlayHeight = -1;
            return;
        }

        OverlayWidth = Math.Clamp(OverlayWidth, 60, 320);
        OverlayHeight = Math.Clamp(OverlayHeight, 48, 240);
        OverlayX = Math.Clamp(OverlayX, 0, 320 - OverlayWidth);
        OverlayY = Math.Clamp(OverlayY, 0, 240 - OverlayHeight);
    }

    public LcdLayer? FindLayer(string? name) => string.IsNullOrWhiteSpace(name)
        ? null
        : Layers.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a layer with a name that is not used yet and returns it.</summary>
    public LcdLayer AddLayer(string? name = null)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? Translator.T("Ebene") : name.Trim();
        var candidate = baseName;
        var number = 2;

        while (FindLayer(candidate) is not null)
            candidate = $"{baseName} {number++}";

        var layer = new LcdLayer { Name = candidate };
        Layers.Add(layer);
        return layer;
    }

    /// <summary>Assigns a widget to another layer; an unknown layer is created on demand.</summary>
    public void AssignLayer(LcdWidget widget, string? layerName)
    {
        var name = (layerName ?? "").Trim();
        widget.Layer = name;

        if (name.Length > 0 && FindLayer(name) is null)
            Layers.Add(new LcdLayer { Name = name });
    }

    public static LcdLayout CreateDefault(string name) => new()
    {
        Name = name,
        Widgets =
        [
            new LcdWidget
            {
                Kind = LcdWidgetKind.Text, Text = name, X = 20, Y = 16, Width = 280, Height = 30,
                FontSize = 22, Bold = true, Color = "#F2F2F4",
            },
            new LcdWidget
            {
                Kind = LcdWidgetKind.Clock, Format = "HH:mm:ss", X = 20, Y = 60, Width = 280,
                Height = 56, FontSize = 44, Bold = true, Color = "#3DDC84",
            },
            new LcdWidget
            {
                Kind = LcdWidgetKind.Value, Source = "cpu", Format = "CPU {0:0} %", X = 20, Y = 140,
                Width = 280, Height = 24, FontSize = 16,
            },
            new LcdWidget
            {
                Kind = LcdWidgetKind.Bar, Source = "cpu", X = 20, Y = 166, Width = 280, Height = 12,
                Color = "#3DDC84", Gradient = "#1D7A4C",
            },
            new LcdWidget
            {
                Kind = LcdWidgetKind.Value, Source = "ram", Format = "RAM {0:0} %", X = 20, Y = 188,
                Width = 280, Height = 24, FontSize = 16,
            },
            new LcdWidget
            {
                Kind = LcdWidgetKind.Bar, Source = "ram", X = 20, Y = 214, Width = 280, Height = 12,
                Color = "#F5C242", Gradient = "#8A6410",
            },
        ],
    };

    /// <summary>Saves next to the other layouts. Returns the file that was written.</summary>
    public string Save(string? path = null)
    {
        var target = path ?? FilePath ?? Path.Combine(Folder, SafeFileName(Name) + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        Normalize();
        File.WriteAllText(target, JsonSerializer.Serialize(this, JsonOptions));
        FilePath = target;
        return target;
    }

    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "Layout" : clean;
    }

    /// <summary>Display name derived from the file name.</summary>
    public static string NameFromFile(string path) => Path.GetFileNameWithoutExtension(path);
}

/// <summary>Parses <c>#RRGGBB</c> colours without throwing; used by layouts, plugins and the editor.</summary>
public static class LcdColor
{
    public static string Normalize(string? hex, string fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;

        var text = hex.Trim().TrimStart('#');
        if (text.Length == 3)
            text = string.Concat(text.Select(c => new string(c, 2)));
        if (text.Length != 6 || !text.All(Uri.IsHexDigit))
            return fallback;

        return "#" + text.ToUpperInvariant();
    }

    public static (byte R, byte G, byte B) Parse(string? hex, string fallback = "#FFFFFF")
    {
        var text = Normalize(hex, fallback).TrimStart('#');
        return (Convert.ToByte(text[..2], 16), Convert.ToByte(text[2..4], 16), Convert.ToByte(text[4..], 16));
    }

    /// <summary>Scales a colour towards black; used for the keyboard brightness.</summary>
    public static (byte R, byte G, byte B) Scale((byte R, byte G, byte B) color, int percent)
    {
        var factor = Math.Clamp(percent, 0, 100) / 100.0;
        return ((byte)Math.Round(color.R * factor),
            (byte)Math.Round(color.G * factor),
            (byte)Math.Round(color.B * factor));
    }
}
