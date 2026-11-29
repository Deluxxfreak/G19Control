using G19Control.Localization;
using System.Buffers.Binary;
using System.Text;
using G19Control.Core.Devices;
using G19Control.LgsShim;

namespace G19Control.LgsIpc;

/// <summary>
/// Maps the LgLcdApi calls that real Logitech applets make onto the managed shim. It owns no
/// device and opens no file; only the host's already opened backend is used through the shim.
/// </summary>
public sealed class LgLcdApiSession
{
    private const int ConnectionHandle = 1;
    private const int DeviceHandle = 2;
    private const int MaxPendingButtonEvents = 32;

    private readonly LgsSdkShim _shim;
    private readonly object _gate = new();
    private readonly StringBuilder _log = new();
    private readonly Queue<int> _buttonEvents = new();
    private int _clientProcessId;
    private uint _sessionKey;
    private int _reportedButtonMask;
    // Read by the UI thread while the host gate is held. A volatile field avoids taking _gate in
    // that direction: IPC holds _gate while SDK callbacks re-enter the host gate.
    private volatile bool _supportsConfigure;
    private bool _configurePending;

    public LgLcdApiSession(LgsSdkShim shim)
    {
        _shim = shim ?? throw new ArgumentNullException(nameof(shim));
    }

    /// <summary>Process id of the applet using this session; the IPC server sets it on connect.</summary>
    public int ClientProcessId
    {
        get
        {
            lock (_gate)
                return _clientProcessId;
        }
        set
        {
            lock (_gate)
                _clientProcessId = value;
        }
    }

    /// <summary>Session key from appFriendlyName; zero for legacy callers without a name.</summary>
    public uint SessionKey
    {
        get
        {
            lock (_gate)
                return _sessionKey;
        }
    }

    /// <summary>
    /// Adopts the identity computed from appFriendlyName for a session that was created by the
    /// unkeyed Init call. Without this, the first applet registration would leave a phantom
    /// unnamed session next to the real one.
    /// </summary>
    public void AssignSessionKey(uint key)
    {
        lock (_gate)
            _sessionKey = key;
    }

    /// <summary>
    /// True after the applet registered the SDK OnConfigure callback in lgLcdConnectContextEx.
    /// Only then may the host offer its LCD settings overlay for this registration.
    /// </summary>
    public bool SupportsConfigure => _supportsConfigure;

    /// <summary>
    /// Arms one configure callback delivery. The signal is consumed by the next successful frame,
    /// because the bridge receives host events only in UpdateBitmap responses.
    /// </summary>
    public bool RequestConfigure()
    {
        lock (_gate)
        {
            if (!_supportsConfigure || !_shim.IsInitialized)
                return false;

            _configurePending = true;
            return true;
        }
    }

    /// <summary>
    /// Queues one hardware LCD key edge for the active applet. The mask is the SDK state after the
    /// edge, not a synthetic key: buttons without an SDK mask (Settings) are rejected here. The
    /// bridge receives the snapshot with the next frame and calls the applet's
    /// lgLcdOpen.OnSoftbuttonsChanged callback with it.
    /// </summary>
    public void ReportButton(LcdButton button, bool down)
    {
        var mask = LgsSdk.MaskOf(button);
        if (mask is null)
            return;

        lock (_gate)
        {
            var next = down ? _reportedButtonMask | mask.Value : _reportedButtonMask & ~mask.Value;
            if (next == _reportedButtonMask)
                return;

            _reportedButtonMask = next;
            if (_buttonEvents.Count == MaxPendingButtonEvents)
            {
                _buttonEvents.Dequeue();
                Record(Translator.T("zu viele Tastenereignisse · ältestes Ereignis verworfen"));
            }

            _buttonEvents.Enqueue(next);
            Record(Translator.TFormat($"Tastenereignis für Applet vorgemerkt: Maske 0x{next:X4}"));
        }
    }

    /// <summary>Every recorded line is also offered to hosts that persist a diagnostic log.</summary>
    public event Action<string>? LineRecorded;

    /// <summary>Recent IPC calls and shim errors, newest first. Never silently drops a failure.</summary>
    public string Diagnostics
    {
        get
        {
            lock (_gate)
            {
                return _log.ToString();
            }
        }
    }

