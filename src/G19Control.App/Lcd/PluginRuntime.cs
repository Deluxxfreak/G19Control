using System.IO;
using G19Control.Core.Audio;
using G19Control.Core.Events;
using G19Control.Core.Keys;
using G19Control.Core.Layers;
using G19Control.Core.Video;
using G19Control.LcdSdk;
using G19Control.App.Localization;

namespace G19Control.App.Lcd;

/// <summary>
/// Host-side owner of every plugin service. Plugins only ever see the SDK contracts; this class
/// keeps the concrete dispatcher, tracker and storage out of their hands.
/// </summary>
internal sealed class PluginRuntime : IDisposable
{
    private readonly object _gate = new();
    private readonly List<PluginHostContext> _hosts = [];
    private readonly Action _invalidateRender;
    private readonly Action<string> _reportError;
    private readonly Action<LayerActionRequest>? _cardLayerAction;
    private LcdInputContext _context = LcdInputContext.Empty;
    private bool _disposed;

    public PluginRuntime(
        Action invalidateRender,
        Action<string>? reportError = null,
        Action<LayerActionRequest>? cardLayerAction = null)
    {
        _invalidateRender = invalidateRender;
        _reportError = reportError ?? (_ => { });
        _cardLayerAction = cardLayerAction;

        KeyTracker = new LcdKeyStateTracker();
        Input = new LcdInputDispatcher
        {
            Error = message =>
            {
                AddError(message);
                _invalidateRender();
            },
        };

        // The bus, the global layer state and the plugin layer registry are host-owned. Rules never
        // receive a device handle, and receivers never run on a publisher's thread.
        Events = new HostEventBus
        {
            Error = message =>
            {
                AddError("Event-Bus: " + message);
                _invalidateRender();
            },
        };
        Events.Subscribe(this, ApplyEventRules);
        GlobalLayers = new GlobalLayerManager();
        PluginLayers = new LcdGlobalLayerRegistry();
        Rules = new EventRuleProcessor();
    }

    public LcdKeyStateTracker KeyTracker { get; }

    public LcdInputDispatcher Input { get; }

    /// <summary>Normalized host events available to every plugin and to rule processing.</summary>
    public HostEventBus Events { get; }

    /// <summary>Card-independent layers managed by the host.</summary>
    public GlobalLayerManager GlobalLayers { get; }

    /// <summary>Optional layers supplied by plugins.</summary>
    public LcdGlobalLayerRegistry PluginLayers { get; }

    public EventRuleProcessor Rules { get; }

    public LcdInputContext Context
    {
        get { lock (_gate) return _context; }
    }

    public void SetContext(LcdInputContext context)
    {
        lock (_gate)
            _context = context;
    }

    /// <summary>Publishes a named host event from any source without exposing the bus to plugins.</summary>
    public void PublishHostEvent(string source, string name, string? payload = null) =>
        Events.Publish(LcdHostEvent.Create(source, name, payload));

    /// <summary>Replaces the active rule set, e.g. after <c>layerevents.json</c> was edited.</summary>
    public void SetRules(IEnumerable<LcdEventRule> rules) => Rules.SetRules(rules);

    /// <summary>Maps a Core key event to the stable SDK key and publishes it to plugins and rules.</summary>
    public void PublishKey(G19KeyEvent keyEvent)
    {
        var key = MapKey(keyEvent.Key);
        if (key == LcdKey.None)
            return;

        var events = KeyTracker.Process(key, keyEvent.IsDown, keyEvent.Timestamp, keyEvent.Mask);
        if (events.Count == 0)
            return;

        Input.Publish(KeyTracker.CreateSnapshot(Context, events));
        foreach (var evt in events)
            PublishKeyEvent(key, evt);
    }

    /// <summary>Drives the single host-wide longpress threshold.</summary>
    public void TickLongPress(DateTimeOffset now)
    {
        var events = KeyTracker.Tick(now);
        if (events.Count == 0)
            return;

        Input.Publish(KeyTracker.CreateSnapshot(Context, events));
        foreach (var evt in events)
            PublishKeyEvent(evt.Key, evt);
    }

