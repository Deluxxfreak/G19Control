# LCD-Seiten: Layouts und Plugins

Stand: 2026-11-26. Alle Pfade relativ zu `%APPDATA%\G19Control`.

**Hinweis zur 1.0-Quellveröffentlichung:** Verweise auf Entwicklungsdokumente, Beispielordner oder
Diagnose-CLIs, die nicht in diesem Baum enthalten sind, bezeichnen historisches Material. Die
mitgelieferten Beispiele liegen in den Release-ZIPs unter `Plugins/`.

Es gibt zwei Wege, eigene LCD-Seiten zu bauen:

| Weg | Datei | Sprache | Geeignet für |
|---|---|---|---|
| Layout | `lcd\<Name>.json` | JSON | Uhrzeit, Datum, CPU/RAM, Profil, freie Texte, Balken, Rechtecke, Linien, Bilder, GIFs, Videos, Ebenen |
| Plugin | `plugins\<Name>\plugin.json` + Einstiegs-DLL | C# | alles, was Rechenlogik braucht (eigene Datenquellen, Animationen, Netzwerk, Dateien) – nur mit vollen Host-Rechten, siehe Sicherheitshinweis unten |
| Plugin | `plugins\<Name>.py` (+ optional `.py.json`) | Python | Seiten ohne C# mit vollem Host-API-Umfang (Frames, Video-Overlay, Eingaben, Ereignisse, Speicher, Layer, Audio); läuft als Kindprozess |

Jede Layout-Datei, jede geladene Plugin-Klasse und jedes Python-Skript wird **eine eigene Seite** in
der Seitenleiste des Hauptfensters. Reihenfolge: Uhr, System, Gerät und im Debug-Build
Speichertest, dann die Layouts alphabetisch, dann die C#-Pluginordner alphabetisch, dann die
Python-Skripte. `%APPDATA%\G19Control\plugin-data` bleibt ausschließlich der Zustandsordner für
Plugins, nicht deren Installationsordner.

> **Sicherheitshinweis (2026-11-20):** Plugins sind Full-Trust-Code im Host-Prozess. Die
> `ILcdPlugin`-API ist eine Konvention, keine Sandbox: Eine DLL kann auf Dateien, Prozesse,
> Netzwerk, statische Felder und Hardware-Typen zugreifen. Python-Skripte starten als Kindprozess
> mit Benutzerrechten; das schützt den Host vor einem Python-Absturz, ist aber keine Sandbox.
> Lade-, Render- und Eingabe-Fehler
> werden abgefangen; Eingabeempfänger laufen auf eigenen Host-Threads und können den Geräte-Leser
> oder andere Plugins nicht blockieren. Ressourcenlimits für `Render`, Unload und Prozessisolation
> fehlen weiterhin. Nur eigene oder geprüfte Plugins laden. Die offenen P0/P1 stehen in
> `docs/KNOWN_ISSUES.md`.

### Abgrenzung zum LGS-Kompatibilitätsshim

`G19Control.LgsShim` ist **kein** dritter Weg für eigene LCD-Seiten und **keine** Plugin-API. Er
übersetzt nur Aufrufe alter Logitech-Applets im Stil von `LogiLcdInit`, `LogiLcdIsConnected`,
`LogiLcdIsButtonPressed`, `LogiLcdColorSetBackground`, `LogiLcdColorSetTitle`, `LogiLcdColorSetText`,
`LogiLcdUpdate` und `LogiLcdShutdown` in die G19-Control-API. Mehr als diese acht im Repo belegten
Exporte gibt es nicht; eine native `LogiLcd*.dll` liegt nur als Nachweis unter
`tests/native/lgs-shim-bridge/` vor und wird nicht ausgeliefert. Der Shim ist auch
keine Sandbox: Er hat keinen direkten Hardware-, Treiber-, USB-, HID- oder Dateizugriff und
verwendet `ILgsCompatBackend` beziehungsweise `FakeLgsCompatBackend` als Brücke. Für neue Plugins
bleibt ausschließlich `G19Control.LcdSdk` die öffentliche Schnittstelle
(`docs/KNOWN_ISSUES.md` 4.4).

Für Plugins gilt Geräteunabhängigkeit: `ILcdCanvas` bietet fest 320 × 240 LCD-Pixel, und ein Plugin
sollte keine Geräteerkennung oder `if (device == G19)`-Logik nachbauen. Hostseitig beschreiben
`DeviceCapabilities`, `DeviceProfiles` und `DeviceUiPolicy`, welche Funktionen ein Profil hat und
welche Karten sichtbar sind; nicht unterstützte Karten werden ausgeblendet, nicht nur deaktiviert.
Das G19-Verhalten bleibt unverändert (`docs/KNOWN_ISSUES.md` 4.3).

---

## Layouts (JSON)

Ordner: `%APPDATA%\G19Control\lcd`, Bilder relativ dazu (oder absoluter Pfad).
Beim ersten Start legt die App `Standard.json` an. Der Editor (Knopf **LCD-Editor**) schreibt
dieselben Dateien, JSON ist aber auch von Hand editierbar – die App liest beim Öffnen der Seite.

```json
{
  "Name": "Standard",
  "Background": "#0E0E12",
  "SeekSeconds": 10,
  "OverlayX": -1, "OverlayY": -1, "OverlayWidth": -1, "OverlayHeight": -1,
  "Layers": [
    { "Name": "Details", "Visible": true, "ShowWhen": "" },
    { "Name": "Nacht", "Visible": false, "Background": "#05050A",
      "ShowWhen": "time:22:00-06:00" }
  ],
  "Widgets": [
    {
      "Kind": "Clock",
      "X": 20, "Y": 60, "Width": 280, "Height": 56,
      "Format": "HH:mm:ss",
      "FontSize": 44,
      "Bold": true,
      "Color": "#3DDC84"
    },
    {
      "Kind": "Bar",
      "X": 20, "Y": 166, "Width": 280, "Height": 12,
      "Source": "cpu",
      "Color": "#3DDC84",
      "Gradient": "#14532D"
    },
    {
      "Kind": "Text",
      "Layer": "Details",
      "Text": "Detail-Ebene · {profile} · {page}",
      "X": 20, "Y": 190, "Width": 280, "Height": 18,
      "FontSize": 12, "Color": "#9A9AA2", "Wrap": true
    }
  ]
}
```

Koordinaten sind LCD-Pixel (0–319 × 0–239), der Ursprung ist oben links. Widgets werden in
Listenreihenfolge gezeichnet, spätere liegen oben; Widgets mit `Layer` erscheinen erst mit ihrer
Ebene (siehe unten).

`SeekSeconds` (1–60, Standard 10) ist der Sprung in Sekunden, den die LCD-Tasten `◀`/`▶` im
Seek-Modus machen. Das Feld gehört zur **Seite**, nicht zum Widget; fehlt es in einer alten Datei,
gilt 10.

`OverlayX`, `OverlayY`, `OverlayWidth`, `OverlayHeight` sind die absolute Geometrie der OSD-
Einblendung in LCD-Pixeln. Alle vier auf `-1` (Standard, auch in alten Layouts) bedeutet
automatische Platzierung als globaler Streifen am unteren Rand des Displays. Sobald einer der Werte
abweicht, hat diese **explizite Konfiguration Vorrang**: Das Rechteck wird aus den angegebenen
Werten gebaut, auf `60–320 × 48–240` begrenzt und vollständig innerhalb des 320×240-Displays
gehalten; fehlende Werte werden mit 60/48 ergänzt. Medienaktionen (LCD- und Windows-Tasten)
blenden das OSD für 3 s ein; danach wird nichts mehr gezeichnet.

### Widget-Typen

| `Kind` | Felder | Bedeutung |
|---|---|---|
| `Text` | `Text` | fester Text mit Platzhaltern (siehe unten) |
| `Clock` | `Format` (Standard `HH:mm:ss`) | Uhrzeit, .NET-Formatstring |
| `Date` | `Format` (Standard `ddd dd.MM.yyyy`) | Datum, .NET-Formatstring |
| `Value` | `Source`, `Format`, `Text` als Präfix | Messwert als Text |
| `Bar` | `Source`, `Color`, optional `Gradient` | Fortschrittsbalken 0–100 % |
| `Rect` | `Color`, optional `Gradient` | gefülltes Rechteck mit runden Ecken |
| `Line` | `Color`, `Height` = Dicke | waagerechte Linie |
| `Image` | `ImagePath` | Bild (auch animiertes GIF), in das Rechteck skaliert |
| `Gif` | `ImagePath` | wie `Image`, aber ausdrücklich für animierte GIFs (komponiert) |
| `Video` | `ImagePath`, `Loop` (Standard `true`), `Fps` (1–60, Standard 30), `HostAudioEnabled` (Standard `false`), `Volume` (0–100, Standard 70) | Video als bewegtes Widget (z. B. rotierendes Logo); `Fps` ist die Obergrenze, die Datei behält ihre Laufzeit. `HostAudioEnabled` schaltet Ton auf dem Host ein, `Volume` ist die Lautstärke dieses Widgets (0 = stumm) |

