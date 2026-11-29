using G19Control.App.Rendering;
using G19Control.App.Screens;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;
using G19Control.LcdSdk;
using G19Control.App.Localization;

namespace G19Control.App.Layers;

/// <summary>
/// Turns the user's layer catalog into runtime state. Every content kind is a candidate; the user's
/// definition plus its condition decides whether it is actually drawn. Plugins only automate this.
/// </summary>
internal sealed class LayerManager
{
    private readonly GlobalLayerConfig _config;
    private readonly GlobalLayerManager _layers;
    private readonly LcdGlobalLayerRegistry _registry;
    private readonly LayerSourceCapture _capture;
    private readonly Func<string, ILcdScreen?> _findScreen;
    private readonly Func<string, byte[]?> _getAppletFrame;
    private readonly Action<string> _report;
    private IReadOnlyList<PluginLayerBinding> _enabledPluginLayers = [];
    private IReadOnlyList<PluginLayerRegistration> _registrations = [];
    private bool _registrationsLoaded;
    private readonly HashSet<string> _knownDefinitionNames;

    private static readonly string[] LoadingLabels = [UiLanguage.T("Laden ."), UiLanguage.T("Laden . ."), UiLanguage.T("Laden . . .")];

    public LayerManager(
        GlobalLayerConfig config,
        GlobalLayerManager layers,
        LcdGlobalLayerRegistry registry,
        LayerSourceCapture capture,
        Func<string, ILcdScreen?> findScreen,
        Func<string, byte[]?> getAppletFrame,
        Action<string> report)
    {
        _config = config;
        _layers = layers;
        _registry = registry;
        _capture = capture;
        _findScreen = findScreen;
        _getAppletFrame = getAppletFrame;
        _report = report;
        _knownDefinitionNames = ValidDefinitions()
            .Select(definition => definition.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in ValidDefinitions())
        {
            var layer = _layers.Ensure(definition.Name);
            layer.Visible = definition.Enabled && definition.Visible;
            layer.Text = definition.Text;
        }
    }

    public IReadOnlyList<GlobalLayerDefinition> Definitions => _config.Layers;

    public IReadOnlyList<PluginLayerBinding> EnabledPluginLayers => _enabledPluginLayers;

    /// <summary>True while at least one visible layer waits for its source frame.</summary>
    public bool HasLoadingSources { get; private set; }

    /// <summary>Refresh interval requested by the visible plugin page layers, if any.</summary>
    public TimeSpan? SourceRefreshInterval { get; private set; }

