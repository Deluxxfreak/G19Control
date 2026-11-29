using G19Control.Localization;
namespace G19Control.LcdSdk;

/// <summary>
/// Services the host gives to one plugin at initialization time. A plugin never receives a device
/// handle, a WPF object or a concrete host type; it only sees this contract.
/// </summary>
public interface ILcdPluginHost
{
    /// <summary>Stable identifier derived from the plugin assembly and type name.</summary>
    string PluginId { get; }

    /// <summary>Version of the plugin API implemented by the host.</summary>
    Version ApiVersion { get; }

    /// <summary>Private, host-managed persistent storage for this plugin only.</summary>
    IPluginStorage Storage { get; }

    /// <summary>Input registration point owned by the host.</summary>
    ILcdInputSource Input { get; }

    /// <summary>Requests one redraw; use this for occasional updates instead of a busy loop.</summary>
    void InvalidateRender();
}

/// <summary>Input registration point exposed to one plugin.</summary>
public interface ILcdInputSource
{
    /// <summary>Latest state snapshot; never <see langword="null"/>.</summary>
    LcdInputSnapshot Current { get; }

    /// <summary>Starts receiving input batches while this plugin's page is active.</summary>
    void Register(ILcdInputReceiver receiver);

    /// <summary>Stops receiving input batches. The host also calls this on shutdown.</summary>
    void Unregister(ILcdInputReceiver receiver);

    /// <summary>True while <paramref name="receiver"/> is registered for this plugin.</summary>
    bool IsRegistered(ILcdInputReceiver receiver);
}

/// <summary>Optional event-based input receiver. Implement it on the plugin class.</summary>
public interface ILcdInputReceiver
{
    /// <summary>
    /// Called on a host-owned background thread. Keep it short; never touch WPF or block waiting
    /// for the UI thread. Use <see cref="ILcdPluginHost.InvalidateRender"/> to publish results.
    /// </summary>
    void OnInput(LcdInputSnapshot input);
}

/// <summary>Optional lifecycle hook. Existing plugins without it keep working unchanged.</summary>
public interface ILcdPluginLifecycle
{
    /// <summary>Called once after construction and before the first render.</summary>
    void Initialize(ILcdPluginHost host);

    /// <summary>Called when the plugin page is rebuilt or the application shuts down.</summary>
    void Shutdown();
}

/// <summary>
/// Optional marker for continuously updated pages. The host runs an animation timer at the
/// requested rate (clamped to 5–20 Hz) only while this page is visible.
/// </summary>
public interface ILcdAnimatedPlugin
{
    /// <summary>Desired redraw interval. Values outside 50–200 ms are clamped by the host.</summary>
    TimeSpan PreferredFrameInterval { get; }
}

/// <summary>
/// Optional direct BGRA32 frame path for plugins that already compose pixels themselves. The host
/// passes its reusable 320×240 buffer, so there is no intermediate WPF render or pixel copy.
/// </summary>
public interface ILcdFrameSource
{
    /// <summary>
    /// Fills <paramref name="frame"/> for one frame. Return <see langword="false"/> to keep the
    /// previously submitted frame. Exceptions are handled like <see cref="ILcdPlugin.Render"/>
    /// exceptions.
    /// </summary>
    bool TryRenderFrame(LcdFrameBuffer frame, LcdRenderContext context);
}

/// <summary>A writable 320×240 BGRA32 LCD buffer. It cannot be stored or captured.</summary>
public ref struct LcdFrameBuffer
{
    private readonly Span<byte> _pixels;

    public LcdFrameBuffer(Span<byte> pixels, int width, int height)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * height * 4)
            throw new ArgumentException(Translator.T("Ungueltiger BGRA32-Frame-Puffer."), nameof(pixels));

        _pixels = pixels;
        Width = width;
        Height = height;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Rows of 4 bytes in B, G, R, A order.</summary>
    public Span<byte> Bgra32 => _pixels;

    /// <summary>Fills the whole buffer with an opaque colour.</summary>
    public void Clear(byte red, byte green, byte blue)
    {
        for (var i = 0; i < _pixels.Length; i += 4)
        {
            _pixels[i] = blue;
            _pixels[i + 1] = green;
            _pixels[i + 2] = red;
            _pixels[i + 3] = 0xFF;
        }
    }
}

/// <summary>Version constants for the additive plugin API.</summary>
public static class LcdPluginApi
{
    /// <summary>API version reported by <see cref="ILcdPluginHost.ApiVersion"/>.</summary>
    public static readonly Version Current = new(1, 4, 0, 0);
}
