using G19Control.Localization;
using G19Control.Core.Devices;
using G19Control.Core.Lcd;
using G19Control.Core.Layers;
using G19Control.Core.Lighting;

namespace G19Control.Core.Compatibility;

/// <summary>
/// Production adapter behind the shim. It receives already opened G19Control objects from the
/// host and translates SDK calls into their API. It never opens a driver, enumerates hardware or
/// touches onboard memory.
/// </summary>
/// <remarks>
/// Display writes still reach a real device when a host passes one. This task never constructs
/// that adapter against hardware; the automated shim test uses <see cref="FakeLgsCompatBackend"/>.
/// </remarks>
public sealed class G19CompatBackend : ILgsCompatBackend, ILgsCompatInput
{
    private const int BgraStride = LcdFrame.Width * 4;
    private const int BgraByteCount = LcdFrame.Width * LcdFrame.Height * 4;
    private static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(40);

    private ILcdDevice? _lcd;
    private KeyboardLighting? _lighting;
    private readonly object _gate = new();
    private readonly object _hardwareGate = new();
    private byte[]? _pendingBgra;
    private string? _title;
    private readonly Dictionary<int, string> _lines = [];
    private int _buttonMask;
    private bool _disposed;
    private Timer? _flushTimer;
    private byte[]? _accumulatedBgra;
    /// <summary>Last complete applet output: background, title and text, without host layers.</summary>
    private byte[]? _lastAppletFrame;
    private int _queuedGeneration;
    private bool _queuedForeground;
    private DateTimeOffset _coalesceDeadline;
    private int _hardwareEpoch;
    private bool _configureOverlayVisible;
    private int _configureSelection;
    private ConfigureOverlayTheme _configureOverlayTheme = ConfigureOverlayTheme.Default;
    private Action<byte[]>? _frameComposer;
    private BackgroundFrameComposer? _sourcedFrameComposer;
    private BackgroundSourceInfo _frameSource = BackgroundSourceInfo.ForApplet(Translator.T("unbekannt"));

    public G19CompatBackend(
        DeviceCapabilities capabilities,
        ILcdDevice? lcd = null,
        KeyboardLighting? lighting = null,
        bool allowDisplayWrites = false)
    {
        Capabilities = capabilities;
        _lcd = lcd;
        _lighting = lighting;
        AllowDisplayWrites = allowDisplayWrites;
    }

    public DeviceCapabilities Capabilities { get; private set; }

    /// <summary>
    /// Rebinds the already opened host objects after a reconnect. The shim and its IPC endpoint
    /// keep running; applets only see a connection loss, never a stale display handle.
    /// </summary>
    public void SetDevice(DeviceCapabilities capabilities, ILcdDevice? lcd, KeyboardLighting? lighting)
    {
        bool lost;
        lock (_gate)
        {
            lost = IsAppletActive && (lcd is not { IsOpen: true } || _lcd is not { IsOpen: true });
            Capabilities = capabilities;
            _lcd = lcd;
            _lighting = lighting;
            if (lost)
            {
                IsAppletActive = false;
                IsForeground = false;
                IsConnected = false;
                _pendingBgra = null;
                AppletGeneration++;
            }
        }

        if (lost)
        {
            ClearQueuedWrite();
            ConnectionLost?.Invoke();
        }
    }

    /// <summary>Explicit host opt-in for frame writes; false keeps this object side-effect free.</summary>
    public bool AllowDisplayWrites { get; }

    /// <summary>
    /// Optional host blend applied to a private copy before a frame reaches the device. The host
    /// supplies a thread-safe snapshot composer; applets never see global-layer objects directly.
    /// </summary>
    public Action<byte[]>? FrameComposer
    {
        get => Volatile.Read(ref _frameComposer);
        set => Volatile.Write(ref _frameComposer, value);
    }

    /// <summary>Preferred composer that also receives the source identity for RemoveBg gating.</summary>
    public BackgroundFrameComposer? SourcedFrameComposer
    {
        get => Volatile.Read(ref _sourcedFrameComposer);
        set => Volatile.Write(ref _sourcedFrameComposer, value);
    }