Gemeinsame Felder: `X`, `Y`, `Width`, `Height`, `FontSize` (5–72), `Color` (`#RRGGBB` oder
`#RGB`), `Gradient` (zweite Farbe, Verlauf von links nach rechts), `Bold`, `Right`
(rechtsbündig am rechten Rand von `X+Width`), `Center`, `Wrap` (Umbruch im Rechteck),
`Scroll`/`ScrollSpeed` (Laufschrift in LCD-Pixeln pro Sekunde), `Blink`/`BlinkMs` (Blinken,
ein Zyklus = an + aus), `Layer` (Ebenenname), `Fps`, `HostAudioEnabled`, `Volume` (nur `Video`).

**Host-Audio:** `HostAudioEnabled` ist standardmäßig `false`; das Video bleibt dann wie früher
stumm. Ist es `true`, spielt genau das **aktive Steuerziel** den Ton über den Standard-Ausgang des
Computers ab – auch wenn mehrere Widgets den Haken haben. Durch `Volume` (0–100, 0 = stumm) wird
die Lautstärke pro Widget im Layout gespeichert; die LCD-Tasten `▲`/`▼` ändern denselben Wert in
5-%-Schritten und der Editor-Slider zeigt ihn sofort. Alte Layouts ohne die Felder laden mit
`false` bzw. 70. Die Hintergründe von Seiten/Ebenen (`BackgroundVideo`) bleiben unverändert stumm.

**Medien-Cache:** Video-Widgets, Video-Hintergründe und Bild-Widgets nutzen einen gemeinsamen
Host-Cache, der jetzt auf 64 Bilder und 8 Videos begrenzt ist. Bei Überlauf wird der am längsten
nicht mehr benutzte Eintrag mitsamt Decoder-Thread freigegeben; jeder Zeichenzugriff aktualisiert die
Nutzung, sodass aktive Videos erhalten bleiben. Damit kann auch ein C#-Plugin mit laufend neuen
Dateipfaden den Speicher nicht unbegrenzt anwachsen lassen. Beim Neuladen von Layouts oder Plugins
wird der Cache vollständig geleert. Eine Budgetierung pro Plugin gibt es weiterhin nicht.

Animierte GIFs laufen durch einen eigenen Compositor: Transparenz, Frame-Versatz, Disposal 0–3
und Interlacing werden angewendet, bevor das Bild gezeichnet wird. Transparente Bereiche zeigen
den Seiten- oder Ebenenhintergrund, nicht Schwarz.

`Text` versteht Zeilenumbrüche (`\n`), Platzhalter und alle .NET-Formatstrings:

| Platzhalter | Ergebnis |
|---|---|
| `{time}` / `{time:HH:mm}` | Uhrzeit, optional mit Format |
| `{date}` / `{date:ddd}` | Datum, optional mit Format |
| `{cpu}`, `{ram}`, `{freeram}`, `{uptime}` | Systemwerte |
| `{profile}`, `{lastkey}`, `{lcd}`, `{page}` | Zustand der App |

Unbekannte Platzhalter bleiben sichtbar, damit ein Tippfehler auffällt.

### Quellen für `Value` und `Bar`

| `Source` | Inhalt |
|---|---|
| `cpu` | CPU-Auslastung in % |
| `ram` | belegter Arbeitsspeicher in % |
| `freeram` | freier Arbeitsspeicher in GB |
| `uptime` | Laufzeit |
| `profile` | aktives Profil, z. B. `Profil 2/3 · Standard` |
| `lastkey` | zuletzt gedrückte G-/M-Taste |
| `lcd` | LCD-Statuszeile |
| `page` | `aktuell/gesamt` |

`Format` ist ein .NET-Formatstring, z. B. `"{0:0} %"`, `"{0:0.0} GB"`, `"CPU {0:0} %"`.

### Ebenen

Eine Ebene ist eine benannte Gruppe von Widgets mit eigenem Hintergrund (Farbe, Bild oder Video).
Sie liegt **über** allen Widgets ohne `Layer`; die Reihenfolge in `Layers` bestimmt, was oben
liegt. Jede Ebene hat:

| Feld | Bedeutung |
|---|---|
| `Name` | Ebenenname; Widgets verweisen über `Layer` darauf |
| `Visible` | Start-Sichtbarkeit (G-Taste `layer:toggle:Name` ändert sie zur Laufzeit) |
| `Background` | Hintergrundfarbe (`#RRGGBB`, leer = durchsichtig) |
| `BackgroundImage` | Hintergrundbild, relativ zum Layout-Ordner |
| `BackgroundVideo` | stummer Hintergrundfilm (loop), z. B. ein langsames Logo |
| `BackgroundFps` | Bildrate des Hintergrundvideos (1–60, Standard 30) |
| `ShowWhen` | Bedingung; leer = immer sichtbar |

`ShowWhen` ist eine kleine Sprache, mehrere Begriffe werden mit `&&` verknüpft, `!` negiert einen
Begriff:

| Begriff | Wahr, wenn … |
|---|---|
| `lcd` | das Display verbunden ist |
| `profile:TEXT` | der Profiltext `TEXT` enthält (Groß-/Kleinschreibung egal) |
| `page:N` | die Seite `N` aktiv ist (1-basiert) |
| `time:22:00-06:00` | die Uhrzeit im Fenster liegt (darf über Mitternacht gehen) |
| `process:game.exe` | der Prozess läuft (ohne `.exe` erlaubt) |
| `always` | immer |

Beispiel: `process:game.exe && !page:2` blendet die Ebene nur im Spiel ein, außer auf Seite 2.
Unbekannte Begriffe gelten als falsch – ein Tippfehler versteckt die Ebene, statt die Seite zu
zerstören.

Eine G-Taste kann Ebenen zur Laufzeit schalten (`layer:toggle:Details`, `layer:show:Details`,
`layer:hide:Details`); die Änderung gilt bis zum Neuladen der Seite bzw. bis zum nächsten Start.
Damit lassen sich z. B. eine Detailansicht, ein Werbe-Logo oder eine Fehleranzeige ein- und
ausblenden, ohne eine zweite Seite zu bauen. Seitenwechsel über `page:next` oder `page:3` beendet
Spiegel/Video und zeigt die Zielseite.

### LCD-Tasten für Video-Widgets

Auf der aktiven Seite steuern die LCD-Tasten das **erste sichtbare Video-Widget mit gültigem Pfad**
in Layout-Reihenfolge. Dieses Ziel erhält eine dezente Akzent-Umrandung; bei mehreren Videos ist
damit klar, welches gesteuert wird.

| Taste | normal | im Seek-Modus |
|---|---|---|
| `OK` | Play/Pause | Play/Pause |
| `Zurück` | Stopp (auch Seek-Modus und Anzeige zurücksetzen) | Stopp |
| `◀` / `▶` | vorheriges / nächstes Video | `SeekSeconds` zurück / vor |
| `▲` / `▼` | Lautstärke +5 % / −5 % | wie normal |
| `Menü` | Seek-Modus an/aus | Seek-Modus an/aus |
| `Einstellungen` | aktuelle OSD-Ansicht einblenden (Release Video/3 s, Debug Auswahl) | aktuelle OSD-Ansicht einblenden |

Jede Aktion zeigt kurz ein Symbol, den zugehörigen Tastennamen und eine kurze Information im OSD;
ein weiterer Tastendruck ersetzt die Anzeige, nach 3 s verschwindet das OSD wieder vollständig.
Die Einblendung erscheint auch ohne Editor und über Video/Spiegel und richtet sich nach der in diesem
Dokument beschriebenen Geometrie. Im Release ist die OSD-Quelle fix auf Video (sonst Windows) und
die Dauer 3 s; im Debug-Build sind Quelle und Dauer in der Karte `Anzeige` wählbar. Die Taste
`Einstellungen` blendet die aktuelle Ansicht ein und wechselt nicht die Quelle. Der Seek-Modus wird
bei Stopp, Seitenwechsel und Neustart zurückgesetzt. Die Lautstärke wird sofort im Widget und im
Editor-Slider aktualisiert und erst nach dem letzten Tastendruck gespeichert. Details:
`docs/KNOWN_ISSUES.md` 10.3 und `docs/USAGE.md` 11.

### Editor

**LCD-Editor** im Hauptfenster:

