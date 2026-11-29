using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using G19Control.App.Capture;
using G19Control.App.Container;
using G19Control.App.Input;
using G19Control.App.Layers;
using G19Control.App.Lcd;
using G19Control.App.Localization;
using G19Control.App.Macros;
using G19Control.App.Rendering;
using G19Control.App.Rules;
using G19Control.App.Screens;
using G19Control.App.Shell;
using G19Control.App.Video;
using G19Control.Core;
using G19Control.Core.Actions;
using G19Control.Core.Audio;
using G19Control.Core.Capture;
using G19Control.Core.Devices;
using G19Control.Core.Events;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;
using G19Control.Core.Lighting;
using G19Control.Core.Macros;
using G19Control.LcdSdk;
using G19Control.Core.Monitoring;
using G19Control.Core.Profiles;
using G19Control.Core.StateEngine;
using G19Control.Core.Video;
using Microsoft.Win32;

namespace G19Control.App;

public partial class MainWindow : Window
{
    private static readonly (string Hex, string Label)[] Presets =
    [
        ("7E0015", "Original"),
        ("FFFFFF", UiLanguage.T("Weiß")),
        ("FF0000", UiLanguage.T("Rot")),
        ("00FF00", UiLanguage.T("Grün")),
        ("0000FF", UiLanguage.T("Blau")),
        ("00FFFF", "Cyan"),
        ("FF00FF", "Magenta"),
        ("FF8000", "Orange"),
        ("000000", UiLanguage.T("Aus")),
    ];

    private static readonly TimeSpan RotationInterval = TimeSpan.FromSeconds(8);

    private readonly LcdSceneRenderer _scene = new();
    private readonly LcdFrame _frame = new();
    private readonly SystemMonitor _system = new();

    /// <summary>Legacy LGS compatibility layer living in this process for the whole connection.</summary>
    private readonly LgsAppletHost _lgsApplet = new();

    /// <summary>Last composed BGRA32 frame per applet registration; each entry is a private copy.</summary>
    private readonly Dictionary<(int ProcessId, uint Key), byte[]> _appletFrames = [];

    /// <summary>Registration whose frame is currently shown in the preview.</summary>
    private (int ProcessId, uint Key) _displayedApplet;

    /// <summary>Newest composed BGRA32 frame of the displayed applet.</summary>
    private byte[]? _appletPixels;

    /// <summary>True while the applet is the selected target and owns the LCD through the shim.</summary>
    private bool _appletMode;

    /// <summary>LGS-style settings overlay: 0 = Konfigurieren, 1 = Abbrechen.</summary>
    private bool _lgsConfigureOverlay;
    private int _lgsConfigureSelection;

    /// <summary>Generation that produced the cached frame; zero until the first applet frame.</summary>
    private int _appletGeneration;

    /// <summary>Last foreground registration seen by the UI, used to follow applet switches once.</summary>
    private (int ProcessId, uint Key) _lastForegroundApplet;

    /// <summary>Signature of the current page buttons; frame events must not recreate them.</summary>
    private string _pageButtonSignature = "";

    /// <summary>One discovered applet EXE; an EXE can host several registered identities.</summary>
    private sealed record AppletExecutableItem(
        string Path, string Name, string? LgsId = null, string? FriendlyName = null)
    {
        /// <summary>LGS name when the catalogue provided one, otherwise the file stem.</summary>
        public string Identity => Name;
    }

    private readonly WriteableBitmap _preview =
        new(LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Pbgra32, null);

    private readonly List<ILcdScreen> _screens = [];

    /// <summary>Owns video-widget playback, LCD key targets, seek mode and the media overlay.</summary>
    private readonly VideoPlaybackCoordinator _coordinator = new();

    /// <summary>Reads the Windows master volume so the always-on OSD can follow external changes.</summary>
    private readonly SystemAudioVolume _systemAudio = new();

    /// <summary>
    /// Polls the Windows volume and redraws the OSD. Media keys change the system volume after the
    /// hook has passed them on, so a short interval makes the LCD follow without swallowing them.
    /// </summary>
    private readonly DispatcherTimer _osdTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private int _lastSystemVolume = -1;
    private bool _lastSystemMuted;

    /// <summary>Guards the general settings controls while they are synchronised.</summary>
    private bool _updatingAutostart;
    private bool _updatingLanguage;

#if DEBUG
    /// <summary>Guards the debug-only OSD controls while they are filled from the saved values.</summary>
    private bool _updatingOsd;
#endif

    /// <summary>Window message source used to observe WM_APPCOMMAND from multimedia keys.</summary>
    private HwndSource? _hwndSource;

    /// <summary>Transparent OSD buffer composited onto direct video and screen-mirror frames.</summary>
    private readonly LcdOverlayRenderer _osdRenderer = new();
    private byte[]? _videoOverlay;
    private bool _osdVisible;