    /// <summary>
    /// Called by the host when the applet process is gone. An applet that exits without DeInit
    /// (crash, task kill) must not leave a phantom session behind: the shim would keep reporting
    /// an active applet and the host would never restore its own display target.
    /// </summary>
    public void ClientDisconnected()
    {
        lock (_gate)
        {
            if (!_shim.IsInitialized && _shim.Applet is null)
                return;

            _shim.Shutdown();
            _supportsConfigure = false;
            _configurePending = false;
            ResetButtonState();
            Record(Translator.T("Applet-Prozess beendet · Shutdown durchgeführt"));
        }
    }

    /// <summary>Handles one wire request and writes the complete response into <paramref name="response"/>.</summary>
    public int Handle(ReadOnlySpan<byte> request, Span<byte> response)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(response.Length, LgsIpcProtocol.ResponseHeaderSize);

        if (request.Length < LgsIpcProtocol.HeaderSize)
            return Write(response, LgsIpcCode.Diagnostics, LgsIpcProtocol.ErrorInvalidParameter, 0, []);

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(request);
        var code = (LgsIpcCode)BinaryPrimitives.ReadUInt32LittleEndian(request[4..]);
        var length = BinaryPrimitives.ReadInt32LittleEndian(request[8..]);
        var payload = request[LgsIpcProtocol.HeaderSize..];
        if (magic != LgsIpcProtocol.Magic || length != payload.Length || length > LgsIpcProtocol.MaxPayload)
        {
            Record(Translator.TFormat($"ungültiger Request magic=0x{magic:X8} code={code} len={length}"));
            return Write(response, code, LgsIpcProtocol.ErrorInvalidParameter, 0, []);
        }