    /// <summary>Identity reported to <see cref="SourcedFrameComposer"/> for this applet session.</summary>
    public BackgroundSourceInfo FrameSource
    {
        get => Volatile.Read(ref _frameSource);
        set => Volatile.Write(ref _frameSource, value);
    }

    /// <summary>
    /// Latest complete applet output as opaque BGRA32: background, title and text lines, but without
    /// host global layers or the settings overlay. A global layer must use this clean source; feeding
    /// the composed preview back into the overlay would blend the overlay into itself on every tick.
    /// </summary>
    public bool TryGetAppletFrame(out byte[] frame)
    {
        lock (_hardwareGate)
        {
            if (_lastAppletFrame is null)
            {
                frame = [];
                return false;
            }

            frame = (byte[])_lastAppletFrame.Clone();
            return true;
        }
    }

    /// <summary>
    /// Second, host-owned gate for the physical LCD. Standalone tests leave it enabled. The
    /// production host clears it outside applet mode so an SDK SetAsLCDForegroundApp cannot steal
    /// the display while a normal page owns it.
    /// </summary>
    public bool HostAllowsAppletWrites { get; set; } = true;

    /// <summary>
    /// Host opt-in for coalescing rapid applet updates. Original applets often emit a partial
    /// frame followed by the final opaque frame a few milliseconds later; sending both to the
    /// device makes the intermediate image visible as a flicker.
    /// </summary>
    public bool CoalesceUpdates { get; set; }

    /// <summary>
    /// Appearance of the LCD settings overlay. Replaceable by the host so a theme engine can restyle
    /// it without changing the shim, the renderer or this backend.
    /// </summary>
    public ConfigureOverlayTheme ConfigureOverlayTheme
    {
        get => _configureOverlayTheme;
        set => _configureOverlayTheme = value ?? throw new ArgumentNullException(nameof(value));
    }

    public bool IsConnected { get; private set; }

    public bool IsAppletActive { get; private set; }

    /// <summary>
    /// Only the foreground applet owns the physical LCD. Background applets still compose their
    /// frame for the host preview, but must not overwrite the selected applet on the device.
    /// </summary>
    public bool IsForeground { get; private set; }

    public string? FriendlyName { get; private set; }

    public int AppletGeneration { get; private set; }

    public event Action<LcdButton, bool>? ButtonChanged;

    public event Action? ConnectionLost;

    public event Action<int, byte[]>? FrameArrived;

    /// <summary>Raised only after a frame was really sent to the physical LCD by an applet.</summary>
    public event Action<string>? HardwareWrite;

