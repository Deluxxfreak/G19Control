using System.Text.Json;

namespace G19Control.Core.Plugins.Sandbox;

/// <summary>
/// Host-side IPC counters. A 4 MiB payload cap alone does not stop a plugin from sending thousands
/// of small messages or holding many requests open, so both rate and concurrency are bounded.
/// </summary>
public sealed class SandboxMessageLimits
{
    private readonly Queue<DateTimeOffset> _timestamps = new();
    private readonly HashSet<long> _requests = [];
    private readonly object _gate = new();

    public SandboxMessageLimits(
        int maxMessagesPerSecond,
        int maxParallelRequests,
        int maxJsonDepth,
        int maxPendingCallbacks)
    {
        MaxMessagesPerSecond = Math.Max(1, maxMessagesPerSecond);
        MaxParallelRequests = Math.Max(1, maxParallelRequests);
        MaxJsonDepth = Math.Clamp(maxJsonDepth, 1, 64);
        MaxPendingCallbacks = Math.Max(1, maxPendingCallbacks);
    }

    public int MaxMessagesPerSecond { get; }

    public int MaxParallelRequests { get; }

    public int MaxJsonDepth { get; }

    public int MaxPendingCallbacks { get; }

    public bool AllowMessage()
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            while (_timestamps.Count > 0 && now - _timestamps.Peek() > TimeSpan.FromSeconds(1))
                _timestamps.Dequeue();

            if (_timestamps.Count >= MaxMessagesPerSecond)
                return false;

            _timestamps.Enqueue(now);
            return true;
        }
    }

    public bool TryBeginRequest(long id)
    {
        lock (_gate)
            return _requests.Count < MaxParallelRequests && _requests.Add(id);
    }

    public void EndRequest(long id)
    {
        lock (_gate)
            _requests.Remove(id);
    }

    public bool TryParseJson(byte[] payload, out JsonDocument? document)
    {
        document = null;
        try
        {
            document = JsonDocument.Parse(payload, new JsonDocumentOptions
            {
                MaxDepth = MaxJsonDepth,
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            });
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