    /// <summary>Debounces layout writes after LCD volume changes; no screen rebuild per key.</summary>
    private readonly DispatcherTimer _volumeSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };

    private readonly HashSet<string> _pendingVolumeSaves = new(StringComparer.OrdinalIgnoreCase);

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Refreshes the animated "Laden . . ." text while a layer source is still starting.</summary>
    private readonly DispatcherTimer _layerLoadingTimer =
        new() { Interval = TimeSpan.FromMilliseconds(333) };

    /// <summary>Keeps plugin page layers live without giving them control of the LCD.</summary>
    private readonly DispatcherTimer _layerSourceTimer = new();

    /// <summary>
    /// Fastest refresh a visible layer source needs. It is folded into the single animation timer so
    /// a GIF cannot start a second render loop competing with the active page.
    /// </summary>
    private TimeSpan? _layerRefreshInterval;

    private static readonly bool LayerDiag =
        Environment.GetEnvironmentVariable("G19_LAYER_DIAG") == "1";

    /// <summary>Optional diagnosis log. Inactive unless G19_LAYER_DIAG=1 is set.</summary>
    private static void Diag(string message)
    {
        if (!LayerDiag)
            return;

        try
        {
            File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "g19-layer-diag.log"),
                $"{Environment.TickCount64} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Runs the active page at its own rate (video/GIF/scroll), while <see cref="_tick"/> keeps
    /// clocks and statistics alive. Without this, a video widget would only reach the LCD once a
    /// second no matter how fast its decoder runs.
    /// </summary>
    private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(33) };

    /// <summary>Drives the one host-wide longpress threshold for all plugin input receivers.</summary>
    private readonly DispatcherTimer _longPressTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    /// <summary>Host services shared by all loaded plugins; never visible to plugin code.</summary>
    private readonly PluginRuntime _pluginRuntime;

    /// <summary>UI-thread renderer for card-independent layers, composited into every LCD mode.</summary>
    private readonly GlobalLayerCompositor _globalLayers = new();

    /// <summary>User-owned layer catalog; plugins and applets are only sources for it.</summary>
    private readonly GlobalLayerConfig _layerConfig;
    private readonly LayerSourceCapture _layerSourceCapture = new();
    private LayerManager _layerManager = null!;
    private LayerManagerWindow? _layerWindow;

    /// <summary>
    /// One central engine for all automation. Fachmodules only register capabilities; they never
    /// run a second rule interpreter.
    /// </summary>
    private readonly StateEngine _stateEngine;
    private StateEngineHostAdapter? _stateAdapter;
    private RuleEditorWindow? _ruleWindow;
    private FlowEditorWindow? _flowWindow;

    private string? _lastEventPage;
    private string? _lastEventProfile;


    private readonly DispatcherTimer _brightnessTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _keyBrightnessTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>
    /// Waits a moment after the last M-key transition before acting, so a key that bounces does
    /// not step through several profiles.
    /// </summary>
    private readonly DispatcherTimer _mKeyTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };

    /// <summary>
    /// Repeats held LCD volume/seek keys. The firmware reports only the first key-down, so the
    /// pulse train is produced locally and throttled by <see cref="LcdKeyRepeat"/>.
    /// </summary>
    private readonly LcdKeyRepeat _keyRepeat = new();

    /// <summary>
    /// Suppresses the LcdOk down that the rocker can report when LcdDown springs back through the
    /// centre on release. Without this guard a long volume-down press looks like a play/pause press.
    /// </summary>
    private readonly LcdOneShotGuard _lcdOneShotGuard = new();

    private readonly DispatcherTimer _keyRepeatTimer =
        new() { Interval = TimeSpan.FromMilliseconds(40) };

    /// <summary>Gives up waiting for a profile number when nothing is typed for a few seconds.</summary>
    private readonly DispatcherTimer _gotoTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>Drives the M-LED animation; the interval is set per step from the sequence.</summary>
    private readonly DispatcherTimer _ledTimer = new();

    /// <summary>Refreshes the LCD while the onboard pattern test publishes progress.</summary>
    private readonly DispatcherTimer _onboardTestTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private static readonly Brush LampOn = Freeze(Color.FromRgb(0x4F, 0xC3, 0xF7));
    private static readonly Brush LampOff = Freeze(Color.FromRgb(0x26, 0x26, 0x2C));

    private readonly KeyboardHook _keyboardHook;
    private readonly GKeyFunctionKeyGuard _functionKeyGuard;

    private readonly MacroLibrary _macros;
    private readonly MacroPlayer _macroPlayer = new();
    private readonly HotkeyManager _hotkeys;
    private readonly TrayIcon _tray;

    private MacroWindow? _macroEditor;
    private LcdEditorWindow? _lcdEditor;
    private ContainerWindow? _containerWindow;
    private bool _updatingActionEditor;
    private bool _updatingKeyBrightness;
    private int _pendingKeyBrightness = -1;

    private readonly byte[] _previewPixels = new byte[LcdFrame.Width * LcdFrame.Height * 4];
    private readonly List<string> _keyLog = [];

    private readonly ScreenMirror _mirror = new();
    private readonly byte[] _mirrorPixels = new byte[LcdFrame.Width * LcdFrame.Height * 4];
    private readonly DispatcherTimer _mirrorStats = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>
    /// Watches the link. USB devices vanish during standby and come back as new nodes, so the
    /// old handles are useless afterwards - only a fresh open brings the LCD back.
    /// </summary>
    private readonly DispatcherTimer _reconnectTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    private bool _recovering;
    private bool _recoverPending;
    private bool _mirrorResumePending;
    private long _lastLgsStopAttempt;
    private bool _mirrorWanted;
    private CaptureKind _mirrorKind = CaptureKind.Screen;
    private IntPtr _mirrorWindow;
    private MonitorTarget? _mirrorMonitor;
    private bool _mirrorPark;
    private int _mirrorFps = 10;
    private MirrorMethod _mirrorMethod = MirrorMethod.Auto;
    private IntPtr _parkedWindow;
    private DesktopCapture.WindowPosition _parkedPosition;

    private readonly VideoMirror _video = new();

    /// <summary>Optional host audio of the directly selected file, exclusive with widget audio.</summary>
    private HostAudioOutput? _videoAudio;
    private string _videoAudioNote = "";

    private readonly byte[] _videoPixels = new byte[LcdFrame.Width * LcdFrame.Height * 4];
    private readonly DispatcherTimer _videoStats = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool _videoWanted;
    private string? _videoPath;
    private bool _videoLoop = true;
    private int _videoFps = 30;
    private long _videoStatsFrames;
    private DateTimeOffset _videoStatsAt = DateTimeOffset.Now;

    private readonly ProfileSettings _profiles;

    private readonly LcdTransportKind _lcdTransport;
    private G19Device? _device;
    private ILcdOutput? _display;
    private string? _sdkError;
    private DeviceUiPolicy _deviceUi = DeviceUiPolicy.For(DeviceProfiles.G19);

    /// <summary>M-keys that define the active profile (1 = M1, 2 = M2, 4 = M3); -1 = M-LEDs off.</summary>
    private bool _mLedOn = true;
    private G19Key _pendingMKey = G19Key.None;

    /// <summary>Steps of the repeating M-LED animation; rebuilt on every profile change.</summary>
    private LedStep[] _ledSequence = [];
    private int _ledStepIndex;
    private bool _ledRunning;
    private int _ledNumber = 1;

    private string? _gotoDigits;
    private bool _updatingProfileList;
    private string _backlightHex = "7E0015";
    private string _lcdSummary = "–";
    private string? _lcdDriverTip;
    private string? _lcdInterfacePath;
    private string _lightingSummary = "–";
    private string _lastKeyText = "–";

    private int _pendingBrightness = -1;
    private string? _profileSaveError;
    private int _screenIndex;
    private bool _autoRotate = true;
    private bool _manualFrame;
    private DateTimeOffset _lastRotation = DateTimeOffset.Now;

    private long _statsWindowSent;
    private DateTimeOffset _statsWindowStart = DateTimeOffset.Now;
    private double _measuredFps;

    public MainWindow(LcdTransportKind lcdTransport = LcdTransportKind.Auto,
        string? languageOverride = null)
    {
        _lcdTransport = lcdTransport;

        InitializeComponent();
        InitializeInfoCards();

#if !DEBUG
        // Diagnostic LCD patterns, the profile container, the onboard test and the key log are
        // development aids and must not appear in a release build.
        TestPatternButton.Visibility = Visibility.Collapsed;
        BlackButton.Visibility = Visibility.Collapsed;
        ContainerButton.Visibility = Visibility.Collapsed;
        OnboardTestButton.Visibility = Visibility.Collapsed;
        KeyDiagnosticsCard.Visibility = Visibility.Collapsed;
#else
        // LED timing and the number probe are debug-only inspection aids.
        LedTimingDebugPanel.Visibility = Visibility.Visible;
        LedProbeDebugPanel.Visibility = Visibility.Visible;
#endif

        _updatingAutostart = true;
        AutostartCheck.IsChecked = Autostart.IsEnabled;
        _updatingAutostart = false;
        AutostartStatus.Text = Autostart.IsEnabled ? UiLanguage.T("aktiv") : UiLanguage.T("aus");
        AutostartStatus.ToolTip = Autostart.ExecutablePath;

        _updatingLanguage = true;
        LanguageSelect.SelectedIndex = UiLanguage.Current == UiLanguage.English ? 1 : 0;
        _updatingLanguage = false;

        // The shim belongs to the process, not to one device connection. Start its IPC endpoint
        // here so applets can reach it for the whole lifetime of g19control, even during a
        // reconnect. A real LCD is bound in Connect() and after every later attach.
        _lgsApplet.Start(
            DeviceProfiles.Resolve(DeviceIds.LogitechVendorId, 0xFFFF),
            Environment.GetEnvironmentVariable("G19_LGS_IPC_LOG"));
        _lgsApplet.FrameArrived += OnAppletFrame;
        _lgsApplet.AppletsChanged += OnAppletsChanged;

#if DEBUG
        _profiles = ProfileStore.Load(null, out var profileWarning);
#else
        // Release ignores any OSD choice a Debug build has written to profiles.json.
        _profiles = ProfileStore.Load(null, out var profileWarning, enforceFixedOsd: true);
#endif

        // An installer-supplied language is applied once and persisted for later starts.
        if (languageOverride is not null && UiLanguage.Normalize(languageOverride) is { } requested
            && requested != _profiles.Language)
        {
            _profiles.Language = requested;
            ProfileStore.TrySave(_profiles, out _);
        }
        _profiles.Language = UiLanguage.Current;

        _macros = MacroStore.Load(null, out var macroWarning);
        _keyboardHook = new KeyboardHook(OnKeyboardHookKey);
        _functionKeyGuard = new GKeyFunctionKeyGuard(IsMacroBoundFunctionKey);
        _pluginRuntime = new PluginRuntime(
            invalidateRender: () => Dispatcher.InvokeAsync(RenderScreen),
            reportError: message => Dispatcher.InvokeAsync(() =>
                AddKeyLog($"{DateTimeOffset.Now:HH:mm:ss.fff}  Plugin-API: {message}")),
            cardLayerAction: request => Dispatcher.InvokeAsync(() => ApplyCardLayerAction(request)));

        // The engine is host-owned and starts with its own configuration. Context facts come from
        // the live plugin runtime, so conditions see the current profile, page and LCD state.
        _stateEngine = new StateEngine(null, () =>
            _stateAdapter?.CreateContext() ?? EngineContext.Empty);
        _stateAdapter = new StateEngineHostAdapter(
            _stateEngine,
            _pluginRuntime,
            StartMacroByName,
            request => Dispatcher.InvokeAsync(() => ApplyCardLayerAction(request)),
            () => { Dispatcher.InvokeAsync(RenderScreen); });

        var layerConfig = LayerEventConfig.Load(out var layerWarning);
        var rules = layerConfig.BuildRules(out var ruleWarnings);
        _pluginRuntime.SetRules(rules);
        if (layerWarning is not null || ruleWarnings.Count > 0)
            AddKeyLog(UiLanguage.TFormat($"{DateTimeOffset.Now:HH:mm:ss.fff}  Layer-Regeln: {layerWarning ?? string.Join("; ", ruleWarnings)}"));

        _layerConfig = GlobalLayerConfig.Load(out var layerConfigWarning);
        if (layerConfigWarning is not null)
            AddKeyLog(UiLanguage.TFormat($"{DateTimeOffset.Now:HH:mm:ss.fff}  Layer-Datei: {layerConfigWarning}"));

        _hotkeys = new HotkeyManager();
        _tray = new TrayIcon(Autostart.IsEnabled);
        _tray.OpenRequested += () => Dispatcher.Invoke(RestoreFromTray);
        _tray.EditorRequested += () => Dispatcher.Invoke(OpenMacroEditor);
        _tray.ExitRequested += () => Dispatcher.Invoke(Close);
        _tray.AutostartChanged += enabled => Dispatcher.Invoke(() => ApplyAutostart(enabled));

        _macroPlayer.Finished += OnMacroFinished;
        _coordinator.VolumeChanged += OnWidgetVolumeChanged;
        _coordinator.AudioStarting += OnWidgetAudioStarting;
        _volumeSaveTimer.Tick += OnVolumeSaveTick;

        // Capture threads read only the cached pixels; WPF rendering stays on the UI thread. Mirror,
        // video and applet frames are already copied before the composer runs, so they can take the
        // full background/foreground path without touching their original buffers.
        _video.SetOverlayProvider(() => _videoOverlay);
        _video.SetGlobalLayerComposer(_globalLayers.ComposeAll);
        _video.SeekLanded += position => _videoAudio?.Seek(position);
        _mirror.SetOverlayProvider(() => _videoOverlay);
        _mirror.SetGlobalLayerComposer(_globalLayers.ComposeAll);
        _lgsApplet.SourcedFrameComposer = _globalLayers.ComposeAll;

        LcdPreview.Source = _preview;
        BuildPresets();
        RefreshScreens();
        RestoreLastPage();

        _layerManager = new LayerManager(
            _layerConfig,
            _pluginRuntime.GlobalLayers,
            _pluginRuntime.PluginLayers,
            _layerSourceCapture,
            name => _screens.FirstOrDefault(screen =>
                string.Equals(screen.Title, name, StringComparison.OrdinalIgnoreCase)),
            name => _lgsApplet.TryGetAppletFrame(name, out var frame) ? frame : null,
            message => AddKeyLog($"{DateTimeOffset.Now:HH:mm:ss.fff}  {message}"));

        _mirrorStats.Tick += OnMirrorStats;
        _videoStats.Tick += OnVideoStats;

        foreach (var fps in new[] { 5, 10, 15, 20, 24, 25, 30, 50, 60 })
            CaptureFps.Items.Add(fps);

        CaptureFps.SelectedItem = 10;

        foreach (var fps in new[] { 5, 10, 15, 20, 24, 25, 30, 50, 60 })
            VideoFps.Items.Add(fps);

        VideoFps.SelectedItem = 30;

        foreach (var method in new[] { UiLanguage.T("Automatisch"), "GDI", "Desktop Duplication" })
            CaptureMethod.Items.Add(method);

        CaptureMethod.SelectedIndex = 0;
        RefreshCaptureTargets();

        for (var i = 1; i <= 12; i++)
            GKeySelect.Items.Add("G" + i);

        foreach (var kind in new[] { UiLanguage.T("Nichts"), UiLanguage.T("Makro"), UiLanguage.T("Tasten senden"), UiLanguage.T("Profil"), UiLanguage.T("Programm"), UiLanguage.T("Ebene"), UiLanguage.T("Karte") })
            ActionKindSelect.Items.Add(kind);

        foreach (var repeat in new[] { UiLanguage.T("wie Makro"), UiLanguage.T("einmalig"), UiLanguage.T("x-mal"), UiLanguage.T("unbegrenzt") })
            ActionRepeatMode.Items.Add(repeat);

        ActionRepeatMode.SelectedIndex = 0;

        foreach (var operation in new[] { UiLanguage.T("umschalten"), UiLanguage.T("zeigen"), UiLanguage.T("verstecken") })
            ActionLayerOp.Items.Add(operation);

        ActionLayerOp.SelectedIndex = 0;
        GKeySelect.SelectedIndex = 0;

        _backlightHex = ActiveProfile.Backlight;
        BacklightWheel.ColorChanged += OnBacklightWheelColorChanged;
        SyncBacklightWheel(_backlightHex);
        ProfileName.Text = ActiveProfile.Name;

        _updatingKeyBrightness = true;
        KeyBrightness.Value = ActiveProfile.KeyBrightness;
        KeyBrightnessLabel.Text = $"{ActiveProfile.KeyBrightness} %";
        _updatingKeyBrightness = false;
        // Screens are loaded later in OnLoaded, so do not render here - just seed the overlay.
#if DEBUG
        // Debug builds may override source and duration from profiles.json via the hidden card.
        _updatingOsd = true;
        OsdSource.SelectedIndex = _profiles.OsdVolumeSource switch
        {
            LcdVolumeSource.Windows => 1,
            LcdVolumeSource.Both => 2,
            _ => 0,
        };
        OsdDuration.Value = Math.Clamp(_profiles.OsdDurationMs / 1000.0, 0.6, 10);
        OsdDurationLabel.Text = $"{OsdDuration.Value:0.0} s".Replace('.', ',');
        _updatingOsd = false;
        _coordinator.Overlay.Source = _profiles.OsdVolumeSource;
        _coordinator.Overlay.Duration = TimeSpan.FromMilliseconds(_profiles.OsdDurationMs);
#else
        // Release is fixed to Video/3 s and ignores any value a Debug build has saved.
        _coordinator.Overlay.Source = LcdMediaOverlay.DefaultSource;
        _coordinator.Overlay.Duration = LcdMediaOverlay.DefaultDuration;
#endif

        RefreshProfileList();
        RefreshGKeyList();
        RefreshLedTimingBoxes();
        LedProbeResult.Text = UiLanguage.T("0–15 eingeben");
        if (profileWarning is not null)
            ProfileStatus.Text = profileWarning;
        if (macroWarning is not null)
            ActionStatus.Text = macroWarning;

        _tick.Tick += OnTick;
        _layerLoadingTimer.Tick += OnLayerSourceTick;
        _layerSourceTimer.Tick += OnLayerSourceTick;
        _osdTimer.Tick += OnOsdTick;
        _animation.Tick += OnAnimationTick;
        _longPressTimer.Tick += OnLongPressTick;
        _longPressTimer.Start();
        _brightnessTimer.Tick += OnBrightnessTick;
        _keyBrightnessTimer.Tick += OnKeyBrightnessTick;
        _mKeyTimer.Tick += OnMKeyTick;
        _keyRepeatTimer.Tick += OnKeyRepeatTick;
        _gotoTimer.Tick += OnGotoTimeout;
        _ledTimer.Tick += OnLedTick;
        _onboardTestTimer.Tick += OnOnboardTestTick;
        _reconnectTimer.Tick += OnReconnectTick;

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>The profile whose colour, brightness and key map are currently active.</summary>
    private Profile ActiveProfile => _profiles.Active ?? _profiles.Profiles[0];

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // The hook serves both the profile-number jump and the G-key F-key suppression, so it
        // belongs to the whole app lifetime, not only to the jump mode.
        _keyboardHook.Install();

        // Multimedia keys are often delivered as WM_APPCOMMAND to the foreground window instead
        // of (or in addition to) a VK code in the low-level hook. Observe both, never swallow.
        if (_hwndSource is null)
        {
            _hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _hwndSource?.AddHook(OnWindowMessage);
        }

        Connect();
        StartAllAvailableApplets();
        ReloadHotkeys();
        _tick.Start();
        _osdTimer.Start();
        RefreshSystemVolume(show: false);
        _reconnectTimer.Start();

        RefreshBridgeSettings();
        MaybeAskBridgeOnFirstStart();

        // Windows sends this right after waking up; the USB handles below are dead by then even
        // if they still look open, so the connection is rebuilt unconditionally.
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    /// <summary>
    /// Opens everything and returns true when the LCD node is usable. Called at startup, by the
    /// "Neu verbinden" button, and by the reconnect watchdog after standby.
    /// </summary>
    private bool Connect()
    {
        StopMirror(render: false, keepIntent: true);

        // libusbK is the standard display transport. Auto uses the direct libusbK writer and
        // reads the LCD navigation keys from its 0x81 endpoint, so an LCore SDK client must not
        // shadow it. The SDK or the direct LGPBTDD writer remain fallbacks when no libusbK
        // display is available; an explicit libusbK switch excludes both.
        string? sdkError = null;
        var useDirectLibusbK = _lcdTransport == LcdTransportKind.LibusbK
            || (_lcdTransport == LcdTransportKind.Auto && LibusbKDevice.IsPresent);
        var sdk = useDirectLibusbK ? null : LgsLcdOutput.TryCreate(out sdkError);
        _sdkError = sdk?.DllPath;

        _display?.Dispose();
        if (sdk is not null)
        {
            _display = sdk;
            sdk.LcdKeyChanged += OnKeyChanged;
            sdk.Lost += OnDisplayLost;
        }
        else
        {
            _display = null;
            _sdkError = sdkError;
        }

        // LGS and its legacy applets have no place while g19control runs, in every mode.
        EnsureLgsStopped(force: true);

        _device?.Dispose();
        _device = G19Device.Open(_lcdTransport);
        _device.Lost += OnDeviceLost;

        // The shell reads one capability-driven policy instead of testing model names. An
        // unavailable device gets the explicit unknown profile, so no dead controls are shown.
        ApplyDeviceUi(DeviceUiPolicy.For(ResolveConnectedCapabilities()));

        if (_device.HasKeyInput)
        {
            _device.KeyChanged += OnKeyChanged;
            try
            {
                // The SDK supplies the same seven keys; avoid duplicate events when both
                // sources happen to be available (Auto falling back to libusbK with LCore up).
                _device.StartKeyMonitor(includeLcdNavKeys: sdk is null);
            }
            catch (InvalidOperationException)
            {
                // reader already running
            }
        }

        if (_device.Lighting is { } lighting)
        {
            _lightingSummary = lighting.Collection;
            ColorStatus.Text = UiLanguage.T("bereit");
        }
        else
        {
            _lightingSummary = UiLanguage.T("nicht verfügbar");
            ColorStatus.Text = UiLanguage.T("keine HID-Verbindung");
        }

        ColorStatus.Text = _device.HasLighting ? UiLanguage.T("bereit") : UiLanguage.T("keine HID-Verbindung");

        AttachLcd();

        RefreshStatusLine();
        _lastRotation = DateTimeOffset.Now;
        _manualFrame = false;
        LeaveAppletMode();

        // Rebind the permanent shim to the display this connection actually opened. Never offer
        // an applet a pipe backed by a null LCD: Init would fail with a misleading device error.
        _lgsApplet.RecordDiagnostic(
            UiLanguage.TFormat($"Connect: LCD={(_device.Lcd is { IsOpen: true } ? UiLanguage.T("offen") : UiLanguage.T("fehlt"))}, Transport={_device.LcdTransport}"));
        _lgsApplet.SetDevice(ResolveConnectedCapabilities(), _device.Lcd, _device.Lighting);

        ApplyProfile(_profiles.ActiveId, persist: false);
        UpdateStats();

        return _display is not null;
    }

    /// <summary>
    /// Selects the capability profile of the hardware currently reachable. The app still opens
    /// G19 interfaces only; an absent device resolves to Unknown so the shell does not offer
    /// functions that cannot exist. No model-name branching lives in the UI.
    /// </summary>
    private DeviceCapabilities ResolveConnectedCapabilities()
    {
        if (_display is not null || _device is { HasAny: true } || G19Device.IsPresentFor(_lcdTransport))
            return DeviceProfiles.G19;

        return DeviceProfiles.Resolve(DeviceIds.LogitechVendorId, 0xFFFF);
    }

    /// <summary>Applies one device-driven policy to the shell.</summary>
    private void ApplyDeviceUi(DeviceUiPolicy policy)
    {
        _deviceUi = policy;

        DisplayPanel.Visibility = Visible(policy.ShowDisplay);
        LcdTitle.Text = policy.ShowDisplay
            ? $"LCD {policy.DisplayWidth} × {policy.DisplayHeight}"
            : UiLanguage.T("Kein LCD verfügbar");
        LcdPreview.Width = Math.Max(1, policy.DisplayWidth);
        LcdPreview.Height = Math.Max(1, policy.DisplayHeight);
        LcdActionsPanel.Visibility = Visible(policy.ShowDisplay);
        LcdEditorButton.Visibility = Visible(policy.ShowLcdEditor);
#if DEBUG
        OnboardTestButton.Visibility = Visible(policy.ShowOnboard);
#else
        OnboardTestButton.Visibility = Visibility.Collapsed;
#endif
        LcdButtonHint.Visibility = Visible(policy.ShowLcdButtonsHint);
#if DEBUG
        OsdSection.Visibility = Visible(policy.ShowDisplay);
        LcdSettingsHint.Visibility = Visible(policy.ShowLcdButtonsHint);
#else
        OsdSection.Visibility = Visibility.Collapsed;
        LcdSettingsHint.Visibility = Visibility.Collapsed;
#endif
        CaptureSection.Visibility = Visible(policy.ShowCapture);
        ExternalDisplayCard.Visibility = Visible(policy.ShowDisplay || policy.ShowCapture);
        ExternalSourceVideo.IsEnabled = policy.ShowDisplay;
        ExternalSourceScreen.IsEnabled = policy.ShowCapture;
        if (!policy.ShowDisplay && policy.ShowCapture)
            ExternalSourceScreen.IsChecked = true;
        else if (policy.ShowDisplay && !policy.ShowCapture)
            ExternalSourceVideo.IsChecked = true;
        ApplyExternalSourceVisibility();

        BacklightCard.Visibility = Visible(policy.ShowBacklightCard);
        ColorPanel.Visibility = Visible(policy.ShowRgbPicker);
        FixedBacklightHint.Visibility = Visible(policy.ShowFixedBacklightHint);
        // LCD brightness is edited directly on the settings page in both builds. The redundant
        // RGB multiplier remains a debug-only inspection control.
        DisplayBrightnessCard.Visibility = Visible(policy.ShowDisplayBrightness);
#if DEBUG
        KeyBrightnessCard.Visibility = Visible(policy.ShowKeyBrightness);
#else
        KeyBrightnessCard.Visibility = Visibility.Collapsed;
#endif

        GKeyCard.Visibility = Visible(policy.ShowGKeys);
        ModeLedCard.Visibility = Visible(policy.ShowModeKeys);
        ProfileCard.Visibility = Visible(policy.ShowGKeys || policy.ShowModeKeys);
        DisplayPanel.ToolTip = policy.Summary;
        // Externe neu laden covers plugins as well, so it stays available on every device.

        // Applet registrations are page buttons, so the buttons follow the same policy.
        BuildPageButtons(force: true);
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows only the settings matching the selected external display source.</summary>
    private void ApplyExternalSourceVisibility()
    {
        // IsChecked="True" fires before the later panels exist during InitializeComponent.
        if (ExternalVideoPanel is null || ExternalCapturePanel is null)
            return;

        ExternalVideoPanel.Visibility =
            Visible(ExternalSourceVideo.IsChecked == true && _deviceUi.ShowDisplay);
        ExternalCapturePanel.Visibility =
            Visible(ExternalSourceScreen.IsChecked == true && _deviceUi.ShowCapture);
    }

    private void OnExternalSourceChanged(object sender, RoutedEventArgs e) =>
        ApplyExternalSourceVisibility();

    /// <summary>Builds the frame pump for the LCD node that is currently open.</summary>
    private void AttachLcd()
    {
        if (_display is LgsLcdOutput sdk)
        {
            _lcdSummary = "LCore SDK";
            _lcdInterfacePath = sdk.DllPath;
#if DEBUG
            _lcdDriverTip = $"LCore-SDK\n{sdk.DllPath}";
            LcdStatus.Text = _lcdDriverTip;
#else
            _lcdDriverTip = "LCore-SDK";
            LcdStatus.Text = string.Empty;
#endif
            return;
        }

        if (_device?.Lcd is not { IsOpen: true } lcd)
        {
            _lcdSummary = UiLanguage.T("nicht verfügbar");
            _lcdDriverTip = null;
            _lcdInterfacePath = null;
            LcdStatus.Text = LgsGuard.IsRunning()
                ? UiLanguage.T("LCD nicht verfügbar · LGS läuft noch und hält das Display. Automatisches Beenden ist aktiv; klappt es nicht, läuft LGS als Administrator.")
                : UiLanguage.T("LCD nicht verfügbar (läuft LGS noch?)");
            return;
        }

        var transport = _device.LcdTransport == LcdTransportKind.LibusbK
            ? _lcdTransport == LcdTransportKind.Auto
                ? UiLanguage.T("libusbK (Standard)")
                : "libusbK"
            : "LGPBTDD (Fallback)";
        _lcdSummary = $"{transport} · {lcd.Info}";
        _lcdInterfacePath = lcd.InterfacePath;
#if DEBUG
        _lcdDriverTip = $"{_lcdSummary}\n{lcd.InterfacePath}";
        LcdStatus.Text = _lcdDriverTip;
#else
        _lcdDriverTip = transport;
        LcdStatus.Text = string.Empty;
#endif

        // The old pump belongs to the old node and must not outlive it.
        _display?.Dispose();
        _display = new LcdDisplay(lcd);
        _display.Lost += OnDisplayLost;
    }

    // ---- reconnect -------------------------------------------------------------------------

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            // Runs before Windows powers the USB controllers down. Closing the handles here is
            // what keeps the LCD driver out of the suspend/resume transition.
            Dispatcher.BeginInvoke(SuspendForSleep);
            return;
        }

        if (e.Mode != PowerModes.Resume)
            return;

        // Not on the SystemEvents thread: reconnecting joins worker threads and touches WPF.
        // The delay matters - the GPU and the USB stack are not ready when Windows raises Resume.
        Dispatcher.BeginInvoke(() => ScheduleRecover(UiLanguage.T("System aufgeweckt"), 2500));
    }

    /// <summary>
    /// Releases the device and stops all timers before the machine sleeps. Writing to the LCD or
    /// probing for it while Windows is powering the USB stack down can take the whole system with
    /// it, so the app becomes completely passive until Resume arrives.
    /// </summary>
    private void SuspendForSleep()
    {
        _mirror.Suspend();
        DestroyConnection();

        _tick.Stop();
        _longPressTimer.Stop();
        _pluginRuntime.KeyTracker.Reset();
        _reconnectTimer.Stop();

        CaptureStatus.Text = _mirrorWanted
            ? UiLanguage.T("Ruhezustand · Aufnahme pausiert")
            : CaptureStatus.Text;
        StatusBar.Text = UiLanguage.T("Ruhezustand · Verbindung getrennt");
    }

    /// <summary>Runs <see cref="Recover"/> once after a delay, coalescing repeated events.</summary>
    private void ScheduleRecover(string reason, int delayMs)
    {
        if (_recoverPending)
            return;

        _recoverPending = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _recoverPending = false;
            Recover(reason);
        };
        timer.Start();
    }

    /// <summary>
    /// A resolution or monitor change invalidates the Desktop-Duplication output; the object stays
    /// alive but delivers stale pictures. Rebuilding it is cheap, so the button is simply pressed.
    /// </summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        RefreshCaptureTargets();

        if (!_mirror.IsSuspended)
            _mirror.Reset();

        CaptureStatus.Text = _mirror.IsRunning
            ? UiLanguage.T("Bildschirm geändert · Aufnahme wird neu aufgebaut")
            : CaptureStatus.Text;
    });

    /// <summary>
    /// The secure desktop is not capturable and repeatedly creating DXGI outputs there is
    /// pointless. While locked or disconnected the mirror is suspended; after unlock it gets one
    /// delayed rebuild instead of an immediate reset.
    /// </summary>
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock
            or SessionSwitchReason.SessionLogoff
            or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect)
        {
            Dispatcher.BeginInvoke(() =>
            {
                _mirror.Suspend();
                CaptureStatus.Text = _mirror.IsRunning
                    ? UiLanguage.T("Sitzung gesperrt · Aufnahme pausiert")
                    : CaptureStatus.Text;
            });
            return;
        }

        if (e.Reason is SessionSwitchReason.SessionUnlock
            or SessionSwitchReason.SessionLogon
            or SessionSwitchReason.ConsoleConnect
            or SessionSwitchReason.RemoteConnect)
            Dispatcher.BeginInvoke(ScheduleMirrorResume);
    }

    /// <summary>Rebuilds the mirror once after the desktop is usable again.</summary>
    private void ScheduleMirrorResume()
    {
        if (_mirrorResumePending)
            return;

        _mirrorResumePending = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _mirrorResumePending = false;

            if (!_mirrorWanted)
                return;

            if (_mirror.IsRunning)
            {
                _mirror.Resume();
                CaptureStatus.Text = UiLanguage.T("Sitzung zurück · Aufnahme wird neu aufgebaut");
            }
            else
            {
                ResumeMirror();
            }
        };
        timer.Start();
    }

    private void OnDeviceLost()
    {
        _lgsApplet.RecordDiagnostic(UiLanguage.T("Host: Gerät meldet Verbindungsverlust"));
        Dispatcher.BeginInvoke(() => Recover(UiLanguage.T("Tastatur meldet sich nicht mehr")));
    }

    private void OnDisplayLost(ILcdOutput display)
    {
        _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"Host: LCD meldet Verbindungsverlust: {display.LastError}"));
        Dispatcher.BeginInvoke(() => Recover(UiLanguage.T("LCD antwortet nicht mehr")));
    }

    /// <summary>
    /// Throws the old objects away and opens everything again. The mirror is remembered and
    /// restarted once the LCD is back, so a standby does not silently end with the clock screen.
    /// </summary>
    private void Recover(string reason)
    {
        if (_recovering)
            return;

        _lgsApplet.RecordDiagnostic($"Recover: {reason}");
        _recovering = true;

        // Both timers are stopped by SuspendForSleep; a resume has to revive them even when the
        // keyboard is not back yet, otherwise nothing would ever retry.
        _tick.Start();
        _longPressTimer.Start();
        _reconnectTimer.Start();

        try
        {
            _mirrorWanted |= _mirror.IsRunning;

            DestroyConnection();

            StatusBar.Text = UiLanguage.TFormat($"{reason} · verbinde neu …");
            var connected = Connect();

            if (!connected)
                StatusBar.Text = UiLanguage.TFormat($"{reason} · Tastatur nicht gefunden, suche weiter …");

            if (connected)
            {
                ResumeMirror();
                ResumeVideo();
            }
        }
        finally
        {
            _recovering = false;
        }
    }

    private void DestroyConnection()
    {
        // The IPC endpoint is process-wide and must not disappear during a reconnect. Clear the
        // stale hardware binding instead; an active applet gets an explicit connection loss.
        // Its last frame must not survive as a live target on a device that is gone.
        LeaveAppletMode();
        _appletPixels = null;
        _appletGeneration = 0;
        _appletFrames.Clear();
        _displayedApplet = default;
        _lastForegroundApplet = default;
        _lgsApplet.SetDevice(ResolveConnectedCapabilities(), null, null);
        StopMirror(render: false, keepIntent: true);
        StopVideo(render: false, keepIntent: true);
        _coordinator.StopAll(); // no orphaned audio while the keyboard is away

        if (_display is not null)
        {
            _display.Lost -= OnDisplayLost;
            _display.Dispose();
            _display = null;
        }

        _device?.Dispose();
        _device = null;
        _lcdInterfacePath = null;
    }

    /// <summary>
    /// Runs every three seconds. Picks the keyboard up when it comes back on its own (replug,
    /// standby without a resume event) and retries the LCD node while LGS still holds it.
    /// </summary>
    private void OnReconnectTick(object? sender, EventArgs e)
    {
        if (_recovering)
            return;

        // LGS may be started after this app; take the display back without waiting for a click.
        EnsureLgsStopped();

        if (_device is null || !_device.HasAny)
        {
            if (!G19Device.IsPresentFor(_lcdTransport))
                return;

            Recover(UiLanguage.T("Tastatur gefunden"));
            return;
        }

        // Handles can look open after the device node vanished; the interface list is the only
        // reliable answer.
        if (_device.HasLcd && !G19Device.IsLcdPresent(_lcdTransport))
        {
            Recover(UiLanguage.T("Tastatur wurde getrennt"));
            return;
        }

        // Everything else works but the LCD is taken: retry only that node instead of tearing
        // down the keyboard connection every few seconds.
        if (!_device.HasLcd && G19Device.IsLcdPresent(_lcdTransport) && _device.TryAttachLcd())
        {
            AttachLcd();
            _lgsApplet.RecordDiagnostic(UiLanguage.T("Reconnect: LCD nachträglich verbunden"));
            _lgsApplet.SetDevice(ResolveConnectedCapabilities(), _device.Lcd, _device.Lighting);

            // StartKeyMonitor already ran when the app opened without a display. The late LCD
            // needs its own interrupt-IN reader; otherwise its keys stay silent until a full
            // reconnect (often only the next app start) starts one.
            if (_display is not LgsLcdOutput)
                _device.StartLcdNavKeyMonitor();

            ApplyProfile(_profiles.ActiveId, persist: false);
            SyncPluginInputRouting();
            RefreshStatusLine();
            LcdStatus.Text = string.Empty;
            ResumeMirror();
        }
    }

    /// <summary>
    /// Ends LGS and all of its legacy applets while g19control is active. Applets served by our
    /// own shim are spared because killing them would only destroy their session. Attempts are
    /// throttled so a protected process is reported instead of being killed every three seconds.
    /// </summary>
    private void EnsureLgsStopped(bool force = false)
    {
        var now = Environment.TickCount64;

        if (!force && now - _lastLgsStopAttempt < 10_000)
            return;

        var keepAlive = _lgsApplet.ManagedProcessIds;
        if (!LgsGuard.IsRunning(keepAlive))
            return;

        _lastLgsStopAttempt = now;
        var result = LgsGuard.Stop(800, keepAlive);

        if (result.AnyStopped)
        {
            LcdStatus.Text = LgsStoppedText(result.Stopped);
            StatusBar.Text = UiLanguage.T("Logitech Gaming Software beendet");
        }
        else if (result.Failed.Count > 0)
        {
            LcdStatus.Text = UiLanguage.TFormat($"LGS läuft weiter (evtl. als Administrator): {result.Failed[0]}");
        }
    }

    private static string LgsStoppedText(int count) =>
        UiLanguage.TFormat($"LGS und Applets beendet ({count} Prozess(e)) · LCD wird übernommen");

#if DEBUG
    /// <summary>Debug-only: pushes the OSD controls into the overlay and persists them.</summary>
    private void ApplyOsdSettings()
    {
        if (_updatingOsd)
            return;

        _profiles.OsdVolumeSource = OsdSource.SelectedIndex switch
        {
            1 => LcdVolumeSource.Windows,
            2 => LcdVolumeSource.Both,
            _ => LcdVolumeSource.Video,
        };
        _profiles.OsdDurationMs = (int)Math.Round(OsdDuration.Value * 1000);
        _profileSaveError = ProfileStore.TrySave(_profiles, out var error) ? null : error;
        ApplyOsdToOverlay();
    }

    private void ApplyOsdToOverlay()
    {
        _coordinator.Overlay.Source = _profiles.OsdVolumeSource;
        _coordinator.Overlay.Duration = TimeSpan.FromMilliseconds(_profiles.OsdDurationMs);
        RefreshVideoOverlay();
        if (!_manualFrame)
            RenderScreen();
    }

    private void OnOsdSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingOsd && _profiles is not null)
            ApplyOsdSettings();
    }

    private void OnOsdDurationChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OsdDurationLabel is not null)
            OsdDurationLabel.Text = $"{e.NewValue:0.0} s".Replace('.', ',');
        if (!_updatingOsd && _profiles is not null)
            ApplyOsdSettings();
    }
#else
    // The XAML wires these handlers in both builds; Release keeps the OSD fixed and ignores them.
    private void ApplyOsdSettings() { }
    private void OnOsdSourceChanged(object sender, SelectionChangedEventArgs e) { }
    private void OnOsdDurationChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { }
#endif

    private void RefreshStatusLine()
    {
        RefreshSettingsDeviceInfo();
        if (_device is null)
        {
            LcdStatusBadge.Text = UiLanguage.T("LCD fehlt ·");
            LcdStatusBadge.ToolTip = null;
            StatusBar.Text = UiLanguage.T("nicht verbunden");
            return;
        }

        LcdStatusBadge.Text = (_display is LgsLcdOutput ? UiLanguage.T("LCD ok (LCore-SDK)")
            : _device.HasLcd ? UiLanguage.T("LCD ok") : UiLanguage.T("LCD fehlt")) + " ·";
        LcdStatusBadge.ToolTip = _lcdDriverTip;

        var parts = new List<string>
        {
            _device.HasLighting ? UiLanguage.T("Beleuchtung ok") : UiLanguage.T("Beleuchtung fehlt"),
            _device.HasKeyInput ? UiLanguage.T("G-Tasten ok") : UiLanguage.T("G-Tasten gesperrt"),
        };

#if DEBUG
        if (_display is null && _device.Lcd is { IsOpen: true } lcd)
            parts.Add(lcd.Info.ToString());
#endif
        if (_lgsApplet.IsRunning)
            parts.Add(UiLanguage.T("LGS-Shim aktiv"));

        StatusBar.Text = string.Join("  ·  ", parts);
    }

    private void BuildPresets()
    {
        for (var i = 0; i < Presets.Length; i++)
        {
            var (hex, label) = Presets[i];
            var color = (Color)ColorConverter.ConvertFromString("#" + hex);
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            content.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(color),
                Stroke = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x46)),
                StrokeThickness = 1,
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xEA)),
            });

            var button = new Button
            {
                Content = content,
                Tag = hex,
                Style = (Style)FindResource("PillButton"),
                MinWidth = 56,
                MinHeight = 24,
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 4, 4),
                ToolTip = "#" + hex,
            };
            AutomationProperties.SetAutomationId(
                button, "ColorPreset" + i.ToString(CultureInfo.InvariantCulture));
            button.Click += (_, _) => ApplyColor((string)button.Tag);
            ColorPanel.Children.Add(button);
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        Diag("tick");
        // Keep global layers alive even when another producer owns the LCD. Rendering the overlay
        // is skipped entirely while no layer is visible. In applet mode the backend owns the final
        // composition, so request a repaint to publish the refreshed overlay to preview and device.
        RefreshGlobalLayerOverlay(DateTimeOffset.Now, null);
        if (_appletMode)
            _lgsApplet.RepaintForeground();

        if (_mirror.IsRunning || _mirrorWanted || _video.IsRunning)
        {
            UpdateStats();
            return;
        }

        if (_manualFrame)
        {
            UpdateStats();
            return;
        }

        if (_autoRotate && DateTimeOffset.Now - _lastRotation >= RotationInterval)
        {
            _screenIndex = (_screenIndex + 1) % _screens.Count;
            _lastRotation = DateTimeOffset.Now;
            SyncCoordinatorPage();
        }

        RenderScreen();
        UpdateStats();
        UpdateAnimationTimer();
    }

    private void OnLayerSourceTick(object? sender, EventArgs e)
    {
        Diag("layersrc");
        // Rebuilding the overlay alone is not enough: the composited frame must also be submitted.
        // Without this, an animated GIF layer updates its snapshot at its own rate but reaches the
        // LCD only on the page timer (often once a second), which drops most of its frames.
        if (_appletMode || _mirror.IsRunning || _mirrorWanted || _video.IsRunning
            || _screens.Count == 0)
        {
            // Those pipelines own the display and call the composer from their own emit loop; they
            // still need a fresh overlay snapshot. RenderScreen would return early for them.
            RefreshGlobalLayerOverlay(DateTimeOffset.Now, null);
            if (_appletMode)
                _lgsApplet.RepaintForeground();
            return;
        }

        RenderScreen();
    }

    /// <summary>
    /// Keeps the permanent OSD in sync with Windows. Only a real change is shown as an action so a
    /// running video feedback is not overwritten by an unchanged poll.
    /// </summary>
    private void OnOsdTick(object? sender, EventArgs e) => RefreshSystemVolume(show: true);

    /// <summary>
    /// Reads the default render endpoint and updates the overlay. <paramref name="show"/> controls
    /// whether a change becomes the active feedback (media keys) or only updates the stored state.
    /// </summary>
    private void RefreshSystemVolume(bool show)
    {
        if (!_systemAudio.TryRead(out var volume, out var muted))
            return;

        var changed = volume != _lastSystemVolume || muted != _lastSystemMuted;
        _lastSystemVolume = volume;
        _lastSystemMuted = muted;
        _coordinator.Overlay.SetSystemVolume(volume, muted, DateTimeOffset.Now, show && changed);

        if (!show && !_video.IsRunning && !_mirror.IsRunning)
            RenderScreen();

        RefreshVideoOverlay();
    }

    /// <summary>
    /// Re-renders the transparent overlay used by direct video and screen mirroring. Once the
    /// feedback expires the buffer becomes fully transparent, so the OSD disappears completely.
    /// </summary>
    private void RefreshVideoOverlay()
    {
        var feedback = _coordinator.Overlay.VisibleFeedback(DateTimeOffset.Now);
        byte[] rendered;

        if (feedback is null)
        {
            rendered = _osdRenderer.Clear();
        }
        else
        {
            var strip = LcdMediaOverlayPainter.DefaultGeometry(feedback.SecondaryVolume is not null);
            rendered = _osdRenderer.Render(feedback, strip);
        }

        var changed = _videoOverlay is null || !rendered.AsSpan().SequenceEqual(_videoOverlay);

        // The renderer reuses its buffer, so publish an independent snapshot to the capture threads.
        _videoOverlay = (byte[])rendered.Clone();

        // A widget page is normally redrawn by its animation timer, but a page without animation
        // still has to lose the OSD when the feedback expires.
        var visible = feedback is not null;
        if (visible != _osdVisible)
        {
            _osdVisible = visible;
            RenderIfIdle();
        }

        // A static desktop produces no new mirror frames, so ask the worker to re-send one when the
        // overlay content actually changed (volume, mute or a media feedback).
        if (changed && _mirror.IsRunning)
            _mirror.RequestOverlayRefresh();
    }

    /// <summary>
    /// Emits the host-wide longpress notification exactly once per held key. Plugin receivers do
    /// not run their own timing loops, so all plugins see the same threshold.
    /// </summary>
    private void OnLongPressTick(object? sender, EventArgs e) =>
        _pluginRuntime.TickLongPress(DateTimeOffset.UtcNow);

    /// <summary>
    /// Draws an animated page at its preferred rate. The mirror and the dedicated video player own
    /// the LCD while they run, so the timer stays out of their way.
    /// </summary>
    private void OnAnimationTick(object? sender, EventArgs e)
    {
        Diag("anim");
        if (_mirror.IsRunning || _mirrorWanted || _video.IsRunning || _manualFrame
            || _gotoDigits is not null)
            return;

        RenderScreen();
    }

    private void OnOnboardTestTick(object? sender, EventArgs e)
    {
        RenderScreen();

        var state = _device?.Onboard?.Snapshot;
        if (state is { Finished: true })
        {
            _onboardTestTimer.Stop();
            ActionStatus.Text = state.Passed
                ? UiLanguage.TFormat($"Onboard-Test PASS · Karte {state.Page}")
                : UiLanguage.TFormat($"Onboard-Test FAIL · {state.Error}");
        }
    }

    /// <summary>Starts, retunes or stops the animation timer for the page that is visible now.</summary>
    private void UpdateAnimationTimer()
    {
        var fps = !_manualFrame && !_mirror.IsRunning && !_mirrorWanted && !_video.IsRunning
                  && _gotoDigits is null
                  && _screenIndex >= 0 && _screenIndex < _screens.Count
                  && _screens[_screenIndex] is var activeScreen
            ? activeScreen switch
            {
                WidgetScreen widget => widget.PreferredFps,
                PluginScreen plugin when plugin.PreferredFrameInterval is { } frameInterval =>
                    1000.0 / Math.Clamp(frameInterval.TotalMilliseconds, 50, 200),
                _ => 0,
            }
            : 0;

        // One timer drives every animated source. A visible GIF used to start the layer timer in
        // addition to the page timer, so both submitted frames and the background alternated
        // between the GIF and the plain page. Fastest required rate wins.
        if (!_manualFrame && _gotoDigits is null && !_mirror.IsRunning && !_mirrorWanted
            && !_video.IsRunning && _layerRefreshInterval is { } layerInterval
            && layerInterval.TotalMilliseconds > 0)
            fps = Math.Max(fps, 1000.0 / Math.Clamp(layerInterval.TotalMilliseconds, 16, 1000));

        if (fps <= 0)
        {
            _animation.Stop();
            return;
        }

        var interval = TimeSpan.FromMilliseconds(Math.Max(16, 1000.0 / fps));

        if (Math.Abs((_animation.Interval - interval).TotalMilliseconds) > 2)
            _animation.Interval = interval;

        if (!_animation.IsEnabled)
            _animation.Start();
    }

    /// <summary>
    /// Copies the Core diagnostic snapshot into SDK-only data. Plugins never see a Core type or
    /// a device handle; this is the single bridge between the two layers.
    /// </summary>
    private static OnboardTestSnapshot? MapOnboardTest(OnboardTestState? state) =>
        state is null ? null : new OnboardTestSnapshot
        {
            Available = state.Available,
            Running = state.Running,
            Finished = state.Finished,
            Passed = state.Passed,
            Page = state.Page,
            Sector = state.Sector,
            Phase = state.Phase,
            CurrentIndex = state.CurrentIndex,
            Total = state.Total,
            Error = state.Error,
            Heartbeat = state.Heartbeat,
            Rows = state.Rows.Select(row => new OnboardTestRowSnapshot
            {
                Name = row.Name,
                Phase = row.Phase,
                Passed = row.Passed,
                Failed = row.Failed,
                Expected = row.Expected,
                Actual = row.Actual,
                Detail = row.Detail,
            }).ToArray(),
        };

    /// <summary>
    /// Current host state for card layers. Applet mode skips the normal screen render, so layer
    /// refreshes must be able to build the same data without submitting a competing LCD frame.
    /// </summary>
    private LcdScreenData CreateScreenData() => new(
        _mLedOn
            ? UiLanguage.TFormat($"Profil {_profiles.ActiveIndex + 1}/{_profiles.Profiles.Count} · {ActiveProfile.Name}")
            : UiLanguage.T("LED aus"),
        _backlightHex,
        _device?.HasLcd == true,
        _lcdSummary,
        _lightingSummary,
        _lastKeyText,
        _system.Sample(),
        _display?.Stats ?? default,
        _measuredFps,
        _screenIndex + 1,
        _screens.Count,
        MapOnboardTest(_device?.Onboard?.Snapshot),
        ActiveProfile.Name);

    /// <summary>Renders the active screen, updates the preview and hands the frame to the pump.</summary>
    private void RenderScreen()
    {
        // While the mirror, a video or a legacy applet runs - or is waiting for the device to come
        // back - it owns the LCD. The applet writes through its own backend directly to the device,
        // so a competing pump submission here would overwrite its frame.
        if (_appletMode || _mirror.IsRunning || _mirrorWanted || _video.IsRunning || _screens.Count == 0)
            return;

        var screen = _screens[_screenIndex];
        SyncPluginInputRouting(screen);

        if (!string.Equals(_lastEventPage, screen.Title, StringComparison.Ordinal)
            || !string.Equals(_lastEventProfile, ActiveProfile.Name, StringComparison.Ordinal))
        {
            _lastEventPage = screen.Title;
            _lastEventProfile = ActiveProfile.Name;
            _pluginRuntime.PublishHostEvent(
                "host", "page.changed", $"{screen.Title}|{ActiveProfile.Name}");
        }

        var data = CreateScreenData();
        var now = DateTimeOffset.Now;
        IReadOnlyList<BackgroundProtectionRegion> protectedRegions =
            screen is WidgetScreen widgetScreen
                ? widgetScreen.RemoveBgProtectedRegions(now, data)
                : [];
        byte[] bgra;
        var directFrame = false;

        // A frame-source plugin writes straight into the reusable buffer. The goto overlay owns the
        // whole display, so it always falls back to the WPF path while it is visible.
        if (screen is PluginScreen framePlugin && _gotoDigits is null)
        {
            var buffer = _scene.PrepareDirectFrame();
            var frame = new LcdFrameBuffer(buffer, LcdFrame.Width, LcdFrame.Height);
            directFrame = framePlugin.TryRenderFrame(frame, now, data, out var frameError);
            if (frameError is not null)
                _pluginRuntime.AddError(frameError);
            if (directFrame)
                bgra = buffer;
            else
                bgra = RenderVectorFrame(screen, now, data);
        }
        else
        {
            bgra = RenderVectorFrame(screen, now, data);
        }

        // Global layers are the last step before RGB565 conversion. The scene renderer reuses its
        // BGRA buffer, so an active background layer needs a separate compositing copy; without one
        // the original foreground-only path stays unchanged. Cards, widget cards and plugin pages
        // are internal sources; mirror, capture and video pass their own hard-excluded identity.
        // A plugin page that implements ILcdSuppressBackgroundRemoval carries removeBg=false here,
        // so its own keying opt-out is honoured in Release without any per-plugin configuration.
        var layerSource = BackgroundSourceInfo.ForScreen(
            screen.Title, screen.SuppressBackgroundRemoval ? (bool?)false : null);
        RefreshGlobalLayerOverlay(now, data);
        if (_globalLayers.HasBackgroundLayers)
            bgra = (byte[])bgra.Clone();
        _globalLayers.ComposeAll(bgra, layerSource, protectedRegions);
        Diag($"render page={screen.Title} vis={_pluginRuntime.GlobalLayers.VisibleLayers.Count}"
            + $" layer1={_pluginRuntime.GlobalLayers.Find("Layer 1")?.Visible}"
            + $" bg={_globalLayers.HasBackgroundLayers}"
            + $" cand={_globalLayers.LastCandidateFound} applied={_globalLayers.LastAppliedFound}"
            + $" src={layerSource.Key} removebg={(layerSource.RemoveBg?.ToString() ?? "null")}");

        _frame.BlitFromBgra32(bgra, LcdFrame.Width * 4);
        ShowPreview(bgra);
        _display?.Submit(_frame);
        UpdateAnimationTimer();
    }

    /// <summary>
    /// Keeps plugin input routing aligned with the visible page without submitting a frame. A
    /// screen rebuild or a late LCD attach can change the page, the connection state or the plugin
    /// instances while <see cref="RenderScreen"/> is skipped; key delivery must not depend on a
    /// rendered frame.
    /// </summary>
    private void SyncPluginInputRouting(ILcdScreen? screen = null)
    {
        if (_appletMode || _mirror.IsRunning || _mirrorWanted || _video.IsRunning
            || _screens.Count == 0)
        {
            _pluginRuntime.SetActiveOwner(null);
            return;
        }

        screen ??= _screens[_screenIndex];
        var inputContext = new LcdInputContext(
            ActiveProfile.Name, screen.Title, _screenIndex + 1, _screens.Count,
            _device?.HasLcd == true);
        _pluginRuntime.SetContext(inputContext);
        _pluginRuntime.SetActiveOwner(screen is PluginScreen inputPlugin ? inputPlugin.InputOwner : null);
    }

    private byte[] RenderVectorFrame(ILcdScreen screen, DateTimeOffset now, LcdScreenData data) =>
        _scene.Render(dc =>
        {
            if (_gotoDigits is not null)
                RenderGotoOverlay(dc);
            else
                screen.Render(dc, now, data);
        });

    /// <summary>
    /// Rebuilds the transparent global-layer overlay on the UI thread. With no visible layer this
    /// only publishes the shared empty snapshot, so hidden layers cost no render work.
    /// </summary>
    private void RefreshGlobalLayerOverlay(DateTimeOffset now, LcdScreenData? data)
    {
        var screenData = data ?? CreateScreenData();
        var context = new LcdRenderContext
        {
            Now = now,
            ProfileText = screenData.ProfileText,
            ProfileName = screenData.ProfileName,
            LcdConnected = screenData.LcdConnected,
            LastKey = screenData.LastKeyText,
            Input = _pluginRuntime.KeyTracker.CreateSnapshot(_pluginRuntime.Context, []),
            CpuPercent = screenData.System.CpuPercent,
            RamPercent = screenData.System.UsedMemoryPercent,
            TotalMemory = screenData.System.TotalMemory,
            AvailableMemory = screenData.System.AvailableMemory,
            Uptime = screenData.System.Uptime,
            PageIndex = screenData.PageIndex,
            PageCount = screenData.PageCount,
        };

        _layerManager.Prepare(
            now, screenData, new LcdConditionData(
                context.ProfileText, context.ProfileName, context.PageIndex, context.PageCount,
                context.LcdConnected),
            _pluginRuntime.PluginLayers.AvailableSources);

        _globalLayers.Refresh(
            _pluginRuntime.GlobalLayers.VisibleLayers,
            _layerManager.EnabledPluginLayers,
            context);

        if (_layerManager.HasLoadingSources)
        {
            if (!_layerLoadingTimer.IsEnabled)
                _layerLoadingTimer.Start();
        }
        else if (_layerLoadingTimer.IsEnabled)
        {
            _layerLoadingTimer.Stop();
        }

        // A pipeline that owns the LCD cannot be driven from RenderScreen; it only needs a fresh
        // overlay snapshot and keeps its own timer. On a normal page the single animation timer
        // carries the layer frame rate, so no second submit loop can compete with it.
        var ownsDisplay = _appletMode || _mirror.IsRunning || _mirrorWanted || _video.IsRunning;
        _layerRefreshInterval = ownsDisplay ? null : _layerManager.SourceRefreshInterval;

        if (ownsDisplay && _layerManager.SourceRefreshInterval is { } interval)
        {
            if (_layerSourceTimer.Interval != interval)
                _layerSourceTimer.Interval = interval;
            if (!_layerSourceTimer.IsEnabled)
                _layerSourceTimer.Start();
        }
        else if (_layerSourceTimer.IsEnabled)
        {
            _layerSourceTimer.Stop();
        }

        Diag($"refresh srcInt={_layerManager.SourceRefreshInterval?.TotalMilliseconds}"
            + $" layerInt={_layerRefreshInterval?.TotalMilliseconds}"
            + $" own={ownsDisplay} layerTimer={_layerSourceTimer.IsEnabled}");
    }

    /// <summary>Applies a card-bound rule action; a missing card means the active layout page.</summary>
    private void ApplyCardLayerAction(LayerActionRequest request)
    {
        var screen = string.IsNullOrWhiteSpace(request.Card)
            ? CurrentWidgetScreen
            : _screens.OfType<WidgetScreen>().FirstOrDefault(candidate =>
                string.Equals(candidate.Title, request.Card, StringComparison.OrdinalIgnoreCase));

        if (screen is null)
            return;

        var operation = request.Action switch
        {
            LayerActionKind.Show => "show",
            LayerActionKind.Hide => "hide",
            LayerActionKind.Update => "show",
            _ => "toggle",
        };

        screen.SetLayer($"{operation}:{request.Target}");
        RenderIfIdle();
    }

    /// <summary>Full-screen page shown while waiting for a profile number.</summary>
    private void RenderGotoOverlay(DrawingContext dc)
    {
        dc.DrawRectangle(LcdDraw.Background, null, new Rect(0, 0, LcdDraw.Width, LcdDraw.Height));

        LcdDraw.Text(dc, UiLanguage.T("Profil springen"), 24, 46, 24, LcdDraw.Foreground, LcdDraw.Bold);
        LcdDraw.Divider(dc, 80);

        var value = string.IsNullOrEmpty(_gotoDigits) ? "–" : _gotoDigits!;
        LcdDraw.Text(dc, value, 24, 96, 64, LcdDraw.Foreground, LcdDraw.Bold);

        var current = UiLanguage.TFormat($"aktuell {_profiles.ActiveIndex + 1}/{_profiles.Profiles.Count} · {ActiveProfile.Name}");
        LcdDraw.Text(dc, current, 24, 176, 15, LcdDraw.Muted);
        LcdDraw.Text(dc, UiLanguage.T("Ziffern tippen · Enter = wechseln · Esc = abbrechen"),
            24, 204, 12, LcdDraw.Dim);
    }

    private void UpdateStats()
    {
        var stats = _display?.Stats ?? default;

        var elapsed = DateTimeOffset.Now - _statsWindowStart;
        if (elapsed >= TimeSpan.FromSeconds(5))
        {
            _measuredFps = (stats.FramesSent - _statsWindowSent) / elapsed.TotalSeconds;
            _statsWindowSent = stats.FramesSent;
            _statsWindowStart = DateTimeOffset.Now;
        }

        LcdStats.Text = _display is null
            ? UiLanguage.T("LCD-Pumpe: keine Verbindung")
            : UiLanguage.TFormat($"LCD Frame {stats.LastSubmitMilliseconds:0} ms · {_measuredFps:0.0} fps effektiv · gesendet {stats.FramesSent} / übersprungen {stats.FramesSkipped}");

        if (_display?.LastError is { } error)
            LcdStats.Text = UiLanguage.TFormat($"LCD-Fehler: {error}");

    }

    private void ShowPreview(byte[] bgra)
    {
        _preview.WritePixels(
            new Int32Rect(0, 0, LcdFrame.Width, LcdFrame.Height),
            bgra,
            LcdFrame.Width * 4,
            0);
    }

    private void RefreshPreview()
    {
        _frame.CopyToBgra32(_previewPixels, LcdFrame.Width * 4);
        ShowPreview(_previewPixels);
    }

    /// <summary>
    /// Applet frames arrive on the IPC thread. Keep one snapshot per process so the UI can switch
    /// between running applets without waiting for the next frame. Only the selected applet is
    /// copied into the preview and into the physical display.
    /// </summary>
    private void OnAppletFrame(int processId, uint sessionKey, int generation, byte[] bgra)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var route = (processId, sessionKey);
            _appletFrames[route] = bgra;

            // The first frame of a background registration must never steal the display. Only the
            // host-selected identity may replace the preview while applet mode is active.
            (int ProcessId, uint Key) foreground =
                (_lgsApplet.ForegroundProcessId, _lgsApplet.ForegroundSessionKey);
            if (_appletMode && foreground == route)
            {
                _displayedApplet = route;
                _appletPixels = bgra;
                _appletGeneration = generation;
                ShowPreview(bgra);
            }
            else if (_displayedApplet == route)
            {
                _appletPixels = bgra;
                _appletGeneration = generation;
            }

            });
    }

    /// <summary>Follows shim registrations and keeps the applet pages in sync on the UI thread.</summary>
    private void OnAppletsChanged()
    {
        // BeginInvoke never blocks the IPC or process-watcher thread that raises this event.
        Dispatcher.BeginInvoke(() =>
        {
            var applets = _lgsApplet.Applets;
            var routes = applets.Select(info => (info.ProcessId, info.SessionKey)).ToHashSet();
            foreach (var stale in _appletFrames.Keys.Where(route => !routes.Contains(route)).ToArray())
                _appletFrames.Remove(stale);

            (int ProcessId, uint Key) foreground =
                (_lgsApplet.ForegroundProcessId, _lgsApplet.ForegroundSessionKey);

            if (foreground.ProcessId > 0 && routes.Contains(foreground)
                && foreground != _lastForegroundApplet)
            {
                _lastForegroundApplet = foreground;
                _displayedApplet = foreground;
                _appletPixels = _appletFrames.TryGetValue(foreground, out var frame)
                    ? frame
                    : null;
                if (_appletMode)
                {
                    if (_appletPixels is { } pixels)
                        ShowPreview(pixels);
                    else
                        ShowAppletPlaceholder();
                }
            }
            else if (_appletMode && !routes.Contains(_displayedApplet))
            {
                // The selected registration is gone and no fallback took over.
                LeaveAppletMode();
                _manualFrame = false;
                _lastForegroundApplet = default;
                RenderScreen();
                PageStatus.Text = UiLanguage.T("Applet beendet · G19Control-Anzeige aktiv");
            }
            else if (_appletMode && _displayedApplet != foreground && routes.Contains(foreground))
            {
                // The shim selected a fallback after the displayed applet stopped.
                _displayedApplet = foreground;
                _lastForegroundApplet = foreground;
                _appletPixels = _appletFrames.TryGetValue(foreground, out var fallbackFrame)
                    ? fallbackFrame
                    : null;
                if (_appletPixels is { } pixels)
                    ShowPreview(pixels);
                else
                    ShowAppletPlaceholder();
            }

            BuildPageButtons();
            });
    }

    /// <summary>Stops the normal pump and hands the physical LCD to the selected applet.</summary>
    private void EnterAppletMode()
    {
        _lgsApplet.SetAppletWritesAllowed(true);
        _appletMode = true;
    }

    /// <summary>
    /// Takes the LCD back from the shim. Without this gate an applet that keeps calling Update would
    /// overwrite the normal page, because G19CompatBackend writes directly to the opened device.
    /// </summary>
    private void LeaveAppletMode()
    {
        CloseLgsConfigureOverlay();
        _appletMode = false;
        _lgsApplet.SetAppletWritesAllowed(false);
    }

    /// <summary>
    /// LGS draws its own "Konfigurieren/Abbrechen" overlay on the LCD when the settings key is
    /// pressed; the SDK has no mask for that key. Reproduce the visible part here and let the
    /// applet's own OnConfigure callback open its host window after confirmation.
    /// </summary>
    private void OpenLgsConfigureOverlay()
    {
        _lgsConfigureSelection = 0;
        _lgsConfigureOverlay = true;
        _lgsApplet.SetConfigureOverlay(true, _lgsConfigureSelection);
        _lgsApplet.RecordDiagnostic(UiLanguage.T("LGS-Konfigurationsoverlay geöffnet (Einstellungstaste)"));
        ActionStatus.Text = UiLanguage.T("LGS-Konfiguration: Konfigurieren");
        PageStatus.Text = UiLanguage.T("◀ ▶ Auswahl · OK bestätigen · ZURÜCK abbrechen");
    }

    private void CloseLgsConfigureOverlay()
    {
        if (!_lgsConfigureOverlay)
            return;

        _lgsConfigureOverlay = false;
        _lgsApplet.SetConfigureOverlay(false, 0);
    }

    /// <summary>Handles navigation inside the settings overlay without starting media actions.</summary>
    private void HandleLgsConfigureKey(G19Key key)
    {
        switch (key)
        {
            case G19Key.LcdLeft:
            case G19Key.LcdRight:
            case G19Key.LcdUp:
            case G19Key.LcdDown:
                _lgsConfigureSelection = 1 - _lgsConfigureSelection;
                _lgsApplet.SetConfigureOverlay(true, _lgsConfigureSelection);
                ActionStatus.Text = UiLanguage.TFormat($"LGS-Konfiguration: {(_lgsConfigureSelection == 0 ? UiLanguage.T("Konfigurieren") : UiLanguage.T("Abbrechen"))}");
                break;

            case G19Key.LcdOk:
                var confirmed = _lgsConfigureSelection == 0;
                CloseLgsConfigureOverlay();
                if (confirmed && !_lgsApplet.RequestConfigure())
                    PageStatus.Text = UiLanguage.T("LGS-Konfiguration: Applet hat keinen OnConfigure-Callback");
                else if (confirmed)
                    PageStatus.Text = UiLanguage.T("LGS-Konfiguration an Applet gesendet");
                else
                    PageStatus.Text = UiLanguage.T("LGS-Konfiguration abgebrochen");
                break;

            case G19Key.LcdBack:
            case G19Key.LcdSettings:
                CloseLgsConfigureOverlay();
                PageStatus.Text = UiLanguage.T("LGS-Konfiguration abgebrochen");
                break;
        }
    }

    /// <summary>
    /// Makes the selected LGS applet the LCD target. Its backend writes straight to the opened
    /// device, so stop the other exclusive producers and never submit a frame from the normal pump.
    /// </summary>
    private void SelectAppletTarget()
    {
        if (!_deviceUi.ShowLgsApplet || !_lgsApplet.IsRunning)
        {
            PageStatus.Text = UiLanguage.T("LGS-Applet-Anzeige ist auf diesem Gerät nicht verfügbar.");
            return;
        }

        StopMirror(render: false);
        StopVideo(render: false);
        _manualFrame = true;
        EnterAppletMode();

        if (_lgsApplet.IsAppletActive && _appletPixels is { } pixels)
            ShowPreview(pixels);
        else
            ShowAppletPlaceholder();

        ActionStatus.Text = UiLanguage.T("Anzeige: LGS-Applet");
    }

    /// <summary>
    /// LCD menu key behaves like LGS: it rotates through the registered applets and then back to
    /// the host's own display. Other LCD keys keep their normal G19Control media action in parallel.
    /// </summary>
    private void CycleLgsApplet()
    {
        CloseLgsConfigureOverlay();
        _lgsApplet.RecordDiagnostic(UiLanguage.T("LCD-Menü: Applet-Wechsel angefordert"));
        var next = _lgsApplet.CycleForeground();
        if (next.ProcessId == 0)
        {
            _lgsApplet.RecordDiagnostic(UiLanguage.T("LCD-Menü-Wechsel: G19Control · System"));
            LeaveAppletMode();
            _manualFrame = false;
            var system = _screens.FindIndex(screen => screen.Title == "System");
            if (system >= 0)
            {
                _screenIndex = system;
                SyncCoordinatorPage();
                RenderScreen();
            }

            ActionStatus.Text = UiLanguage.T("Anzeige: G19Control · System");
            PageStatus.Text = UiLanguage.T("LGS-Applet-Wechsel: G19Control");
            UpdateStats();
            return;
        }

        var nextName = _lgsApplet.Applets.FirstOrDefault(info =>
            info.ProcessId == next.ProcessId && info.SessionKey == next.Key)?.Name;
        if (!_lgsApplet.ActivateApplet(next.ProcessId, next.Key, out var error))
        {
            _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"LCD-Menü-Wechsel fehlgeschlagen: {error}"));
            PageStatus.Text = UiLanguage.TFormat($"Applet-Wechsel fehlgeschlagen: {error}");
            return;
        }

        _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"LCD-Menü-Wechsel: {nextName ?? "LGS-Applet"}"));
        _displayedApplet = (next.ProcessId, next.Key);
        _appletPixels = _appletFrames.TryGetValue(_displayedApplet, out var nextFrame)
            ? nextFrame
            : null;
        if (_appletMode)
        {
            if (_appletPixels is { } pixels)
                ShowPreview(pixels);
            else
                ShowAppletPlaceholder();
        }

        ActionStatus.Text = UiLanguage.TFormat($"Anzeige: {_lgsApplet.FriendlyName ?? "LGS-Applet"}");
        PageStatus.Text = UiLanguage.TFormat($"LGS-Applet-Wechsel: {(_lgsApplet.FriendlyName ?? UiLanguage.T("unbekannt"))}");
    }

    /// <summary>Preview shown when the applet target is selected but no applet has drawn yet.</summary>
    private void ShowAppletPlaceholder()
    {
        var bgra = _scene.Render(dc =>
        {
            dc.DrawRectangle(LcdDraw.Background, null, new Rect(0, 0, LcdDraw.Width, LcdDraw.Height));
            LcdDraw.Text(dc, "LGS-Applet", 24, 52, 24, LcdDraw.Foreground, LcdDraw.Bold);
            LcdDraw.Divider(dc, 96);
            LcdDraw.Text(dc, UiLanguage.T("Kein aktives Applet"), 24, 116, 16, LcdDraw.Muted);
            LcdDraw.Text(dc, UiLanguage.T("Applet-Karte wählen"), 24, 152, 12, LcdDraw.Dim);
        });
        ShowPreview(bgra);
    }

    /// <summary>Finds applet EXEs from our Applets folder and the known LGS applet folders.</summary>
    private IReadOnlyList<AppletExecutableItem> DiscoverAppletExecutables()
    {
        var directories = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Applets"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)") is { Length: > 0 } x86
                ? Path.Combine(x86, "Logitech Gaming Software", "Applets") : "",
            Environment.GetEnvironmentVariable("ProgramFiles") is { Length: > 0 } native
                ? Path.Combine(native, "Logitech Gaming Software", "Applets") : "",
        };

        // One loader, two sources: the original LGS catalogue and the additive G19Control
        // registration written by the installer. Identities stay distinct per appFriendlyName.
        var catalog = LoadLgsAppletCatalog()
            .Concat(LoadRegisteredAppletCatalog())
            .ToArray();
        var items = new List<AppletExecutableItem>(catalog);
        foreach (var directory in directories.Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(directory))
                continue;

            try
            {
                foreach (var path in Directory.EnumerateFiles(directory, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    if (catalog.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    items.Add(new AppletExecutableItem(path, Path.GetFileNameWithoutExtension(path)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"Applet-Ordner {directory} nicht lesbar: {ex.Message}"));
            }
        }

        return items
            .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(nameGroup => nameGroup.First()))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Reads the real LGS applet catalogue. appFriendlyName is the applet identity, not the EXE:
    /// LCDClock.exe provides both "Logitech Leistungsanzeige" and "Logitech LCD-Uhr".
    /// </summary>
    private IReadOnlyList<AppletExecutableItem> LoadLgsAppletCatalog()
    {
        var settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Logitech", "Logitech Gaming Software", "settings.json");
        if (!File.Exists(settingsPath))
            return [];

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(settingsPath));
            var root = document.RootElement;
            if (!root.TryGetProperty("lcd", out var lcd)
                || !lcd.TryGetProperty("applets", out var applets)
                || applets.ValueKind != JsonValueKind.Object)
                return [];

            HashSet<string>? enabled = null;
            if (lcd.TryGetProperty("devices", out var devices)
                && devices.TryGetProperty("Logitech.Gaming.Keyboard.G19", out var keyboard)
                && keyboard.TryGetProperty("applets", out var states)
                && states.ValueKind == JsonValueKind.Object)
            {
                enabled = states.EnumerateObject()
                    .Where(state => state.Value.ValueKind == JsonValueKind.Object
                        && state.Value.TryGetProperty("enabled", out var flag)
                        && flag.ValueKind == JsonValueKind.True)
                    .Select(state => state.Name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }

            var items = new List<AppletExecutableItem>();
            foreach (var entry in applets.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.Object
                    || (enabled is not null && !enabled.Contains(entry.Name)))
                    continue;

                var properties = entry.Value;
                if (!properties.TryGetProperty("autostartable", out var auto)
                    || auto.ValueKind != JsonValueKind.True)
                    continue;
                if (!properties.TryGetProperty("appPath", out var pathValue)
                    || pathValue.ValueKind != JsonValueKind.String)
                    continue;
                if (!properties.TryGetProperty("name", out var nameValue)
                    || nameValue.ValueKind != JsonValueKind.String)
                    continue;

                var path = Path.GetFullPath(pathValue.GetString()!.Replace('/', '\\'));
                if (!File.Exists(path))
                    continue;

                var stem = Path.GetFileNameWithoutExtension(path);
                var friendlyName = nameValue.GetString();
                items.Add(new AppletExecutableItem(
                    path, $"{friendlyName} ({stem})", entry.Name, friendlyName));
            }

            return items;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"LGS-Applet-Katalog nicht lesbar: {ex.Message}"));
            PageStatus.Text = UiLanguage.TFormat($"LGS-Applet-Katalog nicht lesbar: {ex.Message}");
            return [];
        }
    }

    /// <summary>
    /// Reads the additive applet registration produced by the 1.0 installer from ProgramData.
    /// This is the same catalogue shape the LGS loader already consumes, not a second loader.
    /// </summary>
    private IReadOnlyList<AppletExecutableItem> LoadRegisteredAppletCatalog()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "G19Control", "Applets", "applets.json");
        if (!File.Exists(path))
            return [];

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (!root.TryGetProperty("applets", out var applets)
                || applets.ValueKind != JsonValueKind.Array)
                return [];

            var items = new List<AppletExecutableItem>();
            foreach (var entry in applets.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("appPath", out var pathValue)
                    || pathValue.ValueKind != JsonValueKind.String)
                    continue;

                var executable = Path.GetFullPath(pathValue.GetString()!.Replace('/', '\\'));
                if (!File.Exists(executable))
                    continue;

                static string Text(JsonElement element, string name) =>
                    element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                        ? value.GetString() ?? ""
                        : "";

                var friendly = Text(entry, "friendlyName");
                var id = Text(entry, "id");
                var name = Text(entry, "name");
                if (name.Length == 0)
                    name = friendly.Length > 0
                        ? friendly
                        : Path.GetFileNameWithoutExtension(executable);

                items.Add(new AppletExecutableItem(executable, name, id, friendly));
            }

            return items;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"G19Control-Appletregister nicht lesbar: {ex.Message}"));
            return [];
        }
    }

    /// <summary>
    /// Launches every known applet in the background. Registration arrives asynchronously; each
    /// identity then becomes an LCD page. The normal host page keeps the display until the user
    /// selects one of those pages. Failures stay in the page status, never hidden.
    /// </summary>
    private void StartAllAvailableApplets()
    {
        // One executable can carry several LGS identities (LCDClock.exe: performance + clock).
        // Launch it once; both registrations arrive through their own appFriendlyName.
        var paths = DiscoverAppletExecutables()
            .Select(item => item.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var failures = new List<string>();
        foreach (var path in paths)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            try
            {
                // An already running process is picked up through its own shim registration.
                if (Process.GetProcessesByName(name).Length > 0)
                    continue;

                using var process = Process.Start(new ProcessStartInfo(path)
                {
                    WorkingDirectory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory,
                    UseShellExecute = false,
                }) ?? throw new InvalidOperationException(UiLanguage.T("Prozess wurde nicht gestartet."));

                _lgsApplet.TrackBackgroundApplet(process.Id);
                _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"Applet gestartet: {name} (PID {process.Id})"));
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.Message}");
                _lgsApplet.RecordDiagnostic(UiLanguage.TFormat($"Applet-Start fehlgeschlagen: {name}: {ex.Message}"));
            }
        }

        // The count/status line ("N LCD-Applet(s) gestartet · N bekannt") is intentionally gone:
        // successful auto-start is visible through the applet pages. Keep failures visible.
        if (failures.Count > 0)
            PageStatus.Text = UiLanguage.TFormat($"Applet-Start fehlgeschlagen: {string.Join(" · ", failures)}");
    }

    /// <summary>Re-launches every known applet; the page strip is rebuilt once by the caller.</summary>
    private void ReloadApplets()
    {
        StartAllAvailableApplets();
    }

    /// <summary>Activates one exact registration (PID plus appFriendlyName key) as LCD target.</summary>
    private bool ActivateAppletPage(int processId, uint sessionKey)
    {
        if (!_deviceUi.ShowLgsApplet || !_lgsApplet.IsRunning)
        {
            PageStatus.Text = UiLanguage.T("LGS-Applet-Anzeige ist auf diesem Gerät nicht verfügbar.");
            return false;
        }

        if (!_lgsApplet.ActivateApplet(processId, sessionKey, out var error))
        {
            PageStatus.Text = UiLanguage.TFormat($"Applet konnte nicht angezeigt werden: {error}");
            BuildPageButtons(force: true);
            return false;
        }

        var route = (processId, sessionKey);
        var applets = _lgsApplet.Applets;
        var info = applets.FirstOrDefault(item => item.ProcessId == processId && item.SessionKey == sessionKey);
        var label = AppletPageLabel(info, applets);

        _displayedApplet = route;
        _lastForegroundApplet = route;
        _appletPixels = _appletFrames.TryGetValue(route, out var frame) ? frame : null;

        SelectAppletTarget();
        _lgsApplet.RepaintForeground();
        ActionStatus.Text = UiLanguage.TFormat($"Anzeige: {label}");
        return true;
    }

    private static string AppletPageLabel(LgsAppletInfo? info, IReadOnlyList<LgsAppletInfo> applets)
    {
        if (info is null)
            return "LGS-Applet";

        var duplicate = applets.Count(other => string.Equals(
            other.DisplayName, info.DisplayName, StringComparison.OrdinalIgnoreCase)) > 1;
        return duplicate ? $"{info.DisplayName} ({info.ProcessId})" : info.DisplayName;
    }

    private void OnKeyChanged(G19KeyEvent keyEvent)
    {
        // SDK button state is updated on the reader thread so an applet polling ReadSoftButtons
        // sees the edge even while the dispatcher is busy with rendering.
        if (keyEvent.IsLcdKey)
            _lgsApplet.ReportButton(keyEvent.Key, keyEvent.IsDown);

        // Publish the raw edge before the host's debounce/repeat/media routing. Plugins receive the
        // physical transition even when G19Control itself consumes the key for an action.
        _pluginRuntime.PublishKey(keyEvent);

        // Arm before dispatching to the UI thread: the parallel F-key event arrives only about
        // 16 ms after the vendor report and would otherwise overtake a busy dispatcher.
        if (keyEvent.Key is >= G19Key.G1 and <= G19Key.G12)
        {
            if (keyEvent.IsDown)
                _functionKeyGuard.Arm(keyEvent.Key);
            else
                _functionKeyGuard.Release(keyEvent.Key);
        }

        Dispatcher.InvokeAsync(() =>
        {
            _lastKeyText = $"{keyEvent.Key} {(keyEvent.IsDown ? "↓" : "↑")} {keyEvent.Timestamp:HH:mm:ss}";

            var action = keyEvent.IsLcdKey && keyEvent.IsDown
                ? LcdKeyRouter.Route(keyEvent)
                : LcdMediaAction.None;

            // Feed every LCD edge to the debounce tracker: the release of a held key and the
            // spurious centre press that follows it can arrive in either order in one report.
            var bounced = keyEvent.IsLcdKey
                && (_lcdOneShotGuard.ShouldIgnore(keyEvent.Key, DateTimeOffset.Now)
                    || (_keyRepeat.IsHeld && _keyRepeat.Key != keyEvent.Key));
            var ignored = bounced && keyEvent.IsDown && IsOneShot(action);

            var mBits = keyEvent.IsLcdKey ? "-" : keyEvent.MKeyBits.ToString();
            AddKeyLog($"{keyEvent.Timestamp:HH:mm:ss.fff}  {keyEvent.Key,-7} "
                + $"{(keyEvent.IsDown ? "down" : "up")}  mask=0x{keyEvent.Mask:X4}  M-Bits={mBits}"
                + (action is not LcdMediaAction.None ? $"  → {action}" : "")
                + (ignored ? UiLanguage.T("  (Prellen ignoriert)") : ""));

            // LCD navigation keys drive the direct file when it is running, otherwise the active
            // video widget. G-/M-keys keep their own profile and macro routing below.
            if (keyEvent.IsLcdKey)
            {
                if (keyEvent.IsDown)
                {
                    // The settings overlay owns all LCD navigation while it is open. Never let a
                    // selection press also start media playback or the repeat timer.
                    if (_lgsConfigureOverlay && _appletMode && _deviceUi.ShowLgsApplet)
                    {
                        if (!ignored)
                            HandleLgsConfigureKey(keyEvent.Key);
                        return;
                    }

                    // Under LGS the settings key belongs to LCDMon, not to the SDK button mask.
                    // Offer the same overlay when the active applet registered OnConfigure.
                    if (keyEvent.Key == G19Key.LcdSettings && _appletMode
                        && _deviceUi.ShowLgsApplet && _lgsApplet.ForegroundSupportsConfigure)
                    {
                        if (!ignored)
                            OpenLgsConfigureOverlay();
                    }
                    // LGS uses the menu key for "Switch to next applet". While an applet owns the
                    // LCD we consume it here instead of running G19Control's seek-mode toggle.
                    else if (keyEvent.Key == G19Key.LcdMenu && _appletMode && _deviceUi.ShowLgsApplet)
                    {
                        if (!ignored)
                            CycleLgsApplet();
                    }
                    else if (action is not LcdMediaAction.None && !ignored)
                    {
                        HandleMediaAction(action, LcdKeyRouter.KeyLabel(keyEvent.Key), keyEvent.Key,
                            DateTimeOffset.Now);

                        // The hardware sends no further reports while the key is held. Keep the
                        // command and let the timer emit repeats until the matching key-up arrives.
                        _keyRepeat.Press(keyEvent.Key, action);
                        _keyRepeatTimer.Stop();
                        if (LcdKeyRepeat.IsRepeatable(action, SeekIsActive))
                            _keyRepeatTimer.Start();
                    }
                }
                else if (_keyRepeat.Key == keyEvent.Key)
                {
                    _keyRepeatTimer.Stop();
                    _keyRepeat.Release();
                }
            }

            if (keyEvent.Key is >= G19Key.G1 and <= G19Key.G12 && keyEvent.IsDown)
                RunGKey(keyEvent.Key);

            // M1/M3 walk the profile list, M2 starts the jump-to-number mode.
            if ((keyEvent.Key is G19Key.M1 or G19Key.M2 or G19Key.M3) && keyEvent.IsDown)
            {
                _pendingMKey = keyEvent.Key;
                _mKeyTimer.Stop();
                _mKeyTimer.Start();
            }
        });
    }

    /// <summary>
    /// Commands that must only fire once per physical press. Only these are debounced against a
    /// neighbour key; volume and seek are meant to repeat while held.
    /// </summary>
    private static bool IsOneShot(LcdMediaAction action) => action is
        LcdMediaAction.PlayPause or LcdMediaAction.Stop or LcdMediaAction.Mute
        or LcdMediaAction.ToggleSeekMode or LcdMediaAction.SwitchVolumeSource;

    /// <summary>
    /// True while the arrow keys seek. The direct file always seeks; a layout widget seeks when its
    /// coordinator is in seek mode. Both modes must feed the repeat tracker, otherwise a held arrow
    /// repeats only for "Video auf LCD" and appears dead on the widgets.
    /// </summary>
    private bool SeekIsActive =>
        (_video.IsRunning && _videoPath is not null)
        || _videoSeekMode
        || _coordinator.SeekMode;

    /// <summary>Re-dispatches the held key's command when the repeat tracker says another pulse is due.</summary>
    private void OnKeyRepeatTick(object? sender, EventArgs e)
    {
        if (!_keyRepeat.Tick(_keyRepeatTimer.Interval, SeekIsActive))
            return;

        var key = _keyRepeat.Key;
        HandleMediaAction(_keyRepeat.Action, LcdKeyRouter.KeyLabel(key), key, DateTimeOffset.Now);
    }

    /// <summary>Keeps the on-screen key log bounded; called from LCD, HID and hook callbacks.</summary>
    private void AddKeyLog(string line)
    {
        _keyLog.Insert(0, line);
        while (_keyLog.Count > 60)
            _keyLog.RemoveAt(_keyLog.Count - 1);

        KeyLog.ItemsSource = null;
        KeyLog.ItemsSource = _keyLog;
    }

    /// <summary>
    /// Single entry point for LCD and Windows media keys. The direct file wins while it is running;
    /// otherwise the active layout widget is controlled. Volume keys always keep their Windows
    /// function because the hook never swallows them.
    /// </summary>
    private void HandleMediaAction(
        LcdMediaAction action, string label, G19Key key, DateTimeOffset now)
    {
        _pluginRuntime.PublishHostEvent(
            "media", "media." + action.ToString().ToLowerInvariant(), label);

        if (action == LcdMediaAction.SwitchVolumeSource)
        {
            // Release keeps Video (Windows fallback) for 3 s; Debug may select another source in
            // the hidden OSD card. The settings key reveals the current view and never cycles.
            _coordinator.Overlay.Show(_coordinator.Overlay.Current(now), now);
            RefreshVideoOverlay();
            RenderIfIdle();
            return;
        }

        // Mute is handled by Windows itself; the OSD follows the polled system state.
        if (action == LcdMediaAction.Mute)
        {
            _coordinator.Overlay.ShowSystemVolume(now);
            RefreshVideoOverlay();
            RenderIfIdle();
            return;
        }

        if (_video.IsRunning && _videoPath is not null)
        {
            HandleDirectVideoAction(action, label, key, now);
        }
        else
        {
            _coordinator.Apply(action, label, key, now);
        }

        RefreshVideoOverlay();
        RenderIfIdle();
    }

    private void RenderIfIdle()
    {
        if (!_manualFrame)
            RenderScreen();
    }

    private void OnMKeyTick(object? sender, EventArgs e)
    {
        _mKeyTimer.Stop();

        switch (_pendingMKey)
        {
            case G19Key.M1:
                StepProfile(-1);
                break;
            case G19Key.M3:
                StepProfile(+1);
                break;
            case G19Key.M2:
                BeginGoto();
                break;
        }

        _pendingMKey = G19Key.None;
    }

    /// <summary>Walks the profile list; M1 goes back, M3 goes forward, both wrap around.</summary>
    private void StepProfile(int delta)
    {
        var profiles = _profiles.Profiles;
        if (profiles.Count == 0)
            return;

        var index = (_profiles.ActiveIndex + delta + profiles.Count) % profiles.Count;
        ApplyProfile(profiles[index].Id, persist: true);
    }

    // ---- jump to profile number -------------------------------------------------------------

    /// <summary>
    /// Starts the "type a profile number" mode: while it runs, digits are captured system-wide and
    /// swallowed, the LCD shows the entered number, and Enter switches, Esc cancels.
    /// </summary>
    private void BeginGoto()
    {
        _gotoDigits = "";
        _gotoTimer.Stop();
        _gotoTimer.Start();

        RenderScreen();
    }

    /// <summary>Combined hook handler: G-key F-key suppression first, then jump-mode digits.</summary>
    private bool OnKeyboardHookKey(KeyboardHookKeyEvent key)
    {
        if (_functionKeyGuard.ShouldSwallow(key))
            return true;

        // Diagnostic: every hook key-down lands in the key log so the multimedia keys can be
        // identified even when Windows reports them as WM_APPCOMMAND instead of a virtual key.
        if (key.IsDown && !key.IsInjected)
            Dispatcher.BeginInvoke(() => AddKeyLog(
                $"HOOK  VK=0x{key.VirtualKey:X2}  scan=0x{key.ScanCode:X2}  "
                + $"flags=0x{key.Flags:X2}  {(MediaKeyRouter.IsMediaKey(key.VirtualKey)
                    ? "→ " + MediaKeyRouter.Route(key.VirtualKey) : "-")}"));

        // Observe multimedia keys without swallowing them: Windows must still change the master
        // volume / mute state and drive the focused media player. The overlay merely mirrors that
        // and lets the same key steer the active video widget when there is one.
        if (key.IsDown && !key.IsInjected && MediaKeyRouter.IsMediaKey(key.VirtualKey))
        {
            var action = MediaKeyRouter.Route(key.VirtualKey);
            Dispatcher.BeginInvoke(() => OnMediaKey(action));
        }

        return key.IsDown && OnGotoKey(key.VirtualKey);
    }

    /// <summary>
    /// Observes WM_APPCOMMAND for keyboards whose multimedia keys do not produce a VK code. The
    /// command sits in the high word of lParam; <c>handled</c> stays false so Windows still performs
    /// the key's original function (volume, transport) in the focused application.
    /// </summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0319) // WM_APPCOMMAND
        {
            var command = (int)((long)lParam >> 16) & 0xFFFF;
            var action = MediaKeyRouter.RouteAppCommand(command);
            AddKeyLog($"APPCOMMAND cmd={command}  → {(action == LcdMediaAction.None ? "-" : action.ToString())}");
            if (action != LcdMediaAction.None)
                Dispatcher.BeginInvoke(() => OnMediaKey(action));
            // Deliberately not handled: Windows must keep doing its own media/volume action.
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Activates the LCD overlay for a Windows multimedia key and steers the active video. The key's
    /// original Windows function is never suppressed; the hook only mirrors and forwards it.
    /// </summary>
    private void OnMediaKey(LcdMediaAction action) =>
        HandleMediaAction(action, "MEDIA", G19Key.None, DateTimeOffset.Now);

    /// <summary>True when a macro is bound to the G-key that belongs to this F-key.</summary>
    private bool IsMacroBoundFunctionKey(int virtualKey)
    {
        var key = G19KeyMap.FromFunctionKeyVirtualKey(virtualKey);
        return key is >= G19Key.G1 and <= G19Key.G12
            && ActiveProfile.Actions.TryGetValue(key.ToString(), out var text)
            && KeyAction.Parse(text).Kind == KeyActionKind.Macro;
    }

    private bool OnGotoKey(int virtualKey)
    {
        if (_gotoDigits is null)
            return false;

        var digit = virtualKey switch
        {
            >= 0x30 and <= 0x39 => virtualKey - 0x30, // top row 0-9
            >= 0x60 and <= 0x69 => virtualKey - 0x60, // numpad 0-9
            _ => -1,
        };

        if (digit >= 0)
        {
            if (_gotoDigits.Length < 3)
                _gotoDigits += (char)('0' + digit);

            RestartGotoTimer();
            RenderScreen();
            return true;
        }

        switch (virtualKey)
        {
            case 0x08: // backspace
                if (_gotoDigits.Length > 0)
                    _gotoDigits = _gotoDigits[..^1];

                RestartGotoTimer();
                RenderScreen();
                return true;

            case 0x0D: // enter
                CommitGoto();
                return true;

            case 0x1B: // escape
                EndGoto();
                return true;

            default:
                // Any other key ends the mode and is passed on normally.
                EndGoto();
                return false;
        }
    }

    private void RestartGotoTimer()
    {
        _gotoTimer.Stop();
        _gotoTimer.Start();
    }

    private void CommitGoto()
    {
        var text = _gotoDigits ?? "";
        EndGoto();

        if (!int.TryParse(text, out var number) || number < 1 || number > _profiles.Profiles.Count)
            return;

        ApplyProfile(_profiles.Profiles[number - 1].Id, persist: true);
    }

    private void OnGotoTimeout(object? sender, EventArgs e) => EndGoto();

    private void EndGoto()
    {
        _gotoTimer.Stop();
        _gotoDigits = null;

        if (!_manualFrame)
            RenderScreen();
    }

    /// <summary>Applies a stored profile (colour, brightness, M-LED) and updates the UI.</summary>
    private void ApplyProfile(string id, bool persist)
    {
        if (_profiles.Find(id) is not { } profile)
            return;

        _profiles.ActiveId = profile.Id;
        _mLedOn = true;
        _backlightHex = profile.Backlight;
        SyncBacklightWheel(_backlightHex);

        // Setting the slider raises ValueChanged, whose debounced tick sends the brightness.
        if (Math.Abs(Brightness.Value - profile.Brightness) > 0.5)
            Brightness.Value = profile.Brightness;
        else
            SendBrightness(profile.Brightness);

        _updatingKeyBrightness = true;
        if (Math.Abs(KeyBrightness.Value - profile.KeyBrightness) > 0.5)
            KeyBrightness.Value = profile.KeyBrightness;

        KeyBrightnessLabel.Text = $"{profile.KeyBrightness} %";
        _updatingKeyBrightness = false;

        SendBacklight();
        StartLedSequence(_profiles.ActiveIndex + 1);

        if (!_manualFrame)
            RenderScreen();

        if (persist)
            SaveProfiles();
        else
            UpdateProfileUi();
    }

    private bool SendBacklight()
    {
        if (_device?.Lighting is not { } lighting)
        {
            ColorStatus.Text = UiLanguage.T("keine HID-Verbindung");
            return false;
        }

        var (r, g, b) = Rgb565.ToRgb(Rgb565.FromHex(_backlightHex));
        (r, g, b) = LcdColor.Scale((r, g, b), ActiveProfile.KeyBrightness);
        var ok = lighting.SetBacklight(r, g, b);
        ColorStatus.Text = ok
            ? UiLanguage.TFormat($"gesetzt: #{_backlightHex} · {ActiveProfile.KeyBrightness} %")
            : UiLanguage.T("Schreibfehler");
        return ok;
    }

    /// <summary>Phases of the M-LED animation, used for the on-screen explanation.</summary>
    private enum LedPhase
    {
        Start,
        Digit,
        Pause,
        End,
    }

    /// <summary>One step of the LED animation: what to light, for how long, and why.</summary>
    private readonly record struct LedStep(
        byte Mask, int Hold, LedPhase Phase, int DigitIndex, int DigitCount, int DigitValue);

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Starts the LED sequence that shows a profile number: two short pulses, then one decimal
    /// digit after the other in binary (one hold on, one hold off between digits), then two long
    /// pulses - and then it repeats forever. Digit 0 lights all four LEDs because "all off" is
    /// the pause.
    /// </summary>
    private void StartLedSequence(int number)
    {
        _ledTimer.Stop();
        _ledNumber = Math.Max(1, number);
        _ledSequence = BuildLedSequence(_ledNumber, _profiles.Led);
        _ledStepIndex = 0;
        _ledRunning = true;
        ShowLedStep();
    }

    private static LedStep[] BuildLedSequence(int number, LedAnimationSettings timing)
    {
        var steps = new List<LedStep>();

        void Pulses(LedPhase phase, int hold)
        {
            for (var i = 0; i < 2; i++)
            {
                steps.Add(new LedStep(KeyboardLighting.AllLedMask, hold, phase, 0, 0, 0));
                steps.Add(new LedStep(0x00, hold, phase, 0, 0, 0));
            }
        }

        Pulses(LedPhase.Start, timing.ShortPulseMs);

        var digits = Math.Max(1, number).ToString(CultureInfo.InvariantCulture);

        for (var i = 0; i < digits.Length; i++)
        {
            if (i > 0)
                steps.Add(new LedStep(0x00, timing.DigitHoldMs, LedPhase.Pause, i, digits.Length, 0));

            var value = digits[i] - '0';
            steps.Add(new LedStep(
                KeyboardLighting.MaskOfDigit(value), timing.DigitHoldMs, LedPhase.Digit, i, digits.Length, value));
        }

        // A digit 0 lights all four LEDs, which is also the end pulse colour; the short gap keeps
        // the two apart.
        steps.Add(new LedStep(0x00, timing.ShortPulseMs, LedPhase.Pause, 0, 0, 0));

        Pulses(LedPhase.End, timing.LongPulseMs);

        return [.. steps];
    }

    private void ShowLedStep()
    {
        if (_ledSequence.Length == 0)
            return;

        var step = _ledSequence[_ledStepIndex];
        SendLedMask(step.Mask);
        UpdateLedPanel(step);

        _ledTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, step.Hold));
        _ledTimer.Start();
    }

    private void OnLedTick(object? sender, EventArgs e)
    {
        _ledTimer.Stop();

        if (!_ledRunning || _ledSequence.Length == 0)
            return;

        _ledStepIndex = (_ledStepIndex + 1) % _ledSequence.Length;
        ShowLedStep();
    }

    /// <summary>Cancels the animation and leaves the M-LEDs dark.</summary>
    private void StopLedSequence()
    {
        _ledRunning = false;
        _ledTimer.Stop();
        SendLedMask(0x00);

        SetLamp(LedM1, false);
        SetLamp(LedM2, false);
        SetLamp(LedM3, false);
        SetLamp(LedMR, false);
        LedReadout.Text = UiLanguage.T("LED aus · Animation gestoppt");
    }

    /// <summary>Mirrors the current step on the four lamps and explains it in words.</summary>
    private void UpdateLedPanel(LedStep step)
    {
        SetLamp(LedM1, (step.Mask & 0x80) != 0);
        SetLamp(LedM2, (step.Mask & 0x40) != 0);
        SetLamp(LedM3, (step.Mask & 0x20) != 0);
        SetLamp(LedMR, (step.Mask & 0x10) != 0);

        LedReadout.Text = step.Phase switch
        {
            LedPhase.Start => UiLanguage.TFormat($"Profil {_ledNumber} · Start-Signal (2× kurz)"),
            LedPhase.End => UiLanguage.TFormat($"Profil {_ledNumber} · Ende-Signal (2× lang)"),
            LedPhase.Digit =>
                UiLanguage.TFormat($"Profil {_ledNumber} · Ziffer {step.DigitIndex + 1}/{step.DigitCount}: {step.DigitValue} = {DescribeMask(step.Mask)}"),
            _ => UiLanguage.TFormat($"Profil {_ledNumber} · Pause"),
        };
    }

    private static void SetLamp(Border lamp, bool on) => lamp.Background = on ? LampOn : LampOff;

    /// <summary>Turns a mask into LED names, e.g. <c>0x90</c> → "M1 + MR".</summary>
    private static string DescribeMask(byte mask)
    {
        if (mask == 0)
            return UiLanguage.T("aus");

        if (mask == KeyboardLighting.AllLedMask)
            return UiLanguage.T("alle vier");

        var names = new List<string>(4);

        if ((mask & 0x80) != 0) names.Add("M1");
        if ((mask & 0x40) != 0) names.Add("M2");
        if ((mask & 0x20) != 0) names.Add("M3");
        if ((mask & 0x10) != 0) names.Add("MR");

        return string.Join(" + ", names);
    }

    private bool SendLedMask(byte mask)
    {
        if (_device?.Lighting is not { } lighting)
            return false;

        return mask == 0 ? lighting.SetMacroLedsOff() : lighting.SetMacroMask(mask);
    }

    /// <summary>Shows the saved timings in the three text boxes.</summary>
    private void RefreshLedTimingBoxes()
    {
        LedShortPulse.Text = _profiles.Led.ShortPulseMs.ToString(CultureInfo.InvariantCulture);
        LedLongPulse.Text = _profiles.Led.LongPulseMs.ToString(CultureInfo.InvariantCulture);
        LedDigitHold.Text = _profiles.Led.DigitHoldMs.ToString(CultureInfo.InvariantCulture);
    }

    private void OnApplyLedTimings(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(LedShortPulse.Text, out var shortMs)
            || !int.TryParse(LedLongPulse.Text, out var longMs)
            || !int.TryParse(LedDigitHold.Text, out var digitMs))
        {
            LedTimingStatus.Text = UiLanguage.T("Zahlen erwartet");
            return;
        }

        _profiles.Led.ShortPulseMs = shortMs;
        _profiles.Led.LongPulseMs = longMs;
        _profiles.Led.DigitHoldMs = digitMs;
        _profiles.Led.Normalize();

        SaveProfiles();
        RefreshLedTimingBoxes();

        LedTimingStatus.Text =
            UiLanguage.TFormat($"übernommen · {_profiles.Led.ShortPulseMs}/{_profiles.Led.LongPulseMs}/{_profiles.Led.DigitHoldMs} ms");

        if (_ledRunning)
            StartLedSequence(_ledNumber);
    }

    /// <summary>Small helper: type 0-15 and see which LEDs that is.</summary>
    private void OnLedProbeChanged(object sender, TextChangedEventArgs e)
    {
        var text = LedProbe.Text.Trim();

        if (text.Length == 0)
        {
            LedProbeResult.Text = UiLanguage.T("0–15 eingeben");
            return;
        }

        if (!int.TryParse(text, out var value) || value is < 0 or > 15)
        {
            LedProbeResult.Text = UiLanguage.T("nur 0–15");
            return;
        }

        LedProbeResult.Text = $"{value} = {DescribeMask(KeyboardLighting.MaskOfNumber(value))}";
    }

    private void SendBrightness(int value)
    {
        if (_device?.Lcd is { IsOpen: true } lcd)
            Task.Run(() => lcd.SetBrightness(value));
    }

    private void UpdateProfileUi()
    {
        var profile = ActiveProfile;
        var position = $"{_profiles.ActiveIndex + 1}/{_profiles.Profiles.Count}";

        ProfileName.Text = profile.Name;
        ProfileStatus.Text = _mLedOn
            ? UiLanguage.TFormat($"aktiv {position} · {profile.Name} · #{profile.Backlight} · LCD {profile.Brightness} % · Tasten {profile.KeyBrightness} %")
            : UiLanguage.TFormat($"LED aus · {position} „{profile.Name}“ bleibt gespeichert");

        if (_profileSaveError is not null)
            ProfileStatus.Text += UiLanguage.TFormat($" · nicht gespeichert: {_profileSaveError}");

        ProfileStatus.ToolTip = UiLanguage.TFormat($"{ProfileStore.DefaultPath}\nM-LEDs: Profilnummer Ziffer für Ziffer binär (M1=1, M2=2, M3=4, MR=8), Pause zwischen den Ziffern. Ziffer 0 = alle vier LEDs an, weil „alles aus“ die Pause ist. Die Sequenz wiederholt sich; Puls- und Ziffernzeiten stehen im Feld „M-LEDs“.");
        RefreshProfileList();
        RefreshGKeyList();
    }

    /// <summary>Fills the list box; selection changes are ignored while this runs.</summary>
    private void RefreshProfileList()
    {
        _updatingProfileList = true;

        try
        {
            ProfileList.Items.Clear();

            for (var i = 0; i < _profiles.Profiles.Count; i++)
            {
                var profile = _profiles.Profiles[i];
                ProfileList.Items.Add($"{i + 1}. {profile.Name}");
            }

            ProfileList.SelectedIndex = _profiles.ActiveIndex;
        }
        finally
        {
            _updatingProfileList = false;
        }
    }

    private void SaveProfiles()
    {
        _profileSaveError = ProfileStore.TrySave(_profiles, out var error) ? null : error;
        UpdateProfileUi();
    }

    private void OnBacklightWheelColorChanged(Color color)
    {
        var hex = Rgb565.ToHex(Rgb565.FromRgb(color.R, color.G, color.B));
        ApplyColor(hex);
    }

    private void SyncBacklightWheel(string hex)
    {
        var (r, g, b) = Rgb565.ToRgb(Rgb565.FromHex(hex));
        BacklightWheel.SetColor(Color.FromRgb(r, g, b));
    }

    private void ApplyColor(string hex)
    {
        try
        {
            _ = Rgb565.FromHex(hex);
            _backlightHex = hex.Trim().TrimStart('#').ToUpperInvariant();
                SyncBacklightWheel(_backlightHex);

            ActiveProfile.Backlight = _backlightHex;
            SendBacklight();
            SaveProfiles();

            if (!_manualFrame)
                RenderScreen();
        }
        catch (FormatException)
        {
            ColorStatus.Text = UiLanguage.T("ungültiger Wert");
        }
    }

    private void OnProfilePrev(object sender, RoutedEventArgs e) => StepProfile(-1);

    private void OnProfileNext(object sender, RoutedEventArgs e) => StepProfile(+1);

    private void OnProfileGoto(object sender, RoutedEventArgs e) => BeginGoto();

    private void OnProfileAdd(object sender, RoutedEventArgs e)
    {
        var profile = _profiles.Add();
        ApplyProfile(profile.Id, persist: true);

        ProfileName.Focus();
        ProfileName.SelectAll();
    }

    private void OnProfileDelete(object sender, RoutedEventArgs e)
    {
        if (!_profiles.Remove(_profiles.ActiveId))
        {
            ProfileStatus.Text = UiLanguage.T("mindestens ein Profil bleibt erhalten");
            return;
        }

        ApplyProfile(_profiles.ActiveId, persist: true);
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingProfileList || ProfileList.SelectedIndex < 0)
            return;

        var index = ProfileList.SelectedIndex;
        if (index >= _profiles.Profiles.Count)
            return;

        var id = _profiles.Profiles[index].Id;
        if (id != _profiles.ActiveId)
            ApplyProfile(id, persist: true);
    }

    private void OnProfileLedOff(object sender, RoutedEventArgs e)
    {
        _mLedOn = false;
        StopLedSequence();
        UpdateProfileUi();

        if (!_manualFrame)
            RenderScreen();
    }

    private void OnRenameProfile(object sender, RoutedEventArgs e) => RenameProfile();

    private void OnProfileNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            RenameProfile();
    }

    private void RenameProfile()
    {
        var name = ProfileName.Text.Trim();
        if (name.Length == 0)
        {
            UpdateProfileUi();
            return;
        }

        ActiveProfile.Name = name.Length > 40 ? name[..40] : name;
        SaveProfiles();

        if (!_manualFrame)
            RenderScreen();
    }

    private void OnScreenSelect(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
            return;

        if (tag.StartsWith("applet:", StringComparison.Ordinal))
        {
            var parts = tag[7..].Split(':');
            if (parts.Length == 2
                && int.TryParse(parts[0], out var processId)
                && uint.TryParse(parts[1], out var sessionKey)
                && ActivateAppletPage(processId, sessionKey))
                UpdateStats();
            return;
        }

        StopMirror(render: false);
        StopVideo(render: false);
        _manualFrame = false;
        LeaveAppletMode();

        if (tag == "auto")
        {
            _autoRotate = true;
            _lastRotation = DateTimeOffset.Now;
            ClearRememberedPage();
        }
        else
        {
            _autoRotate = false;
            _screenIndex = Math.Clamp(int.Parse(tag), 0, _screens.Count - 1);
            SyncCoordinatorPage();
            RememberCurrentPage();
        }

        RenderScreen();
        UpdateStats();
    }

    /// <summary>
    /// Jumps to an LCD page by <c>next</c>, <c>prev</c> or a 1-based number. Used by the
    /// <c>page:</c> G-key action; mirrors and videos are stopped because they own the LCD.
    /// </summary>
    private void SwitchToPage(string target)
    {
        if (_screens.Count == 0)
            return;

        var wanted = target.Trim().ToLowerInvariant();
        var index = wanted switch
        {
            "next" or "weiter" => (_screenIndex + 1) % _screens.Count,
            "prev" or "previous" or "zurück" or "zurueck" =>
                (_screenIndex - 1 + _screens.Count) % _screens.Count,
            _ => int.TryParse(wanted, out var number) ? number - 1 : -1,
        };

        if (index < 0 || index >= _screens.Count)
        {
            ActionStatus.Text = UiLanguage.TFormat($"Karte „{target}“ gibt es nicht.");
            return;
        }

        StopMirror(render: false);
        StopVideo(render: false);
        _manualFrame = false;
        LeaveAppletMode();
        _autoRotate = false;
        _screenIndex = index;
        SyncCoordinatorPage();
        RememberCurrentPage();

        RenderScreen();
        UpdateStats();
        ActionStatus.Text = UiLanguage.TFormat($"Karte {index + 1}/{_screens.Count}: {_screens[index].Title}");
    }

    /// <summary>Stable key for an LCD page; built-in pages are deliberately not persistent.</summary>
    private static string? ScreenKey(ILcdScreen screen) => screen switch
    {
        WidgetScreen widget => "layout:" + widget.PageKey,
        PluginScreen plugin => plugin.PageKey,
        _ => null,
    };

    private string? CurrentScreenKey() => _screenIndex >= 0 && _screenIndex < _screens.Count
        ? ScreenKey(_screens[_screenIndex])
        : null;

    /// <summary>Remembers the current user-selected card/plugin page in the profile file.</summary>
    private void RememberCurrentPage()
    {
        var key = CurrentScreenKey();
        if (key is null || string.Equals(_profiles.LastPageKey, key, StringComparison.Ordinal))
            return;

        _profiles.LastPageKey = key;
        _profileSaveError = ProfileStore.TrySave(_profiles, out var error) ? null : error;
    }

    /// <summary>Forgets a persisted page when the user switches to a transient mode.</summary>
    private void ClearRememberedPage()
    {
        if (_profiles.LastPageKey is null)
            return;

        _profiles.LastPageKey = null;
        _profileSaveError = ProfileStore.TrySave(_profiles, out var error) ? null : error;
    }

    /// <summary>Restores the last card/plugin page after the page list has been built.</summary>
    private void RestoreLastPage()
    {
        if (_profiles.LastPageKey is not { } key)
            return;

        var index = _screens.FindIndex(s => ScreenKey(s) == key);
        if (index < 0)
        {
            // A deleted/renamed layout or plugin must not leave a stale key behind.
            _profiles.LastPageKey = null;
            _profileSaveError = ProfileStore.TrySave(_profiles, out var error) ? null : error;
            return;
        }

        _autoRotate = false;
        _screenIndex = index;
        _lastRotation = DateTimeOffset.Now;
        SyncCoordinatorPage();
    }

    /// <summary>
    /// Rebuilds the page list: the built-in pages (four in Debug), one page per JSON layout in
    /// <c>%APPDATA%\G19Control\lcd</c> and one page per plugin DLL.
    /// </summary>
    private void RefreshScreens()
    {
        var previousKey = CurrentScreenKey();

        // The previous plugin instances are replaced below. Shut them down first so storage is
        // flushed and input receivers are unsubscribed before new ones can register.
        _pluginRuntime.DisposePluginHosts();
        _pluginRuntime.SetActiveOwner(null);
        LcdPluginLoader.Unload(_screens.OfType<PluginScreen>().Select(screen => screen.Entry));
        _screens.Clear();
        WpfLcdCanvas.ClearCaches();
        _screens.Add(new ClockScreen());
        _screens.Add(new SystemScreen());
        _screens.Add(new DeviceScreen());
#if DEBUG
        _screens.Add(new OnboardTestScreen());
#endif

        var errors = new List<string>();
        var files = LcdLayout.EnumerateFiles();

        // First start: a sample layout makes the feature visible without opening the editor.
        if (files.Count == 0 && !Directory.Exists(LcdLayout.Folder))
        {
            try
            {
                LcdLayout.CreateDefault(UiLanguage.T("Standard")).Save();
                files = LcdLayout.EnumerateFiles();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(UiLanguage.TFormat($"Standard-Layout: {ex.Message}"));
            }
        }

        var videoTargets = new List<VideoTargetDescriptor>();

        foreach (var file in files)
        {
            try
            {
                var layout = LcdLayout.Load(file);
                var screen = new WidgetScreen(layout, Path.GetDirectoryName(file), _coordinator);
                _screens.Add(screen);
                videoTargets.AddRange(screen.BuildVideoTargets());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or System.Text.Json.JsonException or InvalidDataException)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        foreach (var plugin in LcdPluginLoader.Load(errors, _pluginRuntime))
            _screens.Add(new PluginScreen(plugin));

        if (previousKey is not null)
        {
            var index = _screens.FindIndex(s => ScreenKey(s) == previousKey);
            if (index >= 0)
                _screenIndex = index;
        }

        _screenIndex = Math.Clamp(_screenIndex, 0, Math.Max(0, _screens.Count - 1));
        _coordinator.SetTargets(videoTargets);
        SyncCoordinatorPage();
        BuildPageButtons(force: true);

        // The old receivers are gone and the new instances are registered above. Re-establish the
        // routing here instead of waiting for the next rendered frame.
        SyncPluginInputRouting();

        if (errors.Count > 0)
        {
            PageStatus.Text = string.Join(" · ", errors);
        }
        else
        {
            var layouts = _screens.Count(s => s is WidgetScreen);
            var plugins = _screens.Count(s => s is PluginScreen);
            PageStatus.Text = UiLanguage.TFormat($"{_screens.Count} Karten · {layouts} Layout(s) · {plugins} Plugin(s)");
        }
    }

    /// <summary>
    /// Restarts every plugin instance without rebuilding layouts or video targets. Python scripts
    /// are re-read because their child process is stopped here; C# assemblies stay loaded by the
    /// default load context until the application exits, so changed DLLs still need a full restart.
    /// Returns true when a plugin failed to load.
    /// </summary>
    private bool ReloadPlugins(out int pluginCount)
    {
        var previousKey = CurrentScreenKey();
        var errors = new List<string>();

        try
        {
            var oldPlugins = _screens.OfType<PluginScreen>()
                .Select(screen => screen.Entry).ToArray();
            _pluginRuntime.DisposePluginHosts();
            _pluginRuntime.SetActiveOwner(null);
            _screens.RemoveAll(screen => screen is PluginScreen);
            LcdPluginLoader.Unload(oldPlugins);

            foreach (var plugin in LcdPluginLoader.Load(errors, _pluginRuntime))
                _screens.Add(new PluginScreen(plugin));
        }
        catch (Exception ex)
        {
            errors.Add(UiLanguage.TFormat($"Plugin-Reload: {ex.Message}"));
        }

        if (previousKey is not null)
        {
            var index = _screens.FindIndex(s => ScreenKey(s) == previousKey);
            if (index >= 0)
                _screenIndex = index;
        }

        _screenIndex = Math.Clamp(_screenIndex, 0, Math.Max(0, _screens.Count - 1));
        SyncPluginInputRouting();
        RenderScreen();

        // The page strip is rebuilt once in OnReloadExternal after applets were restarted, too.
        pluginCount = _screens.Count(screen => screen is PluginScreen);
        PageStatus.Text = errors.Count > 0
            ? string.Join(" · ", errors)
            : UiLanguage.TFormat($"{_screens.Count} Karten · {_screens.Count(s => s is WidgetScreen)} Layout(s) · {pluginCount} Plugin(s)");
        AddKeyLog(UiLanguage.TFormat($"{DateTimeOffset.Now:HH:mm:ss.fff}  Externe neu geladen · {pluginCount} Plugin(s){(errors.Count > 0 ? " · " + string.Join(" · ", errors) : "")}"));
        return errors.Count > 0;
    }

    /// <summary>One button for both external extension points: plugins and LGS applets.</summary>
    private void OnReloadExternal(object sender, RoutedEventArgs e)
    {
        var failed = ReloadPlugins(out var pluginCount);
        ReloadApplets();
        BuildPageButtons(force: true);
        ActionStatus.Text = failed
            ? UiLanguage.T("Externe neu geladen mit Fehlern")
            : UiLanguage.TFormat($"Externe neu geladen · {pluginCount} Plugin(s)");
    }

    /// <summary>Tells the coordinator which page's video widgets the LCD keys may control.</summary>
    private void SyncCoordinatorPage()
    {
        var key = _screenIndex >= 0 && _screenIndex < _screens.Count
                  && _screens[_screenIndex] is WidgetScreen widget
            ? widget.PageKey
            : null;
        _coordinator.SetActivePage(key);
    }

    /// <summary>
    /// Keeps the GUI in sync with an LCD volume change. The widget object was updated first by the
    /// coordinator, so rendering and preview already show the new value.
    /// </summary>
    private void OnWidgetVolumeChanged(VideoTargetDescriptor target, int volume)
    {
        _lcdEditor?.UpdateVolumeFromLcd(target.PageKey, target.WidgetIndex, volume);
        ActionStatus.Text = UiLanguage.TFormat($"Lautstärke {volume} %{(volume == 0 ? UiLanguage.T(" · stumm") : "")} · {target.Title}");

        _pendingVolumeSaves.Add(target.PageKey);
        _volumeSaveTimer.Stop();
        _volumeSaveTimer.Start();
    }

    /// <summary>Saves edited layouts once, long after the last key press, without rebuilding pages.</summary>
    private void OnVolumeSaveTick(object? sender, EventArgs e)
    {
        _volumeSaveTimer.Stop();

        foreach (var pageKey in _pendingVolumeSaves.ToList())
        {
            var screen = _screens.OfType<WidgetScreen>()
                .FirstOrDefault(s => string.Equals(s.PageKey, pageKey, StringComparison.OrdinalIgnoreCase));
            if (screen is null)
                continue;

            try
            {
                screen.Layout.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                PageStatus.Text = UiLanguage.TFormat($"Lautstärke konnte nicht gespeichert werden: {ex.Message}");
            }
        }

        _pendingVolumeSaves.Clear();
    }

    /// <summary>
    /// Rebuilds the page strip only when its identities change. Built-in cards, plugin pages and
    /// applet pages get one row each, separated by a single line break. Applet frames raise
    /// <see cref="LgsAppletHost.AppletsChanged"/>, but replacing buttons on every frame makes a
    /// click unreliable because WPF destroys the button under the pointer mid-click.
    /// </summary>
    private void BuildPageButtons(bool force = false)
    {
        var builtIn = new List<(string Text, string Tag)> { ("Auto", "auto") };
        var plugins = new List<(string Text, string Tag)>();

        for (var i = 0; i < _screens.Count; i++)
        {
            if (_screens[i] is PluginScreen plugin)
                plugins.Add((plugin.Title, i.ToString()));
            else
                builtIn.Add((_screens[i].Title, i.ToString()));
        }

        var applets = new List<(string Text, string Tag)>();
        if (_deviceUi.ShowLgsApplet)
        {
            // One LCD page per registration, not per EXE: LCDClock.exe hosts two identities.
            var registrations = _lgsApplet.Applets;
            foreach (var info in registrations)
                applets.Add((AppletPageLabel(info, registrations),
                    $"applet:{info.ProcessId}:{info.SessionKey}"));
        }

        var groups = new[]
        {
            ("builtin", builtIn), ("plugin", plugins), ("applet", applets),
        };
        var signature = string.Join("\u001E", groups.SelectMany(group => group.Item2.Select(button =>
            $"{group.Item1}\u001F{button.Text.Length}:{button.Text}{button.Tag.Length}:{button.Tag}")));
        if (!force && signature == _pageButtonSignature)
            return;

        _pageButtonSignature = signature;
        FillPagePanel(PagePanel, builtIn);
        FillPagePanel(PluginPagePanel, plugins);
        FillPagePanel(AppletPagePanel, applets);
    }

    private void FillPagePanel(Panel panel, IReadOnlyList<(string Text, string Tag)> buttons)
    {
        panel.Children.Clear();
        panel.Visibility = Visible(buttons.Count > 0);
        foreach (var (text, tag) in buttons)
        {
            var button = new Button
            {
                Content = text,
                Tag = tag,
                Margin = new Thickness(0, 0, 4, 4),
            };
            button.Click += OnScreenSelect;
            panel.Children.Add(button);
        }
    }

    private void OnOpenLcdEditor(object sender, RoutedEventArgs e)
    {
        if (_lcdEditor is not null)
        {
            _lcdEditor.Activate();
            return;
        }

        var editor = new LcdEditorWindow { Owner = this, OpenFlowEditor = OpenFlowEditor };
        editor.LayoutsChanged += RefreshScreens;
        editor.ShowRequested += ShowLayout;
        editor.Closed += (_, _) =>
        {
            _lcdEditor = null;
            RefreshScreens();
            RenderScreen();
        };

        _lcdEditor = editor;
        editor.Show();
    }

    private void OnOpenLayerManager(object sender, RoutedEventArgs e)
    {
        if (_layerWindow is not null)
        {
            _layerWindow.Activate();
            return;
        }

        var window = new LayerManagerWindow(
            _layerConfig,
            _screens.Select(screen => screen.Title).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            _lgsApplet.Applets.Select(applet => applet.DisplayName).ToArray(),
            _lgsApplet.Applets.Select(applet => applet.Name).ToArray(),
            _screens.OfType<PluginScreen>().Select(screen => screen.Title)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            _pluginRuntime.PluginLayers.AvailableSources,
            () =>
            {
                _layerManager.Save(out _);
                // RenderScreen returns early while an applet owns the LCD, so refresh the overlay
                // here as well; otherwise a layer added in that mode would stay invisible.
                RefreshGlobalLayerOverlay(DateTimeOffset.Now, null);
            })
        {
            OpenFlowEditor = OpenFlowEditor,
            Changed = () => RefreshGlobalLayerOverlay(DateTimeOffset.Now, null),
        };
        window.Closed += (_, _) =>
        {
            _layerWindow = null;
            RenderScreen();
        };

        _layerWindow = window;
        window.Show();
    }

    private void OnOpenRuleEditor(object sender, RoutedEventArgs e)
    {
        if (_ruleWindow is not null)
        {
            _ruleWindow.Activate();
            return;
        }

        var window = new RuleEditorWindow(_stateEngine);
        window.Closed += (_, _) => _ruleWindow = null;
        _ruleWindow = window;
        window.Show();
    }

    /// <summary>Opens the one shared block editor used by all three editors.</summary>
    private void OpenFlowEditor()
    {
        if (_flowWindow is not null)
        {
            _flowWindow.Activate();
            return;
        }

        try
        {
            var window = new FlowEditorWindow(_stateEngine) { Owner = this };
            window.Closed += (_, _) => _flowWindow = null;
            _flowWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                UiLanguage.TFormat($"Der Block-Editor konnte nicht geöffnet werden:\n\n{ex}"),
                UiLanguage.T("Ablauf-Editor"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OnOpenFlowEditor(object sender, RoutedEventArgs e) => OpenFlowEditor();

    private void OnOpenContainer(object sender, RoutedEventArgs e)
    {
        if (_containerWindow is not null)
        {
            _containerWindow.Activate();
            return;
        }

        var window = new ContainerWindow(_profiles, _macros) { Owner = this };
        window.Closed += (_, _) => _containerWindow = null;

        _containerWindow = window;
        window.Show();
    }

    /// <summary>Jumps to the page of a freshly saved layout.</summary>
    private void ShowLayout(LcdLayout layout)
    {
        RefreshScreens();

        var index = _screens.FindIndex(s =>
            s is WidgetScreen widget
            && string.Equals(widget.Layout.FilePath, layout.FilePath, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
        {
            PageStatus.Text = UiLanguage.T("Layout ist noch nicht gespeichert – bitte im Editor speichern.");
            return;
        }

        StopMirror(render: false);
        StopVideo(render: false);
        _manualFrame = false;
        LeaveAppletMode();
        _autoRotate = false;
        _screenIndex = index;
        SyncCoordinatorPage();
        RememberCurrentPage();
        RenderScreen();
        UpdateStats();
    }

    private void OnBrightnessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BrightnessLabel is null)
            return;

        var value = (int)Math.Round(e.NewValue);
        BrightnessLabel.Text = $"{value} %";
        _pendingBrightness = value;

        _brightnessTimer.Stop();
        _brightnessTimer.Start();
    }

    private void OnBrightnessTick(object? sender, EventArgs e)
    {
        _brightnessTimer.Stop();
        var value = _pendingBrightness;
        _pendingBrightness = -1;

        if (value < 0)
            return;

        if (ActiveProfile.Brightness != value)
        {
            ActiveProfile.Brightness = value;
            SaveProfiles();
        }

        SendBrightness(value);
    }

    private void OnKeyBrightnessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingKeyBrightness || KeyBrightnessLabel is null)
            return;

        var value = (int)Math.Round(e.NewValue);
        KeyBrightnessLabel.Text = $"{value} %";
        _pendingKeyBrightness = value;

        _keyBrightnessTimer.Stop();
        _keyBrightnessTimer.Start();
    }

    private void OnKeyBrightnessTick(object? sender, EventArgs e)
    {
        _keyBrightnessTimer.Stop();
        var value = _pendingKeyBrightness;
        _pendingKeyBrightness = -1;

        if (value < 0)
            return;

        if (ActiveProfile.KeyBrightness != value)
        {
            ActiveProfile.KeyBrightness = value;
            SaveProfiles();
        }

        SendBacklight();
    }

    private void OnTestPattern(object sender, RoutedEventArgs e)
    {
        StopMirror(render: false);
        StopVideo(render: false);
        _manualFrame = true;
        LeaveAppletMode();

        _frame.Clear(Rgb565.Black);
        _frame.FillRectangle(0, 0, 160, 120, Rgb565.Red);
        _frame.FillRectangle(160, 0, 160, 120, Rgb565.Green);
        _frame.FillRectangle(0, 120, 160, 120, Rgb565.Blue);
        _frame.FillRectangle(160, 120, 160, 120, Rgb565.White);
        _frame.FillRectangle(0, 0, 40, 40, Rgb565.Magenta);
        _frame.FillRectangle(280, 200, 40, 40, Rgb565.Yellow);

        RefreshPreview();
        _display?.Submit(_frame);
        UpdateAnimationTimer();
    }

    private void OnBlack(object sender, RoutedEventArgs e)
    {
        StopMirror(render: false);
        StopVideo(render: false);
        _manualFrame = true;
        LeaveAppletMode();
        _frame.Clear(Rgb565.Black);
        RefreshPreview();
        _display?.Submit(_frame);
        UpdateAnimationTimer();
    }

    /// <summary>
    /// Starts the pattern test on the already open HID handle and switches the LCD to the live
    /// diagnostic page. The plugin page is preferred when the sample DLL is installed.
    /// </summary>
    private void OnStartOnboardTest(object sender, RoutedEventArgs e)
    {
        var tester = _device?.Onboard;
        if (tester is null)
        {
            ActionStatus.Text = UiLanguage.T("Onboard-Kanal nicht verfügbar – MI_01/COL02 muss HidUsb sein.");
            return;
        }

        if (!tester.TryStart(out var error))
        {
            ActionStatus.Text = UiLanguage.TFormat($"Onboard-Test gestartet: {error}");
            return;
        }

        StopMirror(render: false);
        StopVideo(render: false);
        _manualFrame = false;
        LeaveAppletMode();

        var index = _screens.FindIndex(s => s.Title == UiLanguage.T("Speichertest (Plugin)"));
        if (index < 0)
            index = _screens.FindIndex(s => s.Title == UiLanguage.T("Speichertest"));

        if (index >= 0)
        {
            _autoRotate = false;
            _screenIndex = index;
        }

        ActionStatus.Text = UiLanguage.TFormat($"Onboard-Test läuft · Karte {tester.Page} · Sektor {tester.Sector}");
        _onboardTestTimer.Start();
        RenderScreen();
        UpdateStats();
    }

    private void OnReconnect(object sender, RoutedEventArgs e) => Recover(UiLanguage.T("Neu verbinden"));

    // ---- screen mirroring -------------------------------------------------------------------

    private void RefreshCaptureTargets()
    {
        var previous = (CaptureTargetSelect.SelectedItem as CaptureChoice)?.ToString();
        CaptureTargetSelect.Items.Clear();

        var monitors = DisplayMonitors.Enumerate();

        if (monitors.Count == 0)
        {
            CaptureTargetSelect.Items.Add(new CaptureChoice(CaptureKind.Screen, IntPtr.Zero, null, UiLanguage.T("Hauptbildschirm")));
        }
        else
        {
            foreach (var monitor in monitors)
                CaptureTargetSelect.Items.Add(new CaptureChoice(CaptureKind.Screen, IntPtr.Zero, monitor, monitor.Label));
        }

        foreach (var window in DesktopCapture.EnumerateWindows())
            CaptureTargetSelect.Items.Add(new CaptureChoice(CaptureKind.Window, window.Handle, null, window.Title));

        var index = previous is null
            ? -1
            : CaptureTargetSelect.Items.Cast<CaptureChoice>()
                .ToList()
                .FindIndex(choice => string.Equals(choice.ToString(), previous, StringComparison.Ordinal));

        CaptureTargetSelect.SelectedIndex = index >= 0
            ? index
            : 0;
    }

    private void OnCaptureRefresh(object sender, RoutedEventArgs e) => RefreshCaptureTargets();

    private void OnCaptureToggle(object sender, RoutedEventArgs e)
    {
        if (_mirror.IsRunning)
        {
            StopMirror();
            return;
        }

        if (CaptureTargetSelect.SelectedItem is not CaptureChoice choice)
        {
            CaptureStatus.Text = UiLanguage.T("kein Ziel gewählt");
            return;
        }

        var fps = CaptureFps.SelectedItem is int value ? value : 10;
        var method = CaptureMethod.SelectedIndex switch
        {
            1 => MirrorMethod.Gdi,
            2 => MirrorMethod.Duplication,
            _ => MirrorMethod.Auto,
        };

        StartMirror(choice.Kind, choice.Handle, choice.Monitor, fps, method, CapturePark.IsChecked == true);
    }

    /// <summary>Starts the mirror and remembers the settings for a reconnect after standby.</summary>
    private void StartMirror(
        CaptureKind kind,
        IntPtr window,
        MonitorTarget? monitor,
        int fps,
        MirrorMethod method,
        bool park = false)
    {
        if (_display is null)
        {
            CaptureStatus.Text = UiLanguage.T("keine LCD-Verbindung");
            return;
        }

        // Only one producer may own the LCD.
        StopVideo(render: false);
        RestoreParkedWindow();

        if (park && kind == CaptureKind.Window && !DesktopCapture.IsMinimized(window))
        {
            if (DesktopCapture.TryParkOffscreen(window, out var position))
            {
                _parkedWindow = window;
                _parkedPosition = position;
            }
        }

        if (!_mirror.Start(kind, window, monitor, fps, method, _display, OnMirrorFrame, out var error))
        {
            RestoreParkedWindow();
            CaptureStatus.Text = error ?? UiLanguage.T("Start fehlgeschlagen");
            return;
        }

        _mirrorWanted = true;
        _mirrorKind = kind;
        _mirrorWindow = window;
        _mirrorMonitor = monitor;
        _mirrorPark = park;
        _mirrorFps = fps;
        _mirrorMethod = method;

        _manualFrame = false;
        LeaveAppletMode();
        CaptureToggle.Content = "Stop";
        _mirrorStats.Start();
        CaptureStatus.Text = UiLanguage.TFormat($"läuft · {_mirror.ActiveMethod}{(_mirrorPark ? UiLanguage.T(" · Fenster geparkt") : "")}{(_mirror.LastError is { } note ? " · " + note : "")}");
        UpdateAnimationTimer();
    }

    /// <summary>Puts a window back that was moved out of the desktop for mirroring.</summary>
    private void RestoreParkedWindow()
    {
        if (_parkedWindow == IntPtr.Zero)
            return;

        DesktopCapture.TryRestorePosition(_parkedWindow, _parkedPosition);
        _parkedWindow = IntPtr.Zero;
    }

    /// <summary>Picks the mirror up again after the device came back.</summary>
    private void ResumeMirror()
    {
        if (!_mirrorWanted || _mirror.IsRunning || _display is null)
            return;

        if (_mirrorKind == CaptureKind.Window
            && !DesktopCapture.TryGetWindowBounds(_mirrorWindow, out _, out _, out _, out _))
        {
            // Handle is gone (window closed during standby); keep the last LCD picture instead
            // of mirroring something arbitrary.
            _mirrorWanted = false;
            CaptureStatus.Text = UiLanguage.T("Fenster nicht mehr offen · Aufnahme beendet");
            return;
        }

        StartMirror(_mirrorKind, _mirrorWindow, _mirrorMonitor, _mirrorFps, _mirrorMethod, _mirrorPark);
    }

    /// <summary>Called on the mirror thread; marshals the newest frame to the preview.</summary>
    private void OnMirrorFrame() => Dispatcher.BeginInvoke(() =>
    {
        if (_mirror.IsRunning && _mirror.CopyLatest(_mirrorPixels))
            ShowPreview(_mirrorPixels);
    });

    private void OnMirrorStats(object? sender, EventArgs e)
    {
        if (!_mirror.IsRunning)
        {
            _mirrorStats.Stop();
            return;
        }

        var (width, height) = _mirror.SourceSize;
        CaptureStatus.Text = UiLanguage.TFormat($"läuft · {_mirror.ActiveMethod} · {_mirror.Frames} Bilder · Quelle {width}×{height}{(_mirror.LastError is { } error ? " · " + error : "")}");
    }

    private void StopMirror(bool render = true, bool keepIntent = false)
    {
        if (!keepIntent)
            _mirrorWanted = false;

        if (!_mirror.IsRunning)
            return;

        _mirror.Stop();
        _mirrorStats.Stop();
        RestoreParkedWindow();
        CaptureToggle.Content = "Start";
        CaptureStatus.Text = UiLanguage.T("gestoppt");

        if (render && !_manualFrame)
            RenderScreen();
    }

    private sealed class CaptureChoice(
        CaptureKind kind, IntPtr handle, MonitorTarget? monitor, string label)
    {
        public CaptureKind Kind { get; } = kind;

        public IntPtr Handle { get; } = handle;

        public MonitorTarget? Monitor { get; } = monitor;

        public override string ToString() => label;
    }

    // ---- video on the LCD -------------------------------------------------------------------

    private void OnBrowseVideo(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiLanguage.T("Video für das LCD wählen"),
            Filter = UiLanguage.T("Videos (*.mp4;*.mkv;*.avi;*.wmv;*.mov;*.m4v)|*.mp4;*.mkv;*.avi;*.wmv;*.mov;*.m4v|Alle Dateien (*.*)|*.*"),
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
            VideoPath.Text = dialog.FileName;
    }

    private void OnVideoToggle(object sender, RoutedEventArgs e)
    {
        if (_video.IsRunning)
        {
            StopVideo();
            return;
        }

        var path = VideoPath.Text.Trim();

        if (path.Length == 0 || !File.Exists(path))
        {
            VideoStatus.Text = UiLanguage.T("Bitte zuerst eine Videodatei wählen.");
            return;
        }

        var fps = VideoFps.SelectedItem is int value ? value : 30;
        StartVideo(path, VideoLoop.IsChecked == true, fps);
    }

    /// <summary>Starts playback; the video and the screen mirror never own the LCD together.</summary>
    private void StartVideo(string path, bool loop, int fps)
    {
        if (_display is null)
        {
            VideoStatus.Text = UiLanguage.T("keine LCD-Verbindung");
            return;
        }

        StopMirror(render: false);
        RefreshVideoOverlay();

        if (!_video.Start(path, loop, fps, _display, OnVideoFrame, out var error))
        {
            VideoStatus.Text = error ?? UiLanguage.T("Start fehlgeschlagen");
            VideoToggle.Content = "Start";
            _videoStats.Stop();
            return;
        }

        _videoWanted = true;
        _videoPath = path;
        _videoLoop = loop;
        _videoFps = Math.Clamp(fps, 1, 60);
        _videoStatsFrames = 0;
        _videoStatsAt = DateTimeOffset.Now;
        _manualFrame = false;
        LeaveAppletMode();
        VideoToggle.Content = "Stop";
        _videoStats.Start();
        UpdateAnimationTimer();

        StartDirectAudio(path, loop);
        VideoStatus.Text = VideoRunningStatus() + _videoAudioNote;

        // Direct playback owns the primary OSD volume line while it runs. Host audio uses the
        // slider value, so the overlay must show that value instead of the Windows master volume.
        var volume = (int)Math.Round(VideoVolume.Value);
        _coordinator.Overlay.SetVideoVolume(volume, volume == 0, true, path, DateTimeOffset.Now);
        RefreshVideoOverlay();
    }

    /// <summary>
    /// Starts the optional sound of the directly selected file. Widget audio is released first so
    /// two audio paths can never play at the same time.
    /// </summary>
    private void StartDirectAudio(string path, bool loop)
    {
        StopDirectAudio();

        if (VideoHostAudio.IsChecked != true)
            return;

        _coordinator.DetachAllAudio();
        _videoAudio = new HostAudioOutput(path, (int)Math.Round(VideoVolume.Value), loop);
        if (!_videoAudio.Start())
        {
            var error = _videoAudio.LastError ?? UiLanguage.T("Audioausgabe nicht verfügbar.");
            StopDirectAudio();
            _videoAudioNote = UiLanguage.TFormat($" · Ton: {error}");
            return;
        }

        _videoAudioNote = UiLanguage.TFormat($" · Ton {(int)Math.Round(VideoVolume.Value)} %");
    }

    /// <summary>
    /// Applies a media action to the directly selected file: its host volume is the slider value,
    /// so the OSD must show that value and not the Windows master volume.
    /// </summary>
    private void HandleDirectVideoAction(
        LcdMediaAction action, string label, G19Key key, DateTimeOffset now)
    {
        var volume = (int)Math.Round(VideoVolume.Value);

        switch (action)
        {
            case LcdMediaAction.VolumeUp:
            case LcdMediaAction.VolumeDown:
                volume = Math.Clamp(volume + (action == LcdMediaAction.VolumeUp ? 5 : -5), 0, 100);
                VideoVolume.Value = volume;
                _videoAudio?.SetVolume(volume);
                _videoAudioNote = UiLanguage.TFormat($" · Ton {volume} %");
                VideoStatus.Text = VideoRunningStatus() + _videoAudioNote;
                ActionStatus.Text = UiLanguage.TFormat($"Lautstärke {volume} % · {Path.GetFileName(_videoPath)}");
                break;

            case LcdMediaAction.PlayPause:
                if (_video.IsPaused)
                {
                    _video.Resume();
                    _videoAudio?.Resume();
                    ActionStatus.Text = UiLanguage.T("Direktes Video: Wiedergabe");
                }
                else
                {
                    _video.Pause();
                    _videoAudio?.Pause();
                    ActionStatus.Text = UiLanguage.T("Direktes Video: Pause");
                }
                break;

            case LcdMediaAction.Stop:
                StopVideo();
                return;

            case LcdMediaAction.Previous:
            case LcdMediaAction.Next:
                // A single file has no playlist to navigate, so the arrows always seek in it.
                SeekDirectVideo(action == LcdMediaAction.Next);
                break;

            case LcdMediaAction.ToggleSeekMode:
                _videoSeekMode = !_videoSeekMode;
                ActionStatus.Text = _videoSeekMode ? UiLanguage.T("Seek-Modus AN") : UiLanguage.T("Seek-Modus AUS");
                break;
        }

        _coordinator.Overlay.SetVideoVolume(volume, volume == 0, true, _videoPath, now, show: true);
    }

    private bool _videoSeekMode;

    private void SeekDirectVideo(bool forward)
    {
        var step = TimeSpan.FromSeconds(Math.Clamp(_directSeekSeconds, 1, 60));
        _video.Seek(forward ? step : -step);
        ActionStatus.Text = UiLanguage.TFormat($"{(forward ? UiLanguage.T("Direktes Video: Vor ") : UiLanguage.T("Direktes Video: Zurück "))}{step.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s");
    }

    /// <summary>Seek step for the directly selected file (same 1–60 s range as layout widgets).</summary>
    private int _directSeekSeconds = 10;

    private void StopDirectAudio()
    {
        _videoAudio?.Dispose();
        _videoAudio = null;
        _videoAudioNote = "";
    }

    private string VideoRunningStatus()
    {
        var (width, height) = _video.SourceSize;
        return UiLanguage.TFormat($"läuft · {width}×{height} · Ziel {_videoFps} fps{(_videoLoop ? UiLanguage.T(" · Schleife") : "")}");
    }

    /// <summary>Applies the audio checkbox while the file is already playing.</summary>
    private void OnVideoHostAudioChanged(object sender, RoutedEventArgs e)
    {
        if (_video.IsRunning && _videoPath is not null)
        {
            StartDirectAudio(_videoPath, _videoLoop);
            VideoStatus.Text = VideoRunningStatus() + _videoAudioNote;
        }
        else
        {
            StopDirectAudio();
        }
    }

    /// <summary>Gives up direct audio when an LCD-controlled widget starts its own output.</summary>
    private void OnWidgetAudioStarting() => StopDirectAudio();

    private void OnVideoVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var volume = (int)Math.Round(e.NewValue);
        if (VideoVolumeLabel is not null)
            VideoVolumeLabel.Text = volume + " %";
        _videoAudio?.SetVolume(volume);
        _coordinator.Overlay.SetVideoVolume(
            volume, volume == 0, _video.IsRunning, _videoPath, DateTimeOffset.Now,
            show: _video.IsRunning);
        RefreshVideoOverlay();
    }

    private void StopVideo(bool render = true, bool keepIntent = false)
    {
        if (!keepIntent)
            _videoWanted = false;

        if (!_video.IsRunning)
            return;

        StopDirectAudio();
        _video.Stop();
        _videoStats.Stop();
        VideoToggle.Content = "Start";
        VideoStatus.Text = UiLanguage.T("gestoppt");
        _coordinator.RestoreOverlayVideo();
        RefreshVideoOverlay();

        if (render && !_manualFrame)
            RenderScreen();

        UpdateAnimationTimer();
    }

    /// <summary>Starts the same file again after the keyboard came back.</summary>
    private void ResumeVideo()
    {
        if (!_videoWanted || _video.IsRunning || _display is null || _videoPath is null)
            return;

        if (!File.Exists(_videoPath))
        {
            _videoWanted = false;
            VideoStatus.Text = UiLanguage.T("Datei nicht mehr vorhanden");
            return;
        }

        StartVideo(_videoPath, _videoLoop, _videoFps);
    }

    /// <summary>Called on the video thread; marshals the newest frame to the preview.</summary>
    private void OnVideoFrame() => Dispatcher.BeginInvoke(() =>
    {
        if (_video.IsRunning && _video.CopyLatest(_videoPixels))
            ShowPreview(_videoPixels);
    });

    private void OnVideoStats(object? sender, EventArgs e)
    {
        if (!_video.IsRunning)
        {
            // End of file without looping: the last picture stays on the LCD.
            StopDirectAudio();
            _videoStats.Stop();
            VideoToggle.Content = "Start";
            _videoWanted = false;
            VideoStatus.Text = _video.LastError ?? UiLanguage.T("Ende");
            return;
        }

        var (width, height) = _video.SourceSize;
        var now = DateTimeOffset.Now;
        var elapsed = (now - _videoStatsAt).TotalSeconds;
        var frames = _video.Frames;
        var measured = elapsed > 0.2 ? (frames - _videoStatsFrames) / elapsed : 0;
        _videoStatsFrames = frames;
        _videoStatsAt = now;

        VideoStatus.Text = UiLanguage.TFormat($"läuft · {width}×{height} · Ziel {_videoFps} fps · {measured:0.0} fps · {frames} Bilder{(_video.LastError is { } error ? " · " + error : "")}{_videoAudioNote}{(_videoAudio?.LastError is { } audioError ? UiLanguage.TFormat($" · Ton-Fehler: {audioError}") : "")}");
    }

    // ---- G-keys, hotkeys, tray, autostart ---------------------------------------------------

    /// <summary>Fills the G-key list with the bindings of the active profile.</summary>
    private void RefreshGKeyList()
    {
        var selected = GKeySelect.SelectedIndex;
        GKeyList.Items.Clear();

        for (var i = 1; i <= 12; i++)
        {
            var name = "G" + i;
            var text = ActiveProfile.Actions.TryGetValue(name, out var stored) ? stored : null;
            var action = KeyAction.Parse(text);
            var description = DescribeBinding(action, name);
            if (description == UiLanguage.T("frei"))
                description = UiLanguage.T("Frei");
            GKeyList.Items.Add($"{name} · {description}");
        }

        if (selected >= 0 && selected < GKeyList.Items.Count)
            GKeyList.SelectedIndex = selected;
    }

    private string DescribeBinding(KeyAction action, string? key = null)
    {
        switch (action.Kind)
        {
            case KeyActionKind.Macro:
                var macro = _macros.Find(action.Value);
                var text = UiLanguage.TFormat($"Makro „{macro?.Name ?? action.Value}“");

                if (key is not null
                    && ActiveProfile.MacroBindings.TryGetValue(key, out var binding)
                    && binding.RepeatMode != MacroRepeatOverride.UseMacro)
                {
                    text += " · " + DescribeRepeat(binding.RepeatMode, binding.RepeatCount);
                }

                return text;
            case KeyActionKind.Keys:
                return UiLanguage.TFormat($"Tasten {action.Value}");
            case KeyActionKind.Profile:
                return action.Describe();
            case KeyActionKind.Launch:
                return UiLanguage.TFormat($"Start {Path.GetFileName(action.Value)}{(string.IsNullOrWhiteSpace(action.Arguments) ? "" : " " + action.Arguments)}");
            case KeyActionKind.Layer:
            case KeyActionKind.Page:
                return action.Describe();
            default:
                return UiLanguage.T("frei");
        }
    }

    private static string DescribeRepeat(MacroRepeatOverride mode, int count) => mode switch
    {
        MacroRepeatOverride.Once => "1×",
        MacroRepeatOverride.Times => count.ToString(CultureInfo.InvariantCulture) + "×",
        MacroRepeatOverride.Unlimited => "∞",
        _ => UiLanguage.T("wie Makro"),
    };

    private void OnGKeySelected(object sender, SelectionChangedEventArgs e)
    {
        if (GKeyList.SelectedIndex < 0)
            return;

        if (GKeySelect.SelectedIndex != GKeyList.SelectedIndex)
            GKeySelect.SelectedIndex = GKeyList.SelectedIndex;

        LoadActionEditor();
    }

    private void OnActionTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingActionEditor)
            return;

        if (GKeySelect.SelectedIndex >= 0 && GKeyList.SelectedIndex != GKeySelect.SelectedIndex)
            GKeyList.SelectedIndex = GKeySelect.SelectedIndex;

        LoadActionEditor();
    }

    /// <summary>Shows the saved binding of the selected G-key in the editor fields.</summary>
    private void LoadActionEditor()
    {
        if (_updatingActionEditor)
            return;

        var index = GKeySelect.SelectedIndex;
        if (index is < 0 or >= 12)
            return;

        var name = "G" + (index + 1);
        var text = ActiveProfile.Actions.TryGetValue(name, out var stored) ? stored : null;
        var action = KeyAction.Parse(text);

        _updatingActionEditor = true;

        try
        {
            ActionKindSelect.SelectedIndex = action.Kind switch
            {
                KeyActionKind.Macro => 1,
                KeyActionKind.Keys => 2,
                KeyActionKind.Profile => 3,
                KeyActionKind.Launch => 4,
                KeyActionKind.Layer => 5,
                KeyActionKind.Page => 6,
                _ => 0,
            };

            RefreshMacroChoices(action.Kind == KeyActionKind.Macro ? action.Value : null);
            RefreshProfileChoices(action.Kind == KeyActionKind.Profile ? action.Value : null);

            var (layerOperation, layerName) = action.Kind == KeyActionKind.Layer
                ? SplitLayerTarget(action.Value)
                : ("toggle", (string?)null);

            ActionLayerOp.SelectedIndex = layerOperation switch
            {
                "show" => 1,
                "hide" => 2,
                _ => 0,
            };

            RefreshLayerChoices(layerName);
            RefreshPageChoices(action.Kind == KeyActionKind.Page ? action.Value : null);

            ActionKeysText.Text = action.Kind == KeyActionKind.Keys ? action.Value : "";
            ActionLaunchPath.Text = action.Kind == KeyActionKind.Launch ? action.Value : "";
            ActionLaunchArgs.Text = action.Kind == KeyActionKind.Launch ? action.Arguments ?? "" : "";

            ActiveProfile.MacroBindings.TryGetValue(name, out var binding);
            binding ??= new MacroBindingOptions();
            ActionRepeatMode.SelectedIndex = (int)binding.RepeatMode;
            ActionRepeatCount.Text = binding.RepeatCount.ToString(CultureInfo.InvariantCulture);

            UpdateActionPanels();
        }
        finally
        {
            _updatingActionEditor = false;
        }

        ActionStatus.Text = string.IsNullOrWhiteSpace(text)
            ? UiLanguage.TFormat($"{name} ist nicht belegt.")
            : UiLanguage.TFormat($"{name} → {DescribeBinding(action, name)}");
    }

    private void RefreshMacroChoices(string? selectedId)
    {
        ActionMacroSelect.Items.Clear();

        foreach (var macro in _macros.Macros)
            ActionMacroSelect.Items.Add(new MacroChoice(macro.Id, macro.Name));

        var index = _macros.Macros.FindIndex(m => m.Id == selectedId);
        ActionMacroSelect.SelectedIndex = index >= 0 ? index : (_macros.Macros.Count > 0 ? 0 : -1);
    }

    private void RefreshProfileChoices(string? selected)
    {
        ActionProfileSelect.Items.Clear();
        ActionProfileSelect.Items.Add(new ProfileChoice("next", UiLanguage.T("Profil vor")));
        ActionProfileSelect.Items.Add(new ProfileChoice("prev", UiLanguage.T("Profil zurück")));

        for (var i = 0; i < _profiles.Profiles.Count; i++)
            ActionProfileSelect.Items.Add(new ProfileChoice((i + 1).ToString(), $"{i + 1}. {_profiles.Profiles[i].Name}"));

        var index = ActionProfileSelect.Items.Cast<ProfileChoice>()
            .ToList()
            .FindIndex(choice => string.Equals(choice.Target, selected, StringComparison.OrdinalIgnoreCase));

        ActionProfileSelect.SelectedIndex = index >= 0 ? index : 0;
    }

    private void OnActionKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingActionEditor)
            return;

        if (ActionKindSelect.SelectedIndex == 5)
            RefreshLayerChoices(null);

        if (ActionKindSelect.SelectedIndex == 6)
            RefreshPageChoices(null);

        UpdateActionPanels();
    }

    private void UpdateActionPanels()
    {
        var kind = ActionKindSelect.SelectedIndex;
        ActionMacroPanel.Visibility = kind == 1 ? Visibility.Visible : Visibility.Collapsed;
        ActionMacroRepeatPanel.Visibility = kind == 1 ? Visibility.Visible : Visibility.Collapsed;
        ActionKeysPanel.Visibility = kind == 2 ? Visibility.Visible : Visibility.Collapsed;
        ActionProfilePanel.Visibility = kind == 3 ? Visibility.Visible : Visibility.Collapsed;
        ActionLaunchPanel.Visibility = kind == 4 ? Visibility.Visible : Visibility.Collapsed;
        ActionLayerPanel.Visibility = kind == 5 ? Visibility.Visible : Visibility.Collapsed;
        ActionPagePanel.Visibility = kind == 6 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Fills the layer list from the current LCD page (all layouts as a fallback).</summary>
    private void RefreshLayerChoices(string? target)
    {
        var previous = target ?? ActionLayerSelect.Text;
        ActionLayerSelect.Items.Clear();

        var names = CurrentWidgetScreen is { } current
            ? current.Layers.Select(l => l.Name)
            : _screens.OfType<WidgetScreen>()
                .SelectMany(s => s.Layers)
                .Select(l => l.Name);

        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n))
            ActionLayerSelect.Items.Add(name);

        ActionLayerSelect.Text = previous ?? "";
    }

    /// <summary>
    /// Splits a stored layer target (<c>toggle:Name</c>) into operation and layer name so the
    /// editor can preselect both controls. Unknown operations fall back to <c>toggle</c>, which is
    /// also what <see cref="WidgetScreen.SetLayer"/> does at runtime.
    /// </summary>
    private static (string Operation, string? Name) SplitLayerTarget(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ("toggle", null);

        var separator = value.IndexOf(':');

        if (separator < 0)
            return ("toggle", value.Trim());

        var operation = value[..separator].Trim().ToLowerInvariant();
        var name = value[(separator + 1)..].Trim();

        return operation switch
        {
            "show" or "on" => ("show", name),
            "hide" or "off" => ("hide", name),
            _ => ("toggle", name),
        };
    }

    /// <summary>Fills the page list with next/previous and every page by number.</summary>
    private void RefreshPageChoices(string? target)
    {
        ActionPageSelect.Items.Clear();
        ActionPageSelect.Items.Add("weiter");
        ActionPageSelect.Items.Add("zurück");

        for (var i = 0; i < _screens.Count; i++)
            ActionPageSelect.Items.Add($"{i + 1} · {_screens[i].Title}");

        ActionPageSelect.Text = target ?? "weiter";
    }

    private WidgetScreen? CurrentWidgetScreen => _screenIndex >= 0 && _screenIndex < _screens.Count
        ? _screens[_screenIndex] as WidgetScreen
        : null;

    private void OnAssignGKey(object sender, RoutedEventArgs e)
    {
        var index = GKeySelect.SelectedIndex;

        if (index is < 0 or >= 12)
        {
            ActionStatus.Text = UiLanguage.T("Bitte zuerst eine G-Taste wählen.");
            return;
        }

        var name = "G" + (index + 1);

        if (ActionKindSelect.SelectedIndex == 0)
        {
            ActiveProfile.Actions.Remove(name);
            ActiveProfile.MacroBindings.Remove(name);
            SaveProfiles();
            LoadActionEditor();
            ActionStatus.Text = UiLanguage.TFormat($"{name} ist jetzt frei.");
            return;
        }

        KeyAction action;
        MacroBindingOptions? binding = null;

        switch (ActionKindSelect.SelectedIndex)
        {
            case 1:
                if (ActionMacroSelect.SelectedItem is not MacroChoice macro)
                {
                    ActionStatus.Text = UiLanguage.T("Kein Makro vorhanden – im Makro-Editor eins anlegen.");
                    return;
                }

                if (!int.TryParse(ActionRepeatCount.Text.Trim(), out var repeatCount)
                    || repeatCount < MacroPlaybackRules.MinRepeatCount)
                {
                    ActionStatus.Text = UiLanguage.T("Wiederholung: bitte eine Zahl ab 1 angeben.");
                    return;
                }

                var repeatMode = (MacroRepeatOverride)ActionRepeatMode.SelectedIndex;
                binding = new MacroBindingOptions
                {
                    RepeatMode = repeatMode,
                    RepeatCount = MacroPlaybackRules.NormalizeRepeatCount(repeatCount),
                };
                binding.Normalize();

                action = KeyAction.Macro(macro.Id);
                break;

            case 2:
                if (!VirtualKeys.TryParse(ActionKeysText.Text, out var chord, out var keyError))
                {
                    ActionStatus.Text = UiLanguage.TFormat($"Tasten ungültig: {keyError}");
                    return;
                }

                action = KeyAction.Keys(VirtualKeys.Describe(chord));
                ActionKeysText.Text = action.Value;
                break;

            case 3:
                if (ActionProfileSelect.SelectedItem is not ProfileChoice profile)
                {
                    ActionStatus.Text = UiLanguage.T("Kein Zielprofil gewählt.");
                    return;
                }

                action = KeyAction.Profile(profile.Target);
                break;

            case 4:
                var path = ActionLaunchPath.Text.Trim();

                if (path.Length == 0)
                {
                    ActionStatus.Text = UiLanguage.T("Bitte ein Programm angeben.");
                    return;
                }

                action = KeyAction.Launch(path,
                    string.IsNullOrWhiteSpace(ActionLaunchArgs.Text) ? null : ActionLaunchArgs.Text.Trim());
                break;

            case 5:
                var layerName = ActionLayerSelect.Text.Trim();

                if (layerName.Length == 0)
                {
                    ActionStatus.Text = UiLanguage.T("Bitte eine Ebene angeben (Name aus dem LCD-Editor).");
                    return;
                }

                var operation = ActionLayerOp.SelectedIndex switch
                {
                    1 => "show",
                    2 => "hide",
                    _ => "toggle",
                };

                action = KeyAction.Layer(operation + ":" + layerName);
                break;

            case 6:
                var page = ActionPageSelect.Text.Trim();
                var pageHead = page.Split('·')[0].Trim();

                if (pageHead.Length == 0)
                {
                    ActionStatus.Text = UiLanguage.T("Bitte eine Karte angeben.");
                    return;
                }

                action = KeyAction.Page(pageHead.ToLowerInvariant() switch
                {
                    "weiter" => "next",
                    "zurück" or "zurueck" => "prev",
                    _ => pageHead,
                });
                break;

            default:
                return;
        }

        ActiveProfile.Actions[name] = action.ToString();

        if (binding is null)
            ActiveProfile.MacroBindings.Remove(name);
        else
            ActiveProfile.MacroBindings[name] = binding;

        SaveProfiles();
        LoadActionEditor();
        ActionStatus.Text = UiLanguage.TFormat($"{name} → {DescribeBinding(action, name)}. Gespeichert.");
    }

    private void OnClearGKey(object sender, RoutedEventArgs e)
    {
        var index = GKeySelect.SelectedIndex;

        if (index is < 0 or >= 12)
            return;

        var name = "G" + (index + 1);
        ActiveProfile.Actions.Remove(name);
        ActiveProfile.MacroBindings.Remove(name);
        SaveProfiles();
        LoadActionEditor();
        ActionStatus.Text = UiLanguage.TFormat($"{name} ist jetzt frei.");
    }

    private void OnBrowseActionProgram(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = UiLanguage.T("Programme (*.exe)|*.exe|Alle Dateien (*.*)|*.*"),
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
            ActionLaunchPath.Text = dialog.FileName;
    }

    private void OnOpenMacroEditor(object sender, RoutedEventArgs e) => OpenMacroEditor();

    private void OpenMacroEditor()
    {
        if (_macroEditor is { IsVisible: true } open)
        {
            open.Activate();
            return;
        }

        var editor = new MacroWindow(_macros, SaveMacrosFromEditor)
        {
            // Do not tie the editor to a minimised main window, otherwise it may come up behind
            // everything when opened from the tray.
            Owner = IsVisible && WindowState != WindowState.Minimized ? this : null,
        };

        editor.Closed += (_, _) =>
        {
            _macroEditor = null;
            RefreshGKeyList();
            ReloadHotkeys();
            ActionStatus.Text = UiLanguage.T("Makro-Editor geschlossen.");
        };

        _macroEditor = editor;
        editor.Show();
    }

    /// <summary>Save callback handed to the macro editor.</summary>
    private string? SaveMacrosFromEditor()
    {
        var saved = MacroStore.TrySave(_macros, out var error);

        if (!saved)
            return error;

        ReloadHotkeys(report: true);
        RefreshGKeyList();
        return null;
    }

    /// <summary>(Re-)registers the global hotkeys of all macros.</summary>
    private void ReloadHotkeys(bool report = true)
    {
        _hotkeys.Clear();

        var failures = new List<string>();

        foreach (var macro in _macros.Macros)
        {
            if (string.IsNullOrWhiteSpace(macro.Hotkey))
                continue;

            var captured = macro;

            if (!_hotkeys.Register(captured.Hotkey!, () => PlayMacro(captured), out var error))
                failures.Add($"{captured.Hotkey} ({captured.Name}): {error}");
        }

        if (!report || failures.Count == 0)
            return;

        ActionStatus.Text = UiLanguage.TFormat($"Hotkey nicht möglich – {string.Join("; ", failures)}");
    }

    /// <summary>Runs the action bound to a G-key of the active profile.</summary>
    private void RunGKey(G19Key key)
    {
        var name = key.ToString();
        if (!ActiveProfile.Actions.TryGetValue(name, out var text))
            return;

        var action = KeyAction.Parse(text);
        ActiveProfile.MacroBindings.TryGetValue(name, out var binding);

        if (action.Kind != KeyActionKind.None)
            ExecuteAction(action, binding);
    }

    private void ExecuteAction(KeyAction action, MacroBindingOptions? binding = null)
    {
        try
        {
            switch (action.Kind)
            {
                case KeyActionKind.Macro:
                    if (_macros.Find(action.Value) is { } macro)
                    {
                        PlayMacro(macro, binding);
                    }
                    else
                    {
                        ActionStatus.Text = UiLanguage.TFormat($"Makro {action.Value} existiert nicht mehr.");
                    }

                    break;

                case KeyActionKind.Keys:
                    if (!VirtualKeys.TryParse(action.Value, out var chord, out var keyError))
                    {
                        ActionStatus.Text = UiLanguage.TFormat($"Tasten ungültig: {keyError}");
                        break;
                    }

                    InputSender.Chord(chord);
                    ActionStatus.Text = UiLanguage.TFormat($"gesendet: {VirtualKeys.Describe(chord)}");
                    break;

                case KeyActionKind.Profile:
                    SwitchToProfile(action.Value);
                    break;

                case KeyActionKind.Launch:
                    if (!LaunchTarget.TryValidate(action.Value, out var launchPath, out var launchError))
                    {
                        ActionStatus.Text = UiLanguage.TFormat($"Start fehlgeschlagen: {launchError}");
                        break;
                    }

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = launchPath,
                        Arguments = action.Arguments ?? string.Empty,
                        UseShellExecute = true,
                    });

                    ActionStatus.Text = UiLanguage.TFormat($"gestartet: {Path.GetFileName(launchPath)}");
                    break;

                case KeyActionKind.Layer:
                    if (CurrentWidgetScreen is not { } layoutPage)
                    {
                        ActionStatus.Text = UiLanguage.T("Ebene: die aktuelle Karte ist kein Layout.");
                        break;
                    }

                    ActionStatus.Text = layoutPage.SetLayer(action.Value);

                    if (!_manualFrame && !_mirror.IsRunning && !_video.IsRunning)
                        RenderScreen();

                    break;

                case KeyActionKind.Page:
                    SwitchToPage(action.Value);
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or System.ComponentModel.Win32Exception
            or FileNotFoundException)
        {
            ActionStatus.Text = UiLanguage.TFormat($"Aktion fehlgeschlagen: {ex.Message}");
        }
    }

    /// <summary>Starts a macro by name or id for a state-engine action without exposing the library.</summary>
    private bool StartMacroByName(string name)
    {
        var macro = _macros.Macros.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(candidate.Id, name, StringComparison.OrdinalIgnoreCase));
        if (macro is null)
        {
            Dispatcher.InvokeAsync(() => AddKeyLog(
                UiLanguage.TFormat($"{DateTimeOffset.Now:HH:mm:ss.fff}  State Engine: Makro \"{name}\" nicht gefunden")));
            return false;
        }

        Dispatcher.InvokeAsync(() => PlayMacro(macro));
        return true;
    }

    private void PlayMacro(Macro macro, MacroBindingOptions? binding = null)
    {
        MacroTriggerOptions? options = null;

        if (binding is not null)
        {
            options = new MacroTriggerOptions
            {
                RepeatMode = binding.RepeatMode,
                RepeatCount = binding.RepeatCount,
            };
        }

        if (!_macroPlayer.Trigger(macro, _macros, out var message, options))
        {
            ActionStatus.Text = message ?? UiLanguage.T("Makro konnte nicht gestartet werden.");
            return;
        }

        ActionStatus.Text = message ?? UiLanguage.TFormat($"Makro „{macro.Name}“ läuft …");
    }

    private void OnMacroFinished(Exception? error)
    {
        _stateAdapter?.NotifyMacroFinished(error);
        Dispatcher.InvokeAsync(() =>
            ActionStatus.Text = error is null ? UiLanguage.T("Makro fertig.") : UiLanguage.TFormat($"Makro abgebrochen: {error.Message}"));
    }

    private void SwitchToProfile(string target)
    {
        switch (target.ToLowerInvariant())
        {
            case "next":
                StepProfile(+1);
                return;

            case "prev":
            case "previous":
                StepProfile(-1);
                return;
        }

        if (int.TryParse(target, out var number)
            && number >= 1
            && number <= _profiles.Profiles.Count)
        {
            ApplyProfile(_profiles.Profiles[number - 1].Id, persist: true);
            return;
        }

        if (_profiles.Find(target) is { } profile)
            ApplyProfile(profile.Id, persist: true);
    }

    private void RestoreFromTray()
    {
        Show();

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>Switches the main content area between the three top-level navigation items.</summary>
    private void OnNavigate(object sender, RoutedEventArgs e)
    {
        var lcd = NavLcd.IsChecked == true;
        var control = NavControl.IsChecked == true;

        LcdHeaderPanel.Visibility = Visible(lcd);
        LcdLeftColumn.Visibility = Visible(lcd);
        // Spanning both columns must start at column 0; a span from column 1 is clamped.
        Grid.SetColumn(MainColumn, lcd ? 1 : 0);
        Grid.SetColumnSpan(MainColumn, lcd ? 1 : 2);
        LcdGroup.Visibility = Visible(lcd);
        ControlGroup.Visibility = Visible(control);
        SettingsGroup.Visibility = Visible(!lcd && !control);
        if (SettingsGroup.Visibility == Visibility.Visible)
            RefreshBridgeSettings();
    }

    // ---------------------------------------------------------------- LGS-Applet-Bridge

    /// <summary>
    /// Reads the true registry state through the read-only helper. The app itself never elevates.
    /// A missing helper (e.g. a development build) is reported without changing anything.
    /// </summary>
    private void RefreshBridgeSettings()
    {
        BridgeStatusText.Text = UiLanguage.T("Status: wird gelesen …");
        BridgePathsText.Text = "";
        BridgeBackupStatusText.Text = "";
        BridgeActivateButton.IsEnabled = false;
        BridgeDeactivateButton.IsEnabled = false;

        Task.Run(() => BridgeHelper.Status()).ContinueWith(task =>
        {
            var result = task.Result;
            Dispatcher.InvokeAsync(() =>
            {
                if (result is null)
                {
                    BridgeStatusText.Text = UiLanguage.T("Status: nicht verfügbar – g19bridge.exe fehlt");
                    return;
                }

                var status = result.Status;
                BridgeStatusText.Text = UiLanguage.TFormat($"Status: {(status.Active ? UiLanguage.T("Aktiv") : UiLanguage.T("Inaktiv"))}");
                BridgePathsText.Text = BridgePathLines(status);
                BridgeBackupStatusText.Text = status.BackupExists
                    ? UiLanguage.TFormat($"Sicherung: vorhanden ({status.BackupPath})")
                    : UiLanguage.T("Sicherung: keine – vor der ersten Aktivierung wird eine angelegt");
                BridgeActivateButton.IsEnabled = BridgeHelper.IsAvailable && !status.Active;
                BridgeDeactivateButton.IsEnabled = BridgeHelper.IsAvailable && status.Active;
            });
        }, TaskScheduler.Default);
    }

    private static string BridgePathLines(BridgeStatus status)
    {
        var lines = new List<string>();
        foreach (var view in new[] { "x86", "x64" })
        {
            if (!status.Views.TryGetValue(view, out var entry))
                continue;
            lines.Add(UiLanguage.TFormat($"{view}: {(string.IsNullOrWhiteSpace(entry.Value) ? UiLanguage.T("( leer )") : entry.Value)}"));
            lines.Add($"     {entry.Key}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private void OnBridgeActivate(object sender, RoutedEventArgs e) => ChangeBridge(enabled: true);

    private void OnBridgeDeactivate(object sender, RoutedEventArgs e) => ChangeBridge(enabled: false);

    /// <summary>
    /// The UAC prompt lives in the helper process, so the call runs off the UI thread. A successful
    /// settings toggle also updates the persisted decision; the portable prompt already did that
    /// before calling this method and therefore passes persistDecision: false.
    /// </summary>
    private void ChangeBridge(bool enabled, bool persistDecision = true)
    {
        BridgeActivateButton.IsEnabled = false;
        BridgeDeactivateButton.IsEnabled = false;
        BridgeStatusText.Text = enabled
            ? UiLanguage.T("Status: Aktivierung wird vorbereitet …")
            : UiLanguage.T("Status: Deaktivierung wird vorbereitet …");

        Task.Run(() => BridgeHelper.SetEnabled(enabled)).ContinueWith(task =>
        {
            var result = task.Result;
            Dispatcher.InvokeAsync(() =>
            {
                if (result is not null && !string.IsNullOrWhiteSpace(result.Message))
                    StatusBar.Text = result.Message;
                if (result?.Ok == true && persistDecision)
                    BridgeHelper.WriteDecision(enabled, UiLanguage.T("Einstellungen"));
                RefreshBridgeSettings();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// The portable ZIP asks once inside G19Control, without blocking normal use. An already
    /// active bridge, a saved choice (installer, portable or detection) and the installed edition
    /// never show the question. Declining writes no registry value.
    /// </summary>
    private void MaybeAskBridgeOnFirstStart()
    {
        if (!BridgeHelper.IsPortable || !BridgeHelper.IsAvailable)
            return;

        var decision = BridgeHelper.ReadDecision();
        if (decision?.Asked == true)
        {
            // The decision is permanent. A cancelled UAC prompt or a later deactivation must not
            // bring the question back; the settings card remains available at any time.
            return;
        }

        Task.Run(() => BridgeHelper.Status()).ContinueWith(task =>
        {
            if (task.Result?.Status.Active == true)
            {
                BridgeHelper.WriteDecision(true, UiLanguage.T("Erkennung"));
                return;
            }
            Dispatcher.InvokeAsync(() =>
            {
                var prompt = new BridgePromptWindow(accepted =>
                {
                    BridgeHelper.WriteDecision(accepted, "Portable");
                    if (accepted)
                        ChangeBridge(enabled: true, persistDecision: false);
                    else
                        RefreshBridgeSettings();
                });
                prompt.Show();
            });
        }, TaskScheduler.Default);
    }

    private void InitializeInfoCards()
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0";
        InfoVersionText.Text = $"G19 Control {version}";
        RefreshInfoPaths();
    }

    /// <summary>
    /// Full, selectable paths for support. The LCD interface path is shown when a device is
    /// connected; it is the only driver detail that is not already part of the LCD summary.
    /// </summary>
    private void RefreshInfoPaths()
    {
        var root = AppDataRoot;
        var lines = new List<string>
        {
            UiLanguage.TFormat($"Daten: {root}"),
            $"Plugins: {Path.Combine(root, "plugins")}",
        };
        if (!string.IsNullOrWhiteSpace(_lcdInterfacePath))
            lines.Add(UiLanguage.TFormat($"LCD-Schnittstelle: {_lcdInterfacePath}"));
        InfoPathsText.Text = string.Join("\n", lines);
    }

    private static string AppDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "G19Control");

    /// <summary>Copies version, device state and all full paths as one support block.</summary>
    private void OnCopySupportInfo(object sender, RoutedEventArgs e)
    {
        var info = $"{InfoVersionText.Text}\n{SettingsDeviceInfo.Text}\n{InfoPathsText.Text}";
        try
        {
            Clipboard.SetText(info);
            StatusBar.Text = UiLanguage.T("Support-Info kopiert");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
                                   or InvalidOperationException)
        {
            StatusBar.Text = UiLanguage.TFormat($"Kopieren nicht möglich: {ex.Message}");
        }
    }

    /// <summary>Opens a well-known G19Control data folder from the settings page.</summary>
    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var path = (string?)button.Tag == "Plugins" ? Path.Combine(AppDataRoot, "plugins") : AppDataRoot;
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception)
        {
            StatusBar.Text = UiLanguage.TFormat($"Ordner konnte nicht geöffnet werden: {ex.Message}");
        }
    }

    private void RefreshSettingsDeviceInfo()
    {
        // "Treiber" repeated the transport already contained in "LCD". The distinct interface
        // path lives in the copyable path block instead.
        SettingsDeviceInfo.Text = _device is null
            ? UiLanguage.T("nicht verbunden")
            : UiLanguage.TFormat($"LCD: {_lcdSummary}\nBeleuchtung: {_lightingSummary}");
        RefreshInfoPaths();
    }

    private void SetUiLanguage(string language)
    {
        var normalized = UiLanguage.Normalize(language);
        if (normalized is null || normalized == UiLanguage.Current)
            return;

        UiLanguage.SetLanguage(normalized);
        _profiles.Language = UiLanguage.Current;
        _updatingLanguage = true;
        LanguageSelect.SelectedIndex = UiLanguage.Current == UiLanguage.English ? 1 : 0;
        _updatingLanguage = false;
    }

    private void ApplyAutostart(bool enabled)
    {
        if (!Autostart.TrySet(enabled, out var error))
        {
            AutostartStatus.Text = UiLanguage.TFormat($"{UiLanguage.T("nicht möglich")}: {error}");
            _updatingAutostart = true;
            AutostartCheck.IsChecked = Autostart.IsEnabled;
            _updatingAutostart = false;
            return;
        }

        _updatingAutostart = true;
        AutostartCheck.IsChecked = enabled;
        _updatingAutostart = false;
        AutostartStatus.Text = enabled ? UiLanguage.T("aktiv") : UiLanguage.T("aus");
        AutostartStatus.ToolTip = Autostart.ExecutablePath;
        _tray.SetAutostart(enabled);
    }

    private void OnLanguageSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLanguage || LanguageSelect.SelectedItem is not ComboBoxItem item
            || item.Tag is not string code)
            return;

        SetUiLanguage(code);
        SaveProfiles();
    }

    private void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingAutostart)
            return;

        ApplyAutostart(AutostartCheck.IsChecked == true);
    }

    private sealed class MacroChoice(string id, string name)
    {
        public string Id { get; } = id;

        public override string ToString() => $"{Id} · {name}";
    }

    private sealed class ProfileChoice(string target, string label)
    {
        public string Target { get; } = target;

        public override string ToString() => label;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // Ask every managed applet to close before the shim and its diagnostic log go away. The
        // exit job remains the fallback for crashes and task kills, where this handler never runs.
        _lgsApplet.CloseManagedApplets();
        _lgsApplet.Dispose();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _reconnectTimer.Stop();
        _tick.Stop();
        _layerLoadingTimer.Stop();
        _layerSourceTimer.Stop();
        _longPressTimer.Stop();
        _pluginRuntime.KeyTracker.Reset();
        _osdTimer.Stop();
        _systemAudio.Dispose();
        _brightnessTimer.Stop();
        _keyBrightnessTimer.Stop();
        _mKeyTimer.Stop();
        _keyRepeatTimer.Stop();
        _keyRepeat.Clear();
        _lcdOneShotGuard.Reset();
        _gotoTimer.Stop();
        _ledTimer.Stop();
        _onboardTestTimer.Stop();
        _volumeSaveTimer.Stop();
        OnVolumeSaveTick(null, EventArgs.Empty);
        _coordinator.Dispose();
        _mirrorStats.Stop();
        _mirror.Dispose();
        _videoStats.Stop();
        StopDirectAudio();
        _video.Dispose();
        WpfLcdCanvas.ClearCaches();
        _macroEditor?.Close();
        _macroPlayer.Dispose();
        _hotkeys.Dispose();
        _tray.Dispose();
        _keyboardHook.Dispose();
        _stateAdapter?.Dispose();
        _stateEngine.Dispose();
        _pluginRuntime.Dispose();
        LcdPluginLoader.Unload(_screens.OfType<PluginScreen>().Select(screen => screen.Entry));
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(OnWindowMessage);
            _hwndSource = null;
        }
        _display?.Dispose();
        _display = null;
        _device?.Dispose();
        _device = null;
        _lcdInterfacePath = null;
    }
}