        return code switch
        {
            LgsIpcCode.Init => Init(payload, response),
            LgsIpcCode.DeInit => DeInit(response),
            LgsIpcCode.Connect => Connect(payload, response),
            LgsIpcCode.Open => Open(response),
            LgsIpcCode.Close => ResultCode(code, response),
            LgsIpcCode.Disconnect => ResultCode(code, response),
            LgsIpcCode.ReadButtons => ReadButtons(response),
            LgsIpcCode.UpdateBitmap => UpdateBitmap(payload, response),
            LgsIpcCode.SetForeground => SetForeground(payload, response),
            LgsIpcCode.Diagnostics => DiagnosticsReply(response),
            LgsIpcCode.ConfigureAvailable => ConfigureAvailable(response),
            _ => Unknown(code, response),
        };
    }

    private int Init(ReadOnlySpan<byte> payload, Span<byte> response)
    {
        // Native callers may include a terminating NUL in the text payload. Never let it leak
        // into the friendly name or into the diagnostics the proof runner checks.
        var name = Encoding.UTF8.GetString(payload).Trim().Trim('\0').Trim();
        if (name.Length == 0)
            name = "LGS-Applet";

        lock (_gate)
        {
            var ok = _shim.Initialize(name, LgsSdk.TypeColor);
            if (!ok)
            {
                Record(Translator.TFormat($"Init('{name}') fehlgeschlagen: {_shim.LastError}"));
                return Write(response, LgsIpcCode.Init, Error(_shim.LastErrorKind), 0, []);
            }

            ResetButtonState();
            Record(Translator.TFormat($"Init('{name}') ok · {_shim.DeviceInfo}"));
            return Write(response, LgsIpcCode.Init, LgsIpcProtocol.Success, 0, []);
        }
    }

    private int DeInit(Span<byte> response)
    {
        lock (_gate)
        {
            _shim.Shutdown();
            _supportsConfigure = false;
            _configurePending = false;
            ResetButtonState();
            Record("DeInit ok");
            return Write(response, LgsIpcCode.DeInit, LgsIpcProtocol.Success, 0, []);
        }
    }

    private int Connect(ReadOnlySpan<byte> payload, Span<byte> response)
    {
        // lgLcdConnectContext.appFriendlyName is the only reliable distinction between LGS
        // registrations that share one executable, e.g. LCDClock.exe performance vs clock.
        var name = payload.Length > 0
            ? Encoding.UTF8.GetString(payload).Trim().Trim('\0').Trim()
            : "";

        lock (_gate)
        {
            if (!_shim.IsInitialized)
            {
                // One process can call ConnectEx twice with different appFriendlyName values but
                // only one Init (LCDClock.exe: performance monitor + clock). Each registration is
                // its own SDK state, so initialize a fresh session from its real identity here.
                if (name.Length == 0)
                    return Failure(response, LgsIpcCode.Connect, "Connect ohne Init");
                if (!_shim.Initialize(name, LgsSdk.TypeColor))
                {
                    Record(Translator.TFormat($"Connect('{name}') Init fehlgeschlagen: {_shim.LastError}"));
                    return Write(response, LgsIpcCode.Connect, Error(_shim.LastErrorKind), 0, []);
                }
                Record(Translator.TFormat($"Connect('{name}') hat Session initialisiert"));
            }

            if (name.Length > 0 && !_shim.SetAppletIdentity(name))
            {
                Record(Translator.TFormat($"Connect('{name}') fehlgeschlagen: {_shim.LastError}"));
                return Write(response, LgsIpcCode.Connect, Error(_shim.LastErrorKind), 0, []);
            }

            if (name.Length > 0)
                _sessionKey = LgsIpcProtocol.ComputeSessionKey(name);

            Record(Translator.TFormat($"Connect{(name.Length > 0 ? $"('{name}')" : "")} -> {_sessionKey}"));
            return Write(response, LgsIpcCode.Connect, LgsIpcProtocol.Success, (int)_sessionKey, []);
        }
    }

    private int ConfigureAvailable(Span<byte> response)
    {
        lock (_gate)
        {
            _supportsConfigure = true;
            Record(Translator.T("OnConfigure-Callback des Applets registriert"));
            return Write(response, LgsIpcCode.ConfigureAvailable, LgsIpcProtocol.Success, 0, []);
        }
    }

    private int Open(Span<byte> response)
    {
        lock (_gate)
        {
            if (!_shim.IsInitialized)
                return Failure(response, LgsIpcCode.Open, "Open ohne Init");

            Record($"Open -> {DeviceHandle}");
            return Write(response, LgsIpcCode.Open, LgsIpcProtocol.Success, DeviceHandle, []);
        }
    }

    /// <summary>
    /// Close and Disconnect share the same result shape, but the response must echo the exact
    /// request code. Returning Close for a Disconnect request makes native clients reject the
    /// frame as BadResponse during shutdown.
    /// </summary>
    private int ResultCode(LgsIpcCode code, Span<byte> response)
    {
        lock (_gate)
        {
            if (!_shim.IsInitialized)
                return Failure(response, code, $"{code} ohne Init");

            return Write(response, code, LgsIpcProtocol.Success, 0, []);
        }
    }

    private int ReadButtons(Span<byte> response)
    {
        lock (_gate)
        {
            if (!_shim.IsInitialized)
                return Failure(response, LgsIpcCode.ReadButtons, Translator.T("ReadButtons ohne Init"));

            var mask = _shim.ButtonMask;
            return Write(response, LgsIpcCode.ReadButtons, LgsIpcProtocol.Success, mask, []);
        }
    }

    private int UpdateBitmap(ReadOnlySpan<byte> payload, Span<byte> response)
    {
        if (payload.Length < 8)
        {
            Record("UpdateBitmap ohne Header");
            return Write(response, LgsIpcCode.UpdateBitmap, LgsIpcProtocol.ErrorInvalidParameter, 0, []);
        }

        var format = BinaryPrimitives.ReadInt32LittleEndian(payload);
        var size = BinaryPrimitives.ReadInt32LittleEndian(payload[4..]);
        var extendedHeader = payload.Length >= 12 + size;
        // Priority is LGLCD_PRIORITY_* (64/128/255) plus optional sync flags. The original bridge
        // omitted it; accept that legacy wire form but always log the new value when present.
        var priority = extendedHeader ? BinaryPrimitives.ReadInt32LittleEndian(payload[8..]) : 128;
        var bitmap = payload[(extendedHeader ? 12 : 8)..];
        lock (_gate)
        {
            // Format 3 is LGLCD_BMP_FORMAT_320x240x32 (BGRA32), the only colour format on the G19.
            // Reject other formats explicitly instead of reusing a stale shim error state.
            if (format != 3)
            {
                Record(Translator.TFormat($"UpdateBitmap(format={format}) wird nicht unterstützt"));
                return Write(response, LgsIpcCode.UpdateBitmap, LgsIpcProtocol.ErrorInvalidParameter, 0, []);
            }

            if (!_shim.SetColorBackground(bitmap))
            {
                Record(Translator.TFormat($"UpdateBitmap(format={format}, priority={priority}, {bitmap.Length} Byte) fehlgeschlagen: {_shim.LastError}"));
                return Write(response, LgsIpcCode.UpdateBitmap, Error(_shim.LastErrorKind), 0, []);
            }

            if (!_shim.TryUpdate(out var error))
            {
                Record(Translator.TFormat($"UpdateBitmap(priority={priority}) Update fehlgeschlagen: {error}"));
                return Write(response, LgsIpcCode.UpdateBitmap, LgsIpcProtocol.ErrorDeviceNotConnected, 0, []);
            }

            // Host events ride on the next successful frame. One button edge per frame is enough
            // for the 30-60 fps applets; queuing keeps a press/release pair from collapsing when
            // two hardware reports arrive between two renders.
            int? buttonMask = _buttonEvents.Count > 0 ? _buttonEvents.Dequeue() : null;
            var configureRequested = _configurePending;
            _configurePending = false;
            var eventValue = LgsIpcProtocol.EncodeEventValue(configureRequested, buttonMask);

            Record($"UpdateBitmap(format={format}, priority={priority}, {bitmap.Length} Byte) ok"
                + (configureRequested ? Translator.T(" · OnConfigure-Signal an Applet") : "")
                + (buttonMask is { } sent ? Translator.TFormat($" · Tastenmaske 0x{sent:X4} an Applet") : ""));
            return Write(response, LgsIpcCode.UpdateBitmap, LgsIpcProtocol.Success, eventValue, []);
        }
    }

    private int SetForeground(ReadOnlySpan<byte> payload, Span<byte> response)
    {
        if (payload.Length < 8)
            return Write(response, LgsIpcCode.SetForeground, LgsIpcProtocol.ErrorInvalidParameter, 0, []);

        var foreground = BinaryPrimitives.ReadInt32LittleEndian(payload[4..]) != 0;
        lock (_gate)
        {
            if (!_shim.SetAsLCDForegroundApp(foreground))
            {
                Record(Translator.TFormat($"SetForeground({foreground}) fehlgeschlagen: {_shim.LastError}"));
                return Write(response, LgsIpcCode.SetForeground, Error(_shim.LastErrorKind), 0, []);
            }

            return Write(response, LgsIpcCode.SetForeground, LgsIpcProtocol.Success, 0, []);
        }
    }

    private int DiagnosticsReply(Span<byte> response)
    {
        var text = Encoding.UTF8.GetBytes(Diagnostics);
        return Write(response, LgsIpcCode.Diagnostics, LgsIpcProtocol.Success, 0, text);
    }

    private int Unknown(LgsIpcCode code, Span<byte> response)
    {
        Record(Translator.TFormat($"unbekannter IPC-Code {(uint)code}"));
        return Write(response, code, LgsIpcProtocol.ErrorInvalidParameter, 0, []);
    }

    private int Failure(Span<byte> response, LgsIpcCode code, string message)
    {
        Record(Translator.TFormat($"{code} fehlgeschlagen: {message}"));
        return Write(response, code, LgsIpcProtocol.ErrorServiceNotActive, 0, []);
    }

    private static int Error(LgsSdkError kind)
    {
        var error = LgsIpcProtocol.ToSdkError(kind);
        return error == LgsIpcProtocol.Success ? LgsIpcProtocol.ErrorDeviceNotConnected : error;
    }

    private static int Write(Span<byte> response, LgsIpcCode code, int result, int value, ReadOnlySpan<byte> text)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(response, LgsIpcProtocol.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(response[4..], (uint)code);
        BinaryPrimitives.WriteInt32LittleEndian(response[8..], text.Length);
        BinaryPrimitives.WriteInt32LittleEndian(response[12..], result);
        BinaryPrimitives.WriteInt32LittleEndian(response[16..], value);
        text.CopyTo(response[LgsIpcProtocol.ResponseHeaderSize..]);
        return LgsIpcProtocol.ResponseHeaderSize + text.Length;
    }

    /// <summary>Called with <see cref="_gate"/> held; stale edges must never survive a re-init.</summary>
    private void ResetButtonState()
    {
        _reportedButtonMask = 0;
        _buttonEvents.Clear();
    }

    private void Record(string line)
    {
        string stamped;
        lock (_gate)
        {
            // The bridge opens one pipe per call, so the PID is the only reliable writer identity.
            var label = _clientProcessId > 0
                ? $"[PID {_clientProcessId} '{_shim.Applet?.FriendlyName ?? "Applet"}'] "
                : "";
            stamped = DateTimeOffset.Now.ToString("HH:mm:ss.fff") + "  " + label + line;
            if (_log.Length > 32_000)
                _log.Clear();
            _log.AppendLine(stamped);
        }

        LineRecorded?.Invoke(stamped);
    }
}
