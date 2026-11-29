using G19Control.Localization;
namespace G19Control.Core.StateEngine;

public enum PendingOperationStatus
{
    Pending,
    Completed,
    Cancelled,
}

public sealed record PendingOperationInfo(
    string Id,
    string Name,
    string Owner,
    string RuleId,
    DateTimeOffset Started,
    PendingOperationStatus Status);

/// <summary>
/// Engine-owned state, execution log and pending replies. None of it is tied to a layer or a view,
/// so hiding a layer never discards an outstanding workflow.
/// </summary>
public sealed class EngineRuntimeState
{
    private const int MaxLogEntries = 500;

    private sealed class PendingOperation(
        string id, string name, string owner, string ruleId)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string Owner { get; } = owner;
        public string RuleId { get; } = ruleId;
        public DateTimeOffset Started { get; } = DateTimeOffset.UtcNow;
        public PendingOperationStatus Status { get; set; } = PendingOperationStatus.Pending;

        public TaskCompletionSource<EngineActionResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, string> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<EngineLogEntry> _log = [];
    private readonly Dictionary<string, PendingOperation> _pending = new(StringComparer.Ordinal);

    /// <summary>Raised for every state change, including changes made by transitions.</summary>
    public event Action<string, string>? StateChanged;

    public void LoadStates(IReadOnlyDictionary<string, string>? states)
    {
        lock (_gate)
        {
            _states.Clear();
            if (states is null)
                return;
            foreach (var (name, value) in states)
                _states[name] = value;
        }
    }

    public IReadOnlyDictionary<string, string> SnapshotStates()
    {
        lock (_gate)
            return _states.ToDictionary(pair => pair.Key, pair => pair.Value,
                StringComparer.OrdinalIgnoreCase);
    }

    public string Get(string name)
    {
        lock (_gate)
            return _states.TryGetValue(name, out var value) ? value : "";
    }

    public bool TryGet(string name, out string value)
    {
        lock (_gate)
            return _states.TryGetValue(name, out value!);
    }

    public void Set(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;

        lock (_gate)
            _states[name] = value;

        StateChanged?.Invoke(name, value);
    }

    public IReadOnlyList<EngineLogEntry> Log(int limit = 200)
    {
        lock (_gate)
            return limit <= 0 ? [.. _log] : _log.TakeLast(limit).ToArray();
    }

    public void AppendLog(EngineLogLevel level, string ruleId, string message, string? correlationId)
    {
        lock (_gate)
        {
            _log.Add(new EngineLogEntry(
                DateTimeOffset.Now, level, ruleId, message, correlationId));
            if (_log.Count > MaxLogEntries)
                _log.RemoveRange(0, _log.Count - MaxLogEntries);
        }
    }

    public void ClearLog()
    {
        lock (_gate)
            _log.Clear();
    }

    public string BeginOperation(string name, string owner, string ruleId)
    {
        var id = Guid.NewGuid().ToString("N");
        lock (_gate)
            _pending[id] = new PendingOperation(id, name, owner, ruleId);
        return id;
    }

    public bool CompleteOperation(string operationId, EngineActionResult result)
    {
        PendingOperation? operation;
        lock (_gate)
        {
            if (!_pending.TryGetValue(operationId, out operation)
                || operation.Status != PendingOperationStatus.Pending)
                return false;
            operation.Status = PendingOperationStatus.Completed;
        }

        operation.Completion.TrySetResult(result);
        return true;
    }

    public bool CancelOperation(string operationId)
    {
        PendingOperation? operation;
        lock (_gate)
        {
            if (!_pending.TryGetValue(operationId, out operation)
                || operation.Status != PendingOperationStatus.Pending)
                return false;
            operation.Status = PendingOperationStatus.Cancelled;
        }

        operation.Completion.TrySetCanceled();
        return true;
    }

    public IReadOnlyList<PendingOperationInfo> PendingSnapshot()
    {
        lock (_gate)
            return _pending.Values
                .OrderBy(operation => operation.Started)
                .ThenBy(operation => operation.Id, StringComparer.Ordinal)
                .Select(operation => new PendingOperationInfo(
                    operation.Id, operation.Name, operation.Owner, operation.RuleId,
                    operation.Started, operation.Status))
                .ToArray();
    }

    public async Task<EngineActionResult> WaitForOperationAsync(
        string operationId, int timeoutMs, CancellationToken cancellationToken)
    {
        PendingOperation operation;
        lock (_gate)
        {
            if (!_pending.TryGetValue(operationId, out operation!))
                return EngineActionResult.Failed(Translator.TFormat($"ausstehender Vorgang \"{operationId}\" unbekannt"));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeoutMs > 0)
            timeout.CancelAfter(timeoutMs);

        try
        {
            return await operation.Completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return EngineActionResult.Failed(Translator.T("abgebrochen"));
        }
        catch (OperationCanceledException)
        {
            CancelOperation(operationId);
            return EngineActionResult.Failed(Translator.T("Zeitüberschreitung bei asynchroner Antwort"));
        }
        finally
        {
            lock (_gate)
                _pending.Remove(operationId);
        }
    }

    /// <summary>Cancels and removes all pending operations on shutdown.</summary>
    public void CancelAll()
    {
        PendingOperation[] operations;
        lock (_gate)
        {
            operations = [.. _pending.Values];
            _pending.Clear();
        }

        foreach (var operation in operations)
        {
            operation.Status = PendingOperationStatus.Cancelled;
            operation.Completion.TrySetCanceled();
        }
    }
}
