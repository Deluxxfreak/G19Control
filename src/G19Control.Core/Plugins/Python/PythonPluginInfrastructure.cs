using System.Text;

namespace G19Control.Core.Plugins.Python;

/// <summary>Creates the generated Python helper module so scripts need no protocol code.</summary>
public static class PythonPluginInfrastructure
{
    private const string HelperName = "g19_lcd.py";

    public static string HelperFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control", "python");

    /// <summary>Returns the path of the generated helper, writing it only when it changed.</summary>
    public static string EnsureHelper()
    {
        Directory.CreateDirectory(HelperFolder);
        var path = Path.Combine(HelperFolder, HelperName);
        if (!File.Exists(path) || !string.Equals(File.ReadAllText(path), HelperSource, StringComparison.Ordinal))
            File.WriteAllText(path, HelperSource, new UTF8Encoding(false));

        return path;
    }

    /// <summary>Python module installed next to user scripts via PYTHONPATH.</summary>
    public const string HelperSource = """
        # Generated helper for G19Control Python plugins. Do not edit; the app rewrites this file.
        # Frames are BGRA32, 320x240, 4 bytes per pixel in B,G,R,A order.
        # This module mirrors the C# plugin host surface: ILcdCanvas drawing, frames, video,
        # input, host events, storage, global layers, lifecycle, host audio and render context.

        from __future__ import annotations

        import array
        import itertools
        import os
        import json
        import queue
        import struct
        import sys
        import threading

        WIDTH = 320
        HEIGHT = 240
        FRAME_BYTES = WIDTH * HEIGHT * 4

        # Stable SDK key names for is_down() and pressed_keys().
        G1 = "G1"
        G2 = "G2"
        G3 = "G3"
        G4 = "G4"
        G5 = "G5"
        G6 = "G6"
        G7 = "G7"
        G8 = "G8"
        G9 = "G9"
        G10 = "G10"
        G11 = "G11"
        G12 = "G12"
        M1 = "M1"
        M2 = "M2"
        M3 = "M3"
        LCD_UP = "LcdUp"
        LCD_DOWN = "LcdDown"
        LCD_LEFT = "LcdLeft"
        LCD_RIGHT = "LcdRight"
        LCD_OK = "LcdOk"
        LCD_MENU = "LcdMenu"
        LCD_BACK = "LcdBack"
        LCD_SETTINGS = "LcdSettings"

        _FRAME = b"F"
        _JSON = b"J"
        _INPUT = b"I"
        _HOST = b"H"
        _AUDIO = b"A"
        _SHUTDOWN = b"S"

        _stdout_lock = threading.Lock()
        _latest_input = None
        _host_info = None
        _callbacks = {"input": [], "event": [], "initialize": [], "shutdown": []}
        _callback_queue = queue.Queue()
        _pending = {}
        _request_ids = itertools.count(1)
        _audio_ids = itertools.count(1)
        _video_ids = itertools.count(1)
        _state_lock = threading.Lock()
        _reader_started = False
        _shutdown = threading.Event()


        def _send(kind: bytes, payload: bytes) -> None:
            message = kind + struct.pack("<I", len(payload)) + payload
            with _stdout_lock:
                sys.stdout.buffer.write(message)
                sys.stdout.buffer.flush()


        def _send_json(data: dict) -> None:
            _send(_JSON, json.dumps(data).encode("utf-8"))


        def _dispatch(kind: str, data: dict) -> None:
            for callback in list(_callbacks.get(kind, [])):
                try:
                    callback(data)
                except Exception as exc:
                    error(f"{kind}-Callback: {exc}")


        def _reader_loop() -> None:
            stream = sys.stdin.buffer
            while True:
                header = stream.read(5)
                if len(header) < 5:
                    break
                kind = header[:1]
                length = struct.unpack("<I", header[1:])[0]
                payload = stream.read(length)
                if len(payload) < length:
                    break

                if kind == _SHUTDOWN:
                    _dispatch("shutdown", {"kind": "shutdown"})
                    _shutdown.set()
                    break

                if kind == _INPUT:
                    try:
                        data = json.loads(payload.decode("utf-8"))
                    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
                        error(f"ungueltiger Input-Frame: {exc}")
                        continue
                    global _latest_input
                    _latest_input = data
                    _callback_queue.put(("input", data))
                    continue

                if kind != _HOST:
                    continue

                try:
                    data = json.loads(payload.decode("utf-8"))
                except (UnicodeDecodeError, json.JSONDecodeError) as exc:
                    error(f"ungueltiger Host-Frame: {exc}")
                    continue

                message_kind = data.get("kind")
                if message_kind == "response":
                    request_id = data.get("id")
                    with _state_lock:
                        pending = _pending.pop(request_id, None)
                    if pending is not None:
                        event, slot = pending
                        slot.update(
                            ok=bool(data.get("ok")),
                            value=data.get("value"),
                            error=data.get("error"),
                        )
                        event.set()
                elif message_kind == "initialize":
                    global _host_info
                    _host_info = data
                    _callback_queue.put(("initialize", data))
                elif message_kind == "event":
                    _callback_queue.put(("event", data))
                elif message_kind == "shutdown":
                    _callback_queue.put(("shutdown", data))
            _shutdown.set()


        def _callback_loop() -> None:
            while True:
                item = _callback_queue.get()
                if item is None:
                    return
                kind, data = item
                _dispatch(kind, data)


        def _ensure_reader() -> None:
            global _reader_started
            with _state_lock:
                if _reader_started:
                    return
                _reader_started = True
            threading.Thread(target=_reader_loop, name="g19-reader", daemon=True).start()
            threading.Thread(target=_callback_loop, name="g19-callbacks", daemon=True).start()


        def _request(timeout: float = 5.0, **fields) -> str | None:
            # Blocking request/response over the same JSON channel. Safe from callbacks because
            # responses are handled by the reader thread, not by the callback thread.
            _ensure_reader()
            request_id = next(_request_ids)
            event = threading.Event()
            slot = {}
            with _state_lock:
                _pending[request_id] = (event, slot)
            data = dict(fields)
            data["id"] = request_id
            _send_json(data)
            if not event.wait(timeout):
                with _state_lock:
                    _pending.pop(request_id, None)
                raise TimeoutError(f"{data.get('kind')}: " + ("no reply from host" if os.environ.get("G19CONTROL_LANGUAGE", "").startswith("en") else "keine Antwort vom Host"))
            if not slot.get("ok"):
                raise RuntimeError(slot.get("error") or f"{data.get('kind')}: " + ("failed" if os.environ.get("G19CONTROL_LANGUAGE", "").startswith("en") else "fehlgeschlagen"))
            return slot.get("value")


        def on_input(callback) -> None:
            # Receives {"events": [...], "pressedKeys": [...], "held": [...], ...} batches.
            # Register callbacks before calling wait_shutdown()/listen() so none are missed.
            _callbacks["input"].append(callback)


        def on_host_event(callback) -> None:
            # Receives {"source", "name", "timestamp", "payload"} from the host event bus.
            _callbacks["event"].append(callback)


        def on_initialize(callback) -> None:
            # Receives {"pluginId", "apiVersion", "pageTitle"} once the interpreter is running.
            _callbacks["initialize"].append(callback)
            if _host_info is not None:
                _callback_queue.put(("initialize", _host_info))


        def on_shutdown(callback) -> None:
            # Called when the host unloads the page. Keep it short; do not call storage here.
            _callbacks["shutdown"].append(callback)


        def host_info() -> dict | None:
            # Host identity for this plugin, or None before the initialize message.
            _ensure_reader()
            with _state_lock:
                return dict(_host_info) if _host_info else None


        def plugin_id() -> str:
            info = host_info()
            return info.get("pluginId", "") if info else ""


        def api_version() -> str:
            info = host_info()
            return info.get("apiVersion", "") if info else ""


        def current_input():
            # Latest input snapshot as a dict, or None before the first batch.
            _ensure_reader()
            with _state_lock:
                return _latest_input


        def is_down(key: str) -> bool:
            # True while the key is held; multiple keys can be held at the same time.
            snapshot = current_input()
            return snapshot is not None and key in snapshot.get("pressedKeys", [])


        def pressed_keys():
            # All currently held SDK key names.
            snapshot = current_input()
            return list(snapshot.get("pressedKeys", [])) if snapshot else []


        def input_events():
            # Edge/longpress notifications from the latest batch.
            snapshot = current_input()
            return list(snapshot.get("events", [])) if snapshot else []


        def wait_shutdown(timeout=None) -> bool:
            # Starts the reader and blocks until the host unloads the page. Event-driven scripts
            # register their callbacks first and then call this (or listen()).
            _ensure_reader()
            return _shutdown.wait(timeout)


        def listen() -> None:
            # Event-driven main loop: start reading host frames and wait for shutdown.
            wait_shutdown()


        def publish_event(name: str, payload: str | None = None) -> None:
            # Publish a plugin event through the host bus (ILcdEventHost.PublishEvent).
            data = {"kind": "publish_event", "name": name}
            if payload is not None:
                data["payload"] = payload
            _send_json(data)


        def storage_keys():
            # All keys stored for this plugin (IPluginStorage.Keys).
            raw = _request(kind="storage", op="keys", key="")
            return list(json.loads(raw)) if raw else []


        def storage_read(key: str, default=None):
            # Reads one JSON value, returning default when absent or unreadable.
            raw = _request(kind="storage", op="read", key=key)
            return default if raw is None else json.loads(raw)


        def storage_write(key: str, value) -> None:
            # Stores any JSON-serializable value under key.
            _request(kind="storage", op="write", key=key, value=json.dumps(value))


        def storage_delete(key: str) -> None:
            # Deletes one key; deleting a missing key is harmless.
            _request(kind="storage", op="delete", key=key)


        def storage_update(key: str, update):
            # Reads, transforms and writes a value. Cross-process, therefore not atomic.
            current = storage_read(key)
            result = update(current)
            storage_write(key, result)
            return result


        def set_layer_visible(value: bool) -> None:
            # Provider readiness for the optional global layer declared in the manifest.
            _send_json({"kind": "layer_visible", "value": bool(value)})


        def publish_bgra(frame) -> None:
            # Publish one 320x240 BGRA32 frame. Accepts bytes, bytearray or memoryview.
            data = bytes(frame)
            if len(data) != FRAME_BYTES:
                raise ValueError(f"BGRA frame must be {FRAME_BYTES} bytes, got {len(data)}")
            _send(_FRAME, data)


        def _canvas_op(op: str, **fields) -> None:
            # ILcdCanvas calls are queued here and replayed by the host on the render thread.
            data = {"kind": "canvas", "op": op}
            data.update(fields)
            _send_json(data)


        def clear(color: str = "#000000") -> None:
            # ILcdCanvas.Clear
            _canvas_op("clear", color=color)


        def fill_rect(x: float, y: float, width: float, height: float,
                      color: str = "#FFFFFF") -> None:
            # ILcdCanvas.FillRect
            _canvas_op("fill_rect", x=x, y=y, width=width, height=height, color=color)


        def stroke_rect(x: float, y: float, width: float, height: float,
                        thickness: float = 1, color: str = "#FFFFFF") -> None:
            # ILcdCanvas.StrokeRect
            _canvas_op("stroke_rect", x=x, y=y, width=width, height=height,
                       thickness=thickness, color=color)


        def line(x1: float, y1: float, x2: float, y2: float,
                 thickness: float = 1, color: str = "#FFFFFF") -> None:
            # ILcdCanvas.Line
            _canvas_op("line", x1=x1, y1=y1, x2=x2, y2=y2,
                       thickness=thickness, color=color)


        def text(value: str, x: float, y: float, size: float = 10,
                 color: str = "#FFFFFF", bold: bool = False) -> None:
            # ILcdCanvas.Text. "text" is also available because value is the first argument.
            _canvas_op("text", text=value, x=x, y=y, size=size, color=color, bold=bold)


        def text_right(value: str, right: float, y: float, size: float = 10,
                       color: str = "#FFFFFF", bold: bool = False) -> None:
            # ILcdCanvas.TextRight
            _canvas_op("text_right", text=value, right=right, y=y, size=size,
                       color=color, bold=bold)


        def bar(x: float, y: float, width: float, height: float,
                percent: float, color: str = "#FFFFFF") -> None:
            # ILcdCanvas.Bar
            _canvas_op("bar", x=x, y=y, width=width, height=height,
                       percent=percent, color=color)


        def gradient_bar(x: float, y: float, width: float, height: float,
                         percent: float, from_color: str = "#FFFFFF",
                         to_color: str = "#FFFFFF") -> None:
            # ILcdCanvas.GradientBar
            _canvas_op("gradient_bar", x=x, y=y, width=width, height=height,
                       percent=percent, fromHex=from_color, toHex=to_color)


        def gradient_rect(x: float, y: float, width: float, height: float,
                          from_color: str = "#FFFFFF",
                          to_color: str = "#FFFFFF") -> None:
            # ILcdCanvas.GradientRect
            _canvas_op("gradient_rect", x=x, y=y, width=width, height=height,
                       fromHex=from_color, toHex=to_color)


        def image(path: str, x: float, y: float, width: float, height: float) -> None:
            # ILcdCanvas.Image. Relative paths are resolved next to the plugin script.
            _canvas_op("image", path=path, x=x, y=y, width=width, height=height)


        # PascalCase aliases mirror the C# ILcdCanvas method names exactly.
        Clear = clear
        FillRect = fill_rect
        StrokeRect = stroke_rect
        Line = line
        Text = text
        TextRight = text_right
        Bar = bar
        Image = image
        GradientBar = gradient_bar
        GradientRect = gradient_rect
        Width = WIDTH
        Height = HEIGHT


        def context() -> dict:
            # Snapshot of LcdRenderContext for this page: now, profile, page, host metrics,
            # input and onboard-test state.
            raw = _request(kind="context")
            return json.loads(raw) if raw else {}


        render_context = context


        def invalidate_render() -> None:
            # ILcdPluginHost.InvalidateRender. Python pages usually publish frames continuously;
            # this asks the host for one extra render when an event needs immediate repainting.
            _send_json({"kind": "invalidate_render"})


        def video(path: str, x: float, y: float, width: float, height: float,
                  loop: bool = True) -> int:
            # Draw the newest decoded frame of a video file on top of the published BGRA frame.
            # Decoding runs on the host, like ILcdCanvas.Video for C# plugins. Returns an id for
            # stop_video(). Relative paths are resolved next to the plugin script.
            video_id = next(_video_ids)
            _send_json({
                "kind": "video",
                "id": video_id,
                "path": path,
                "x": x,
                "y": y,
                "width": width,
                "height": height,
                "loop": loop,
            })
            return video_id


        # Aliases: play_* for scripts that prefer that style, PascalCase to mirror ILcdCanvas.Video.
        play_video = video
        Video = video


        def stop_video(video_id: int | None = None) -> None:
            # Stop one video overlay, or every overlay of this plugin when no id is given.
            data = {"kind": "video_stop"}
            if video_id is not None:
                data["id"] = video_id
            _send_json(data)


        def status(message: str) -> None:
            # Show a short status line while no frame has been published yet.
            _send_json({"kind": "status", "message": message})


        def error(message: str) -> None:
            # Show an error line in the host page status.
            _send_json({"kind": "error", "message": message})


        def play_audio(path: str, volume: int = 70, loop: bool = False) -> int:
            # Play a media file's audio on the host and return a playback id for control.
            audio_id = next(_audio_ids)
            _send_json({
                "kind": "play_audio",
                "id": audio_id,
                "path": path,
                "volume": volume,
                "loop": loop,
            })
            return audio_id


        def pause_audio(audio_id: int) -> None:
            _send_json({"kind": "pause_audio", "id": audio_id})


        def resume_audio(audio_id: int) -> None:
            _send_json({"kind": "resume_audio", "id": audio_id})


        def set_audio_volume(audio_id: int, volume: int) -> None:
            _send_json({"kind": "audio_volume", "id": audio_id, "volume": volume})


        def stop_audio(audio_id: int | None = None) -> None:
            # Stop one playback, or every playback of this plugin when no id is given.
            data = {"kind": "stop_audio"}
            if audio_id is not None:
                data["id"] = audio_id
            _send_json(data)


        def open_audio_stream(sample_rate: int = 48000, channels: int = 2,
                              latency_ms: int = 80) -> int:
            # Live PCM sink on the host's default output device (ILcdPcmAudioHost).
            # Returns a stream id for write_audio_stream()/close_audio_stream().
            raw = _request(kind="audio_open", sampleRate=sample_rate,
                           channels=channels, latencyMs=latency_ms)
            return int(raw)


        def write_audio_stream(stream_id: int, samples) -> None:
            # Push one interleaved 16-bit PCM block without decoding files.
            # Accepts bytes/bytearray/memoryview (little-endian) or an iterable of ints,
            # e.g. array('h') filled by an emulator core audio callback.
            if isinstance(samples, (bytes, bytearray, memoryview)):
                data = bytes(samples)
            else:
                data = array.array("h", samples).tobytes()
            if len(data) < 2 or len(data) % 2:
                raise ValueError("PCM data must contain whole 16-bit samples")
            _send(_AUDIO, struct.pack("<I", stream_id) + data)


        def close_audio_stream(stream_id: int) -> None:
            # Stop one stream. The host stops every stream when the page unloads anyway.
            _request(kind="audio_close", stream=stream_id)


        def audio_playing(audio_id: int) -> bool:
            # ILcdAudioPlayback.IsPlaying for one file playback.
            raw = _request(kind="audio_playing", audio=audio_id)
            return bool(json.loads(raw)) if raw else False


        def pcm_info(stream_id: int) -> dict:
            # ILcdPcmAudioStream state: format, state, droppedSamples and lastError.
            raw = _request(kind="pcm_info", stream=stream_id)
            return json.loads(raw) if raw else {}


        audio_stream_info = pcm_info


        def blank(rgb=(0, 0, 0)) -> bytearray:
            # Return an opaque BGRA frame filled with one RGB colour.
            red, green, blue = rgb
            return bytearray(bytes((blue, green, red, 255)) * (WIDTH * HEIGHT))


        class LcdPlugin:
            # Small optional base class holding a reusable frame buffer.
            def __init__(self) -> None:
                self.frame = blank()

            def publish(self, frame=None) -> None:
                publish_bgra(self.frame if frame is None else frame)
        """;
}