    /// <summary>Rebuilds host layer state and the enabled plugin providers on the UI thread.</summary>
    public void Prepare(DateTimeOffset now, LcdScreenData? data, LcdConditionData condition,
        IReadOnlyList<LcdGlobalLayerSource> pluginSources)
    {
        AdoptInstallations(pluginSources);
        HasLoadingSources = false;
        SourceRefreshInterval = null;

        var definitions = ValidDefinitions().ToArray();
        PruneRemoved(definitions);

        foreach (var definition in definitions)
        {
            var layer = _layers.Ensure(definition.Name);
            layer.SourceKind = definition.Kind;
            layer.Source = definition.Source.Trim();
            layer.AllowWhen = definition.AllowWhen.Trim();
            layer.X = definition.X;
            layer.Y = definition.Y;
            layer.Width = Math.Max(1, definition.Width);
            layer.Height = Math.Max(1, definition.Height);
            layer.Opacity = definition.Opacity;
            layer.ZOrder = definition.ZOrder;
            layer.IsBackground = definition.IsBackground;
            layer.Detection = (definition.Detection ?? new()).Clone();
            layer.Background = definition.Background;
            layer.Foreground = definition.Foreground;
            layer.FontSize = Math.Max(6, definition.FontSize);
            layer.CropX = definition.CropX;
            layer.CropY = definition.CropY;
            layer.CropWidth = definition.CropWidth;
            layer.CropHeight = definition.CropHeight;
            layer.Pixels = null;
            layer.Text = "";

            if (!definition.Enabled || !LcdCondition.IsSatisfied(definition.AllowWhen, condition))
            {
                layer.Visible = false;
                continue;
            }

            switch (definition.Kind)
            {
                case GlobalLayerSourceKind.Card:
                    var card = _findScreen(definition.Source.Trim());
                    if (card is null)
                    {
                        layer.Visible = false;
                        break;
                    }

                    layer.Pixels = data is null
                        ? null
                        : _capture.RenderCard(card, now, data);
                    if (layer.Pixels is null)
                    {
                        layer.Visible = false;
                        HasLoadingSources = true;
                    }
                    break;

                case GlobalLayerSourceKind.Applet:
                    var source = definition.Source.Trim();
                    var frame = _getAppletFrame(source);
                    if (frame is { Length: >= LcdFrame.Width * LcdFrame.Height * 4 })
                    {
                        // An Applet layer is always a scaled source texture: the complete image the
                        // applet paints on the LCD, including title and text, cropped and scaled by
                        // the user's transform. It must never take over the physical display.
                        layer.Pixels = frame;
                        layer.Visible = true;
                    }
                    else
                    {
                        // A missing source must be visible as a diagnosis, not as a black box. The
                        // animated dots tell the user that the applet is still starting.
                        layer.Pixels = null;
                        layer.Text = LoadingLabels[now.Millisecond / 333 % LoadingLabels.Length];
                        layer.Visible = true;
                        HasLoadingSources = true;
                    }
                    break;

                case GlobalLayerSourceKind.Image:
                    var imagePath = definition.Source.Trim();
                    if (imagePath.Length == 0 || MediaCache.Image(imagePath) is null)
                    {
                        layer.Visible = false;
                        break;
                    }

                    // MediaCache resolves the current GIF frame from the wall clock. A still image
                    // needs no extra ticks; an animated GIF sets the overlay refresh interval.
                    var imageRate = MediaCache.ImageFrameRate(imagePath);
                    if (imageRate > 0
                        && (SourceRefreshInterval is null
                            || TimeSpan.FromMilliseconds(imageRate) < SourceRefreshInterval))
                        SourceRefreshInterval = TimeSpan.FromMilliseconds(imageRate);
                    layer.Visible = true;
                    break;

                case GlobalLayerSourceKind.Plugin:
                    var pluginSource = definition.Source.Trim();

                    // A registered ILcdGlobalLayer keeps its original provider-drawn path. It is
                    // intentionally static; the user's plugin page layers below are frame sources.
                    if (pluginSources.Any(source => GlobalLayerConfig.MatchesPluginSource(
                            definition, source.PluginId, source.LayerName)))
                        break;

                    var pageTitle = GlobalLayerSourceName.TryGetPluginPageTitle(pluginSource, out var title)
                        ? title
                        : pluginSource;
                    var pluginPage = _findScreen(pageTitle);
                    if (pluginPage is null)
                    {
                        layer.Text = LoadingLabels[now.Millisecond / 333 % LoadingLabels.Length];
                        HasLoadingSources = true;
                        break;
                    }

                    // Same offscreen path as a card: direct ILcdFrameSource output when available,
                    // otherwise the plugin's normal Render() into a BGRA32 buffer. The host owns the
                    // pixels; the plugin never sees the LCD or the other layers.
                    layer.Pixels = data is null
                        ? null
                        : _capture.RenderCard(pluginPage, now, data);
                    if (layer.Pixels is null)
                    {
                        HasLoadingSources = true;
                        break;
                    }

                    var interval = (pluginPage as PluginScreen)?.PreferredFrameInterval
                                   ?? TimeSpan.FromMilliseconds(100);
                    interval = TimeSpan.FromMilliseconds(
                        Math.Clamp(interval.TotalMilliseconds, 33, 500));
                    if (SourceRefreshInterval is null || interval < SourceRefreshInterval)
                        SourceRefreshInterval = interval;
                    break;

                default:
                    if (definition.Text.Length > 0)
                        layer.Text = definition.Text;
                    layer.Visible = true;
                    break;
            }
        }

        _enabledPluginLayers = ResolvePluginLayers(condition, pluginSources);
    }