- Stage 2× vergrößert, Widget anklicken und ziehen (Raster 1 px), Eigenschaften rechts ändern.
- **+ Widget** fügt den im Dropdown gewählten Typ ein, **Duplizieren**/▲/▼ ordnen die Zeichenreihenfolge.
- Vorschau zeigt exakt das Geräte-Rendering (320×240, derselbe Renderer wie auf dem LCD) und
  läuft bei animierten Seiten mit deren eigener Bildrate (max. 30 fps), damit GIFs, Videos,
  Laufschrift und Blinken schon im Editor animieren.
- Ebenenliste unter den Widgets: **+ Ebene** legt eine Ebene an, die Auswahl rechts zeigt Name,
  Sichtbarkeit, Hintergrund, Hintergrundbild/-video und `ShowWhen`. Ein Widget wandert über das
  Feld **Ebene des Widgets** in eine Ebene; die Reihenfolge in der Liste ist die Zeichenreihenfolge
  (unten → oben).
- **Neu** legt ein Layout an, **Speichern** schreibt die JSON-Datei, **Karte anzeigen** springt
  sofort auf die neue Karte, **Löschen** entfernt die Datei.
- Änderungen an Namen und Feldern werden erst mit **Speichern** dauerhaft.

Ein Beispiel-Layout mit Ebenen, Laufschrift, Verlaufsbalken und Blinken liegt in
`samples\lcd-demo.json`; zum Ausprobieren in `%APPDATA%\G19Control\lcd` kopieren oder im Editor
öffnen.

---

## Plugins (C#-DLL)

### Schnittstelle

Die SDK-Assembly `G19Control.LcdSdk.dll` ist die einzige Assembly, die ein Plugin braucht.
`ILcdPlugin` und `ILcdCanvas` sind **unverändert** geblieben; alle neuen Fähigkeiten sind additive,
optionale Verträge. `LcdPluginApi.Current` meldet die API-Version `1.4.0.0`.

```csharp
// Bestehender Vertrag – Plugins mit net10.0-windows laden unverändert;
// bestehende net8.0-windows-Plugins bleiben ebenfalls kompatibel.
public interface ILcdPlugin
{
    string Title { get; }
    void Render(ILcdCanvas canvas, LcdRenderContext context);
}

// Neu: Lebenszyklus und hostverwaltete Dienste.
public interface ILcdPluginLifecycle
{
    void Initialize(ILcdPluginHost host);
    void Shutdown();
}

public interface ILcdPluginHost
{
    string PluginId { get; }
    Version ApiVersion { get; }
    IPluginStorage Storage { get; }
    ILcdInputSource Input { get; }
    void InvalidateRender();
}

// Neu: Eingabe – ereignisbasiert und zustandsbasiert.
public interface ILcdInputReceiver
{
    void OnInput(LcdInputSnapshot input);
}

public interface ILcdInputSource
{
    LcdInputSnapshot Current { get; }
    void Register(ILcdInputReceiver receiver);
    void Unregister(ILcdInputReceiver receiver);
    bool IsRegistered(ILcdInputReceiver receiver);
}

public enum LcdKeyEventKind { Press, Release, LongPress }

public readonly record struct LcdKeyEvent(
    LcdKey Key, LcdKeyEventKind Kind, DateTimeOffset Timestamp,
    DateTimeOffset PressTimestamp, TimeSpan HeldDuration, ushort HardwareMask);

public readonly record struct LcdKeyState(
    LcdKey Key, bool IsDown, DateTimeOffset PressTimestamp,
    TimeSpan HeldDuration, bool IsLongPress, ushort HardwareMask);

public sealed record LcdInputContext(
    string ProfileName, string PageTitle, int PageIndex, int PageCount, bool LcdConnected);

public sealed record LcdInputSnapshot
{
    public IReadOnlyList<LcdKeyEvent> Events { get; init; }
    public IReadOnlyDictionary<LcdKey, LcdKeyState> HeldKeys { get; init; }
    public IReadOnlyList<LcdKey> PressedKeys { get; init; }
    public TimeSpan LongPressThreshold { get; init; }
    public LcdInputContext Context { get; init; }
    public bool IsActivePage { get; init; }
    public bool IsDown(LcdKey key);
    public bool TryGetState(LcdKey key, out LcdKeyState state);
}

// Neu: Persistenz und Rendering.
public interface IPluginStorage
{
    string PluginId { get; }
    IReadOnlyList<string> Keys { get; }
    T? Read<T>(string key, T? defaultValue = default);
    bool TryRead<T>(string key, out T? value, out string? error);
    bool TryWrite<T>(string key, T value, out string? error);
    bool TryUpdate<T>(string key, Func<T?, T> update, out T? result, out string? error);
    bool TryDelete(string key, out string? error);
}

public interface ILcdAnimatedPlugin
{
    TimeSpan PreferredFrameInterval { get; }   // sichtbare Seite: 50–200 ms; Plugin-Seiten-Layerquelle: 33–500 ms; Default 100 ms
}

public interface ILcdFrameSource
{
    bool TryRenderFrame(LcdFrameBuffer frame, LcdRenderContext context);
}

// Neu seit 1.3.0.0: eigene Seite vor automatischer Hintergrund-Entfernung schützen.
public interface ILcdSuppressBackgroundRemoval
{
    bool SuppressBackgroundRemoval { get; }
}

// Neu: Ereignisse und globale Layer (ebenfalls alle optional).
public interface ILcdHostEventReceiver
{
    void OnHostEvent(LcdHostEvent evt);   // läuft auf einem Host-Hintergrundthread
}

public interface ILcdEventHost
{
    void PublishEvent(string name, string? payload = null);  // nur über Cast auf den Host
}

// Neu seit 1.4.0.0: Medien-Ton auf dem Windows-Host (ebenfalls optional).
public interface ILcdAudioHost
{
    ILcdAudioPlayback Play(string path, int volume = 70, bool loop = false);
    void StopAll();
}

public interface ILcdAudioPlayback : IDisposable
{
    bool IsPlaying { get; }
    void Pause();
    void Resume();
    void SetVolume(int volume);
    void Stop();
}

// Ebenfalls additiv und optional: Echtzeit-PCM statt Mediendatei (z. B. Emulator-Core).
public sealed record PcmAudioFormat(int SampleRate, int Channels); // 8–192 kHz, 1–8 Kanäle, 16-Bit

public enum PcmAudioStreamState { Open, Running, Stopped, Failed }

public interface ILcdPcmAudioStream : IDisposable
{
    PcmAudioFormat Format { get; }
    PcmAudioStreamState State { get; }
    long DroppedSamples { get; }
    string? LastError { get; }
    void Write(ReadOnlySpan<short> interleavedSamples);
    void WriteBytes(ReadOnlySpan<byte> interleavedPcm16Le); // Little-Endian
    void Stop();
}

public interface ILcdPcmAudioHost
{
    ILcdPcmAudioStream OpenPcmStream(PcmAudioFormat format, int latencyMs = 80);
}

public interface ILcdGlobalLayer
{
    string LayerName { get; }
    int LayerZOrder { get; }
    bool IsLayerVisible { get; }
    void RenderLayer(ILcdCanvas canvas, LcdRenderContext context);
}
```

`LcdKey` deckt G1–G12, M1–M3 und alle acht LCD-Tasten (`LcdUp`, `LcdDown`, `LcdLeft`,
`LcdRight`, `LcdOk`, `LcdMenu`, `LcdBack`, `LcdSettings`) mit stabilen numerischen Werten ab.
Alle Zeitstempel sind UTC, damit die verschiedenen Gerätetransporte nicht gemischt werden.
`LcdRenderContext` hat zusätzlich `Input` erhalten: die aktuelle Tastenlage für zustandsbasierte
Auswertung direkt beim Zeichnen. Farben bleiben `#RRGGBB`-Strings, unbekannte Werte fallen auf
Weiß zurück. `Image` erwartet weiterhin einen Dateipfad; fehlt die Datei, zeichnet die Seite
`Bild?` statt zu crashen.

`LgsLcdOutput` ist aus Kompatibilitätsgründen weiterhin in der SDK-Assembly öffentlich, ist aber
**Host-intern** und darf von Plugins nicht verwendet werden: ein Plugin darf keinen zweiten
Hardware-Writer erzeugen.

#### Beispiel: Eingaben mit zentralem Longpress

