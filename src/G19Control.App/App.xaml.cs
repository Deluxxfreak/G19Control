using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.App.Lcd;
using G19Control.App.Localization;
using G19Control.App.Rendering;
using G19Control.App.Screens;
using G19Control.Core;
using G19Control.Core.Lcd;
using G19Control.Core.Monitoring;
using G19Control.Core.Profiles;

namespace G19Control.App;

public partial class App : Application
{
    public App()
    {
        // Must happen before the first window so macro coordinates and SendInput use physical pixels.
        DpiAwareness.Enable();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The culture must be set before the first window is constructed. A future installer can
        // preseed profiles.json or pass --language <code> / --language=<code>.
        var languageOverride = ReadLanguageArgument(e.Args);
        UiLanguage.Initialize(languageOverride ?? ProfileStore.Load(null, out _).Language);

        // Headless helpers for tests and for checking layouts/plugins without the LCD attached.
        if (e.Args.Length > 0 && e.Args[0].Equals("--render", StringComparison.OrdinalIgnoreCase))
        {
            Shutdown(e.Args.Length > 1 ? RenderLayout(e.Args[1], e.Args.Length > 2 ? e.Args[2] : null) : 2);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--plugins", StringComparison.OrdinalIgnoreCase))
        {
            Shutdown(PrintPlugins(e.Args.Length > 1 ? e.Args[1] : null));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--gif", StringComparison.OrdinalIgnoreCase))
        {
            Shutdown(InspectGif(
                e.Args.Length > 1 ? e.Args[1] : null,
                e.Args.Length > 2 ? e.Args[2] : null));
            return;
        }

        var transport = e.Args.Any(IsLibusbKLcdFlag)
            ? LcdTransportKind.LibusbK
            : LcdTransportKind.Auto;

        new MainWindow(transport, languageOverride).Show();
    }

    /// <summary>Reads the optional language switch accepted by installers and shortcuts.</summary>
    private static string? ReadLanguageArgument(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--language=", StringComparison.OrdinalIgnoreCase))
                return args[i]["--language=".Length..];

            if (args[i].Equals("--language", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                return args[i + 1];
        }

        return null;
    }

    /// <summary>
    /// Accepts both spellings of the explicit libusbK switch. Auto already prefers libusbK;
    /// the switch additionally excludes the SDK/LGPBTDD fallback.
    /// </summary>
    private static bool IsLibusbKLcdFlag(string argument) =>
        argument.Equals("--lcd-libusbk", StringComparison.OrdinalIgnoreCase)
        || argument.Equals("--lcd=libusbk", StringComparison.OrdinalIgnoreCase);

    /// <summary>Renders a JSON layout to BGRA, prints pixel statistics and optionally saves a PNG.</summary>
    private static int RenderLayout(string layoutPath, string? pngPath)
    {
        LcdLayout layout;
        try
        {
            layout = LcdLayout.Load(layoutPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.Text.Json.JsonException or InvalidDataException)
        {
            Console.Error.WriteLine("Layout: " + ex.Message);
            return 1;
        }

        var monitor = new SystemMonitor();
        var data = new LcdScreenData(
            UiLanguage.T("Profil 1/1 · ") + layout.Name,
            "#7E0015",
            true,
            UiLanguage.T("LCD verbunden"),
            "–",
            "–",
            monitor.Sample(),
            default,
            0,
            1,
            1);

        var renderer = new LcdSceneRenderer();
        var screen = new WidgetScreen(layout, Path.GetDirectoryName(Path.GetFullPath(layoutPath)));
        var bgra = renderer.Render(dc => screen.Render(dc, DateTimeOffset.Now, data));

        var width = LcdFrame.Width;
        var height = LcdFrame.Height;
        double luminance = 0;
        var distinct = new HashSet<int>();
        var bright = 0;

        for (var y = 0; y < height; y += 2)
        {
            for (var x = 0; x < width; x += 2)
            {
                var offset = (y * width + x) * 4;
                var b = bgra[offset];
                var g = bgra[offset + 1];
                var r = bgra[offset + 2];
                luminance += (r + g + b) / 3.0;

                if (r + g + b > 60)
                    bright++;

                distinct.Add((r << 16) | (g << 8) | b);
            }
        }

        var samples = (height / 2) * (width / 2);
        Console.WriteLine(
            UiLanguage.TFormat($"Layout \"{layout.Name}\": {layout.Widgets.Count} Widget(s), ") +
            UiLanguage.TFormat($"Mittelwert {luminance / samples:0.0}, helle Punkte {bright}/{samples}, ") +
            UiLanguage.TFormat($"Farben {distinct.Count}"));

        if (pngPath is not null)
        {
            var bitmap = BitmapSource.Create(
                width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            using var stream = File.Create(pngPath);
            encoder.Save(stream);
            Console.WriteLine("PNG: " + Path.GetFullPath(pngPath));
        }

        return distinct.Count > 1 ? 0 : 1;
    }

    /// <summary>
    /// Decodes a GIF with the same compositor the widgets use, prints its frame count and writes
    /// every composited frame as a PNG when a folder is given. Useful for checking disposal and
    /// transparency without the LCD attached.
    /// </summary>
    private static int InspectGif(string? gifPath, string? outputFolder)
    {
        if (string.IsNullOrWhiteSpace(gifPath))
        {
            Console.Error.WriteLine(UiLanguage.T("Aufruf: g19control.exe --gif DATEI.gif [AUSGABEORDNER]"));
            return 2;
        }

        var path = Path.GetFullPath(gifPath);

        if (!GifImage.TryLoad(path, out var gif) || gif is null)
        {
            Console.Error.WriteLine(UiLanguage.TFormat($"GIF nicht lesbar: {path}"));
            return 1;
        }

        Console.WriteLine(
            UiLanguage.TFormat($"GIF \"{Path.GetFileName(path)}\": {gif.FrameCount} Bild(er), ")
            + UiLanguage.TFormat($"kürzeste Verzögerung {gif.ShortestDelay} ms"));

        if (outputFolder is null)
            return gif.FrameCount > 0 ? 0 : 1;

        Directory.CreateDirectory(outputFolder);
        var stem = LcdLayout.SafeFileName(Path.GetFileNameWithoutExtension(path));

        for (var i = 0; i < gif.Frames.Count; i++)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(gif.Frames[i]));

            var target = Path.Combine(outputFolder, $"{stem}-{i + 1:000}.png");
            using var stream = File.Create(target);
            encoder.Save(stream);
            Console.WriteLine("  " + target);
        }

        return 0;
    }

    private static int PrintPlugins(string? outputFolder)
    {
        var errors = new List<string>();
        using var runtime = new PluginRuntime(invalidateRender: () => { }, reportError: message =>
        {
            errors.Add(message);
            Console.WriteLine("  Plugin-API: " + message);
        });
        var plugins = LcdPluginLoader.Load(errors, runtime);

        Console.WriteLine(UiLanguage.TFormat($"Plugin-Ordner: {LcdPluginLoader.Folder}"));

        foreach (var plugin in plugins)
            Console.WriteLine(UiLanguage.TFormat($"  {plugin.Title}  ({Path.GetFileName(plugin.FilePath)})"));

        foreach (var error in errors)
            Console.WriteLine(UiLanguage.T("  Fehler: ") + error);

        Console.WriteLine(UiLanguage.TFormat($"{plugins.Count} Plugin(s), {errors.Count} Fehler."));

        if (outputFolder is null)
        {
            LcdPluginLoader.Unload(plugins);
            return plugins.Count > 0 ? 0 : 1;
        }

        // Render every plugin once so a crashing page shows up before it reaches the LCD.
        var monitor = new SystemMonitor();
        var data = new LcdScreenData(
            UiLanguage.T("Profil 1/1 · Plugin-Test"),
            "#7E0015",
            true,
            UiLanguage.T("LCD verbunden"),
            "–",
            "–",
            monitor.Sample(),
            default,
            0,
            1,
            1);

        Directory.CreateDirectory(outputFolder);
        var renderer = new LcdSceneRenderer();
        var failures = 0;

        foreach (var plugin in plugins)
        {
            var screen = new PluginScreen(plugin);

            try
            {
                var bgra = renderer.Render(dc => screen.Render(dc, DateTimeOffset.Now, data));

                if (screen.LastError is not null)
                {
                    Console.WriteLine(UiLanguage.TFormat($"  {plugin.Title}: Fehler beim Rendern: {screen.LastError}"));
                    failures++;
                }

                var bitmap = BitmapSource.Create(
                    LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Bgra32, null,
                    bgra, LcdFrame.Width * 4);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));

                var path = Path.Combine(outputFolder, LcdLayout.SafeFileName(plugin.Title) + ".png");
                using (var stream = File.Create(path))
                    encoder.Save(stream);

                Console.WriteLine(UiLanguage.TFormat($"  {plugin.Title}: gerendert -> {path}"));
            }
            catch (Exception ex)
            {
                Console.WriteLine(UiLanguage.TFormat($"  {plugin.Title}: {ex.GetType().Name}: {ex.Message}"));
                failures++;
            }
        }

        LcdPluginLoader.Unload(plugins);
        return failures == 0 ? 0 : 1;
    }
}