    /// <summary>Drops runtime layers whose definitions were deleted or renamed.</summary>
    private void PruneRemoved(IReadOnlyList<GlobalLayerDefinition> definitions)
    {
        var current = definitions
            .Select(definition => definition.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var stale in _knownDefinitionNames.Where(name => !current.Contains(name)))
            _layers.Remove(stale);

        _knownDefinitionNames.Clear();
        foreach (var name in current)
            _knownDefinitionNames.Add(name);
    }

    public void Save(out string? error)
    {
        _config.Save(out error);
        if (error is null)
            _report(UiLanguage.T("Layer-Definitionen gespeichert."));
        else
            _report("Layer-Definitionen: " + error);
    }

    /// <summary>
    /// A plugin's own installer writes a registration file. The host adopts it once, but only while
    /// the plugin actually offers that layer. The saved user decision wins from then on.
    /// </summary>
    private void AdoptInstallations(IReadOnlyList<LcdGlobalLayerSource> sources)
    {
        if (!_registrationsLoaded)
        {
            _registrationsLoaded = true;
            _registrations = PluginLayerRegistration.Load(null, out var warning);
            if (warning is not null)
                _report(UiLanguage.T("Plugin-Layer-Registrierung: ") + warning);
        }

        foreach (var registration in _registrations)
        {
            if (!sources.Any(source => SourceMatches(source, registration)))
                continue;

            var adopted = _config.AdoptPluginLayer(registration);
            if (adopted is null)
                continue;

            _config.Save(out var error);
            _report(error is null
                ? UiLanguage.TFormat($"Plugin-Layer \"{adopted.Name}\" aus Installation übernommen – im Layer-Dialog änderbar.")
                : UiLanguage.TFormat($"Plugin-Layer \"{adopted.Name}\" konnte nicht gespeichert werden: {error}"));
        }
    }

    private static bool SourceMatches(
        LcdGlobalLayerSource source, PluginLayerRegistration registration) =>
        (!string.IsNullOrWhiteSpace(registration.PluginId)
         && string.Equals(source.PluginId, registration.PluginId.Trim(),
             StringComparison.OrdinalIgnoreCase))
        || (!string.IsNullOrWhiteSpace(registration.LayerName)
            && string.Equals(source.LayerName, registration.LayerName.Trim(),
                StringComparison.OrdinalIgnoreCase));

    private IReadOnlyList<PluginLayerBinding> ResolvePluginLayers(
        LcdConditionData condition, IReadOnlyList<LcdGlobalLayerSource> sources)
    {
        var enabled = new List<PluginLayerBinding>();

        foreach (var source in sources)
        {
            // A removed source stays removed even if the plugin keeps announcing it.
            if (_config.IsPluginSourceRejected(source.PluginId, source.LayerName))
                continue;

            var definition = ValidDefinitions().FirstOrDefault(candidate =>
                GlobalLayerConfig.MatchesPluginSource(candidate, source.PluginId, source.LayerName));

            // Registration is an offer, not a decision. Without a user definition the plugin is
            // available in the UI but not drawn.
            if (definition is null || !definition.Enabled)
                continue;

            var state = _layers.Find(definition.Name);
            if (state is not { Visible: true } || !LcdCondition.IsSatisfied(definition.AllowWhen, condition))
                continue;

            if (_registry.TryResolve(source.Owner, out var provider) && provider.IsLayerVisible)
                enabled.Add(new PluginLayerBinding(state, provider));
        }

        return enabled;
    }

    private IEnumerable<GlobalLayerDefinition> ValidDefinitions() =>
        _config.Layers.Where(definition => !string.IsNullOrWhiteSpace(definition.Name));
}