    public bool Initialize(string friendlyName, int lcdType, out string error)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(friendlyName))
            {
                error = Translator.T("Applet-Name leer");
                return false;
            }

            if (!Capabilities.Display.Present
                || Capabilities.Supports(CapabilityOperation.DisplayOutput) != OperationSupport.Supported)
            {
                error = Translator.T("Gerät hat kein nutzbares Display");
                return false;
            }

            if (_lcd is not { IsOpen: true })
            {
                error = Translator.T("Kein geöffnetes LCD im Host vorhanden");
                return false;
            }

            FriendlyName = friendlyName;
            IsConnected = true;
            IsAppletActive = true;
            // The host owns foreground selection. Several applets may be registered at once, so a
            // new registration must never take the LCD from the currently selected applet.
            IsForeground = false;
            AppletGeneration++;
            _title = null;
            _lines.Clear();
            _buttonMask = 0;
            error = "";
            return true;
        }
    }

    public void Shutdown()
    {
        lock (_gate)
        {
            if (!IsAppletActive)
                return;

            IsAppletActive = false;
            IsForeground = false;
            IsConnected = false;
            FriendlyName = null;
            AppletGeneration++;
            _pendingBgra = null;
            _title = null;
            _lines.Clear();
            _buttonMask = 0;
        }

        ClearQueuedWrite();
    }

    public bool SetMonoBackground(ReadOnlySpan<byte> bitmap, out string error)
    {
        error = Capabilities.Display.ColorMode == DisplayColorMode.Monochrome
            ? Translator.T("Monochrome Ausgabe ist noch nicht implementiert")
            : Translator.T("Gerät hat kein Monochrom-Display");
        return false;
    }

    public bool SetMonoText(int line, string text, out string error)
    {
        error = Capabilities.Display.ColorMode == DisplayColorMode.Monochrome
            ? Translator.T("Monochrome Ausgabe ist noch nicht implementiert")
            : Translator.T("Gerät hat kein Monochrom-Display");
        return false;
    }

    public bool SetColorBackground(ReadOnlySpan<byte> bitmap, out string error)
    {
        lock (_gate)
        {
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            if (!Capabilities.Display.IsColor)
            {
                error = Translator.T("Gerät hat kein Farbdisplay");
                return false;
            }

            var required = Capabilities.Display.Width * Capabilities.Display.Height * 4;
            if (bitmap.Length < required)
            {
                error = Translator.TFormat($"Bitmap zu klein: {bitmap.Length} < {required}");
                return false;
            }

            _pendingBgra = bitmap[..required].ToArray();
            error = "";
            return true;
        }
    }

    public bool SetColorTitle(string title, byte red, byte green, byte blue, out string error)
    {
        lock (_gate)
        {
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            _title = title;
            error = "";
            return true;
        }
    }

    public bool SetColorText(int line, string text, byte red, byte green, byte blue, out string error)
    {
        lock (_gate)
        {
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            if (line < 0 || line > 3)
            {
                error = Translator.T("Zeilenindex außerhalb des LCD-Bereichs");
                return false;
            }

            _lines[line] = text;
            error = "";
            return true;
        }
    }

    public bool Update(out string error)
    {
        LcdFrame frame;
        byte[]? bitmap;
        byte[] appletFrame;
        int generation;
        byte[] preview;
        bool isForeground;

        lock (_gate)
        {
            if (!IsAppletActive || !IsConnected)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            if (!AllowDisplayWrites)
            {
                error = Translator.T("Display-Schreiben ist im Host nicht freigegeben");
                return false;
            }

            if (_pendingBgra is null)
            {
                error = Translator.T("Kein Hintergrund übergeben");
                return false;
            }

            bitmap = _pendingBgra;

            // Build the complete applet image first: background, title and text. This opaque copy is
            // the layer source and the input to the device composition; the host overlay is applied
            // afterwards and is never stored here.
            appletFrame = ComposeAppletOutput(bitmap);
            lock (_hardwareGate)
                _lastAppletFrame = (byte[])appletFrame.Clone();

            frame = new LcdFrame();
            frame.BlitFromBgra32(ComposeForDisplay(appletFrame), BgraStride);

            // The host's LGS-style settings overlay belongs to the same displayed image.
            DrawConfigureOverlay(frame);

            preview = new byte[BgraStride * LcdFrame.Height];
            frame.CopyToBgra32(preview, BgraStride);
            generation = AppletGeneration;
            isForeground = IsForeground;
        }

        if (CoalesceUpdates)
        {
            // Real applets emit a base frame followed milliseconds later by a partially
            // transparent overlay. LGS composites those layers before displaying them; writing
            // each one separately makes the overlay's transparent pixels overwrite the base with
            // black and lets the applet underneath flash through. Accumulate the burst in BGRA
            // space, honour alpha, and send exactly one composed frame to the device. This must
            // happen for background applets too: the host needs their latest frame so a foreground
            // switch can show it immediately. FlushHardwareWrite owns the physical write gate.
            QueueCompositeFrame(appletFrame, generation, isForeground);
            error = "";
            return true;
        }

        // Publish before the hardware write. The snapshot is private, so the host may marshal it to
        // its UI thread; a failed transfer is still reported explicitly to the caller below.
        FrameArrived?.Invoke(generation, preview);

        // Several applets compose frames at the same time. Only the host-selected foreground owns
        // the LCD, and only while the host has handed the display to applets. A background applet
        // still returns success because its SDK Update did succeed.
        if (!isForeground || !HostAllowsAppletWrites)
        {
            error = "";
            return true;
        }

        var lcd = _lcd;
        if (lcd is not { IsOpen: true })
        {
            error = Translator.T("Kein geöffnetes LCD im Host vorhanden");
            return false;
        }

        try
        {
            lcd.SendFrame(frame.Buffer);
        }
        catch (Exception ex)
        {
            error = Translator.TFormat($"LCD-Übertragung fehlgeschlagen: {ex.Message}");
            return false;
        }

        if (HardwareWrite is not null)
        {
            AlphaStats(bitmap, out var transparent, out var opaque, out var blended);
            HardwareWrite?.Invoke(Translator.TFormat($"Applet-Frame auf LCD geschrieben · Generation {generation}")
                + $" · Pixel-Hash 0x{PixelHash(frame.Buffer):X8}"
                + $" · Alpha 0={transparent} 255={opaque} mix={blended}");
        }
        error = "";
        return true;
    }

    public bool IsButtonPressed(int sdkMask, out string error)
    {
        lock (_gate)
        {
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            if (!Capabilities.Display.Buttons.Any(b => b.HasSdkMask && b.SdkMask == sdkMask))
            {
                error = Translator.TFormat($"Unbekannte SDK-Tastenmaske 0x{sdkMask:X6}");
                return false;
            }

            error = "";
            return (_buttonMask & sdkMask) != 0;
        }
    }

    public bool SetAsForegroundApp(bool foreground, out string error)
    {
        lock (_gate)
        {
            if (!IsAppletActive)
            {
                error = Translator.T("Kein aktives Applet");
                return false;
            }

            IsForeground = foreground;
            error = "";
            return true;
        }
    }

    /// <summary>
    /// Re-sends the last composed frame after the host changed the foreground applet. This is a
    /// host-initiated switch, so the write must be immediate: going through the coalescing window
    /// would leave the old applet on the LCD until the next applet update arrives.
    /// Returns false without an error when that applet has not drawn a frame yet.
    /// </summary>
    public bool Repaint(out string error)
    {
        byte[]? bitmap;
        int generation;
        ILcdDevice? lcd;
        lock (_hardwareGate)
        {
            bitmap = _lastAppletFrame is not null
                ? (byte[])_lastAppletFrame.Clone()
                : null;
        }

        lock (_gate)
        {
            bitmap ??= _pendingBgra is null ? null : ComposeAppletOutput(_pendingBgra);
            generation = AppletGeneration;
            lcd = _lcd;
            if (bitmap is null || !IsForeground || !HostAllowsAppletWrites)
            {
                error = "";
                return false;
            }
        }

        if (lcd is not { IsOpen: true })
        {
            error = Translator.T("Kein geöffnetes LCD im Host vorhanden");
            return false;
        }

        // Cancel a pending burst so a stale queued frame cannot overwrite this repaint.
        ClearQueuedWrite();

        var frame = new LcdFrame();
        frame.BlitFromBgra32(ComposeForDisplay(bitmap), BgraStride);
        DrawConfigureOverlay(frame);

        var preview = new byte[BgraStride * LcdFrame.Height];
        frame.CopyToBgra32(preview, BgraStride);
        FrameArrived?.Invoke(generation, preview);

        try
        {
            lcd.SendFrame(frame.Buffer);
        }
        catch (Exception ex)
        {
            error = Translator.TFormat($"LCD-Übertragung fehlgeschlagen: {ex.Message}");
            return false;
        }

        lock (_hardwareGate)
            _lastAppletFrame = (byte[])bitmap.Clone();

        if (HardwareWrite is not null)
        {
            AlphaStats(bitmap, out var transparent, out var opaque, out var blended);
            HardwareWrite?.Invoke(Translator.TFormat($"Applet-Frame auf LCD geschrieben (Repaint) · Generation {generation}")
                + $" · Pixel-Hash 0x{PixelHash(frame.Buffer):X8}"
                + $" · Alpha 0={transparent} 255={opaque} mix={blended}");
        }

        error = "";
        return true;
    }

    public bool SetBacklightColor(byte red, byte green, byte blue, out string error)
    {
        if (_lighting is null)
        {
            error = Translator.T("Keine Beleuchtung im Host vorhanden");
            return false;
        }

        return _lighting.SetBacklight(red, green, blue)
            ? Success(out error)
            : Failure(Translator.T("Beleuchtung konnte nicht gesetzt werden"), out error);
    }

    public bool SetModeLed(int index, bool on, out string error)
    {
        if (_lighting is null || index < 0 || index >= 4)
        {
            error = Translator.T("M-LED nicht vorhanden");
            return false;
        }

        var state = index switch
        {
            0 => MacroState.M1,
            1 => MacroState.M2,
            2 => MacroState.M3,
            _ => MacroState.MR,
        };

        var current = _lighting.GetMacroMask() ?? 0;
        var mask = KeyboardLighting.MaskOf(state);
        var target = (byte)(on ? current | mask : current & ~mask);

        return _lighting.SetMacroMask(target)
            ? Success(out error)
            : Failure(on ? Translator.T("M-LED konnte nicht gesetzt werden") : Translator.T("M-LED konnte nicht gelöscht werden"), out error);
    }

    /// <summary>
    /// G19Control extension, not an SDK export: shows the LGS-style settings overlay on top of the
    /// applet frame. The clean applet image stays stored underneath, so toggling the selection or
    /// closing the overlay never accumulates stale pixels.
    /// </summary>
    public void SetConfigureOverlay(bool visible, int selection)
    {
        lock (_hardwareGate)
        {
            _configureOverlayVisible = visible;
            _configureSelection = selection;
        }
    }

    private void DrawConfigureOverlay(LcdFrame frame)
    {
        bool visible;
        int selection;
        lock (_hardwareGate)
        {
            visible = _configureOverlayVisible;
            selection = _configureSelection;
        }

        if (!visible)
            return;

        var theme = _configureOverlayTheme;
        var borderX = theme.PanelX - 2;
        var borderY = theme.PanelY - 2;
        frame.FillRectangleBlended(borderX, borderY,
            theme.PanelWidth + 4, 2, theme.BorderColor, theme.BorderAlpha);
        frame.FillRectangleBlended(borderX, theme.PanelY + theme.PanelHeight,
            theme.PanelWidth + 4, 2, theme.BorderColor, theme.BorderAlpha);
        frame.FillRectangleBlended(borderX, theme.PanelY,
            2, theme.PanelHeight, theme.BorderColor, theme.BorderAlpha);
        frame.FillRectangleBlended(theme.PanelX + theme.PanelWidth, theme.PanelY,
            2, theme.PanelHeight, theme.BorderColor, theme.BorderAlpha);
        frame.FillRectangleBlended(theme.PanelX, theme.PanelY,
            theme.PanelWidth, theme.PanelHeight, theme.PanelColor, theme.PanelAlpha);

        LcdTextRenderer.DrawText(frame, Translator.T("EINSTELLUNGEN"), theme.PanelX + 12, theme.PanelY - 20,
            2, theme.TitleColor);
        LcdTextRenderer.DrawText(frame, "KONFIGURIEREN", theme.PanelX + 16, theme.PanelY + 24,
            2, selection == 0 ? theme.SelectedTextColor : theme.TextColor);
        LcdTextRenderer.DrawText(frame, Translator.T("ABBRECHEN"), theme.PanelX + 16, theme.PanelY + 68,
            2, selection == 1 ? theme.SelectedTextColor : theme.TextColor);
        frame.FillRectangle(theme.PanelX + theme.PanelWidth - 22,
            theme.PanelY + (selection == 0 ? 28 : 72), 6, 14, theme.SelectionBarColor);
    }

    private byte[] WithConfigureOverlay(byte[] clean)
    {
        bool visible;
        lock (_hardwareGate)
            visible = _configureOverlayVisible;

        if (!visible || clean.Length < BgraByteCount)
            return clean;

        var frame = new LcdFrame();
        frame.BlitFromBgra32(clean, BgraStride);
        DrawConfigureOverlay(frame);
        var display = new byte[BgraByteCount];
        frame.CopyToBgra32(display, BgraStride);
        return display;
    }

    public void ReportButton(LcdButton button, bool down)
    {
        int mask;
        lock (_gate)
        {
            var definition = Capabilities.Display.Buttons.FirstOrDefault(b => b.Button == button);
            if (!definition.HasSdkMask)
                return;

            mask = definition.SdkMask!.Value;
            _buttonMask = down ? _buttonMask | mask : _buttonMask & ~mask;
        }

        ButtonChanged?.Invoke(button, down);
    }

    public void ReportConnectionLost()
    {
        lock (_gate)
        {
            IsConnected = false;
            IsAppletActive = false;
        }

        ConnectionLost?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Shutdown();
        ClearQueuedWrite();
        _flushTimer?.Dispose();
        _flushTimer = null;
    }

    private void QueueCompositeFrame(byte[] bgra, int generation, bool foreground)
    {
        if (_disposed || bgra.Length < BgraByteCount)
            return;

        lock (_hardwareGate)
        {
            var now = DateTimeOffset.UtcNow;
            if (_accumulatedBgra is null)
            {
                // First frame of a burst opens a fixed window. Later layers may replace its
                // contents but never extend the deadline, so one tick can never stall the LCD.
                _accumulatedBgra = bgra[..BgraByteCount].ToArray();
                _queuedGeneration = generation;
                _queuedForeground = foreground;
                _coalesceDeadline = now + CoalesceWindow;
            }
            else
            {
                // Alpha-composite the new layer over what is already accumulated. Fully opaque
                // pixels replace the background; alpha=0 leaves it untouched; in between blends.
                var target = _accumulatedBgra;
                for (var i = 0; i < target.Length; i += 4)
                {
                    var alpha = bgra[i + 3];
                    if (alpha == 0)
                        continue;

                    if (alpha == 255)
                    {
                        target[i] = bgra[i];
                        target[i + 1] = bgra[i + 1];
                        target[i + 2] = bgra[i + 2];
                        target[i + 3] = 255;
                        continue;
                    }

                    var inverse = (byte)(255 - alpha);
                    target[i] = (byte)((bgra[i] * alpha + target[i] * inverse) / 255);
                    target[i + 1] = (byte)((bgra[i + 1] * alpha + target[i + 1] * inverse) / 255);
                    target[i + 2] = (byte)((bgra[i + 2] * alpha + target[i + 2] * inverse) / 255);
                    target[i + 3] = (byte)Math.Max(target[i + 3], alpha);
                }

                _queuedGeneration = generation;
                _queuedForeground = foreground;
            }

            var due = _coalesceDeadline - now;
            if (due < TimeSpan.Zero)
                due = TimeSpan.Zero;

            _flushTimer ??= new Timer(_ => FlushHardwareWrite(), null, Timeout.Infinite, Timeout.Infinite);
            _flushTimer.Change(due, Timeout.InfiniteTimeSpan);
        }
    }

    private void FlushHardwareWrite()
    {
        byte[]? bgra;
        int generation;
        bool foreground;
        int epoch;
        lock (_hardwareGate)
        {
            bgra = _accumulatedBgra;
            if (bgra is null)
                return;

            generation = _queuedGeneration;
            foreground = _queuedForeground;
            epoch = _hardwareEpoch;
            _accumulatedBgra = null;
        }

        // Keep the composed result and publish the preview regardless of foreground. A background
        // applet still renders frames; the host needs that latest frame to switch to it instantly.
        // Only the physical write is gated below.
        lock (_hardwareGate)
            _lastAppletFrame = (byte[])bgra.Clone();

        // Draw the settings overlay only on the display copy. The stored frame stays clean so
        // closing the overlay restores the applet's own image without waiting for a new frame.
        var frame = new LcdFrame();
        frame.BlitFromBgra32(WithConfigureOverlay(ComposeForDisplay(bgra)), BgraStride);

        // The preview must show exactly the pixels that go to the hardware, not the individual
        // base/overlay layers that arrived on the IPC thread.
        var preview = new byte[BgraStride * LcdFrame.Height];
        frame.CopyToBgra32(preview, BgraStride);
        FrameArrived?.Invoke(generation, preview);

        ILcdDevice? lcd;
        lock (_gate)
        {
            if (_disposed || Volatile.Read(ref _hardwareEpoch) != epoch
                || !IsForeground || !HostAllowsAppletWrites || IsForeground != foreground
                || AppletGeneration != generation)
                return;

            lcd = _lcd;
        }

        if (lcd is not { IsOpen: true })
        {
            HardwareWrite?.Invoke(Translator.T("LCD-Übertragung fehlgeschlagen: kein geöffnetes LCD"));
            return;
        }

        try
        {
            lcd.SendFrame(frame.Buffer);
        }
        catch (Exception ex)
        {
            HardwareWrite?.Invoke(Translator.TFormat($"LCD-Übertragung fehlgeschlagen: {ex.Message}"));
            return;
        }

        if (HardwareWrite is not null)
        {
            AlphaStats(bgra, out var transparent, out var opaque, out var blended);
            HardwareWrite?.Invoke(Translator.TFormat($"Applet-Frame auf LCD geschrieben · Generation {generation}")
                + $" · Pixel-Hash 0x{PixelHash(frame.Buffer):X8}"
                + $" · Alpha 0={transparent} 255={opaque} mix={blended}"
                + " · komponiert/koalesziert");
        }
    }

    /// <summary>
    /// Renders exactly what the applet paints: the SDK background plus title and text lines. The
    /// result is opaque BGRA32 so WPF can use it as a layer texture; host overlays are deliberately
    /// absent. Callers hold <see cref="_gate"/> because the title and lines are applet state.
    /// </summary>
    private byte[] ComposeAppletOutput(byte[] bgra)
    {
        var frame = new LcdFrame();
        frame.BlitFromBgra32(bgra, BgraStride);

        var color = Rgb565.FromRgb(255, 255, 255);
        if (!string.IsNullOrWhiteSpace(_title))
            LcdTextRenderer.DrawText(frame, _title, 4, 4, 2, color);

        foreach (var (line, text) in _lines.OrderBy(pair => pair.Key))
        {
            if (!string.IsNullOrWhiteSpace(text))
                LcdTextRenderer.DrawText(frame, text, 4, 24 + line * 18, 2, color);
        }

        var output = new byte[BgraByteCount];
        frame.CopyToBgra32(output, BgraStride);
        return output;
    }

    private byte[] ComposeForDisplay(byte[] source)
    {
        var sourced = SourcedFrameComposer;
        var composer = FrameComposer;
        if (sourced is null && composer is null)
            return source;

        var copy = (byte[])source.Clone();
        try
        {
            if (sourced is not null)
                sourced(copy, FrameSource);
            else
                composer?.Invoke(copy);
        }
        catch (Exception)
        {
            // Global layers are cosmetic; never break an applet write because a layer failed.
        }

        return copy;
    }

    private void ClearQueuedWrite()
    {
        lock (_hardwareGate)
        {
            _hardwareEpoch++;
            _accumulatedBgra = null;
            _lastAppletFrame = null;
            _flushTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private static bool Success(out string error)
    {
        error = "";
        return true;
    }

    private static bool Failure(string message, out string error)
    {
        error = message;
        return false;
    }

    /// <summary>Counts fully transparent, fully opaque and partially transparent BGRA pixels.</summary>
    private static void AlphaStats(ReadOnlySpan<byte> bgra, out int transparent, out int opaque, out int blended)
    {
        transparent = opaque = blended = 0;
        for (var i = 3; i < bgra.Length; i += 4)
        {
            if (bgra[i] == 0)
                transparent++;
            else if (bgra[i] == 255)
                opaque++;
            else
                blended++;
        }
    }

    /// <summary>Stable FNV-1a over the transmitted pixels; lets a host log distinguish frames.</summary>
    private static uint PixelHash(ReadOnlySpan<byte> pixels)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var value in pixels)
            {
                hash ^= value;
                hash *= 16777619;
            }
            return hash;
        }
    }
}
