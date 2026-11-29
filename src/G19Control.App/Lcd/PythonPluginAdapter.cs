using System.IO;
using System.Text.Json;
using G19Control.Core.Events;
using G19Control.Core.Plugins.Python;
using G19Control.App.Rendering;
using G19Control.LcdSdk;
using G19Control.App.Localization;

namespace G19Control.App.Lcd;

/// <summary>
/// SDK adapter for a Python page. All process, protocol and status-frame work lives in the Core
/// module; this class maps it onto the full set of plugin contracts: frames, input, host events,
/// storage, global layers, lifecycle and host audio.
/// </summary>
internal sealed class PythonPluginAdapter : ILcdPlugin, ILcdFrameSource, ILcdAnimatedPlugin,
    ILcdSuppressBackgroundRemoval, ILcdPluginLifecycle, ILcdInputReceiver, ILcdHostEventReceiver
{
    private const int MaxPendingHostEvents = 512;

    private readonly PythonPluginManifest _manifest;
    private readonly PluginRuntime? _runtime;
    private readonly PythonLayer? _layer;
    private readonly object _processGate = new();
    private ILcdPluginHost? _host;
    private object? _layerOwner;
    private PythonPluginProcess? _process;
    private byte[]? _statusFrame;
    private string? _statusKey;
    private readonly object _eventGate = new();
    private readonly object _pcmGate = new();
    private readonly object _canvasGate = new();
    private readonly object _contextGate = new();
    private readonly Dictionary<int, ILcdPcmAudioStream> _pcmStreams = [];
    private readonly PythonVideoLifetime<MediaCache.VideoHandle> _videos = new(
        clip => MediaCache.OpenVideo(clip.Path, clip.Loop),
        handle => handle.Dispose());
    private readonly List<PythonCanvasCommand> _canvasCommands = [];
    private readonly PythonCanvasCompositor _canvasCompositor;
    private readonly PythonVideoCompositor _videoCompositor = new();
    private readonly List<LcdHostEvent> _pendingEvents = [];
    private LcdRenderContext? _lastContext;
    private PythonInputState? _lastInput;
    private int _nextPcmId;
    private volatile bool _ready;
    private volatile bool _layerVisible;

    public PythonPluginAdapter(PythonPluginManifest manifest, PluginRuntime? runtime = null)
    {
        _manifest = manifest;
        _runtime = runtime;
        _canvasCompositor = new PythonCanvasCompositor(
            Path.GetDirectoryName(manifest.ScriptPath));
        _layerVisible = manifest.Layer?.Visible ?? true;
        if (manifest.Layer is { } layer)
            _layer = new PythonLayer(this, layer.Name, layer.ZOrder);
    }

    public string Title => _manifest.Title;

    public TimeSpan PreferredFrameInterval => TimeSpan.FromMilliseconds(_manifest.IntervalMs);

    public bool SuppressBackgroundRemoval => _manifest.SuppressBackground;

    public void Initialize(ILcdPluginHost host)
    {
        // The interpreter is started on the first visible frame, not while merely listing pages.
        // Registrations still happen now, so the first input/event after start is not lost.
        _host = host;
        if (_layer is not null && _runtime is not null)
        {
            _layerOwner = host;
            _runtime.PluginLayers.Register(host, _layer);
        }
    }

    public void Shutdown()
    {
        if (_layer is not null && _layerOwner is not null)
            _runtime?.PluginLayers.Unregister(_layerOwner);
        _layerOwner = null;
        _host = null;
        lock (_eventGate)
            _pendingEvents.Clear();
        // Releases every decoder thread and decoded frame owned by this page.
        _videos.Clear();
        lock (_canvasGate)
            _canvasCommands.Clear();
        lock (_contextGate)
        {
            _lastContext = null;
            _lastInput = null;
        }

        ILcdPcmAudioStream[] streams;
        lock (_pcmGate)
        {
            streams = [.. _pcmStreams.Values];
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
                // A broken stream must not block page unload.
            }
        }

        _process?.Dispose();
        _process = null;
    }

    /// <summary>Forwards every host input batch to the child, including all simultaneously held keys.</summary>
    public void OnInput(LcdInputSnapshot input)
    {
        var state = MapInput(input);
        lock (_contextGate)
            _lastInput = state;
        _process?.SendInput(state);
    }

    /// <summary>
    /// Forwards normalized host events to scripts that registered on_host_event(). The interpreter
    /// starts lazily with the first frame, so earlier events are buffered and replayed on start.
    /// </summary>
    public void OnHostEvent(LcdHostEvent evt)
    {
        lock (_eventGate)
        {
            if (!_ready)
            {
                // A page that is only listed, never shown, must not grow this buffer forever.
                if (_pendingEvents.Count == MaxPendingHostEvents)
                    _pendingEvents.RemoveAt(0);
                if (_pendingEvents.Count < MaxPendingHostEvents)
                    _pendingEvents.Add(evt);
                return;
            }

            _process?.SendEvent(evt);
        }
    }

    public bool TryRenderFrame(LcdFrameBuffer frame, LcdRenderContext context)
    {
        lock (_contextGate)
            _lastContext = context;

        PrepareFrame(frame.Bgra32);
        return true;
    }

    /// <summary>
    /// Copies the newest child frame into a destination buffer, then replays queued ILcdCanvas calls
    /// and persistent video clips on the render thread. Shared by the visible page and global layer.
    /// </summary>
    private void PrepareFrame(Span<byte> destination)
    {
        var process = EnsureProcess();
        if (!process.IsRunning || !process.TryCopyFrame(destination))
            CopyStatusFrame(process, destination);

        PythonCanvasCommand[] commands;
        lock (_canvasGate)
        {
            commands = [.. _canvasCommands];
            _canvasCommands.Clear();
        }
        _canvasCompositor.Compose(destination, commands);

        // Copy frames while the handles are still alive; a later stop may dispose them, but the
        // frozen ImageSource reference taken here stays valid until this frame has been submitted.
        var active = _videos.Snapshot();
        var frames = new PythonVideoFrame[active.Length];
        for (var i = 0; i < active.Length; i++)
        {
            var (clip, handle) = active[i];
            frames[i] = new PythonVideoFrame(
                handle.Frame, clip.X, clip.Y, clip.Width, clip.Height);
        }
        _videoCompositor.Compose(destination, frames);
    }

    private void ApplyCanvas(PythonCanvasCommand command)
    {
        lock (_canvasGate)
        {
            // A buggy script must not grow this queue without bound while the page is hidden.
            if (_canvasCommands.Count == 2048)
                _canvasCommands.RemoveAt(0);
            _canvasCommands.Add(command);
        }
    }

    private PythonRenderContext GetRenderContext()
    {
        LcdRenderContext? context;
        PythonInputState? input;
        lock (_contextGate)
        {
            context = _lastContext;
            input = _lastInput;
        }

        var now = context?.Now ?? DateTimeOffset.UtcNow;
        return new PythonRenderContext(
            now.ToString("O"),
            context?.ProfileText ?? "",
            context?.ProfileName ?? "",
            context?.LcdConnected ?? false,
            context?.LastKey ?? "",
            context?.CpuPercent ?? 0,
            context?.RamPercent ?? 0,
            context?.TotalMemory ?? 0,
            context?.AvailableMemory ?? 0,
            (context?.Uptime ?? TimeSpan.Zero).TotalMilliseconds,
            context?.PageIndex ?? 0,
            context?.PageCount ?? 0,
            input,
            MapOnboardTest(context?.OnboardTest));
    }

    private static PythonOnboardTest? MapOnboardTest(OnboardTestSnapshot? snapshot)
    {
        if (snapshot is null)
            return null;

        return new PythonOnboardTest(
            snapshot.Available, snapshot.Running, snapshot.Finished, snapshot.Passed,
            snapshot.Page, snapshot.Sector, snapshot.Phase, snapshot.CurrentIndex, snapshot.Total,
            snapshot.Error, snapshot.Heartbeat,
            [.. snapshot.Rows.Select(row => new PythonOnboardTestRow(
                row.Name, row.Phase, row.Passed, row.Failed,
                row.Expected, row.Actual, row.Detail))]);
    }

    private string GetPcmInfo(int streamId)
    {
        ILcdPcmAudioStream? stream;
        lock (_pcmGate)
            _pcmStreams.TryGetValue(streamId, out stream);

        if (stream is null)
            return "{}";

        return System.Text.Json.JsonSerializer.Serialize(new
        {
            id = streamId,
            sampleRate = stream.Format.SampleRate,
            channels = stream.Format.Channels,
            state = stream.State.ToString(),
            droppedSamples = stream.DroppedSamples,
            lastError = stream.LastError,
        });
    }

    /// <summary>
    /// Routes an additive video request to the owning lifetime manager. A stop, a replacement with
    /// another source or a page unload disposes the host decoder instead of leaving a cached thread.
    /// </summary>
    private void ApplyVideo(PythonVideoRequest request) => _videos.Apply(request);

    public void Render(ILcdCanvas canvas, LcdRenderContext context)
    {
        var process = _process;
        var error = process?.ErrorMessage;
        var status = process?.StatusMessage;

        canvas.Clear("#000000");
        canvas.Text(_manifest.Title, 12, 18, 16, "#FFFFFF", bold: true);

        if (!string.IsNullOrWhiteSpace(error))
        {
            canvas.Text(UiLanguage.T("Python-Fehler"), 12, 62, 11, "#FF5050", bold: true);
            canvas.Text(error, 12, 82, 10, "#FF8080");
        }

        if (!string.IsNullOrWhiteSpace(status))
            canvas.Text(status, 12, 112, 10, "#60D060");
        else if (string.IsNullOrWhiteSpace(error))
            canvas.Text(UiLanguage.T("Warte auf Frame ..."), 12, 112, 10, "#60C0D0");
    }

    private PythonPluginProcess EnsureProcess()
    {
        var process = _process;
        if (process is not null)
            return process;

        // A Python page with a global layer can be requested by the page and the compositor at the
        // same time; only one child process may ever be started per adapter.
        lock (_processGate)
        {
            process = _process;
            if (process is not null)
                return process;

            var host = _host;
            var info = new PythonHostInfo(
                host?.PluginId ?? "",
                (host?.ApiVersion ?? LcdPluginApi.Current).ToString(),
                _manifest.Title);
            var pluginId = host?.PluginId ?? info.PluginId;

            process = new PythonPluginProcess(
                _manifest,
                info,
                HandleStorage,
                (name, payload) => _runtime?.PublishHostEvent("plugin:" + pluginId, name, payload),
                value => _layerVisible = value,
                OpenPcmStream,
                ClosePcmStream,
                WritePcm,
                ApplyVideo,
                ApplyCanvas,
                () => _host?.InvalidateRender(),
                GetRenderContext,
                GetPcmInfo);
            _process = process;
            process.Start();
            if (host is not null)
                process.SendInput(MapInput(host.Input.Current));
        }

        ReplayPendingEvents(process);
        return process;
    }

    private void ReplayPendingEvents(PythonPluginProcess process)
    {
        lock (_eventGate)
        {
            if (_ready)
                return;

            var pending = _pendingEvents.ToArray();
            _pendingEvents.Clear();
            _ready = true;
            foreach (var evt in pending)
                process.SendEvent(evt);
        }
    }

    private PythonStorageReply HandleStorage(string operation, string key, string? value)
    {
        var storage = _host?.Storage;
        if (storage is null)
            return new PythonStorageReply(false, null, UiLanguage.T("Speicher nicht verfügbar."));

        try
        {
            switch (operation)
            {
                case "keys":
                    return new PythonStorageReply(true, JsonSerializer.Serialize(storage.Keys), null);

                case "read":
                    if (!storage.TryRead<JsonElement>(key, out var element, out var readError))
                        return new PythonStorageReply(false, null, readError);
                    var json = element.ValueKind == JsonValueKind.Undefined ? null : element.GetRawText();
                    return new PythonStorageReply(true, json, null);

                case "write":
                    using (var document = JsonDocument.Parse(value ?? "null"))
                    {
                        if (!storage.TryWrite(key, document.RootElement, out var writeError))
                            return new PythonStorageReply(false, null, writeError);
                    }
                    return new PythonStorageReply(true, null, null);

                case "delete":
                    if (!storage.TryDelete(key, out var deleteError))
                        return new PythonStorageReply(false, null, deleteError);
                    return new PythonStorageReply(true, null, null);

                default:
                    return new PythonStorageReply(false, null, UiLanguage.T("Unbekannte Speicheroperation: ") + operation);
            }
        }
        catch (Exception ex)
        {
            return new PythonStorageReply(false, null, ex.Message);
        }
    }

    private int OpenPcmStream(int sampleRate, int channels, int latencyMs)
    {
        if (_host is not ILcdPcmAudioHost pcmHost)
            throw new InvalidOperationException(UiLanguage.T("Der Host bietet keine PCM-Streams an."));

        var stream = pcmHost.OpenPcmStream(new PcmAudioFormat(sampleRate, channels), latencyMs);
        var id = Interlocked.Increment(ref _nextPcmId);
        lock (_pcmGate)
            _pcmStreams[id] = stream;
        return id;
    }

    private void ClosePcmStream(int id)
    {
        ILcdPcmAudioStream? stream;
        lock (_pcmGate)
        {
            if (!_pcmStreams.Remove(id, out stream))
                return;
        }

        stream.Dispose();
    }

    private void WritePcm(int id, ReadOnlySpan<byte> pcm16Le)
    {
        ILcdPcmAudioStream? stream;
        lock (_pcmGate)
            _pcmStreams.TryGetValue(id, out stream);
        stream?.WriteBytes(pcm16Le);
    }

    private static PythonInputState MapInput(LcdInputSnapshot input)
    {
        var events = new List<PythonInputEvent>(input.Events.Count);
        foreach (var evt in input.Events)
        {
            events.Add(new PythonInputEvent(
                evt.Key.ToString(),
                evt.Kind.ToString(),
                evt.Timestamp.ToString("O"),
                evt.PressTimestamp.ToString("O"),
                evt.HeldDuration.TotalMilliseconds,
                evt.HardwareMask));
        }

        var pressed = new List<string>(input.PressedKeys.Count);
        foreach (var key in input.PressedKeys)
            pressed.Add(key.ToString());

        var held = new List<PythonKeyState>(input.HeldKeys.Count);
        foreach (var pair in input.HeldKeys)
        {
            held.Add(new PythonKeyState(
                pair.Key.ToString(),
                pair.Value.HeldDuration.TotalMilliseconds,
                pair.Value.IsLongPress,
                pair.Value.HardwareMask));
        }

        var context = input.Context;
        return new PythonInputState(
            events, pressed, held,
            context.ProfileName, context.PageTitle, context.PageIndex, context.PageCount,
            context.LcdConnected, input.IsActivePage, input.LongPressThreshold.TotalMilliseconds);
    }

    private void CopyStatusFrame(PythonPluginProcess process, Span<byte> destination)
    {
        var key = (process.ErrorMessage ?? "") + "\u0000" + (process.StatusMessage ?? "");
        if (!string.Equals(key, _statusKey, StringComparison.Ordinal) || _statusFrame is null)
        {
            _statusFrame = PythonStatusFrame.Create(_manifest.Title, process.ErrorMessage, process.StatusMessage);
            _statusKey = key;
        }

        _statusFrame.AsSpan().CopyTo(destination);
    }

    /// <summary>
    /// Card-independent layer backed by the newest frame of the Python process. The user still has
    /// to enable the source in the layer dialog; this provider only reports readiness.
    /// </summary>
    private sealed class PythonLayer(PythonPluginAdapter owner, string name, int zOrder) : ILcdGlobalLayer
    {
        public string LayerName { get; } = name;

        public int LayerZOrder { get; } = zOrder;

        public bool IsLayerVisible => owner._layerVisible;

        public void RenderLayer(ILcdCanvas canvas, LcdRenderContext context)
        {
            lock (owner._contextGate)
                owner._lastContext = context;

            var pixels = new byte[PythonFrameProtocol.FrameByteCount];
            owner.PrepareFrame(pixels);

            // The host always supplies WpfLcdCanvas; other canvas implementations get a short hint
            // because ILcdCanvas deliberately has no raw pixel method (public API stays unchanged).
            if (canvas is WpfLcdCanvas wpf)
                wpf.DrawBgra(pixels);
            else
                canvas.Text(owner.Title, 4, 4, 10, "#FFFFFF");
        }
    }
}