```csharp
public sealed class MyPlugin : ILcdPlugin, ILcdInputReceiver, ILcdPluginLifecycle
{
    private bool _longPressed;
    private ILcdPluginHost _host = null!;

    public string Title => "Mein Plugin";

    public void Initialize(ILcdPluginHost host)
    {
        _host = host;                       // Anmeldung läuft über den Host
        host.Input.Register(this);          // optional; ILcdInputReceiver wird auch automatisch erkannt
    }

    public void Shutdown() => _host.Input.Unregister(this);

    public void OnInput(LcdInputSnapshot input)
    {
        if (!input.IsActivePage)            // nur die sichtbare Plugin-Seite bekommt Eingaben
            return;

        foreach (var e in input.Events)
        {
            if (e.Key == LcdKey.LcdOk && e.Kind == LcdKeyEventKind.LongPress)
            {
                _longPressed = true;
                _host.InvalidateRender();   // einmalig neu zeichnen, kein eigener Timer nötig
            }
            if (e.Key == LcdKey.LcdOk && e.Kind == LcdKeyEventKind.Release)
                _longPressed = false;       // e.HeldDuration enthält die Gesamtdauer
        }

        // Zustandsbasiert: links + hoch gleichzeitig
        if (input.IsDown(LcdKey.LcdLeft) && input.IsDown(LcdKey.LcdUp))
            _longPressed = true;
    }

    public void Render(ILcdCanvas canvas, LcdRenderContext context) =>
        canvas.Text(_longPressed ? "LANG" : " bereit ", 20, 100, 18, "#FFFFFF");
}
```

Der Host besitzt genau **eine** `LcdKeyStateTracker`-Instanz mit einer gemeinsamen Schwelle
(Standard 600 ms). `LongPress` ist ein zusätzlicher, einmaliger Hinweis; `Press` und `Release`
werden dadurch nie ersetzt. Doppelte Press-Meldungen und Release ohne Press werden verworfen.
`LcdInputDispatcher` stellt die Ereignisse pro Plugin in eine eigene Warteschlange auf einem
Host-Thread zu: blockierende oder wiederholt werfende Empfänger werden deaktiviert, ohne andere
Plugins, die Oberfläche oder den Geräte-Leser zu blockieren (Standard: 256 ausstehende Batches,
3 Fehler). Die Zustellung erfolgt nur an die aktive Plugin-Seite; beim Seitenwechsel erhält der
alte Empfänger eine leere Deaktivierungs-Meldung.

#### Beispiel: hostverwaltete Persistenz

```csharp
public sealed class CounterPlugin : ILcdPlugin, ILcdPluginLifecycle
{
    private IPluginStorage _store = null!;
    private int _count;

    public string Title => "Zähler";

    public void Initialize(ILcdPluginHost host)
    {
        _store = host.Storage;              // bereits auf dieses Plugin eingegrenzt
        _count = _store.Read<int>("count"); // Default 0 bei fehlender/beschädigter Datei
    }

    public void Shutdown() { }              // Writes sind sofort atomar auf Platte

    public void OnOk() => _store.TryUpdate<int>("count", old => old + 1, out _);

    public void Render(ILcdCanvas canvas, LcdRenderContext context) =>
        canvas.Text(_count.ToString(), 20, 100, 24, "#FFFFFF");
}
```

Speicherort ist `%APPDATA%\G19Control\plugin-data\<stabile Plugin-ID>\<Schlüssel>.json`. Die ID
wird aus Assembly- und Typname abgeleitet und bleibt über Neustarts stabil. Schlüssel dürfen nur
Buchstaben, Ziffern, `.`, `_` und `-` enthalten; Pfadtrenner werden abgelehnt. Ein Plugin kann
dadurch keine fremden Daten lesen oder überschreiben. Schreiben erfolgt über eine temporäre Datei
und atomaren Ersatz. Beschädigte JSON-Dateien werden gemeldet, in `*.corrupt-<Ticks>` verschoben
und beim nächsten Schreiben ersetzt.

#### Beispiel: regelmäßige und direkte Frame-Ausgabe

```csharp
// Nur gelegentlich aktualisieren:
public sealed class StatusPlugin : ILcdPlugin, ILcdPluginLifecycle
{
    private ILcdPluginHost _host = null!;
    public string Title => "Status";

    public void Initialize(ILcdPluginHost host) => _host = host;
    public void Shutdown() { }
    private void OnExternalChange() => _host.InvalidateRender();

    public void Render(ILcdCanvas canvas, LcdRenderContext context) { /* zeichnen */ }
}

// Dauerhaft animieren (5–20 Hz, nur solange die Seite sichtbar ist):
public sealed class AnimatedPlugin : ILcdPlugin, ILcdAnimatedPlugin
{
    public string Title => "Animation";
    public TimeSpan PreferredFrameInterval => TimeSpan.FromMilliseconds(100);
    public void Render(ILcdCanvas canvas, LcdRenderContext context) { /* zeichnen */ }
}

// Pixel bereits selbst erzeugt: kein WPF-Render und kein plugin-eigener Frame-Puffer;
// bei aktiven Background-Layern klont der Host den Puffer vor dem Compositing.
public sealed class DirectPlugin : ILcdPlugin, ILcdFrameSource
{
    public string Title => "Direkt";
    public void Render(ILcdCanvas canvas, LcdRenderContext context) { }

    public bool TryRenderFrame(LcdFrameBuffer frame, LcdRenderContext context)
    {
        frame.Clear(0x11, 0x22, 0x33);
        // frame.Bgra32 ist ein Span<byte> über den wiederverwendeten 320×240-Host-Puffer.
        return true;
    }
}
```

Der Host bleibt für die Ausgabe auf das physische LCD verantwortlich: er wandelt das BGRA-Bild
einmal in das RGB565-Spaltenformat, aktualisiert die Vorschau und übergibt den Frame an den
Display-Pump. `ILcdFrameSource` überspringt nur den WPF-Zwischenschritt; `false` bedeutet „kein
neues Bild“, der vorherige Frame bleibt stehen. `InvalidateRender()` ist für einzelne Änderungen
gedacht, `ILcdAnimatedPlugin` für dauerhafte Animation. Seit API `1.2.0.0` kann ein Plugin
zusätzlich einen **globalen Layer** bereitstellen (`ILcdGlobalLayer`). Registrierung und
Zeichenreihenfolge liegen in der hostverwalteten `LcdGlobalLayerRegistry`; der finale
LCD-Schreibzugriff bleibt beim Host. Die Registrierung ist nur ein **Angebot**: der Benutzer sieht
die Quelle im Dialog „Layer“ und entscheidet selbst, ob und wann sie angezeigt wird. Ohne eine
gespeicherte `Plugin`-Definition wird nichts gezeichnet.

Das Plugin registriert und konfiguriert sich bei seiner **eigenen Installation** – G19Control
startet sie nicht und bietet keinen Setup-Hinweis im SDK an. Der Installer schreibt
`%APPDATA%\G19Control\plugins\<id>.layer.json`:

```json
{
  "pluginId": "stabile-id",
  "layerName": "Mein Layer",
  "enabled": true,
  "visible": true,
  "x": 0,
  "y": 0,
  "width": 320,
  "height": 240,
  "opacity": 255,
  "zOrder": 10,
  "allowWhen": "lcd"
}
```

`pluginId` ist die stabile ID aus Assembly- und Typname, `layerName` der `LayerName` des
`ILcdGlobalLayer`; zur Zuordnung genügt auch der `pluginId` allein. `enabled` ist die Auswahl des
Users im Installer. G19Control übernimmt die Datei einmalig, aber nur wenn das geladene Plugin auch
einen passenden Layer anbietet; danach gilt die gespeicherte Definition in `globallayers.json`.
Abwählen oder Löschen im Layer-Dialog widerruft dauerhaft, eine neue Datei
aktiviert nichts wieder. Eine manuell angelegte Definition ist gleichwertig und kann jederzeit
widerrufen werden. Ein Plugin muss keinen Layer verwenden; Applet, Plugin und Layer sind daher
keine Synonyme.

#### Ereignisse und globale Layer

`ILcdHostEventReceiver` erhält normalisierte `LcdHostEvent`-Objekte (Quelle, Name, UTC-Zeit,
optionaler Text) auf einem gemeinsamen Hintergrund-Worker. `ILcdEventHost` erlaubt einem Plugin,
über den übergebenen Host eigene Ereignisse zu veröffentlichen; der Name der Quelle ist dann
`plugin:<PluginId>`. Der Worker ist begrenzt (512 Ereignisse, älteste werden verworfen) und fängt
Ausnahmen einzelner Empfänger ab. Empfänger sollten kurz sein und bei Bedarf
`InvalidateRender()` aufrufen.

Wichtige Ereignisnamen:

| Quelle | Name | Auslöser |
|---|---|---|
| `key` | `key.g1.press`, `key.g1.release`, `key.g1.longpress` (entsprechend G1–G12, M1–M3 und LCD-Tasten) | rohe Tastenkante vor Debounce und Aktionsrouting |
| `media` | `media.playpause`, `media.stop`, `media.previous`, `media.next`, `media.volumeup`, `media.volumedown`, `media.mute`, … | LCD-Medientaste |
| `host` | `page.changed` | Seiten- oder Profilwechsel; Text ist `Seite|Profil` |
| `plugin:<PluginId>` | vom Plugin gewählt | `PublishEvent(...)` eines Plugins |

