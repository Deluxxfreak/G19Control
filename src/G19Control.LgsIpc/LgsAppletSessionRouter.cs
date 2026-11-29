using G19Control.Localization;
namespace G19Control.LgsIpc;

/// <summary>
/// Keeps one IPC session per LGS applet registration. The key is derived from appFriendlyName,
/// because one process can register several applets with different identities (LCDClock.exe
/// contains both the performance monitor and the clock). Sessions are created on first contact
/// and removed when their process is gone; this class owns no device, driver or file.
/// </summary>
public sealed class LgsAppletSessionRouter
{
    private readonly object _gate = new();
    private readonly Func<int, uint, LgLcdApiSession> _factory;
    private readonly Dictionary<(int ProcessId, uint Key), LgLcdApiSession> _sessions = [];

    public LgsAppletSessionRouter(Func<int, uint, LgLcdApiSession> factory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
    }

    /// <summary>Returns the session of this client registration, creating it on first contact.</summary>
    public LgLcdApiSession For(int processId, uint key)
    {
        lock (_gate)
        {
            var route = (processId, key);
            if (_sessions.TryGetValue(route, out var existing))
                return existing;

            var created = _factory(processId, key)
                ?? throw new InvalidOperationException(
                    Translator.TFormat($"Keine Applet-Session für PID {processId}, Schlüssel {key} erstellt."));
            _sessions.Add(route, created);
            return created;
        }
    }

    /// <summary>Discards all sessions of a finished applet process. Returns false if none existed.</summary>
    public bool Remove(int processId)
    {
        lock (_gate)
        {
            var keys = _sessions.Keys
                .Where(route => route.ProcessId == processId)
                .ToArray();
            foreach (var key in keys)
                _sessions.Remove(key);
            return keys.Length > 0;
        }
    }

    /// <summary>Process ids with a live session, for the host's applet list.</summary>
    public IReadOnlyCollection<int> ProcessIds
    {
        get
        {
            lock (_gate)
            {
                return _sessions.Keys.Select(route => route.ProcessId).Distinct().ToArray();
            }
        }
    }

    /// <summary>Combined diagnostics of all sessions, newest last.</summary>
    public string Diagnostics
    {
        get
        {
            lock (_gate)
            {
                return string.Join("\n", _sessions.Values.Select(session => session.Diagnostics));
            }
        }
    }
}
