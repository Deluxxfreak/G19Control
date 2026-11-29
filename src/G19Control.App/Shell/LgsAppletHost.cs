using System.Diagnostics;
using System.Text;
using G19Control.Core.Compatibility;
using G19Control.Core.Devices;
using G19Control.Core.Interop;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;
using G19Control.Core.Lighting;
using G19Control.LgsIpc;
using G19Control.LgsShim;
using G19Control.App.Localization;

namespace G19Control.App.Shell;

/// <summary>Lightweight snapshot of one registered applet for the WPF host list.</summary>
public sealed record LgsAppletInfo(
    int ProcessId,
    uint SessionKey,
    string Name,
    int Generation,
    bool IsForeground,
    bool HasFrame,
    bool CanConfigure)
{
    /// <summary>Readable label for the WPF list, e.g. "LCD Clock" instead of "LCDClock.exe".</summary>
    public string DisplayName
    {
        get
        {
            var stem = Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? Name[..^4]
                : Name;

            if (stem.StartsWith("LCD", StringComparison.Ordinal) && stem.Length > 3)
            {
                var rest = stem[3..];
                var words = new System.Text.StringBuilder("LCD ");
                for (var i = 0; i < rest.Length; i++)
                {
                    if (i > 0 && char.IsUpper(rest[i]) && char.IsLower(rest[i - 1]))
                        words.Append(' ');
                    words.Append(rest[i]);
                }
                return words.ToString();
            }

            return stem;
        }
    }

    public override string ToString() => DisplayName
        + (IsForeground ? " · Anzeigeziel" : "")
        + (HasFrame ? "" : UiLanguage.T(" · wartet auf Frame"));
}

