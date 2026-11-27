using System.Text.Json;
using G19Control.Core.Events;

namespace G19Control.Core.Plugins.Python;

/// <summary>Host identity handed to the child once its interpreter is running.</summary>
/// <param name="PluginId">Stable ID of this Python page.</param>
/// <param name="ApiVersion">Plugin API version of the host.</param>
/// <param name="PageTitle">Title of this page.</param>
public sealed record PythonHostInfo(string PluginId, string ApiVersion, string PageTitle);

/// <summary>Result of one storage operation requested by a Python child process.</summary>
/// <param name="Ok">Whether the operation succeeded.</param>
/// <param name="Value">Raw JSON for reads and key listings, otherwise <see langword="null"/>.</param>
/// <param name="Error">Diagnostic text when <paramref name="Ok"/> is false.</param>
public sealed record PythonStorageReply(bool Ok, string? Value, string? Error);

/// <summary>Host callback that executes one storage operation for a Python plugin.</summary>
public delegate PythonStorageReply PythonStorageHandler(string operation, string key, string? value);

/// <summary>Host callback that writes one raw PCM block from a Python plugin.</summary>
public delegate void PythonPcmWriteHandler(int streamId, ReadOnlySpan<byte> pcm16Le);

/// <summary>A parsed child-to-host storage request.</summary>
public sealed record PythonStorageRequest(long Id, string Operation, string Key, string? Value);

/// <summary>
/// A parsed child-to-host PCM stream request. <see cref="Open"/> selects <c>audio_open</c> with
/// format fields, otherwise <c>audio_close</c> with <see cref="Stream"/>.
/// </summary>
public sealed record PythonAudioRequest(
    long Id, bool Open, int SampleRate, int Channels, int LatencyMs, int Stream);

/// <summary>One queued ILcdCanvas call requested by a Python page.</summary>
/// <param name="Op">Canonical snake_case operation name.</param>
/// <param name="Args">Cloned JSON arguments of the request.</param>
public sealed record PythonCanvasCommand(string Op, JsonElement Args);

