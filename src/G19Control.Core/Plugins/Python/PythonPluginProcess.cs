using G19Control.Localization;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using G19Control.Core.Events;
using G19Control.Core.Video;

namespace G19Control.Core.Plugins.Python;

/// <summary>
/// Owns one Python child process and the newest BGRA frame it published. The process is started
/// lazily, read on background threads and never runs inside the host process.
/// </summary>
public sealed class PythonPluginProcess : IDisposable
{
    private readonly PythonPluginManifest _manifest;
    private readonly PythonHostInfo _hostInfo;
    private readonly PythonStorageHandler? _storage;
    private readonly Action<string, string?>? _publishEvent;
    private readonly Action<bool>? _layerVisibility;
    private readonly Func<int, int, int, int>? _openPcmStream;
    private readonly Action<int>? _closePcmStream;
    private readonly PythonPcmWriteHandler? _writePcm;
    private readonly Action<PythonVideoRequest>? _video;
    private readonly Action<PythonCanvasCommand>? _canvas;
    private readonly Action? _invalidate;
    private readonly Func<PythonRenderContext>? _renderContext;
    private readonly Func<int, string>? _pcmInfo;
    private readonly object _gate = new();
    private readonly object _audioGate = new();
    private readonly object _stdinGate = new();
    private readonly List<HostAudioOutput> _playbacks = [];
    private readonly Dictionary<int, HostAudioOutput> _audioById = [];
    private Process? _process;
    private byte[]? _frame;
    private ulong _generation;
    private string? _error;
    private string? _status;
    private bool _started;
    private bool _disposed;

    public PythonPluginProcess(
        PythonPluginManifest manifest,
        PythonHostInfo hostInfo,
        PythonStorageHandler? storage = null,
        Action<string, string?>? publishEvent = null,
        Action<bool>? layerVisibility = null,
        Func<int, int, int, int>? openPcmStream = null,
        Action<int>? closePcmStream = null,
        PythonPcmWriteHandler? writePcm = null,
        Action<PythonVideoRequest>? video = null,
        Action<PythonCanvasCommand>? canvas = null,
        Action? invalidate = null,
        Func<PythonRenderContext>? renderContext = null,
        Func<int, string>? pcmInfo = null)
    {
        _manifest = manifest;
        _hostInfo = hostInfo;
        _storage = storage;
        _publishEvent = publishEvent;
        _layerVisibility = layerVisibility;
        _openPcmStream = openPcmStream;
        _closePcmStream = closePcmStream;
        _writePcm = writePcm;
        _video = video;
        _canvas = canvas;
        _invalidate = invalidate;
        _renderContext = renderContext;
        _pcmInfo = pcmInfo;
    }

    public ulong FrameGeneration
    {
        get { lock (_gate) return _generation; }
    }

    public string? ErrorMessage
    {
        get { lock (_gate) return _error; }
    }

    public string? StatusMessage
    {
        get { lock (_gate) return _status; }
    }