Die Zuordnung liegt in `%APPDATA%\G19Control\layerevents.json`. Eine fehlende oder beschädigte
Datei ist harmlos: sie ergibt eine leere Regelmenge und eine Statusmeldung. `action` ist `show`,
`hide`, `toggle` oder `update` (Text des Ereignisses wird zum Layer-Text); `scope` ist `global`
oder `card`. Kartenaktionen brauchen einen eindeutigen Kartenbezug über `card`; ohne Angabe wird
die aktive Layout-Seite verwendet. Globale Layer behalten ihren Zustand über Kartenwechsel hinweg.

```json
{
  "rules": [
    { "event": "key.g1.press", "action": "toggle", "scope": "global", "target": "Status" },
    { "event": "media.playpause", "action": "show", "scope": "card", "target": "Pause", "card": "Video" },
    { "event": "ready", "source": "plugin:<stabile ID>", "action": "update", "scope": "global", "target": "Hinweis" }
  ]
}
```

**Der Benutzer entscheidet, nicht die Registrierung.** Die Sichtbarkeit liegt getrennt in
`%APPDATA%\G19Control\globallayers.json` und wird über den Knopf „Layer“ im Hauptfenster
bearbeitet. Dort sind `Text`, `Card`, `Plugin` und `Applet` gleichwertige Quelltypen; Karten
einschließlich ihrer Ebenen, alte Applets und Plugin-Seiten rendert der Host offscreen in BGRA32.
Bei `Plugin` sind zwei Fälle zu unterscheiden:

- Ein registrierter `ILcdGlobalLayer` ist statisch und wird vom Plugin selbst gezeichnet. Position,
  Größe, Deckkraft, ZOrder und Clip gelten; es gibt keine Bildpixels und daher keinen Crop.
- Eine geladene Plugin-Seite mit dem Suffix `(Plugin-Seite)` ist eine dynamische Benutzerquelle.
  Der Host rendert sie wie eine Karte oder ein Applet offscreen; Crop, Deckkraft, ZOrder,
  `AllowWhen` und das aus `PreferredFrameInterval` abgeleitete 33–500-ms-Update gelten entsprechend.
  Sie übernimmt nie die LCD-Hoheit.

Ein Plugin erscheint nur, wenn der Benutzer eine passende `Plugin`-Definition aktiviert. Plugins
können den Prozess automatisieren – zum Beispiel Ereignisse veröffentlichen –, aber nicht festlegen,
was auf der Leinwand erscheint.

```json
{
  "layers": [
    {
      "name": "Plugin-Hinweis",
      "sourceKind": "Plugin",
      "source": "<stabile Plugin-ID oder Layername>",
      "allowWhen": "lcd && process:game.exe",
      "enabled": true,
      "visible": true,
      "x": 8, "y": 8, "width": 180, "height": 36,
      "opacity": 210, "zOrder": 5, "fontSize": 14
    }
  ]
}
```

Die stabile ID ist der Wert aus `ILcdPluginHost.PluginId` (SHA-256-Auszug aus Assembly- und
Typname), nicht der Anzeigetitel. Globale Layer werden je nach `IsBackground` vor oder nach dem
aktiven Frame in den finalen BGRA32-Frame geblendet – auch während Spiegelung, Video und LGS-Applet.
Background-Layer können dabei die einzige Erkennungsmaske für das aktive Frame liefern; `RemoveBg`
und die harte Quellenklassifizierung steuern, ob sie angewendet wird. Unsichtbare Layer erzeugen
keine Renderlast. Es gibt
kein neues Sicherheitsmodell: der Host besitzt weiterhin Event-Bus, Layer-State und Hardwarezugriff.
HTTP-/Home-Assistant-Trigger sind bewusst ein Folgeschritt; ein Plugin kann dafür heute schon
`PublishEvent` als Brücke nutzen.

#### Beispiel: Ton auf dem Host (seit `1.4.0.0`)

Der Audio-Host ist kein Pflicht-Vertrag: Im `Initialize` wird der übergebene Host auf
`ILcdAudioHost` gecastet. Ist er vorhanden, spielt `Play` eine Mediendatei über den Standardausgang
des Windows-Hosts ab; `null` bedeutet „dieser Host unterstützt kein Audio“.

```csharp
public sealed class TonPlugin : ILcdPlugin, ILcdPluginLifecycle
{
    private ILcdAudioPlayback? _playback;

    public string Title => "Ton";

    public void Initialize(ILcdPluginHost host)
    {
        if (host is not ILcdAudioHost audio)
            return; // älterer Host: Plugin läuft stumm weiter

        _playback = audio.Play(@"C:\Sounds\ping.mp3", volume: 60, loop: false);
    }

    public void Shutdown()
    {
        _playback?.Stop(); // alternativ: audio.StopAll() für alle Playbacks des Plugins
    }

    public void Render(ILcdCanvas canvas, LcdRenderContext context)
    {
        canvas.Clear("#000000");
        canvas.Text(_playback?.IsPlaying == true ? "Ton läuft" : "stumm", 12, 20, 14, "#FFFFFF");
    }
}
```

`Play` wirft bei fehlender Datei bzw. fehlender Audioausgabe; das bleibt am Plugin hängen und darf
deshalb nicht ungefangen aus `Render` kommen. Lautstärke (0–100) gilt nur für dieses Playback, die
Systemlautstärke wird nie geändert. Der Host stoppt alle Playbacks automatisch beim Entladen des
Plugins und beim Beenden der App.

#### Beispiel: Echtzeit-PCM-Stream (additiv, kein Datei-Audio)

Für einen Emulator-Core oder eine laufende PCM-Quelle gibt es einen zweiten, getrennten Vertrag.
Im `Initialize` wird der Host zusätzlich auf `ILcdPcmAudioHost` gecastet. `OpenPcmStream` öffnet
sofort die Windows-Standardausgabe über `waveOut` und liefert einen Stream, in den der Producer
fortlaufend samples schiebt:

```csharp
public sealed class CorePlugin : ILcdPlugin, ILcdPluginLifecycle
{
    private ILcdPcmAudioStream? _stream;

    public string Title => "Core-Ton";

    public void Initialize(ILcdPluginHost host)
    {
        if (host is not ILcdPcmAudioHost pcm)
            return; // älterer Host: Plugin bleibt stumm, keine Exception

        // 48 kHz, Stereo, 16-Bit interleaved; Puffer/Latenz ~80 ms (20–1000 ms)
        _stream = pcm.OpenPcmStream(new PcmAudioFormat(48000, 2), 80);
    }

    // Wird z. B. aus dem Audio-Callback des Cores aufgerufen.
    public void OnCoreAudio(ReadOnlySpan<short> interleavedSamples)
        => _stream?.Write(interleavedSamples);

    public void Shutdown() => _stream?.Stop();
    public void Render(ILcdCanvas canvas, LcdRenderContext context) { }
}
```

`Write` kopiert nur in einen begrenzten Ringpuffer und wartet nie auf das Audiogerät. Fehlende
Samples werden als Stille gespielt, damit die Audio-Uhr weiterläuft; bei Überlauf verwirft der
Ring die **ältesten** Samples (`DroppedSamples`). `WriteBytes` nimmt rohe Little-Endian-16-Bit-Daten
für native C-Puffer an. Jeder Stream wird beim Entladen des Plugins und beim Beenden der App
gestoppt. `Play`/`ILcdAudioHost` bleibt davon unberührt: dort dekodiert der Host eine Datei, hier
liefert der Aufrufer die Samples. `LcdPluginApi.Current` bleibt `1.4.0.0`; `ILcdPlugin` und
`ILcdCanvas` sind unverändert.

### Laden

Der Loader scannt nicht mehr alle DLLs im Stamm, sondern einen Ordner pro C#-Plugin unter
`%APPDATA%\G19Control\plugins` (der Editor hat einen Knopf für den Stammordner):

```text
plugins\
  G19Emu\
    plugin.json            # Pflicht: Einstiegspunkt, optional typ/title
    G19EmuPlugin.dll       # verwaltete Einstiegs-Assembly
    libmgba.dll            # native Abhängigkeit, kein Plugin-Kandidat
    mgba_shim.dll          # native Abhängigkeit, kein Plugin-Kandidat
    libmgba.LICENSE
  Sample\
    plugin.json
    G19Control.SamplePlugin.dll
  hello.py                 # Python-Skripte bleiben im Stamm
  hello.py.json            # optional
```

`plugin.json` ist der Ladevertrag, keine neue SDK-API:

```json
{
  "assembly": "G19Control.SamplePlugin.dll",
  "type": "G19Control.SamplePlugin.SamplePlugin",
  "title": "Beispiel"
}
```