    private void PublishKeyEvent(LcdKey key, LcdKeyEvent evt)
    {
        var suffix = evt.Kind switch
        {
            LcdKeyEventKind.Press => "press",
            LcdKeyEventKind.Release => "release",
            LcdKeyEventKind.LongPress => "longpress",
            _ => evt.Kind.ToString().ToLowerInvariant(),
        };
        PublishHostEvent("key", $"key.{key.ToString().ToLowerInvariant()}.{suffix}",
            Context.PageTitle);
    }

    private void ApplyEventRules(LcdHostEvent evt)
    {
        foreach (var request in Rules.Match(evt))
        {
            if (request.Scope == LayerTargetScope.Global)
            {
                GlobalLayers.Apply(request);
                continue;
            }

            if (_cardLayerAction is not null)
            {
                try
                {
                    _cardLayerAction(request);
                }
                catch (Exception ex)
                {
                    AddError(UiLanguage.TFormat($"Kartenaktion: {ex.Message}"));
                }
            }
        }

        // Hidden/no-layer frames are cheap, but a newly shown layer needs a redraw in every mode.
        _invalidateRender();
    }

    public void SetActiveOwner(object? owner)
    {
        Input.SetActiveOwner(owner, KeyTracker.CreateSnapshot(Context, []));
    }

    public PluginHostContext CreateHost(
        ILcdPlugin plugin, Type type, string filePath, string? pluginIdOverride = null)
    {
        var assemblyName = type.Assembly.GetName().Name ?? Path.GetFileNameWithoutExtension(filePath);
        var pluginId = pluginIdOverride ?? Core.Plugins.PluginDataStore.StableId(
            assemblyName, type.FullName ?? type.Name);

        var host = new PluginHostContext(
            this,
            plugin,
            pluginId,
            new JsonPluginStorage(
                Core.Plugins.PluginDataStore.DefaultRoot,
                pluginId,
                AddError),
            AddError,
            _invalidateRender);

        if (plugin is ILcdInputReceiver receiver)
            host.Input.Register(receiver);
        if (plugin is ILcdHostEventReceiver eventReceiver)
            Events.Subscribe(host, eventReceiver.OnHostEvent);
        if (plugin is ILcdGlobalLayer layer)
            PluginLayers.Register(host, layer);

        lock (_gate)
        {
            if (_disposed)
            {
                host.Dispose();
                throw new ObjectDisposedException(nameof(PluginRuntime));
            }

            _hosts.Add(host);
        }

        return host;
    }

    public void DisposePluginHosts()
    {
        PluginHostContext[] hosts;
        lock (_gate)
        {
            hosts = [.. _hosts];
            _hosts.Clear();
            SetActiveOwner(null);
        }

        foreach (var host in hosts)
            host.Dispose();
    }

    public void AddError(string message) => _reportError(message);

    public static LcdKey MapKey(G19Key key) => key switch
    {
        G19Key.G1 => LcdKey.G1, G19Key.G2 => LcdKey.G2, G19Key.G3 => LcdKey.G3,
        G19Key.G4 => LcdKey.G4, G19Key.G5 => LcdKey.G5, G19Key.G6 => LcdKey.G6,
        G19Key.G7 => LcdKey.G7, G19Key.G8 => LcdKey.G8, G19Key.G9 => LcdKey.G9,
        G19Key.G10 => LcdKey.G10, G19Key.G11 => LcdKey.G11, G19Key.G12 => LcdKey.G12,
        G19Key.M1 => LcdKey.M1, G19Key.M2 => LcdKey.M2, G19Key.M3 => LcdKey.M3,
        G19Key.LcdUp => LcdKey.LcdUp, G19Key.LcdDown => LcdKey.LcdDown,
        G19Key.LcdLeft => LcdKey.LcdLeft, G19Key.LcdRight => LcdKey.LcdRight,
        G19Key.LcdOk => LcdKey.LcdOk, G19Key.LcdMenu => LcdKey.LcdMenu,
        G19Key.LcdBack => LcdKey.LcdBack, G19Key.LcdSettings => LcdKey.LcdSettings,
        _ => LcdKey.None,
    };

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        Events.Unsubscribe(this);
        DisposePluginHosts();
        PluginLayers.Dispose();
        Events.Dispose();
        Input.Dispose();
        KeyTracker.Reset();
    }
}

