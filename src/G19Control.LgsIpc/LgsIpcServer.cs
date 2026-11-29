using G19Control.Localization;
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace G19Control.LgsIpc;

/// <summary>
/// Local transport between a real x86 LgLcdApi applet and the shim hosted in g19control.exe.
/// The pipe exists only while the host keeps a working display connection. No device, driver or
/// registry access happens here.
/// </summary>
public sealed class LgsIpcServer : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly object _logGate = new();
    private readonly object _routeGate = new();
    private Task? _acceptLoop;
    private readonly Dictionary<(int ProcessId, uint Key), LgLcdApiSession> _routed = [];
    private bool _disposed;

    public LgsIpcServer(LgLcdApiSession session, string? pipeName = null, string? logPath = null)
        : this((_, _) => session ?? throw new ArgumentNullException(nameof(session)), pipeName, logPath)
    {
        Session = session;
    }

    /// <summary>
    /// Routes each LGS applet registration to its own session. The key is the hash of
    /// appFriendlyName; one process can host several applets, e.g. LCDClock.exe performance + clock.
    /// </summary>
    public LgsIpcServer(Func<int, uint, LgLcdApiSession> sessionResolver, string? pipeName = null, string? logPath = null)
    {
        SessionResolver = sessionResolver ?? throw new ArgumentNullException(nameof(sessionResolver));
        PipeName = string.IsNullOrWhiteSpace(pipeName) ? LgsIpcProtocol.DefaultPipeName : pipeName;
        LogPath = logPath;
    }

    /// <summary>The single session of the simple constructor; null when a router is used.</summary>
    public LgLcdApiSession? Session { get; }

    public Func<int, uint, LgLcdApiSession> SessionResolver { get; }

    public string PipeName { get; }

    /// <summary>Optional log path; the native proof runner uses it to observe real applet calls.</summary>
    public string? LogPath { get; }

    /// <summary>
    /// Raised with the id of the process that opened a pipe. The legacy bridge uses one pipe per
    /// call, so closing a pipe is not an applet lifetime signal; the client process id is.
    /// </summary>
    public event Action<int>? ClientProcessObserved;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);

    public bool IsRunning => _acceptLoop is { IsCompleted: false };

    /// <summary>
    /// Arms one OnConfigure delivery for a specific registration. Returns false when that applet
    /// never registered the callback or its session is gone; the caller must report the failure.
    /// </summary>
    public bool RequestConfigure(int processId, uint key)
    {
        lock (_routeGate)
        {
            return _routed.TryGetValue((processId, key), out var session)
                && session.RequestConfigure();
        }
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_acceptLoop is not null)
            return;

        if (!string.IsNullOrWhiteSpace(LogPath))
        {
            var directory = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            lock (_logGate)
                File.AppendAllText(LogPath, Translator.TFormat($"{DateTimeOffset.Now:HH:mm:ss.fff}  IPC-Server gestartet ({PipeName})\n"));
        }

        _acceptLoop = Task.Run(() => AcceptLoopAsync(_stop.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(
                PipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.None,
                LgsIpcProtocol.MaxPayload,
                LgsIpcProtocol.MaxPayload);

            try
            {
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (IOException ex)
            {
                WriteLog(Translator.TFormat($"Pipe-Verbindung fehlgeschlagen: {ex.Message}"));
                await pipe.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            _ = Task.Run(() => ClientLoop(pipe), CancellationToken.None);
        }
    }

    private void ClientLoop(NamedPipeServerStream pipe)
    {
        var response = new byte[LgsIpcProtocol.ResponseHeaderSize + LgsIpcProtocol.MaxPayload];
        try
        {
            if (!TryGetClientProcessId(pipe, out var processId))
            {
                WriteLog(Translator.T("Client-PID nicht verfügbar · Verbindung ohne Applet-Session abgelehnt"));
                return;
            }

            while (pipe.IsConnected)
            {
                var header = new byte[LgsIpcProtocol.HeaderSize];
                pipe.ReadExactly(header, 0, header.Length);
                var rawCode = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
                var length = BitConverter.ToInt32(header, 8);
                if (length is < 0 or > LgsIpcProtocol.MaxPayload)
                    throw new InvalidDataException(Translator.TFormat($"Ungültige Payload-Länge {length}"));

                var request = new byte[LgsIpcProtocol.HeaderSize + length];
                header.CopyTo(request, 0);
                pipe.ReadExactly(request, LgsIpcProtocol.HeaderSize, length);

                var keyed = (rawCode & LgsIpcProtocol.KeyedFlag) != 0;
                var code = (LgsIpcCode)(rawCode & ~LgsIpcProtocol.KeyedFlag);
                var payload = request.AsSpan(LgsIpcProtocol.HeaderSize, length);
                uint key = 0;
                uint namedKey = 0;

                if (keyed)
                {
                    if (payload.Length < 4)
                        throw new InvalidDataException(Translator.T("Keyed Request ohne Sitzungsschlüssel"));
                    key = BinaryPrimitives.ReadUInt32LittleEndian(payload);
                }
                else if (code == LgsIpcCode.Connect && length > 0)
                {
                    // Connect carries appFriendlyName, so the session can be created under its real
                    // identity from the first call onward.
                    var name = Encoding.UTF8.GetString(payload).Trim().Trim('\0').Trim();
                    namedKey = name.Length > 0 ? LgsIpcProtocol.ComputeSessionKey(name) : 0;
                    key = namedKey;
                }

                if (keyed)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), (uint)code);
                    request = request[..LgsIpcProtocol.HeaderSize]
                        .Concat(request[(LgsIpcProtocol.HeaderSize + 4)..])
                        .ToArray();
                    length -= 4;
                    BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(8), length);
                }

                LgLcdApiSession session;

                // Routing uses its own gate. SessionResolver enters the host gate, and SDK calls
                // inside a session can re-enter the host while it holds the session gate. Keeping
                // the log gate out of that path prevents a three-way lock cycle. Resolution stays
                // inside the route gate so concurrent first frames cannot create duplicate sessions.
                lock (_routeGate)
                {
                    var route = (processId, key);
                    if (namedKey > 0 && _routed.TryGetValue((processId, 0), out var pending))
                    {
                        // Init arrived before Connect and created an unnamed session. Adopt it
                        // instead of leaving a phantom registration beside the real applet.
                        _routed.Remove((processId, 0));
                        pending.AssignSessionKey(namedKey);
                        session = pending;
                        key = namedKey;
                        route = (processId, key);
                        _routed[route] = session;
                    }
                    else if (key is 0 or uint.MaxValue
                             && code is not (LgsIpcCode.Init or LgsIpcCode.Connect)
                             && _routed.Count(entry => entry.Key.ProcessId == processId
                                 && entry.Key.Key != 0) == 1)
                    {
                        // Original applets may render their first frame before lgLcdOpen returns a
                        // device handle. They pass key 0 or the LGS invalid-device sentinel -1.
                        // With exactly one named registration in this process, route it there instead
                        // of creating an anonymous session that was never initialized. Never guess
                        // across several applet identities in the same process.
                        session = _routed.First(entry => entry.Key.ProcessId == processId
                            && entry.Key.Key != 0).Value;
                    }
                    else if (_routed.TryGetValue(route, out var cached))
                    {
                        session = cached;
                    }
                    else
                    {
                        session = SessionResolver(processId, key);
                        _routed.Add(route, session);
                        session.LineRecorded += OnLineRecorded;
                    }
                }

                session.ClientProcessId = processId;

                ClientProcessObserved?.Invoke(processId);

                var written = session.Handle(request, response);
                pipe.Write(response, 0, written);
                pipe.Flush();
            }
        }
        catch (EndOfStreamException)
        {
            // Applet exited without DeInit. Release its shim registration so the host no longer
            // reports it as active; the pipe itself is per-process and needs no other cleanup.
        }
        catch (IOException ex)
        {
            WriteLog($"IPC-Verbindung unterbrochen: {ex.Message}");
        }
        catch (Exception ex)
        {
            // A malformed or hostile client must not take the host down; the error is visible.
            WriteLog(Translator.TFormat($"IPC-Fehler: {ex.GetType().Name}: {ex.Message}"));
        }
        finally
        {
            pipe.Dispose();
        }
    }

    private static bool TryGetClientProcessId(NamedPipeServerStream pipe, out int processId)
    {
        processId = 0;
        try
        {
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var native)
                || native == 0 || native > int.MaxValue)
                return false;

            processId = (int)native;
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private void OnLineRecorded(string line) => WriteLog(line);

    /// <summary>Writes one host-side diagnostic line into the same proof log as applet calls.</summary>
    public void Record(string line) => WriteLog($"{DateTimeOffset.Now:HH:mm:ss.fff}  {line}");

    private void WriteLog(string line)
    {
        if (string.IsNullOrWhiteSpace(LogPath))
            return;

        lock (_logGate)
        {
            try
            {
                File.AppendAllText(LogPath, line + "\n");
            }
            catch (IOException)
            {
                // The optional proof log must never affect the device connection.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        lock (_routeGate)
        {
            foreach (var session in _routed.Values)
                session.LineRecorded -= OnLineRecorded;
            _routed.Clear();
        }

        _stop.Cancel();
        _acceptLoop?.Wait(TimeSpan.FromSeconds(2));
        _stop.Dispose();
        if (!string.IsNullOrWhiteSpace(LogPath))
        {
            lock (_logGate)
            {
                try
                {
                    File.AppendAllText(LogPath, Translator.TFormat($"{DateTimeOffset.Now:HH:mm:ss.fff}  IPC-Server beendet\n"));
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