- `assembly` ist Pflicht und muss eine Datei im selben Pluginordner sein. `type` und `title` sind
  optional. Ohne `type` werden alle öffentlichen, nicht abstrakten Klassen mit parameterlosem
  Konstruktor geladen, die `ILcdPlugin` implementieren; ohne `title` gilt `ILcdPlugin.Title`.
- Kandidaten sind ausschließlich Dateien mit CLR-Kopf (geprüft über `PEReader`). Native DLLs wie
  `libmgba.dll` und `mgba_shim.dll` werden nie als Plugins geladen; sie bleiben Abhängigkeiten von
  `G19EmuPlugin.dll`.
- **Pro Pluginordner** entsteht ein collectible `AssemblyLoadContext` mit
  `AssemblyDependencyResolver` und `LoadUnmanagedDll`. Managed- und Native-Dependencies kommen aus
  genau diesem Ordner. `G19Control.*`-Assemblies werden bewusst mit dem Default-Kontext geteilt,
  damit `ILcdPlugin` dieselbe Typidentität wie der Host hat; eine mitkopierte SDK-Assembly wird
  nicht geladen. Nach dem Entfernen der Plugin-Seiten beziehungsweise beim Beenden wird `Unload()`
  angefordert; native Handles oder Threads können das tatsächliche Entladen verzögern.
- Python-Seiten findet `Core/Plugins/Python`: Jede `*.py`-Datei im Stamm wird mit optionalem
  `*.py.json` zur Plugin-Seite; Titel, Interpreter, Argumente und Takt kommen aus dem Manifest
  (siehe unten). Der Interpreter startet erst beim ersten Frame.
- Eine Plugin-DLL muss für `net10.0-windows` gebaut sein (oder kompatibel), sonst meldet die App
  einen Ladefehler in der Statuszeile. Fehlerhafte DLLs werden beim Laden übersprungen und beenden
  die App nicht.
- `plugin.json` und der eigene ALC ändern **nicht** die Plugin-API: `LcdPluginApi.Current` bleibt
  `1.4.0.0`, `ILcdPlugin` und `ILcdCanvas` sind unverändert.
- `Render` läuft weiterhin auf dem UI-Thread. Ohne `ILcdAnimatedPlugin` wird die Seite vom 1-Hz-
  Tick und von Ereignissen aktualisiert; mit dem Interface läuft der Animation-Timer während der
  Sichtbarkeit mit 5–20 Hz (50–200 ms). Wird die Plugin-Seite zugleich als `Plugin (Plugin-Seite)`-
  Layerquelle verwendet, aktualisiert der Layer-Manager sie mit 2–30 Hz (33–500 ms, Default 100 ms).
  `ILcdFrameSource` ersetzt den WPF-Zeichenschritt durch einen direkten BGRA32-Puffer.
- Ein Plugin, das `ILcdSuppressBackgroundRemoval` implementiert und `SuppressBackgroundRemoval =
  true` liefert, schaltet die automatische Hintergrund-Entfernung globaler Layer für **seine eigene
  Seite** ab. Der Host liest den Wert bei jedem Compositing-Durchlauf; dafür sind kein Debug-Build,
  keine layer-Konfiguration und keine Prüfliste pro Plugin nötig. Ohne das Interface oder bei
  `false` bleibt das bisherige Verhalten.
- `Initialize`/`Shutdown` aus `ILcdPluginLifecycle` werden beim Laden beziehungsweise beim
  Entladen/Beenden aufgerufen. Eingabeempfänger werden dabei automatisch abgemeldet; der Host
  speichert keine Plugin-Instanz über den Lebenszyklus hinaus. Der optionale `ILcdAudioHost`
  stoppt alle Playbacks dieses Plugins; Python-Audio und Python-Video-Overlays enden beim Entladen
  der Seite ebenfalls.
- Langsame Arbeit (Dateien, Netzwerk) gehört weiterhin in einen eigenen Thread mit gecachtem
  Ergebnis. Für Eingaben ist das nicht nötig: `OnInput` läuft bereits auf einem Host-Worker und
  blockiert weder Geräte-Leser noch Oberfläche. Bei dauerhaft blockierenden Empfängern deaktiviert
  der Host die Zustellung für dieses Plugin (siehe oben); ein harter Absturz bleibt ein Absturz der
  App, da keine Prozessisolierung eingesetzt wird.
- Eine Exception in `Render` oder `TryRenderFrame` wird abgefangen: die Seite zeigt „Plugin-Fehler“
  mit Meldung und Dateinamen, die App läuft weiter. Eingabe-Ausnahmen werden gemeldet und führen
  nach drei Fehlern zur Deaktivierung des Empfängers.

### Python-Plugins (seit API `1.3.0.0`, Host-Audio/Video additiv)

Neben C#-DLLs erkennt der Loader jetzt auch `*.py`-Dateien im Plugin-Ordner. Pro Seite braucht es
**kein** C# mehr: Der Host startet einen Python-Prozess, übergibt ihm das automatisch erzeugte
Hilfsmodul `g19_lcd.py` über `PYTHONPATH` und nimmt BGRA32-Frames über eine binäre Pipe entgegen.
Das Hilfsmodul liegt unter `%APPDATA%\G19Control\python\g19_lcd.py` und wird bei Bedarf neu
geschrieben; es gehört **nicht** in den Plugin-Ordner.

Dateien:

```text
%APPDATA%\G19Control\plugins\
  hello.py            # Pflicht: das Skript
  hello.py.json       # optional: Titel, Interpreter, Argumente, Takt, Background-Opt-out
```

Manifest (`hello.py.json`):

```json
{
  "title": "Python Demo",
  "python": "C:\\Python312\\python.exe",
  "args": [],
  "intervalMs": 100,
  "suppressBackground": true
}
```

`python` ist optional; ohne Angabe gilt `G19_PYTHON`, dann `python.exe` aus `PATH`, dann `py -3`.
`intervalMs` wird auf 50–200 ms begrenzt (Default 100 ms). `suppressBackground` entspricht dem
C#-Interface `ILcdSuppressBackgroundRemoval` und wirkt im Release ohne Debug-Build.

Minimales Skript:

```python
import time
from g19_lcd import LcdPlugin, status

class MeineSeite(LcdPlugin):
    def tick(self):
        # self.frame ist ein wiederverwendbarer 320x240-BGRA-Puffer.
        self.frame[:] = bytes((0, 160, 255, 255)) * (320 * 240)
        self.publish()

status("Läuft")
seite = MeineSeite()
while True:
    seite.tick()
    time.sleep(0.05)
```

`publish_bgra(frame)` akzeptiert jedes 307200 Byte lange `bytes`/`bytearray`-Objekt;
`blank((r, g, b))` erzeugt einen gefüllten Puffer. `status(...)` und `error(...)` erscheinen auf der
Seite, solange kein Frame geliefert wurde. Der Prozess läuft außerhalb von `g19control.exe`; ein
Python-Absturz beendet also nicht den Host. Beim Entladen der Seite stoppt der Host alle Audio- und Video-Playbacks
dieses Python-Prozesses automatisch.

#### Vollständige Python-API (`g19_lcd.py`)

Das Hilfsmodul bildet den gesamten SDK-Umfang auf reine Python-Funktionen ab. Die C#-API bleibt bei
`1.4.0.0`; erweitert wurde nur das additive Python-Protokoll (`Input`, `Host`, Version 2). Python
kennt jetzt dieselben `ILcdCanvas`-Zeichenmethoden wie ein C#-Plugin –als snake_case-Funktionen
und unter den exakten C#-Namen als Alias. Die Aufrufe laufen über das Protokoll zum Render-Thread;
`Video` bleibt als zustandbehafteter, hostseitig dekodierter Clip erhalten.