/// <summary>A host-decoded video drawn over the newest frame published by a Python page.</summary>
public sealed record PythonVideoClip(
    int Id, string Path, double X, double Y, double Width, double Height, bool Loop)
{
    /// <summary>
    /// True when a new request can reuse the existing decoder: only geometry changed. A different
    /// file or loop mode needs a fresh handle, because the host keeps its own decoder per source.
    /// </summary>
    public bool SameSource(PythonVideoClip other) =>
        Loop == other.Loop && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A parsed child-to-host video request. <see cref="Add"/> selects <c>video</c> with
/// <see cref="Clip"/>; otherwise <c>video_stop</c> removes one clip, or all clips when
/// <see cref="Id"/> is zero.
/// </summary>
public sealed record PythonVideoRequest(bool Add, int Id, PythonVideoClip? Clip);

/// <summary>One rendered row of the host's onboard memory test.</summary>
public sealed record PythonOnboardTestRow(
    string Name, string Phase, bool Passed, bool Failed,
    string Expected, string Actual, string Detail);

/// <summary>Read-only onboard test state exposed through the Python render context.</summary>
public sealed record PythonOnboardTest(
    bool Available, bool Running, bool Finished, bool Passed,
    int Page, int Sector, string Phase, int CurrentIndex, int Total,
    string Error, long Heartbeat, IReadOnlyList<PythonOnboardTestRow> Rows);

/// <summary>Transport-neutral equivalent of <c>LcdRenderContext</c> for Python scripts.</summary>
public sealed record PythonRenderContext(
    string Now, string ProfileText, string ProfileName, bool LcdConnected, string LastKey,
    double CpuPercent, double RamPercent, ulong TotalMemory, ulong AvailableMemory,
    double UptimeMs, int PageIndex, int PageCount,
    PythonInputState? Input, PythonOnboardTest? OnboardTest);

/// <summary>Serializes host-to-child JSON frames and parses child-to-host requests.</summary>
public static class PythonHostMessages
{
    /// <summary>Protocol version of the host message frame; increment on incompatible changes.</summary>
    public const int Version = 2;

    private static readonly JsonSerializerOptions ContextOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static byte[] Initialize(string pluginId, string apiVersion, string pageTitle)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteHeader(writer, "initialize");
            writer.WriteString("pluginId", pluginId);
            writer.WriteString("apiVersion", apiVersion);
            writer.WriteString("pageTitle", pageTitle);
            WriteFooter(writer);
        }

        return stream.ToArray();
    }

    public static byte[] Event(LcdHostEvent evt)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteHeader(writer, "event");
            writer.WriteString("source", evt.Source);
            writer.WriteString("name", evt.Name);
            writer.WriteString("timestamp", evt.Timestamp.ToString("O"));
            if (evt.Payload is not null)
                writer.WriteString("payload", evt.Payload);
            WriteFooter(writer);
        }

        return stream.ToArray();
    }

    public static byte[] HostShutdown()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteHeader(writer, "shutdown");
            WriteFooter(writer);
        }

        return stream.ToArray();
    }

    public static byte[] Response(long id, PythonStorageReply reply)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteHeader(writer, "response");
            writer.WriteNumber("id", id);
            writer.WriteBoolean("ok", reply.Ok);
            if (reply.Value is not null)
                writer.WriteString("value", reply.Value);
            if (reply.Error is not null)
                writer.WriteString("error", reply.Error);
            WriteFooter(writer);
        }

        return stream.ToArray();
    }

    /// <summary>Parses a <c>storage</c> request; other kinds are ignored by the caller.</summary>
    public static bool TryStorageRequest(JsonElement root, out PythonStorageRequest request)
    {
        request = null!;
        if (!string.Equals(Property(root, "kind"), "storage", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!root.TryGetProperty("id", out var idNode) || !idNode.TryGetInt64(out var id))
            return false;

        var operation = Property(root, "op") ?? "";
        if (operation is not ("read" or "write" or "delete" or "keys"))
            return false;

        var key = Property(root, "key") ?? "";
        if (operation != "keys" && key.Length == 0)
            return false;

        request = new PythonStorageRequest(id, operation, key, Property(root, "value"));
        return true;
    }

    /// <summary>Parses an <c>audio_open</c> or <c>audio_close</c> request.</summary>
    public static bool TryAudioRequest(JsonElement root, out PythonAudioRequest request)
    {
        request = null!;
        var kind = Property(root, "kind");
        var open = string.Equals(kind, "audio_open", StringComparison.OrdinalIgnoreCase);
        if (!open && !string.Equals(kind, "audio_close", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!root.TryGetProperty("id", out var idNode) || !idNode.TryGetInt64(out var id))
            return false;

        if (open)
        {
            if (!Number(root, "sampleRate", out var rate) || !Number(root, "channels", out var channels))
                return false;
            if (!Number(root, "latencyMs", out var latency))
                latency = 80;
            request = new PythonAudioRequest(id, true, rate, channels, latency, 0);
            return true;
        }

        if (!Number(root, "stream", out var stream))
            return false;

        request = new PythonAudioRequest(id, false, 0, 0, 0, stream);
        return true;
    }

    /// <summary>Parses a <c>video</c> or <c>video_stop</c> request.</summary>
    public static bool TryVideoRequest(JsonElement root, out PythonVideoRequest request)
    {
        request = null!;
        var kind = Property(root, "kind");
        var id = root.TryGetProperty("id", out var idNode) && idNode.TryGetInt32(out var parsed)
            ? parsed
            : 0;

        if (string.Equals(kind, "video_stop", StringComparison.OrdinalIgnoreCase))
        {
            request = new PythonVideoRequest(false, id, null);
            return true;
        }

        if (!string.Equals(kind, "video", StringComparison.OrdinalIgnoreCase) || id <= 0)
            return false;

        var path = Property(root, "path");
        if (string.IsNullOrWhiteSpace(path))
            return false;
        if (!DoubleNumber(root, "x", out var x) || !DoubleNumber(root, "y", out var y)
            || !DoubleNumber(root, "width", out var width) || !DoubleNumber(root, "height", out var height))
            return false;

        var loop = !root.TryGetProperty("loop", out var loopNode)
                   || loopNode.ValueKind != JsonValueKind.False;
        request = new PythonVideoRequest(true, id, new PythonVideoClip(id, path, x, y, width, height, loop));
        return true;
    }

    /// <summary>Parses one queued ILcdCanvas call. Arguments are cloned for the render thread.</summary>
    public static bool TryCanvasRequest(JsonElement root, out PythonCanvasCommand command)
    {
        command = null!;
        if (!string.Equals(Property(root, "kind"), "canvas", StringComparison.OrdinalIgnoreCase))
            return false;

        var op = Property(root, "op");
        if (string.IsNullOrWhiteSpace(op))
            return false;

        command = new PythonCanvasCommand(op, root.Clone());
        return true;
    }

    /// <summary>Parses a request/response pair that only needs a request id.</summary>
    public static bool TryInfoRequest(JsonElement root, string kind, out long id)
    {
        id = 0;
        return string.Equals(Property(root, "kind"), kind, StringComparison.OrdinalIgnoreCase)
               && root.TryGetProperty("id", out var node)
               && node.TryGetInt64(out id);
    }

    /// <summary>Serializes the render context exposed to Python.</summary>
    public static string ContextJson(PythonRenderContext context) =>
        JsonSerializer.Serialize(context, ContextOptions);

    private static bool Number(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var node) && node.TryGetInt32(out value);
    }

    private static bool DoubleNumber(JsonElement root, string name, out double value)
    {
        value = 0;
        return root.TryGetProperty(name, out var node)
               && node.ValueKind == JsonValueKind.Number
               && node.TryGetDouble(out value);
    }

    private static void WriteHeader(Utf8JsonWriter writer, string kind)
    {
        writer.WriteStartObject();
        writer.WriteNumber("protocol", Version);
        writer.WriteString("kind", kind);
    }

    private static void WriteFooter(Utf8JsonWriter writer) => writer.WriteEndObject();

    private static string? Property(JsonElement root, string name) =>
        root.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String
            ? node.GetString()
            : null;
}