/// <summary>
/// Lifetime owner of the LGS compatibility layer inside g19control.exe. The shim transport is a
/// permanent part of this process; every applet process gets its own session, shim and backend,
/// matching the per-process state of the original LgLcdApi.dll. Hardware stays behind those
/// backends, never inside the shim or IPC.
/// </summary>
public sealed class LgsAppletHost : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<AppletRoute, AppletEntry> _entries = [];
    /// <summary>Identity of one LGS registration: process plus appFriendlyName key.</summary>
    public readonly record struct AppletRoute(int ProcessId, uint Key);
    private readonly StringBuilder _diagnostics = new();
    private DeviceCapabilities _capabilities =
        DeviceProfiles.Resolve(DeviceIds.LogitechVendorId, 0xFFFF);
    private ILcdDevice? _lcd;
    private KeyboardLighting? _lighting;
    private LgsIpcServer? _server;
    private LgsAppletSessionRouter? _router;
    private AppletRoute _foreground;
    /// <summary>Exact registration waiting for its first frame after an explicit launch.</summary>
    private AppletRoute? _pendingForeground;
    private int _nextSequence;
    private readonly HashSet<int> _launchedPids = [];
    private readonly HashSet<int> _trackedPids = [];
    private AppletProcessJob? _appletJob;
    private bool _appletsClosed;
    private ConfigureOverlayTheme _configureOverlayTheme = ConfigureOverlayTheme.Default;
    private bool _appletWritesAllowed;
    private bool _disposed;

    /// <summary>Optional host blend for final applet frames; forwarded to every new backend.</summary>
    public Action<byte[]>? FrameComposer { get; set; }

    /// <summary>Preferred host blend that receives the active applet identity for RemoveBg gating.</summary>
    public BackgroundFrameComposer? SourcedFrameComposer { get; set; }

    /// <summary>True while the in-process shim and its applet transport are available.</summary>
    public bool IsRunning => _server is { IsRunning: true };

    /// <summary>True while the host has handed the physical LCD to the selected applet.</summary>
    public bool AppletWritesAllowed
    {
        get
        {
            lock (_gate)
                return _appletWritesAllowed;
        }
    }

    /// <summary>True while at least one applet has an active session on the shim.</summary>
    public bool IsAppletActive
    {
        get
        {
            lock (_gate)
                return _entries.Values.Any(entry => entry.Shim.IsInitialized);
        }
    }

    /// <summary>Name of the selected applet, or of the first active one during startup.</summary>
    public string? FriendlyName
    {
        get
        {
            lock (_gate)
            {
                if (_entries.TryGetValue(_foreground, out var selected))
                    return selected.Shim.Applet?.FriendlyName;

                return _entries.Values
                    .FirstOrDefault(entry => entry.Shim.IsInitialized)?.Shim.Applet?.FriendlyName;
            }
        }
    }

    /// <summary>Generation of the selected applet session; zero before the first registration.</summary>
    public int AppletGeneration
    {
        get
        {
            lock (_gate)
                return _foreground.ProcessId > 0 && _entries.TryGetValue(_foreground, out var selected)
                    ? selected.Backend.AppletGeneration
                    : 0;
        }
    }

    /// <summary>Process id whose applet currently owns the physical LCD.</summary>
    public int ForegroundProcessId
    {
        get
        {
            lock (_gate)
                return _foreground.ProcessId;
        }
    }

    /// <summary>Session key of the applet that currently owns the physical LCD.</summary>
    public uint ForegroundSessionKey
    {
        get
        {
            lock (_gate)
                return _foreground.Key;
        }
    }

    /// <summary>
    /// True when the selected applet registered the SDK OnConfigure callback and can therefore
    /// handle G19Control's LGS-style settings overlay.
    /// </summary>
    public bool ForegroundSupportsConfigure
    {
        get
        {
            lock (_gate)
                return _foreground.ProcessId > 0
                    && _entries.TryGetValue(_foreground, out var selected)
                    && selected.Session.SupportsConfigure;
        }
    }

    /// <summary>
    /// Shows or hides the settings overlay on the selected applet's frame. Changing the selection
    /// repaints immediately so the host does not wait for the applet's next render burst.
    /// </summary>
    public void SetConfigureOverlay(bool visible, int selection)
    {
        AppletEntry? selected;
        lock (_gate)
            _entries.TryGetValue(_foreground, out selected);

        if (selected is null)
            return;

        selected.Backend.SetConfigureOverlay(visible, selection);
        selected.Backend.Repaint(out var error);
        if (error.Length > 0)
            RecordDiagnostic(UiLanguage.TFormat($"Konfigurationsoverlay konnte nicht gezeichnet werden: {error}"));
        RecordDiagnostic(visible
            ? UiLanguage.TFormat($"LGS-Konfigurationsoverlay: {(selection == 0 ? "Konfigurieren" : "Abbrechen")}")
            : UiLanguage.T("LGS-Konfigurationsoverlay geschlossen"));
    }

    /// <summary>
    /// Repaints the foreground applet after the host changed a global layer. This carries the
    /// composed overlay to both the preview and the physical LCD even when the applet is idle.
    /// </summary>
    public void RepaintForeground()
    {
        AppletEntry? selected;
        lock (_gate)
            _entries.TryGetValue(_foreground, out selected);

        if (selected is null)
            return;

        selected.Backend.Repaint(out var error);
        if (error.Length > 0)
            RecordDiagnostic(UiLanguage.TFormat($"Overlay-Repaint fehlgeschlagen: {error}"));
    }

    /// <summary>
    /// Applies a theme to every applet backend. A future theme engine can call this at runtime;
    /// registrations that appear later inherit the same value from the host-owned default.
    /// </summary>
    public void SetConfigureOverlayTheme(ConfigureOverlayTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        lock (_gate)
        {
            _configureOverlayTheme = theme;
            foreach (var entry in _entries.Values)
                entry.Backend.ConfigureOverlayTheme = theme;
        }
    }

    /// <summary>
    /// Asks the selected applet to invoke its OnConfigure callback on the next frame. The host
    /// overlay is only offered to registrations that actually registered that callback.
    /// </summary>
    public bool RequestConfigure()
    {
        AppletRoute route;
        lock (_gate)
            route = _foreground;

        if (route.ProcessId == 0)
        {
            RecordDiagnostic(UiLanguage.T("Konfiguration fehlgeschlagen: kein aktives Applet"));
            return false;
        }

        var accepted = _server?.RequestConfigure(route.ProcessId, route.Key) ?? false;
        RecordDiagnostic(accepted
            ? UiLanguage.TFormat($"Konfiguration an Applet gesendet: PID {route.ProcessId}, Schlüssel {route.Key}")
            : UiLanguage.TFormat($"Konfiguration abgelehnt: PID {route.ProcessId} hat keinen OnConfigure-Callback"));
        return accepted;
    }

    /// <summary>
    /// Arms OnConfigure for one selected registration. The settings key still uses the foreground
    /// applet; a UI button must name its target so a background applet cannot receive it by accident.
    /// </summary>
    public bool RequestConfigure(int processId, uint sessionKey, out string error)
    {
        AppletEntry entry;
        lock (_gate)
        {
            if (!_entries.TryGetValue(new AppletRoute(processId, sessionKey), out var found)
                || !found.Shim.IsInitialized)
            {
                error = UiLanguage.T("Applet ist nicht mehr registriert");
                return false;
            }
            entry = found;
        }

        if (!entry.Session.SupportsConfigure)
        {
            error = UiLanguage.T("Dieses Applet hat keinen Konfigurations-Dialog registriert");
            RecordDiagnostic(UiLanguage.TFormat($"Konfiguration abgelehnt: PID {processId} ohne OnConfigure-Callback"));
            return false;
        }

        if (!(_server?.RequestConfigure(processId, sessionKey) ?? false))
        {
            error = UiLanguage.T("Konfigurationsanforderung wurde vom Applet nicht angenommen");
            RecordDiagnostic(UiLanguage.TFormat($"Konfiguration fehlgeschlagen: PID {processId}, Schlüssel {sessionKey}"));
            return false;
        }

        error = "";
        RecordDiagnostic(UiLanguage.TFormat($"Konfiguration an Applet gesendet: PID {processId}, Schlüssel {sessionKey}"));
        return true;
    }

    /// <summary>Recent applet activity and shim errors; never silently drops a failure.</summary>
    public string Diagnostics
    {
        get
        {
            lock (_gate)
            {
                return _diagnostics.ToString() + "\n" + (_router?.Diagnostics ?? "");
            }
        }
    }

    /// <summary>Composed frame of one applet: process id, generation and private BGRA32 copy.</summary>
    public event Action<int, uint, int, byte[]>? FrameArrived;

    /// <summary>Raised when applets start, stop, repaint or change the selected display target.</summary>
    public event Action? AppletsChanged;

    /// <summary>
    /// Snapshots for the WPF applet list in stable registration order. The foreground flag is
    /// data only; sorting by it would move an active applet's page button and rebuild the strip
    /// on activation, so the menu keeps the same order as <see cref="CycleForeground"/>.
    /// </summary>
    public IReadOnlyList<LgsAppletInfo> Applets
    {
        get
        {
            lock (_gate)
            {
                // A session created by a stray frame before Init has no identity yet. Showing it
                // would produce an unusable "unbekannt" row; applets re-register after a host
                // restart, so uninitialized entries are internal routing state only.
                return _entries.Values
                    .Where(entry => entry.Shim.IsInitialized)
                    .OrderBy(entry => entry.Sequence)
                    .Select(entry => new LgsAppletInfo(
                        entry.ProcessId,
                        entry.Key,
                        entry.Shim.Applet?.FriendlyName ?? UiLanguage.T("unbekannt"),
                        entry.Backend.AppletGeneration,
                        entry.Route == _foreground,
                        entry.LastFrame is not null,
                        entry.Session.SupportsConfigure))
                    .ToArray();
            }
        }
    }

    /// <summary>Accepts both catalogue labels ("Uhr (LCDClock)") and raw friendly names.</summary>
    private static string WithoutExecutableSuffix(string name)
    {
        var open = name.IndexOf('(');
        return open > 0 && name.EndsWith(')') ? name[..open].Trim() : name;
    }

    /// <summary>
    /// Last complete applet output, addressed by friendly name or UI display name. Global layers use
    /// this clean frame; host overlays and the settings dialog are never part of it.
    /// </summary>
    public bool TryGetAppletFrame(string name, out byte[] frame)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var requested = WithoutExecutableSuffix(name.Trim());
        lock (_gate)
        {
            foreach (var entry in _entries.Values.Where(e => e.Shim.IsInitialized))
            {
                var friendly = entry.Shim.Applet?.FriendlyName ?? "";
                var display = new LgsAppletInfo(
                    entry.ProcessId, entry.Key, friendly, entry.Backend.AppletGeneration,
                    entry.Route == _foreground, entry.LastFrame is not null,
                    entry.Session.SupportsConfigure).DisplayName;

                if (!string.Equals(requested, WithoutExecutableSuffix(friendly),
                        StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(requested, WithoutExecutableSuffix(display),
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                if (entry.LastAppletFrame is not null)
                {
                    frame = (byte[])entry.LastAppletFrame.Clone();
                    return true;
                }
            }
        }

        frame = [];
        return false;
    }

    /// <summary>
    /// Process ids that use the shim: active sessions, launched clients and every PID seen on the
    /// IPC pipe. The legacy LGS auto-stop must skip them, including the short window before the
    /// first registration, and shutdown uses the same set to close every managed applet.
    /// </summary>
    public IReadOnlySet<int> ManagedProcessIds
    {
        get
        {
            lock (_gate)
            {
                var ids = new HashSet<int>(_entries.Keys.Select(route => route.ProcessId));
                ids.UnionWith(_launchedPids);
                ids.UnionWith(_trackedPids);
                if (_pendingForeground is { ProcessId: > 0 } pending)
                    ids.Add(pending.ProcessId);
                return ids;
            }
        }
    }

    /// <summary>
    /// Binds one applet process to the exit job so a crash or task kill of g19control still closes
    /// it. AIDA64 is left alone, and a process that needs privileges is reported instead of being
    /// silently ignored.
    /// </summary>
    private void TrackForExit(int processId)
    {
        if (processId <= 0 || processId == Environment.ProcessId || IsSelfContained(processId, null))
            return;

        AppletProcessJob job;
        lock (_gate)
        {
            if (_disposed || _appletsClosed || !_trackedPids.Add(processId))
                return;

            if (_appletJob is null)
            {
                try
                {
                    _appletJob = new AppletProcessJob();
                }
                catch (Exception ex)
                {
                    RecordDiagnostic(UiLanguage.TFormat($"Applet-Job konnte nicht erstellt werden: {ex.Message}"));
                    return;
                }
            }

            job = _appletJob;
        }

        if (!job.Track(processId, out var error))
            RecordDiagnostic(UiLanguage.TFormat($"Applet {processId} nicht an Beendigungs-Job gebunden: {error}"));
    }

    /// <summary>True for AIDA64, which stays self-contained when g19control exits.</summary>
    private bool IsSelfContained(int processId, string? friendlyName)
    {
        if (AppletProcessJob.IsSelfContainedName(null, friendlyName))
            return true;

        try
        {
            using var process = Process.GetProcessById(processId);
            return AppletProcessJob.IsSelfContainedName(process.ProcessName);
        }
        catch (ArgumentException)
        {
            // Already gone; nothing to protect.
            return false;
        }
        catch (InvalidOperationException)
        {
            // Process exited between lookup and name read.
            return false;
        }
        catch (Exception ex)
        {
            RecordDiagnostic(UiLanguage.TFormat($"Applet {processId} konnte nicht geprüft werden: {ex.Message}"));
            return false;
        }
    }

    /// <summary>
    /// Starts the shim once for the whole application lifetime. Display writes are explicitly
    /// enabled here: this is the production host, not a device-free unit test.
    /// </summary>
    public void Start(DeviceCapabilities capabilities, string? logPath = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_server is { IsRunning: true })
            return;

        Stop();
        lock (_gate)
        {
            _capabilities = capabilities;
            _router = new LgsAppletSessionRouter(CreateSession);
            _server = new LgsIpcServer(_router.For, logPath: logPath);
            _server.ClientProcessObserved += OnClientProcessObserved;
            _server.Start();
        }
    }

    /// <summary>
    /// Remembers that the user launched this exact LGS identity from g19control. LGS distinguishes
    /// registrations by appFriendlyName, not by process: LCDClock.exe hosts both the clock and the
    /// performance monitor under one PID. An empty key keeps the legacy PID-only fallback.
    /// </summary>
    public void RequestForegroundOnRegister(int processId, string? friendlyName)
    {
        var key = string.IsNullOrWhiteSpace(friendlyName)
            ? 0u
            : LgsIpcProtocol.ComputeSessionKey(friendlyName);
        RequestForegroundOnRegister(processId, key);
    }

    /// <summary>
    /// Arms first-registration activation for one <see cref="AppletRoute"/>. Key zero means that any
    /// registration of the process may take the display, as before for unnamed manual launches.
    /// </summary>
    public void RequestForegroundOnRegister(int processId, uint sessionKey)
    {
        if (processId <= 0)
            return;

        lock (_gate)
        {
            _launchedPids.Add(processId);
            var route = new AppletRoute(processId, sessionKey);
            _pendingForeground = route;

            if (_entries.TryGetValue(route, out var pending) && pending.Shim.IsInitialized)
            {
                _pendingForeground = null;
                SetForegroundCore(pending.Route, repaint: false);
            }
            else if (sessionKey == 0)
            {
                var unnamed = _entries.Values
                    .Where(entry => entry.ProcessId == processId)
                    .OrderBy(entry => entry.Sequence)
                    .FirstOrDefault();
                if (unnamed is not null)
                {
                    _pendingForeground = null;
                    SetForegroundCore(unnamed.Route, repaint: false);
                }
            }
        }

        TrackForExit(processId);
    }

    /// <summary>
    /// Remembers an automatically launched applet so the LGS auto-stop leaves it alone. It never
    /// takes the display: the user has to pick it explicitly with "Anzeigen".
    /// </summary>
    public void TrackBackgroundApplet(int processId)
    {
        if (processId > 0)
        {
            lock (_gate)
                _launchedPids.Add(processId);

            TrackForExit(processId);
        }
    }

    /// <summary>Selects which running applet registration owns the LCD.</summary>
    public bool ActivateApplet(int processId, uint sessionKey, out string error)
    {
        AppletEntry selected;
        lock (_gate)
        {
            if (!_entries.TryGetValue(new AppletRoute(processId, sessionKey), out selected!)
                || !selected.Shim.IsInitialized)
            {
                error = UiLanguage.T("Applet ist nicht mehr aktiv");
                return false;
            }

            if (!SetForegroundCore(selected.Route, repaint: false))
            {
                error = UiLanguage.T("Vordergrund konnte nicht gesetzt werden");
                return false;
            }

            error = "";
        }

        if (!selected.Backend.Repaint(out var repaintError) && repaintError.Length > 0)
        {
            RecordDiagnostic(UiLanguage.TFormat($"Repaint nach Applet-Wechsel fehlgeschlagen: {repaintError}"));
            error = repaintError;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Advances to the next registered applet in stable registration order. The zero route means
    /// the caller should hand the LCD back to a normal G19Control page, just like LGS wraps from
    /// the last applet back to its own display.
    /// </summary>
    public AppletRoute CycleForeground()
    {
        lock (_gate)
        {
            var ordered = _entries.Values
                .Where(entry => entry.Shim.IsInitialized)
                .OrderBy(entry => entry.Sequence)
                .ToArray();
            if (ordered.Length == 0)
                return default;

            var index = Array.FindIndex(ordered, entry => entry.Route == _foreground);
            var next = ordered[(index + 1) % ordered.Length];
            return index >= 0 && index == ordered.Length - 1 ? default : next.Route;
        }
    }

    /// <summary>
    /// Hands the physical LCD to applets or takes it back for a normal G19Control page. Revocation
    /// clears every backend's foreground flag; granting restores the host-selected applet only.
    /// </summary>
    public void SetAppletWritesAllowed(bool allowed)
    {
        lock (_gate)
        {
            if (_appletWritesAllowed == allowed)
                return;

            _appletWritesAllowed = allowed;
            foreach (var entry in _entries.Values)
            {
                entry.Backend.HostAllowsAppletWrites = allowed;
                if (!allowed)
                    entry.Backend.SetAsForegroundApp(false, out _);
            }

            if (allowed && _foreground.ProcessId > 0 && _entries.ContainsKey(_foreground))
                SetForegroundCore(_foreground, repaint: true);
        }

        RaiseAppletsChanged();
    }

    /// <summary>
    /// Handles SetAsLCDForegroundApp from an applet. The request is advisory: an already selected
    /// applet keeps the LCD until the user changes it in the UI. This prevents applets from
    /// writing over each other in a loop.
    /// </summary>
    private bool OnForegroundRequested(AppletEntry entry, bool foreground, out string error)
    {
        error = "";
        lock (_gate)
        {
            if (!foreground)
            {
                if (_foreground == entry.Route)
                {
                    foreach (var other in _entries.Values)
                        other.Backend.SetAsForegroundApp(false, out _);
                    _foreground = default;
                    RaiseAppletsChanged();
                }

                return true;
            }

            if (!_appletWritesAllowed)
            {
                error = UiLanguage.T("LCD gehört derzeit nicht den LGS-Applets");
                return false;
            }

            if (_foreground.ProcessId != 0 && _foreground != entry.Route)
            {
                var current = _entries.TryGetValue(_foreground, out var selected)
                    ? selected.Shim.Applet?.FriendlyName ?? UiLanguage.TFormat($"PID {_foreground.ProcessId}")
                    : UiLanguage.TFormat($"PID {_foreground.ProcessId}");
                RecordDiagnostic(UiLanguage.TFormat($"Vordergrundwunsch von {entry.Shim.Applet?.FriendlyName ?? $"PID {entry.ProcessId}"}")
                    + $" ignoriert · {current} bleibt Anzeigeziel");
                return true;
            }

            return SetForegroundCore(entry.Route, repaint: false);
        }
    }

    /// <summary>Stops an applet process and releases its shim session immediately.</summary>
    public bool StopApplet(int processId, out string error)
    {
        lock (_gate)
        {
            if (!_entries.Values.Any(entry => entry.ProcessId == processId))
            {
                error = UiLanguage.T("Applet ist nicht mehr aktiv");
                return false;
            }
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (ArgumentException)
        {
            // Already gone; the watcher would have removed it. Cleanup below is still required.
        }
        catch (InvalidOperationException)
        {
            // Process exited between lookup and Kill.
        }
        catch (Exception ex)
        {
            error = UiLanguage.TFormat($"Applet konnte nicht beendet werden: {ex.Message}");
            RecordDiagnostic(error);
            return false;
        }

        RemoveProcess(processId, UiLanguage.TFormat($"Applet-Prozess {processId} durch g19control beendet"));
        error = "";
        return true;
    }

    /// <summary>
    /// Watches the applet process, not its pipe: the compatibility bridge opens a fresh pipe for
    /// every SDK call and a force-killed applet never gets to send DeInit. Each process gets its
    /// own watcher so several applets can live side by side.
    /// </summary>
    private void OnClientProcessObserved(int processId)
    {
        if (processId <= 0)
            return;

        // Every IPC frame reports the client PID. TrackForExit is idempotent per PID, so repeated
        // frames neither rebind nor re-report the process.
        TrackForExit(processId);

        lock (_gate)
        {
            var unwatched = _entries.Values
                .Where(entry => entry.ProcessId == processId && !entry.WatchStarted)
                .OrderBy(entry => entry.Sequence)
                .FirstOrDefault();
            if (unwatched is null)
                return;

            unwatched.WatchStarted = true;
            _ = Task.Run(() => WatchAppletProcess(unwatched));
        }
    }

    private void WatchAppletProcess(AppletEntry entry)
    {
        var token = entry.Watch.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var process = Process.GetProcessById(entry.ProcessId);
                    if (process.HasExited)
                        break;
                }
                catch (ArgumentException)
                {
                    break;
                }

                Thread.Sleep(250);
            }
        }
        catch (Exception ex)
        {
            RecordDiagnostic(UiLanguage.TFormat($"Applet-Prozess {entry.ProcessId} konnte nicht überwacht werden: {ex.Message}"));
            return;
        }

        if (token.IsCancellationRequested)
            return;

        RemoveProcess(entry.ProcessId,
            UiLanguage.TFormat($"Applet-Prozess {entry.ProcessId} beendet · Shim-Session geschlossen"));
    }

    private LgLcdApiSession CreateSession(int processId, uint sessionKey)
    {
        lock (_gate)
        {
            var route = new AppletRoute(processId, sessionKey);
            if (_entries.TryGetValue(route, out var existing))
                return existing.Session;

            var backend = new G19CompatBackend(_capabilities, _lcd, _lighting,
                allowDisplayWrites: true)
            {
                // The host owns the display. Inherit the current gate: SetAppletWritesAllowed only
                // updates existing entries, so a later registering applet would otherwise keep the
                // default false and could never be switched to without leaving applet mode first.
                HostAllowsAppletWrites = _appletWritesAllowed,
                // Real applets emit partial and final frames milliseconds apart; only the last
                // frame of that burst may reach the LCD.
                CoalesceUpdates = true,
                ConfigureOverlayTheme = _configureOverlayTheme,
                FrameComposer = FrameComposer,
                SourcedFrameComposer = SourcedFrameComposer,
            };
            var shim = new LgsSdkShim(backend);
            var entry = new AppletEntry(route, ++_nextSequence, backend, shim,
                new LgLcdApiSession(shim));
            _entries.Add(route, entry);

            backend.FrameArrived += (_, bgra) => OnBackendFrameArrived(entry, bgra);
            backend.HardwareWrite += note => RecordDiagnostic(
                UiLanguage.TFormat($"{shim.Applet?.FriendlyName ?? "unbekannt"} (PID {processId}): {note}"));
            shim.ForegroundRequest = (bool foreground, out string requestError) =>
                OnForegroundRequested(entry, foreground, out requestError);
            shim.AppletStarted += session => OnAppletStarted(entry, session);
            shim.AppletIdentityChanged += session =>
            {
                var identityKey = LgsIpcProtocol.ComputeSessionKey(session.FriendlyName);
                lock (_gate)
                {
                    if (entry.Key != identityKey
                        && !_entries.ContainsKey(new AppletRoute(entry.ProcessId, identityKey)))
                    {
                        var previous = entry.Route;
                        _entries.Remove(previous);
                        entry.Route = new AppletRoute(entry.ProcessId, identityKey);
                        _entries.Add(entry.Route, entry);
                        if (_foreground == previous)
                            _foreground = entry.Route;
                    }
                }

                RecordDiagnostic(UiLanguage.TFormat($"Applet-Identität: {session.FriendlyName} (PID {entry.ProcessId},")
                    + UiLanguage.TFormat($" Schlüssel {entry.Key})"));
                TryActivatePending(entry);
                RaiseAppletsChanged();
            };
            shim.AppletStopped += _ => OnAppletStopped(entry);
            backend.ConnectionLost += () => OnConnectionLost(entry);
            return entry.Session;
        }
    }

    private void OnAppletStarted(AppletEntry entry, AppletSession session)
    {
        // Only the exact identity named by "Starten" may take the LCD. A second registration of the
        // same executable must leave both the pending request and the current display untouched.
        var activate = TryActivatePending(entry);
        entry.Backend.FrameSource = BackgroundSourceInfo.ForApplet(session.FriendlyName);
        RecordDiagnostic(UiLanguage.TFormat($"Applet angemeldet: {session.FriendlyName} (PID {entry.ProcessId},")
            + UiLanguage.TFormat($" Schlüssel {entry.Key})") + (activate ? UiLanguage.T(" · als Anzeigeziel gewählt") : ""));
        RaiseAppletsChanged();
    }

    /// <summary>
    /// Consumes a pending launch request when this registration matches it. Returns false without
    /// clearing the request for every other identity of the same process.
    /// </summary>
    private bool TryActivatePending(AppletEntry entry)
    {
        lock (_gate)
        {
            var pending = _pendingForeground;
            if (pending is null
                || pending.Value.ProcessId != entry.ProcessId
                || (pending.Value.Key != 0 && pending.Value.Key != entry.Key)
                || !entry.Shim.IsInitialized)
                return false;

            _pendingForeground = null;
            SetForegroundCore(entry.Route, repaint: false);
            return true;
        }
    }

    private void OnAppletStopped(AppletEntry entry)
    {
        lock (_gate)
        {
            if (_foreground == entry.Route)
            {
                var fallback = _entries.Values
                    .FirstOrDefault(other => other.Route != entry.Route && other.Shim.IsInitialized);
                if (fallback is not null)
                    SetForegroundCore(fallback.Route, repaint: true);
                else
                    _foreground = default;
            }
        }

        RecordDiagnostic(UiLanguage.TFormat($"Applet abgemeldet: PID {entry.ProcessId}"));
        RaiseAppletsChanged();
    }

    private void OnConnectionLost(AppletEntry entry)
    {
        RecordDiagnostic(UiLanguage.TFormat($"Applet PID {entry.ProcessId} meldet Verbindungsverlust"));
        RaiseAppletsChanged();
    }

    private void OnBackendFrameArrived(AppletEntry entry, byte[] bgra)
    {
        // The preview frame already contains the host overlay. A layer source must use the clean
        // applet image instead, otherwise each overlay refresh blends the overlay into itself.
        var hasAppletFrame = entry.Backend.TryGetAppletFrame(out var appletFrame);
        lock (_gate)
        {
            entry.LastFrame = bgra;
            if (hasAppletFrame)
                entry.LastAppletFrame = appletFrame;
        }

        FrameArrived?.Invoke(entry.ProcessId, entry.Key, entry.Backend.AppletGeneration, bgra);
        RaiseAppletsChanged();
    }

    private bool SetForegroundCore(AppletRoute route, bool repaint)
    {
        // Caller holds _gate.
        if (!_entries.TryGetValue(route, out var selected) || !selected.Shim.IsInitialized)
            return false;

        foreach (var (candidate, entry) in _entries)
        {
            if (!entry.Shim.IsInitialized)
                continue;

            // A settings overlay belongs to the applet that opened it. Never carry it over to a
            // different registration when the LCD target changes.
            entry.Backend.SetConfigureOverlay(false, 0);
            entry.Backend.FrameComposer = FrameComposer;
            entry.Backend.SourcedFrameComposer = SourcedFrameComposer;
            entry.Backend.FrameSource = BackgroundSourceInfo.ForApplet(
                entry.Shim.Applet?.FriendlyName ?? UiLanguage.T("unbekannt"));

            if (!entry.Backend.SetAsForegroundApp(candidate == route, out var error))
            {
                RecordDiagnostic(UiLanguage.TFormat($"Vordergrund für {entry.Shim.Applet?.FriendlyName ?? "Applet"}")
                    + UiLanguage.TFormat($" (PID {candidate.ProcessId}) konnte nicht gesetzt werden: {error}"));
                return false;
            }
        }

        _foreground = route;
        if (repaint && !selected.Backend.Repaint(out var repaintError) && repaintError.Length > 0)
            RecordDiagnostic(UiLanguage.TFormat($"Repaint für {selected.Shim.Applet?.FriendlyName ?? "Applet"}")
                + UiLanguage.TFormat($" (PID {route.ProcessId}) fehlgeschlagen: {repaintError}"));

        RaiseAppletsChanged();
        return true;
    }

    private void RemoveProcess(int processId, string reason)
    {
        List<AppletEntry> removed;
        lock (_gate)
        {
            _trackedPids.Remove(processId);
            removed = _entries.Values
                .Where(entry => entry.ProcessId == processId)
                .ToList();
            if (removed.Count == 0)
                return;

            foreach (var entry in removed)
            {
                _entries.Remove(entry.Route);
                entry.Watch.Cancel();
            }

            if (_foreground.ProcessId == processId)
            {
                var fallback = _entries.Values
                    .FirstOrDefault(other => other.Shim.IsInitialized);
                _foreground = fallback?.Route ?? default;
                if (fallback is not null)
                    SetForegroundCore(fallback.Route, repaint: true);
            }
        }

        foreach (var entry in removed)
        {
            entry.Session.ClientDisconnected();
            entry.Shim.Dispose();
            entry.Backend.Dispose();
            entry.Watch.Dispose();
        }

        _router?.Remove(processId);
        RecordDiagnostic(reason);
        RaiseAppletsChanged();
    }

    /// <summary>
    /// Binds the current display and lighting objects to every live backend. A reconnect swaps
    /// them without stopping the shim, so applets only have to register again after a real loss.
    /// </summary>
    public void SetDevice(DeviceCapabilities capabilities, ILcdDevice? lcd, KeyboardLighting? lighting)
    {
        lock (_gate)
        {
            _capabilities = capabilities;
            _lcd = lcd;
            _lighting = lighting;
            foreach (var entry in _entries.Values)
                entry.Backend.SetDevice(capabilities, lcd, lighting);
        }

        RecordDiagnostic(lcd is { IsOpen: true }
            ? UiLanguage.TFormat($"Host-LCD verfügbar: {lcd.Info}, {capabilities.Display.Width}x{capabilities.Display.Height}")
            : UiLanguage.T("Host-LCD nicht verfügbar"));
    }

    /// <summary>Adds a host-side line to the same diagnostic log the applet calls use.</summary>
    public void RecordDiagnostic(string message)
    {
        if (_disposed)
            return;

        lock (_gate)
        {
            _diagnostics.AppendLine(DateTimeOffset.Now.ToString("HH:mm:ss.fff") + "  " + message);
            if (_diagnostics.Length > 32_000)
                _diagnostics.Remove(0, _diagnostics.Length - 32_000);
        }

        _server?.Record(message);
    }

    /// <summary>Feeds one hardware LCD key edge into the selected applet's SDK button state.</summary>
    public void ReportButton(G19Key key, bool down)
    {
        if (!ToLcdButton(key, out var button))
            return;

        AppletEntry? selected;
        lock (_gate)
        {
            // Only the applet that currently owns the LCD receives SDK button edges. The selected
            // route can stay set after returning to a G19Control page, so check the host gate too.
            if (!_appletWritesAllowed || _foreground.ProcessId <= 0
                || !_entries.TryGetValue(_foreground, out selected))
                return;
        }

        // The backend keeps the polling mask (ReadSoftButtons); the session queues the edge so
        // applets that registered lgLcdOpen.OnSoftbuttonsChanged really receive every key. Call the
        // session outside the host gate: session calls can raise SDK callbacks that re-enter it.
        selected.Backend.ReportButton(button, down);
        selected.Session.ReportButton(button, down);
    }

    public void ReportConnectionLost()
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Values)
                entry.Backend.ReportConnectionLost();
        }
    }

    private void RaiseAppletsChanged() => AppletsChanged?.Invoke();

    /// <summary>
    /// Closes every registered applet that can be managed without elevation: first WM_CLOSE, then
    /// a forced kill, then a job sweep for children. AIDA64 is explicitly excluded. The same job
    /// also handles crashes and task kills of g19control, when this method never gets the chance
    /// to run. Every failure is written to the diagnostics log.
    /// </summary>
    public void CloseManagedApplets()
    {
        int[] pids;
        lock (_gate)
        {
            if (_appletsClosed)
                return;

            _appletsClosed = true;
            pids = ManagedProcessIds.ToArray();
        }

        const int closeGraceMs = 1500;
        var targets = new List<(int ProcessId, Process Process)>();
        var selfContained = 0;

        foreach (var pid in pids)
        {
            if (pid <= 0 || pid == Environment.ProcessId)
                continue;

            if (IsSelfContained(pid, null))
            {
                selfContained++;
                continue;
            }

            try
            {
                var process = Process.GetProcessById(pid);
                if (process.HasExited)
                    process.Dispose();
                else
                    targets.Add((pid, process));
            }
            catch (ArgumentException)
            {
                // Applet exited before the shutdown; no action needed.
            }
            catch (InvalidOperationException)
            {
                // Process exited between lookup and state read.
            }
            catch (Exception ex)
            {
                RecordDiagnostic(UiLanguage.TFormat($"Applet {pid} konnte für das Beenden nicht geöffnet werden: {ex.Message}"));
            }
        }

        foreach (var (processId, process) in targets)
        {
            try
            {
                var window = process.MainWindowHandle;
                if (window == IntPtr.Zero)
                    continue;

                if (!AppletProcessJob.TryPostClose(window, out var error))
                    RecordDiagnostic(UiLanguage.TFormat($"WM_CLOSE an Applet {processId} nicht zustellbar: {error}"));
            }
            catch (Exception ex)
            {
                RecordDiagnostic(UiLanguage.TFormat($"WM_CLOSE an Applet {processId} nicht vorbereitet: {ex.Message}"));
            }
        }

        // Give all windows one shared grace period instead of waiting N times in sequence.
        Parallel.ForEach(targets,
            new ParallelOptions { MaxDegreeOfParallelism = 8 },
            target =>
            {
                try
                {
                    target.Process.WaitForExit(closeGraceMs);
                }
                catch (Exception ex)
                {
                    RecordDiagnostic(UiLanguage.TFormat($"Warten auf Applet {target.ProcessId} fehlgeschlagen: {ex.Message}"));
                }
            });

        var forced = 0;
        var failed = 0;
        foreach (var (processId, process) in targets)
        {
            if (process.HasExited)
                continue;

            try
            {
                process.Kill(entireProcessTree: true);
                forced++;
                RecordDiagnostic(UiLanguage.TFormat($"Applet {processId} nach WM_CLOSE zwangsweise beendet"));
            }
            catch (Exception ex)
            {
                failed++;
                RecordDiagnostic(UiLanguage.TFormat($"Applet {processId} konnte ohne Privilegien nicht beendet werden: {ex.Message}"));
            }
        }

        if (_appletJob is not null && !_appletJob.Terminate(out var jobError))
        {
            failed++;
            RecordDiagnostic(UiLanguage.TFormat($"Applet-Job konnte nicht beendet werden: {jobError}"));
        }

        foreach (var (_, process) in targets)
            process.Dispose();

        RecordDiagnostic(UiLanguage.TFormat($"Applet-Beendigung: {targets.Count - failed} geschlossen, ")
            + UiLanguage.TFormat($"{forced} davon zwangsweise, {selfContained} eigenständig (AIDA64) weiterlaufend, ")
            + UiLanguage.TFormat($"{failed} nicht ohne Privilegien beendbar"));
    }

    private static bool ToLcdButton(G19Key key, out LcdButton button)
    {
        button = key switch
        {
            G19Key.LcdUp => LcdButton.Up,
            G19Key.LcdDown => LcdButton.Down,
            G19Key.LcdLeft => LcdButton.Left,
            G19Key.LcdRight => LcdButton.Right,
            G19Key.LcdMenu => LcdButton.Menu,
            G19Key.LcdBack => LcdButton.Back,
            G19Key.LcdOk => LcdButton.Ok,
            G19Key.LcdSettings => LcdButton.Settings,
            _ => LcdButton.Settings,
        };
        return key is >= G19Key.LcdUp and <= G19Key.LcdSettings;
    }

    public void Stop()
    {
        LgsIpcServer? server;
        List<AppletEntry> entries;
        lock (_gate)
        {
            server = _server;
            _server = null;
            entries = _entries.Values.ToList();
            _entries.Clear();
            _foreground = default;
            _pendingForeground = null;
            _router = null;
        }

        if (server is not null)
        {
            server.ClientProcessObserved -= OnClientProcessObserved;
            server.Dispose();
        }

        foreach (var entry in entries)
        {
            entry.Watch.Cancel();
            entry.Session.ClientDisconnected();
            entry.Shim.Dispose();
            entry.Backend.Dispose();
            entry.Watch.Dispose();
        }

        RaiseAppletsChanged();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        // Normal shutdown reaches this through MainWindow.OnClosed; keeping the call here as well
        // covers every other owner. The guard makes the second call a no-op.
        CloseManagedApplets();
        _disposed = true;
        Stop();
        _appletJob?.Dispose();
        _appletJob = null;
    }

    private sealed class AppletEntry(AppletRoute route, int sequence, G19CompatBackend backend,
        LgsSdkShim shim, LgLcdApiSession session)
    {
        public AppletRoute Route { get; set; } = route;
        public int ProcessId => Route.ProcessId;
        public uint Key => Route.Key;
        public int Sequence { get; } = sequence;
        public G19CompatBackend Backend { get; } = backend;
        public LgsSdkShim Shim { get; } = shim;
        public LgLcdApiSession Session { get; } = session;
        public CancellationTokenSource Watch { get; } = new();
        public bool WatchStarted { get; set; }
        public byte[]? LastFrame { get; set; }
        public byte[]? LastAppletFrame { get; set; }
    }
}