| Bereich | Python-Funktion | Entspricht |
|---|---|---|
| Frame / Seite | `publish_bgra(frame)`, `blank(rgb)`, `LcdPlugin` | `ILcdFrameSource`, `ILcdPlugin` |
| Zeichen-Surface | `clear`, `fill_rect`, `stroke_rect`, `line`, `text`, `text_right`, `bar`, `gradient_bar`, `gradient_rect`, `image`; Aliase `Clear`, `FillRect`, `StrokeRect`, `Line`, `Text`, `TextRight`, `Bar`, `GradientBar`, `GradientRect`, `Image`; `WIDTH`/`HEIGHT` bzw. `Width`/`Height` | `ILcdCanvas` inklusive `Width`/`Height` |
| Eingabe | `on_input(cb)`, `current_input()`, `is_down(key)`, `pressed_keys()`, `input_events()` | `ILcdInputReceiver`, `LcdInputSnapshot` |
| Host-Ereignisse | `on_host_event(cb)`, `publish_event(name, payload)` | `ILcdHostEventReceiver`, `ILcdEventHost` |
| Speicher | `storage_keys()`, `storage_read(key, default)`, `storage_write(key, value)`, `storage_delete(key)`, `storage_update(key, fn)` | `IPluginStorage` |
| Globaler Layer | `set_layer_visible(bool)`, Manifestfeld `layer` | `ILcdGlobalLayer` |
| Lebenszyklus | `on_initialize(cb)`, `on_shutdown(cb)`, `host_info()`, `plugin_id()`, `api_version()`, `listen()`/`wait_shutdown()` | `ILcdPluginLifecycle`, `ILcdPluginHost` |
| Render-Kontext | `context()` (Alias `render_context()`), `invalidate_render()` | `LcdRenderContext`, `ILcdPluginHost.InvalidateRender()` |
| Ton (Datei) | `play_audio(path, volume, loop) -> id`, `pause_audio(id)`, `resume_audio(id)`, `set_audio_volume(id, volume)`, `stop_audio(id=None)`, `audio_playing(id)` | `ILcdAudioHost`, `ILcdAudioPlayback.IsPlaying` |
| Ton (Echtzeit-PCM) | `open_audio_stream(sample_rate=48000, channels=2, latency_ms=80) -> id`, `write_audio_stream(id, samples)`, `close_audio_stream(id)`, `pcm_info(id)` | `ILcdPcmAudioHost`, `ILcdPcmAudioStream` |
| Video | `video(path, x, y, width, height, loop=True) -> id`, `play_video`, `Video` (Aliase), `stop_video(video_id=None)` | `ILcdCanvas.Video` (Host-Dekoder, Overlay über das BGRA-Frame) |

Wichtige Details:

- **Canvas-Parität:** `clear(color)`, `fill_rect(x, y, width, height, color)`,
  `stroke_rect(..., thickness, color)`, `line(x1, y1, x2, y2, thickness, color)`,
  `text(value, x, y, size, color, bold)`, `text_right(value, right, y, ...)`,
  `bar(..., percent, color)`, `gradient_bar(..., percent, from_color, to_color)`,
  `gradient_rect(..., from_color, to_color)` und `image(path, x, y, width, height)` entsprechen
  einschließlich ihrer Parameter den C#-Methoden. Die PascalCase-Aliase `Clear`, `FillRect`,
  `StrokeRect`, `Line`, `Text`, `TextRight`, `Bar`, `GradientBar`, `GradientRect` und `Image`
  tragen die exakten SDK-Namen; `Video` ist ein Alias von `video()`. Relative Bildpfade werden
  neben dem Skript aufgelöst.
- **Wie Canvas-Aufrufe ankommen:** Das Hilfsmodul zeichnet nicht selbst, sondern stellt additive
  `canvas`-Nachrichten in eine Warteschlange (höchstens 2048 Einträge). Der Host führt sie auf dem
  Render-Thread über `WpfLcdCanvas` aus –demselben Zeichengerät wie bei C#-Plugins. Text, Farben,
  Verläufe, Balken und Bilder sind damit pixelgleich zur C#-Seite. `publish_bgra(frame)` bleibt
  zusätzlich für Skripte verfügbar, die ihre Pixel selbst erzeugen; die Canvas-Aufrufe werden über
  das veröffentlichte Frame gelegt. Bei einem verborgenen Plugin werden die ältesten Einträge
  verworfen, damit ein fehlerhaftes Skript die Queue nicht unbegrenzt füllt.
- **Render-Kontext und Introspektion:** `context()` liefert einen Schnappschuss von
  `LcdRenderContext` mit `now`, `profileText`, `profileName`, `lcdConnected`, `lastKey`,
  `cpuPercent`, `ramPercent`, `totalMemory`, `availableMemory`, `uptimeMs`, `pageIndex`,
  `pageCount`, `input` und `onboardTest`. `invalidate_render()` bittet wie
  `ILcdPluginHost.InvalidateRender()` um einen zusätzlichen Redraw, `audio_playing(id)` spiegelt
  `IsPlaying` eines Audio-Playbacks und `pcm_info(id)` Format, Zustand, verworfene Samples und
  letzten Fehler eines PCM-Streams.
- **Multitasten:** Ein Input-Batch enthält `events` (Press/Release/LongPress inklusive `mask` und
  `heldMs`), `pressedKeys` (alle gleichzeitig gehaltenen Tasten) und `held` (Dauer pro Taste).
  `is_down(LCD_UP) and is_down(LCD_LEFT)` funktioniert wie im C#-Plugin. Gemessen wurden bis zu vier
  gleichzeitige Tasten (`E880` = Hoch+Runter+Links+OK), siehe `docs/TESTING.md` Abschnitt 28.
- **Tastennamen:** `G1`–`G12`, `M1`–`M3`, `LCD_UP`, `LCD_DOWN`, `LCD_LEFT`, `LCD_RIGHT`, `LCD_OK`,
  `LCD_MENU`, `LCD_BACK`, `LCD_SETTINGS` – identisch mit dem SDK-Enum.
- **Ereignis-Loop:** Callbacks zuerst registrieren, dann `listen()` (oder `wait_shutdown(0.05)` in
  der Frame-Schleife) aufrufen. Erst der Aufruf startet den Leser, damit keine frühe Nachricht
  verloren geht. Callbacks laufen auf einem Helper-Thread und sollen kurz sein.
- **Speicher:** `storage_read`/`write`/`delete`/`keys` laufen über eine Antwort mit Request-ID und
  benutzen exakt denselben hostverwalteten Speicher wie C#-Plugins. `storage_update(key, fn)` liest,
  ruft `fn` in Python auf und schreibt zurück; über die Prozessgrenze ist das **nicht atomar** – für
  atomare Updates ein C#-Plugin mit `TryUpdate` nutzen.
- **Layer:** Ein `layer`-Objekt im Manifest meldet einen kartenunabhängigen Layer an:

  ```json
  "layer": { "name": "Python Overlay", "zOrder": 10, "visible": false }
  ```

  Der Layer wird **nicht** automatisch aktiviert; der User muss ihn im Layer-Dialog freigeben.
  `set_layer_visible(True)` meldet nur die Bereitschaft des Plugin-Anbieters. Der Layer zeichnet das
  letzte BGRA-Frame des Skripts einschließlich der nachgezogenen Canvas-Aufrufe und Video-Overlays.
  Ohne `layer` gibt es keine Layer-Registrierung.
- **Audio (Datei):** `play_audio()` liefert eine ID für `pause_audio`, `resume_audio`,
  `set_audio_volume` und `stop_audio(id)`. Ohne ID stoppt `stop_audio()` alle Playbacks dieses
  Plugins. Relative Pfade werden relativ zum Skript aufgelöst.
- **Audio (Echtzeit-PCM):** `open_audio_stream()` liefert eine Stream-ID,
  `write_audio_stream(id, samples)` schiebt einen Block 16-Bit-PCM-Samples und
  `close_audio_stream(id)` beendet ihn. `samples` sind entweder `bytes`/`bytearray`/
  `memoryview` (Little-Endian) oder eine Iterable von `int`, z. B. `array('h')` aus dem
  Audio-Callback eines Cores. Der Host stoppt alle Streams automatisch beim Entladen der Seite.
  Der Frame-Typ `A` ist additiv zum Protokoll; `J`-Requests `audio_open`/`audio_close` liefern
  Antworten mit Request-ID. Weder das Hilfsmodul noch der Protokolltest öffnen ein Audiogerät.
- **Video:** `video(...)` liefert eine Clip-ID; `play_video` und `Video` sind Aliase dafür.
  `stop_video(id)` stoppt genau diesen Clip, `stop_video()` alle Clips des Plugins. Die Datei wird
  vom Host dekodiert und über das letzte BGRA-Frame gezeichnet – wie `ILcdCanvas.Video` für
  C#-Plugins. Anders als die Zeichenmethoden ist Video ein dauerhafter Clip mit ID, kein einmaliger
  Aufruf pro Frame. Relative Pfade werden relativ zum Skript aufgelöst. Ton wird bei Python-Video
  **nicht** automatisch abgespielt; dafür `play_audio(path, ...)` verwenden.
  Jeder Clip hält einen eigenen Decoder-Handle. `stop_video`, ein Wechsel von Datei oder `loop`
  und das Entladen der Seite geben ihn genau einmal frei; nur eine Geometrieänderung behält
  denselben Decoder. Python-Clips liegen deshalb nicht im gemeinsamen C#-Cache. Der Nachweis der
  Freigaben ist headless (`g19macro pluginapitest` 111/111, `docs/TESTING.md` 33), nicht am LCD
  oder im Live-Dauerbetrieb gemessen.
- **Grenzen:** Es gibt weiterhin keine `ILcdCanvas`-Methode für einzelne Pixel; dafür bleiben
  `publish_bgra(frame)` für ganze Frames und die Canvas-Aufrufe für Text, Formen und Bilder.
  `storage_update` ist nicht atomar. C#-Plugins laufen unverändert mit vollen Host-Rechten.
