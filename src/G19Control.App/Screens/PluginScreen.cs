using System.Windows;
using System.Windows.Media;
using G19Control.App.Lcd;
using G19Control.App.Localization;
using G19Control.App.Rendering;
using G19Control.LcdSdk;

namespace G19Control.App.Screens;

/// <summary>An LCD page rendered by a plugin DLL (see <see cref="ILcdPlugin"/>).</summary>
internal sealed class PluginScreen : ILcdScreen
{
    private readonly LcdPluginEntry _entry;

    public PluginScreen(LcdPluginEntry entry) => _entry = entry;

    internal LcdPluginEntry Entry => _entry;

    public string Title => _entry.Title;

    /// <summary>Stable identity across restarts, independent of the page order.</summary>
    public string PageKey => "plugin:" + (_entry.Host?.PluginId ?? _entry.FilePath);

    /// <summary>
    /// A plugin can protect its own page from the global layer's automatic background removal by
    /// implementing <see cref="ILcdSuppressBackgroundRemoval"/>. This works in every build; a
    /// failing getter errs on the side of protecting the plugin's frame.
    /// </summary>
    public bool SuppressBackgroundRemoval => LcdPluginBackgroundPolicy.Suppresses(_entry.Instance);

    /// <summary>Object used as the input-routing key for this page's plugin.</summary>
    public object InputOwner => _entry.Instance;

    /// <summary>Requested animation interval of the plugin, if it opted into continuous rendering.</summary>
    public TimeSpan? PreferredFrameInterval =>
        (_entry.Instance as ILcdAnimatedPlugin)?.PreferredFrameInterval;

    public string? LastError { get; private set; }

    /// <summary>
    /// Lets a plugin that implements <see cref="ILcdFrameSource"/> write directly into the host's
    /// reusable BGRA32 buffer, skipping WPF rendering and one full-frame conversion.
    /// </summary>
    public bool TryRenderFrame(LcdFrameBuffer frame, DateTimeOffset now, LcdScreenData data,
        out string? error)
    {
        error = null;

        if (_entry.Instance is not ILcdFrameSource source)
            return false;

        try
        {
            if (!source.TryRenderFrame(frame, BuildContext(now, data)))
            {
                error = UiLanguage.T("Kein Frame geliefert.");
                return false;
            }

            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            LastError = ex.Message;
            return false;
        }
    }

    public void Render(DrawingContext dc, DateTimeOffset now, LcdScreenData data)
    {
        // Build the snapshot inside the guard as well: malformed host data must never escape the
        // render loop and take down the whole page rotation.
        try
        {
            _entry.Instance.Render(new WpfLcdCanvas(dc), BuildContext(now, data));
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            DrawError(dc, ex);
        }
    }

    private LcdRenderContext BuildContext(DateTimeOffset now, LcdScreenData? data) => new()
    {
        Now = now,
        ProfileText = data?.ProfileText ?? "",
        ProfileName = data is null
            ? ""
            : string.IsNullOrEmpty(data.ProfileName) ? ActiveProfileFallback(data) : data.ProfileName,
        LcdConnected = data?.LcdConnected ?? false,
        LastKey = data?.LastKeyText ?? "",
        Input = _entry.Host?.CurrentInput,
        CpuPercent = data?.System.CpuPercent ?? 0,
        RamPercent = data?.System.UsedMemoryPercent ?? 0,
        TotalMemory = data?.System.TotalMemory ?? 0,
        AvailableMemory = data?.System.AvailableMemory ?? 0,
        Uptime = data?.System.Uptime ?? TimeSpan.Zero,
        PageIndex = data?.PageIndex ?? 0,
        PageCount = data?.PageCount ?? 0,
        OnboardTest = data?.OnboardTest,
    };

    private static string ActiveProfileFallback(LcdScreenData data)
    {
        // Older callers (title-only listings, tests) do not pass a separate profile name. Deriving it
        // from the compact label keeps the field meaningful without changing the existing text.
        var marker = " · ";
        var index = data.ProfileText.LastIndexOf(marker, StringComparison.Ordinal);
        return index >= 0 ? data.ProfileText[(index + marker.Length)..] : data.ProfileText;
    }

    private void DrawError(DrawingContext dc, Exception ex)
    {
        dc.DrawRectangle(LcdDraw.Background, null, new Rect(0, 0, LcdDraw.Width, LcdDraw.Height));
        LcdDraw.Text(dc, _entry.Title, 20, 70, 22, LcdDraw.Foreground, LcdDraw.Bold);
        LcdDraw.Text(dc, UiLanguage.T("Plugin-Fehler"), 20, 108, 16, LcdDraw.Alert, LcdDraw.Bold);

        var message = ex.Message.Length > 64 ? ex.Message[..64] + "…" : ex.Message;
        LcdDraw.Text(dc, message, 20, 136, 12, LcdDraw.Muted);
        LcdDraw.Text(dc, System.IO.Path.GetFileName(_entry.FilePath), 20, 156, 11, LcdDraw.Dim);
    }
}