/// <summary>The per-plugin implementation of every SDK service contract.</summary>
internal sealed class PluginHostContext : ILcdPluginHost, ILcdEventHost, ILcdAudioHost,
    ILcdPcmAudioHost, IDisposable
{
    private readonly PluginRuntime _runtime;
    private readonly ILcdPlugin _plugin;
    private readonly Action<string> _reportError;
    private readonly Action _invalidateRender;
    private readonly InputSource _input;
    private readonly object _audioGate = new();
    private readonly object _pcmGate = new();
    private readonly List<AudioPlayback> _playbacks = [];
    private readonly List<PcmStream> _pcmStreams = [];
    private bool _disposed;

    public PluginHostContext(
        PluginRuntime runtime,
        ILcdPlugin plugin,
        string pluginId,
        IPluginStorage storage,
        Action<string> reportError,
        Action invalidateRender)
    {
        _runtime = runtime;
        _plugin = plugin;
        _reportError = reportError;
        _invalidateRender = invalidateRender;
        PluginId = pluginId;
        Storage = storage;
        _input = new InputSource(this);

        if (plugin is ILcdPluginLifecycle lifecycle)
        {
            try
            {
                lifecycle.Initialize(this);
            }
            catch (Exception ex)
            {
                reportError(UiLanguage.TFormat($"{pluginId}: Initialize: {ex.Message}"));
            }
        }
    }

    public string PluginId { get; }

    public Version ApiVersion => LcdPluginApi.Current;

    public IPluginStorage Storage { get; }

    public ILcdInputSource Input => _input;

    /// <summary>Snapshot for the render context of this plugin's current page.</summary>
    internal LcdInputSnapshot CurrentInput => _runtime.KeyTracker.CreateSnapshot(
        _runtime.Context, []);

    public void InvalidateRender() => _invalidateRender();

    /// <summary>Optional event publishing service; only reachable by casting the host reference.</summary>
    public void PublishEvent(string name, string? payload = null) =>
        _runtime.PublishHostEvent("plugin:" + PluginId, name, payload);

    /// <summary>Optional host audio service; only reachable by casting the host reference.</summary>
    public ILcdAudioPlayback Play(string path, int volume = 70, bool loop = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new FileNotFoundException(UiLanguage.T("Audio-Datei fehlt."), path);

        var output = new HostAudioOutput(Path.GetFullPath(path), volume, loop);
        var playback = new AudioPlayback(this, output);
        try
        {
            if (!output.Start())
                throw new InvalidOperationException(
                    output.LastError ?? UiLanguage.T("Audioausgabe nicht verfügbar."));

            lock (_audioGate)
                _playbacks.Add(playback);

            return playback;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Optional live PCM service; only reachable by casting the host reference. Unlike
    /// <see cref="Play"/>, no file or decoder is involved: the caller pushes samples continuously.
    /// </summary>
    public ILcdPcmAudioStream OpenPcmStream(PcmAudioFormat format, int latencyMs = 80)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.SampleRate is < 8000 or > 192000)
            throw new ArgumentOutOfRangeException(nameof(format), format.SampleRate, UiLanguage.T("8–192 kHz erlaubt."));
        if (format.Channels is < 1 or > 8)
            throw new ArgumentOutOfRangeException(nameof(format), format.Channels, UiLanguage.T("1–8 Kanäle erlaubt."));

        var output = new PcmStreamAudioOutput(format.SampleRate, format.Channels, latencyMs);
        if (!output.Start())
        {
            var error = output.LastError ?? UiLanguage.T("PCM-Audioausgabe nicht verfügbar.");
            output.Dispose();
            throw new InvalidOperationException(error);
        }

        var stream = new PcmStream(this, output, format);
        lock (_pcmGate)
            _pcmStreams.Add(stream);
        return stream;
    }

    /// <summary>Stops every live PCM stream owned by this plugin.</summary>
    public void StopAllPcm()
    {
        PcmStream[] streams;
        lock (_pcmGate)
        {
            streams = _pcmStreams.ToArray();
            _pcmStreams.Clear();
        }

        foreach (var stream in streams)
        {
            try
            {
                stream.Dispose();
            }
            catch
            {
                // A broken stream must not block plugin reload or application shutdown.
            }
        }
    }

    private void Forget(PcmStream stream)
    {
        lock (_pcmGate)
            _pcmStreams.Remove(stream);
    }

    public void StopAll()
    {
        AudioPlayback[] playbacks;
        lock (_audioGate)
        {
            playbacks = _playbacks.ToArray();
            _playbacks.Clear();
        }

        foreach (var playback in playbacks)
        {
            try
            {
                playback.Dispose();
            }
            catch
            {
                // A broken playback must not block plugin reload or application shutdown.
            }
        }
    }

    private void Forget(AudioPlayback playback)
    {
        lock (_audioGate)
            _playbacks.Remove(playback);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _runtime.Input.Unregister(_plugin);
        _runtime.Events.Unsubscribe(this);
        _runtime.PluginLayers.Unregister(this);

        if (_plugin is ILcdPluginLifecycle lifecycle)
        {
            try
            {
                lifecycle.Shutdown();
            }
            catch (Exception ex)
            {
                _reportError(UiLanguage.TFormat($"{PluginId}: Shutdown: {ex.Message}"));
            }
        }

        StopAll();
        StopAllPcm();
    }

    private sealed class PcmStream(PluginHostContext owner, PcmStreamAudioOutput output, PcmAudioFormat format)
        : ILcdPcmAudioStream
    {
        private bool _disposed;
        private PcmAudioStreamState _state = PcmAudioStreamState.Running;

        public PcmAudioFormat Format { get; } = format;

        public PcmAudioStreamState State => _disposed ? PcmAudioStreamState.Stopped : _state;

        public long DroppedSamples => output.DroppedSamples;

        public string? LastError => output.LastError;

        public void Write(ReadOnlySpan<short> interleavedSamples)
        {
            ThrowIfDisposed();
            output.Write(interleavedSamples);
        }

        public void WriteBytes(ReadOnlySpan<byte> interleavedPcm16Le)
        {
            ThrowIfDisposed();
            output.WriteBytes(interleavedPcm16Le);
        }

        public void Stop() => Dispose();

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _state = PcmAudioStreamState.Stopped;
            owner.Forget(this);
            output.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ILcdPcmAudioStream));
        }
    }

    private sealed class AudioPlayback(PluginHostContext owner, HostAudioOutput output)
        : ILcdAudioPlayback
    {
        private bool _disposed;

        public bool IsPlaying => !_disposed && output.IsRunning;

        public void Pause()
        {
            ThrowIfDisposed();
            output.Pause();
        }

        public void Resume()
        {
            ThrowIfDisposed();
            output.Resume();
        }

        public void SetVolume(int volume)
        {
            ThrowIfDisposed();
            output.SetVolume(volume);
        }

        public void Stop() => Dispose();

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            owner.Forget(this);
            output.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ILcdAudioPlayback));
        }
    }

    private sealed class InputSource(PluginHostContext owner) : ILcdInputSource
    {
        private ILcdInputReceiver? _receiver;

        public LcdInputSnapshot Current => owner._runtime.KeyTracker.CreateSnapshot(
            owner._runtime.Context, []);

        public void Register(ILcdInputReceiver receiver)
        {
            ArgumentNullException.ThrowIfNull(receiver);

            if (_receiver is not null && !ReferenceEquals(_receiver, receiver))
                throw new InvalidOperationException(UiLanguage.T("Pro Plugin ist ein Eingabeempfänger erlaubt."));

            _receiver = receiver;
            owner._runtime.Input.Register(owner._plugin, receiver);
        }

        public void Unregister(ILcdInputReceiver receiver)
        {
            if (!ReferenceEquals(_receiver, receiver))
                return;

            _receiver = null;
            owner._runtime.Input.Unregister(owner._plugin);
        }

        public bool IsRegistered(ILcdInputReceiver receiver) => ReferenceEquals(_receiver, receiver);
    }
}