- **Ausführungspfad im veröffentlichten Build:** Python-Seiten laufen als gewöhnlicher Kindprozess
  mit normalen Benutzerrechten. Das ist Prozessisolation, keine OS-Sandbox; ein Absturz des Workers
  trifft nicht den Host, der Prozess hat aber weiterhin Zugriff auf Benutzerressourcen.
  `storage_update` bleibt über die Prozessgrenze nicht atomar.
- **Sandbox (in Arbeit, nicht aktiv):** Die AppContainer-Variante ist implementiert, startet den
  Worker im Job-Object und verweigert den Start ohne Richtlinie vollständig; es gibt keinen
  ungeschützten Full-Trust-Fallback in den Host. Auf Windows `10.0.26300` (`26H2`) scheitert der
  AppContainer-Start mit `Win32=575`. Nachweis und Variantenliste in `docs/KNOWN_ISSUES.md` Nr. 47
  und `docs/TESTING.md` Abschnitt 39. Der veröffentlichte Build verwendet nicht diesen Pfad.

Das ausgelieferte Beispiel `Plugins/pr0gramm.py` zeigt BGRA-Frame, Canvas-Overlay, Audio und Video;
die Release-Pakete enthalten `pr0gramm.py.json` als Manifest.

### Zweck, Aussehen und Inhalt

- **Aussehen:** Jede geladene Klasse wird ein Knopf in der Seitenleiste, beschriftet mit ihrem
  `Title`, und verhält sich wie eine eingebaute Seite: sie kann per `page:`-Aktion angesprungen und
  in der automatischen Rotation angezeigt werden. Es gibt kein eigenes Fenster und keinen eigenen
  Prozess – das Plugin zeichnet nur in den 320×240-Rahmen.
- **Zweck:** Alles, was JSON nicht kann: Werte aus fremden Dateien/APIs, eigene Animationen,
  Zustandslogik über mehrere Frames, Zugriff auf ein lokales Gerät. Reine Anzeige (Uhr, Balken,
  Text, Bild, Video) braucht **kein** Plugin.
- **Inhalt:** eine `net10.0-windows`-Klassenbibliothek mit genau einer öffentlichen Klasse pro
  Seite. Nötig ist nur `G19Control.LcdSdk.dll` als Referenz (`Private=false`, nicht mitkopieren).
  Weitere Abhängigkeiten dürfen neben der DLL im `plugins`-Ordner liegen; sie werden aber nicht
  automatisch aufgelöst, wenn sie nicht ladbar sind – am einfachsten alles Nötige zur DLL
  dazukopieren.
- **Dokumentation:** Diese Seite ist die vollständige API-Beschreibung. Alle Erweiterungen sind
  öffentliche, optionale Interfaces der SDK-Assembly; Plugins müssen keine internen Host-Typen,
  PCIe-/HID-Handles oder die konkrete `WpfLcdCanvas`-Implementierung kennen.

### Warum kein Browser / keine externen Datenquellen?

Die App bleibt bewusst klein und ohne Netzwerkabhängigkeiten:

- Kein WebView2, kein Chromium, kein Node: das würde hunderte MB und einen zweiten Updater
  mitbringen und den Speicherbedarf im Hintergrund vervielfachen.
- Keine eingebaute HTTP-Abfrage: ein Widget, das im Sekundentakt eine API fragt, wäre im
  Hintergrundbetrieb unangenehm und schwer vorhersagbar. Wer so etwas braucht, kapselt es in ein
  Plugin und cached dort selbst (z. B. alle 60 s abfragen, Ergebnis im Feld halten).
- Keine Telemetrie, keine Cloud, kein Konto. Alles, was angezeigt wird, stammt aus dem lokalen
  System oder aus Dateien, die der Nutzer selbst angibt.

Damit ist das Verhalten offline identisch, die Startzeit kurz und der Datenverkehr null – passend
zu einer reinen lokalen Hardware-Steuerung.

### Beispielprojekt

`G19Control\samples\G19Control.SamplePlugin` (Seite „Beispiel“) ist die Vorlage:

```xml
<ProjectReference Include="..\..\src\G19Control.LcdSdk\G19Control.LcdSdk.csproj">
  <Private>false</Private>
</ProjectReference>
```

Bauen und installieren:

```powershell
cd G19Control
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release samples\G19Control.SamplePlugin
Copy-Item .\samples\G19Control.SamplePlugin\bin\Release\net10.0-windows\G19Control.SamplePlugin.dll `
          "$env:APPDATA\G19Control\plugins" -Force
```

Danach in der App **Seiten neu laden** (Editor schließen oder Layout speichern) bzw. die App neu
starten. Die Seite erscheint als Knopf neben den Layouts.

---

## Ohne Gerät prüfen

Beide Wege lassen sich headless testen, ohne dass der LCD angeschlossen ist:

```powershell
g19control.exe --render "$env:APPDATA\G19Control\lcd\Standard.json" out.png
# Layout "Standard": 6 Widget(s), Mittelwert 27,6, helle Punkte 2924/19200, Farben 126

g19control.exe --render "samples\lcd-demo.json" out.png
# Layout "Demo · Ebenen": 8 Widget(s), Mittelwert ≈ 26, ≈ 250 Farben

g19control.exe --plugins out
# listet alle Plugins, rendert jede Seite einmal nach out\<Titel>.png
# Exitcode: ohne Ausgabeordner 0, wenn Plugins geladen wurden, sonst 1;
# mit Ausgabeordner 0, wenn beim Rendern keine Fehler gezählt wurden (Ladefehler zählen nicht)

g19macro shimtest
# 111 Prüfungen, 0 Fehler, "Shimtest bestanden.", Exitcode 0
# prüft die LGS-Kompatibilitätsschicht ohne Gerät – nicht mit g19macro selftest verwechseln

g19macro pluginapitest
# 130 Prüfungen, 0 Fehler, "Plugin-API-Test bestanden.", Exitcode 0
# prüft Press/Release, D-Pad, Longpress, Zustellung, Persistenz und direkten Renderpfad
```

`--render` gibt einen Fehlercode zurück, wenn das Layout nicht lesbar ist oder nur eine Farbe
enthält – damit taugt es als schneller Regressionscheck nach dem Bearbeiten einer JSON-Datei.
Der `shimtest` deckt keine Plugin-DLL ab, sondern nur die Kompatibilitätsschicht und ihre
Capability-/Exporttabellen (`docs/TESTING.md` 2.4b/8). Im Verifizierungslauf 2026-11-21 lief er
mit 111/111 und Exit 0; `g19macro selftest` ist headless mit 182/182 und ebenfalls kein
Shimtest (`docs/TESTING.md` 2.4/9).

---

## 1.0-Installer: mitgelieferte Beispielplugins

Seit 1.0 liefert der Installer drei feste Plugins aus (`installer/payload/Plugins`). Sie werden
ausschließlich über den regulären Loader unter `%APPDATA%\G19Control\plugins` bereitgestellt;
`%ProgramFiles%\G19Control\Plugins` ist nur die schreibgeschützte Masterkopie. Es gibt keine
Installer-Sonderlogik zum Laden und keinen zweiten Loader. Bestehende `*.json`-Dateien werden
nicht überschrieben.

| Plugin | Dateien | Abhängigkeiten / Netzwerk |
|---|---|---|
| `pr0gramm.py` | `pr0gramm.py`, `pr0gramm.py.json` | CPython 3.14, Hostmodul `g19_lcd`, **Pillow** (`PIL`); optional Playwright/Chromium für den Browser-Login. Nutzt `urllib` und greift aktiv auf `https://pr0gramm.com` sowie die Medien-CDN zu. Sitzungs-Cookie und Medien-Cache bleiben im Benutzerprofil und werden nicht ausgeliefert. |
| `G19EmuPlugin.dll` | `plugin.json`, `libmgba.dll`, `mgba_shim.dll`, `libmgba.LICENSE` | C#-Plugin in-process; die beiden nativen DLLs müssen im selben Ordner liegen und werden vom Loader aus dem Pluginordner aufgelöst. Entwicklungsbeispiel, kein Produktivspiel. |
| `G19Control.SamplePlugin.dll` | `plugin.json` | Nur `G19Control.LcdSdk` (vom Host geteilt, nicht mitkopiert); minimales Entwicklungsbeispiel (`samples/G19Control.SamplePlugin`). |

Der **G19Control-Core selbst hat keinen Netzwerkzugriff**. Netzwerkaktivität entsteht nur durch
`pr0gramm.py` und die lokale LGS-Shim-IPC. C#-Plugins laufen ohne Sandbox im Hostprozess; es gilt
der Sicherheitshinweis am Anfang dieser Datei. Details zum Paket: `docs/INSTALLER.md` und
`installer/payload/README.md`.