    public bool IsRunning
    {
        get
        {
            var process = _process;
            if (process is null)
                return false;

            try
            {
                return !process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    private bool IsDisposed
    {
        get { lock (_gate) return _disposed; }
    }

    /// <summary>Starts the interpreter once; later calls are no-ops.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _started)
                return;

            _started = true;
        }

        try
        {
            var (fileName, prefix) = ResolvePython(_manifest);
            var start = new ProcessStartInfo
            {
                FileName = fileName,
                WorkingDirectory = Path.GetDirectoryName(_manifest.ScriptPath) ?? Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            foreach (var argument in prefix)
                start.ArgumentList.Add(argument);
            start.ArgumentList.Add(_manifest.ScriptPath);
            foreach (var argument in _manifest.Arguments)
                start.ArgumentList.Add(argument);

            start.Environment["PYTHONUNBUFFERED"] = "1";
            var pythonPath = Environment.GetEnvironmentVariable("PYTHONPATH");
            start.Environment["PYTHONPATH"] = string.IsNullOrWhiteSpace(pythonPath)
                ? PythonPluginInfrastructure.HelperFolder
                : PythonPluginInfrastructure.HelperFolder + Path.PathSeparator + pythonPath;

            var process = Process.Start(start)
                ?? throw new InvalidOperationException(Translator.T("Python-Prozess konnte nicht gestartet werden."));
            lock (_gate)
                _process = process;

            _ = Task.Run(() => ReadStdout(process));
            _ = Task.Run(() => ReadStderr(process));
            SendHostJson(process, PythonHostMessages.Initialize(
                _hostInfo.PluginId, _hostInfo.ApiVersion, _hostInfo.PageTitle));
            SetStatus(Translator.T("Python gestartet"));
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    /// <summary>Copies the newest published frame into a 320×240 BGRA32 destination.</summary>
    public bool TryCopyFrame(Span<byte> destination)
    {
        lock (_gate)
        {
            if (_frame is null || destination.Length < PythonFrameProtocol.FrameByteCount)
                return false;

            _frame.AsSpan().CopyTo(destination);
            return true;
        }
    }

    /// <summary>Sends one input snapshot to the child. Silently drops it when no process is alive.</summary>
    public void SendInput(PythonInputState state)
    {
        var process = _process;
        if (process is null || IsDisposed)
            return;

        try
        {
            Send(process, PythonFrameProtocol.Input, PythonInputSerializer.Serialize(state));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            SetError(Translator.T("Input an Python: ") + ex.Message);
        }
    }

    /// <summary>Forwards one normalized host event to the child, if it is already running.</summary>
    public void SendEvent(LcdHostEvent evt)
    {
        var process = _process;
        if (process is null || IsDisposed)
            return;

        try
        {
            SendHostJson(process, PythonHostMessages.Event(evt));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            SetError(Translator.T("Host-Ereignis an Python: ") + ex.Message);
        }
    }

    private void SendHostJson(Process process, byte[] payload) =>
        Send(process, PythonFrameProtocol.Host, payload);

    private void Send(Process process, byte type, byte[] payload)
    {
        lock (_stdinGate)
        {
            var message = PythonFrameProtocol.Build(type, payload);
            process.StandardInput.BaseStream.Write(message);
            process.StandardInput.BaseStream.Flush();
        }
    }

    public void Dispose()
    {
        Process? process;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            process = _process;
        }

        StopAudio();

        if (process is null)
            return;

        try
        {
            if (!process.HasExited)
            {
                SendHostJson(process, PythonHostMessages.HostShutdown());
                Send(process, PythonFrameProtocol.Shutdown, []);
                process.StandardInput.Close();
                if (!process.WaitForExit(250))
                    process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // A broken child must never block page reload or application shutdown.
        }
        finally
        {
            try
            {
                process.Dispose();
            }
            catch
            {
                // Same best-effort rule as above.
            }
        }
    }

    private void ReadStdout(Process process)
    {
        try
        {
            var stream = process.StandardOutput.BaseStream;
            while (PythonFrameProtocol.TryRead(stream, out var type, out var payload))
            {
                switch (type)
                {
                    case PythonFrameProtocol.Frame:
                        if (payload.Length != PythonFrameProtocol.FrameByteCount)
                        {
                            SetError(Translator.TFormat($"Ungültiger Python-Frame: {payload.Length} Bytes"));
                            break;
                        }

                        lock (_gate)
                        {
                            _frame = payload;
                            _generation++;
                        }

                        break;

                    case PythonFrameProtocol.Json:
                        HandleJson(payload);
                        break;

                    case PythonFrameProtocol.Audio:
                        ReadPcmAudio(payload);
                        break;
                }
            }

            if (!IsDisposed)
                SetError(Translator.T("Python-Prozess hat den Frame-Strom beendet."));
        }
        catch (Exception ex) when (!IsDisposed)
        {
            SetError(ex.Message);
        }
    }

    private void ReadStderr(Process process)
    {
        try
        {
            string? line;
            while ((line = process.StandardError.ReadLine()) is not null)
            {
                if (line.Length > 0)
                    SetError("python: " + Trim(line));
            }
        }
        catch (Exception ex) when (!IsDisposed)
        {
            SetError(ex.Message);
        }
    }

    private void HandleJson(byte[] payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            var kind = root.TryGetProperty("kind", out var kindNode) ? kindNode.GetString() : null;
            var message = root.TryGetProperty("message", out var messageNode)
                ? messageNode.GetString()
                : null;

            if (string.Equals(kind, "error", StringComparison.OrdinalIgnoreCase))
                SetError(message ?? Translator.T("Python-Fehler"));
            else if (string.Equals(kind, "status", StringComparison.OrdinalIgnoreCase))
                SetStatus(message ?? "");
            else if (string.Equals(kind, "play_audio", StringComparison.OrdinalIgnoreCase))
                PlayAudio(root);
            else if (string.Equals(kind, "stop_audio", StringComparison.OrdinalIgnoreCase))
                StopAudio(RequestedAudioId(root));
            else if (string.Equals(kind, "pause_audio", StringComparison.OrdinalIgnoreCase))
                AudioControl(root, static (output, _) => output.Pause());
            else if (string.Equals(kind, "resume_audio", StringComparison.OrdinalIgnoreCase))
                AudioControl(root, static (output, _) => output.Resume());
            else if (string.Equals(kind, "audio_volume", StringComparison.OrdinalIgnoreCase))
                AudioControl(root, static (output, volume) => output.SetVolume(volume));
            else if (string.Equals(kind, "publish_event", StringComparison.OrdinalIgnoreCase))
                PublishEvent(root);
            else if (string.Equals(kind, "layer_visible", StringComparison.OrdinalIgnoreCase))
                SetLayerVisibility(root);
            else if (PythonHostMessages.TryCanvasRequest(root, out var canvasCommand))
                ApplyCanvas(canvasCommand);
            else if (string.Equals(kind, "invalidate_render", StringComparison.OrdinalIgnoreCase))
                _invalidate?.Invoke();
            else if (PythonHostMessages.TryInfoRequest(root, "context", out var contextId))
                AnswerInfo(contextId, () => PythonHostMessages.ContextJson(
                    _renderContext?.Invoke() ?? EmptyContext()));
            else if (PythonHostMessages.TryInfoRequest(root, "pcm_info", out var pcmId))
                AnswerInfo(pcmId, () =>
                    _pcmInfo?.Invoke(OptionalInt(root, "stream")) ?? "{}");
            else if (PythonHostMessages.TryInfoRequest(root, "audio_playing", out var playingId))
                AnswerInfo(playingId, () => IsAudioPlaying(OptionalInt(root, "audio")) ? "true" : "false");
            else if (PythonHostMessages.TryVideoRequest(root, out var videoRequest))
                ApplyVideo(videoRequest);
            else if (PythonHostMessages.TryAudioRequest(root, out var audioRequest))
                AnswerAudio(audioRequest);
            else if (PythonHostMessages.TryStorageRequest(root, out var request))
                AnswerStorage(request);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            SetError(ex.Message);
        }
    }

    private int? RequestedAudioId(JsonElement root) =>
        root.TryGetProperty("id", out var node) && node.TryGetInt32(out var id) ? id : null;

    private void AudioControl(JsonElement root, Action<HostAudioOutput, int> action)
    {
        var id = RequestedAudioId(root);
        if (id is null)
        {
            SetError(Translator.T("Audio-Steuerung: id fehlt."));
            return;
        }

        var volume = root.TryGetProperty("volume", out var volumeNode)
            && volumeNode.TryGetInt32(out var value) ? value : 70;
        lock (_audioGate)
        {
            if (!_audioById.TryGetValue(id.Value, out var output))
            {
                SetError(Translator.TFormat($"Audio-Steuerung: unbekannte id {id.Value}."));
                return;
            }

            try
            {
                action(output, volume);
            }
            catch (Exception ex)
            {
                SetError("Audio-Steuerung: " + ex.Message);
            }
        }
    }

    private void PublishEvent(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameNode) ? nameNode.GetString() : null;
        if (string.IsNullOrWhiteSpace(name))
        {
            SetError(Translator.T("publish_event: Name fehlt."));
            return;
        }

        var payload = root.TryGetProperty("payload", out var payloadNode)
            && payloadNode.ValueKind == JsonValueKind.String ? payloadNode.GetString() : null;
        _publishEvent?.Invoke(name, payload);
    }

    private void SetLayerVisibility(JsonElement root)
    {
        if (root.TryGetProperty("value", out var valueNode)
            && valueNode.ValueKind is JsonValueKind.True or JsonValueKind.False)
            _layerVisibility?.Invoke(valueNode.GetBoolean());
    }

    private void ApplyCanvas(PythonCanvasCommand command)
    {
        if (_canvas is null)
            return;

        try
        {
            _canvas(command);
        }
        catch (Exception ex) when (!IsDisposed)
        {
            SetError("Canvas: " + ex.Message);
        }
    }

    private static int OptionalInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var node) && node.TryGetInt32(out var value) ? value : 0;

    private bool IsAudioPlaying(int audioId)
    {
        lock (_audioGate)
            return _audioById.TryGetValue(audioId, out var output) && output.IsRunning;
    }

    private static PythonRenderContext EmptyContext() => new(
        DateTimeOffset.UtcNow.ToString("O"), "", "", false, "", 0, 0, 0, 0, 0, 0, 0, null, null);

    private void AnswerInfo(long requestId, Func<string> value)
    {
        var process = _process;
        if (process is null || IsDisposed)
            return;

        PythonStorageReply reply;
        try
        {
            reply = new PythonStorageReply(true, value(), null);
        }
        catch (Exception ex)
        {
            reply = new PythonStorageReply(false, null, ex.Message);
        }

        try
        {
            SendHostJson(process, PythonHostMessages.Response(requestId, reply));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            SetError(Translator.T("Info-Antwort an Python: ") + ex.Message);
        }
    }

    private void ApplyVideo(PythonVideoRequest request)
    {
        if (_video is null)
            return;

        try
        {
            if (request.Add && request.Clip is { } clip)
            {
                // Same asset rule as play_audio(): scripts may name a file next to themselves.
                var fullPath = ResolveAssetPath(clip.Path);
                _video(new PythonVideoRequest(true, request.Id, clip with { Path = fullPath }));
            }
            else
            {
                _video(request);
            }
        }
        catch (Exception ex) when (!IsDisposed)
        {
            SetError("Video: " + ex.Message);
        }
    }

    private string ResolveAssetPath(string path) => Path.IsPathRooted(path)
        ? path
        : Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(_manifest.ScriptPath) ?? Environment.CurrentDirectory, path));

    private void ReadPcmAudio(byte[] payload)
    {
        // One 4-byte little-endian stream id followed by raw interleaved 16-bit PCM bytes.
        if (_writePcm is null || payload.Length < 6)
            return;

        var streamId = BinaryPrimitives.ReadInt32LittleEndian(payload);
        var pcm = payload.AsSpan(4);
        if (pcm.Length % 2 != 0)
        {
            SetError("PCM-Audio: ungerade Byte-Anzahl verworfen.");
            return;
        }

        try
        {
            _writePcm(streamId, pcm);
        }
        catch (Exception ex)
        {
            SetError("PCM-Audio: " + ex.Message);
        }
    }

    private void AnswerAudio(PythonAudioRequest request)
    {
        var process = _process;
        if (process is null)
            return;

        PythonStorageReply reply;
        try
        {
            if (request.Open)
            {
                var id = _openPcmStream?.Invoke(
                    request.SampleRate, request.Channels, request.LatencyMs)
                    ?? throw new InvalidOperationException(Translator.T("PCM-Audio wird vom Host nicht angeboten."));
                reply = new PythonStorageReply(true, id.ToString(), null);
            }
            else
            {
                _closePcmStream?.Invoke(request.Stream);
                reply = new PythonStorageReply(true, null, null);
            }
        }
        catch (Exception ex)
        {
            reply = new PythonStorageReply(false, null, ex.Message);
        }

        try
        {
            SendHostJson(process, PythonHostMessages.Response(request.Id, reply));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            SetError(Translator.T("PCM-Antwort an Python: ") + ex.Message);
        }
    }

    private void AnswerStorage(PythonStorageRequest request)
    {
        var process = _process;
        if (process is null)
            return;

        PythonStorageReply reply;
        try
        {
            reply = _storage?.Invoke(request.Operation, request.Key, request.Value)
                ?? new PythonStorageReply(false, null, Translator.T("Kein Speicher für dieses Plugin."));
        }
        catch (Exception ex)
        {
            reply = new PythonStorageReply(false, null, ex.Message);
        }

        try
        {
            SendHostJson(process, PythonHostMessages.Response(request.Id, reply));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            SetError(Translator.T("Speicherantwort an Python: ") + ex.Message);
        }
    }

    private void PlayAudio(JsonElement root)
    {
        try
        {
            var path = root.GetProperty("path").GetString();
            if (string.IsNullOrWhiteSpace(path))
            {
                SetError(Translator.T("play_audio: Pfad fehlt."));
                return;
            }

            var fullPath = ResolveAssetPath(path);
            if (!File.Exists(fullPath))
            {
                SetError(Translator.TFormat($"Audio fehlt: {fullPath}"));
                return;
            }

            var volume = root.TryGetProperty("volume", out var volumeNode) && volumeNode.TryGetInt32(out var v)
                ? v
                : 70;
            var loop = root.TryGetProperty("loop", out var loopNode) && loopNode.ValueKind == JsonValueKind.True;

            var output = new HostAudioOutput(fullPath, volume, loop);
            if (!output.Start())
            {
                var error = output.LastError ?? Translator.T("Audioausgabe nicht verfügbar.");
                output.Dispose();
                SetError(error);
                return;
            }

            lock (_audioGate)
            {
                _playbacks.Add(output);
                if (RequestedAudioId(root) is { } id)
                    _audioById[id] = output;
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    private void StopAudio(int? id = null)
    {
        HostAudioOutput[] playbacks;
        lock (_audioGate)
        {
            if (id is { } wanted && _audioById.Remove(wanted, out var one))
            {
                playbacks = [one];
                _playbacks.Remove(one);
            }
            else if (id is not null)
            {
                playbacks = [];
            }
            else
            {
                playbacks = _playbacks.ToArray();
                _playbacks.Clear();
                _audioById.Clear();
            }
        }

        foreach (var playback in playbacks)
        {
            try
            {
                playback.Dispose();
            }
            catch
            {
                // A broken playback must not block the reader thread or process shutdown.
            }
        }
    }

    private void SetError(string message)
    {
        lock (_gate)
            _error = Trim(message);
    }

    private void SetStatus(string message)
    {
        lock (_gate)
            _status = Trim(message);
    }

    private static string Trim(string text)
    {
        text = text.Trim();
        return text.Length <= 240 ? text : text[..240] + "…";
    }

    private static (string FileName, string[] Prefix) ResolvePython(PythonPluginManifest manifest)
    {
        if (!string.IsNullOrWhiteSpace(manifest.PythonExecutable) && File.Exists(manifest.PythonExecutable))
            return (Path.GetFullPath(manifest.PythonExecutable), []);

        var configured = Environment.GetEnvironmentVariable("G19_PYTHON");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return (Path.GetFullPath(configured), []);

        if (FindOnPath("python.exe") is { } python)
            return (python, []);

        if (FindOnPath("py.exe") is { } launcher)
            return (launcher, ["-3"]);

        throw new InvalidOperationException(
            Translator.T("Python nicht gefunden. G19_PYTHON oder \"python\" im Manifest setzen."));
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        foreach (var folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(folder.Trim('"'), fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry is ignored; other entries still get checked.
            }
        }

        return null;
    }
}
