# Testen

Stand: 2026-11-27 (Nachtrag zur .NET-10-Migration, Hardwarefreigabe und optionalen
LGS-Applet-Bridge). Dieses Dokument trennt strikt zwischen **automatisierten Prüfungen**, die auf
dieser Maschine tatsächlich gelaufen sind, und **manuellen Hardware-Tests**. Für letztere liegt
seit 2026-11-26 eine ausdrückliche Freigabe vor; die tatsächlich ausgeführten Prüfungen stehen in
**Abschnitt 0a**, nicht ausgeführte Punkte bleiben dort offen markiert. Es werden keine Ergebnisse
erfunden. Jeder Eintrag nennt Datum und Ausgabe.

**Geltungsbereich der 1.0-Quellveröffentlichung:** Dieses Dokument ist ein historisches
Prüfprotokoll. Verweise auf nicht mehr enthaltene Entwicklungsdokumente, Diagnose-CLIs
(`g19macro`, `g19hid`, `g19lcd`), `docs/research/**`, `Vorschläge/**` oder `tools/re/**`
bezeichnen Material, das nicht Teil der veröffentlichten 1.0-Quellen ist. Die datierten
Ergebnisse bleiben als Nachweis gültig; die dort genannten Befehle sind aus diesem Baum nicht
ausführbar.

**Aktueller Stand (2026-11-27):** Die datierten Abschnitte 1–60 sind historische Schrittnachweise
mit den damaligen Prüfzahlen. Der aktuelle Stand steht in **Abschnitt 61** (Treiberanzeige und
vollständig kopierbare Pfade) und **Abschnitt 62** (optionale LGS-Applet-Bridge): Release 0
Warnungen/0 Fehler, `g19install scenarios` mit 11 Szenarien, `pluginapitest` 130/130,
`shimtest` 111/111, UI- und Plugin-Gate-Nachweis sowie Bridge mit Backup, Verifikation und
Rollback. **Abschnitt 33** hielt `pluginapitest` 130/130 bei API `1.4.0.0` (Python-Brücke mit
denselben `ILcdCanvas`-Methoden, Input-Multitasten, PCM-Stream, Video-Overlay samt
Decoder-Lebensdauer, begrenzter Medien-Cache und Persistenz der letzten Karten-/Plugin-Seite),
Python-Helfer-Protokoll inklusive Canvas, PCM und Video geprüft und LCD-Multitasten am Gerät
gemessen. Die übrigen Prüfzahlen aus Abschnitt 26–28 bleiben unverändert nachweisbar.
Background-Erkennung einschließlich `Automatic` und adaptiver Stabilisierung ist vollständig
umgesetzt. Ergänzend dokumentiert **Abschnitt 0a** die am 2026-11-26 mit Freigabe tatsächlich
ausgeführten Hardwareprüfungen des neuen .NET-10-Release-Builds.

**Aufbau dieses Dokuments:** Abschnitt 0/0a ist der aktuelle Release-Teststatus; 0a enthält die am
2026-11-26 tatsächlich ausgeführte Hardware-Abnahme. Abschnitt 2 und die Abschnitte 61–63 enthalten
automatisierte Prüfungen und Paketnachweise. Abschnitt 1 sowie die Abschnitte 3–60 sind historische
Entwicklungsschritte (Anhang): dortige Diagnosebefehle, Prozess-IDs und temporäre Pfade sind
Zeitdokumente und keine aktuellen Anweisungen.

## 0. Nachweis der .NET-10-Migration (2026-11-26)

Toolchain: SDK **10.0.404** (via `global.json`), Host 10.0.15, `Microsoft.WindowsDesktop.App`
10.0.15, RID `win-x64`. Build und alle Pfade laufen jetzt unter `net10.0-windows`.

| Prüfung | Ergebnis unter .NET 10 |
|---|---|
| `dotnet clean G19Control.sln -c Release` | erfolgreich, 0 Warnungen / 0 Fehler |
| `dotnet build G19Control.sln -c Release --nologo` | erfolgreich, 0 Warnungen / 0 Fehler |
| `g19macro selftest` | bestanden (196/196), Exit 0 |
| `g19macro securitytest` | 7/7, Exit 0 |
| `g19macro shimtest` | 111/111, Exit 0 |
| `g19macro ipctest` | 46/46, Exit 0 |
| `g19macro jobtest` | 13/13, Exit 0 |
| `g19macro pluginapitest` | bestanden, Exit 0 |
| `g19macro stateenginetest` | 39/39, Exit 0 |
| `g19macro layereventtest` | **3 Fehler** (Exit 1) – identisch mit der .NET-8-Baseline, keine Migrationregression |
| `g19macro containertest` | 148/148, `Containertest: OK`, Exit 0 |
| `g19macro workertest` | bestanden, Exit 0 (fail-closed mit `Win32=575` erwartet) |
| `g19macro proxytest` | bestanden, Exit 0 |
| `g19macro recordtest` | bestanden, Exit 0 |
| `g19macro sandboxtest` | **2 Fehler** (Exit 1) – `Win32=575`, AppContainer lokal nicht verfügbar; identisch mit .NET 8, Sandbox im Produktionspfad inaktiv |
| `g19macro appcontainerproof` | Exit 2 = kein Laufzeitnachweis, **kein** Erfolg |
| `g19macro diag` | Exit 0 |
| `g19control --render samples\lcd-demo.json` | Exit 0, 8 Widgets, 19200 Pixel ausgewertet |
| `g19control --plugins <Temp-Ordner>` | Exit 0, 5 Seiten gerendert; 2 bekannte Fehler durch native `libmgba.dll`/`mgba_shim.dll` im Pluginordner |

Zum Vergleich wurden die verbliebenen `net8.0-windows`-Binaries mit denselben Befehlen ausgeführt;
die Ergebnisse sind identisch. Der `selftest` ist seit 2026-11-26 headless; `recordtest`
verwendet weiterhin synthetische Eingaben gegen ein eigenes Testfenster. Daraus wird kein
Hardwarenachweis abgeleitet.

**Hardwarestand direkt nach der Migration:** echte Geräteerkennung, HID/LCD am G19, G-/M-Tasten,
LCD-Tasten, RGB/LED, Onboard-Speicher und die Windows-Applet-Brücken waren zu diesem Zeitpunkt
ungeprüft. Nach erteilter Freigabe wurden die nachfolgend in Abschnitt 0a aufgeführten Prüfungen
tatsächlich ausgeführt; historische Abschnitte bleiben unverändert als Zeitdokumente.
Einzelheiten: `docs/RELEASE_NOTES_1.0.md` (Einträge vom 2026-11-26) und `docs/KNOWN_ISSUES.md`.

## 0a. Hardwareprüfungen unter .NET 10 (2026-11-26, Freigabe erteilt)

Der User hat am 2026-11-26 mit `freigabe erteilt für hardware test` die Hardwareprüfung
freigegeben. Zuvor wurde die laufende net8-App (PID 8508) über `CloseMainWindow()` sauber
beendet; `dotnet clean` und
`dotnet build -c Release` liefen danach erneut mit SDK 10.0.404 (0 Warnungen, 0 Fehler). Alle
Prüfungen in diesem Abschnitt verwenden die neuen Binaries unter `bin\Release\net10.0-windows\`.
Protokolle: `%TEMP%\opencode\net10-hw-tests\`.

| Prüfung | Ergebnis |
|---|---|
| `g19hid list` | Exit 0; C228 und C229 erkannt, 5 HID-Collections, Feature-Reports lesbar |
| `g19hid features --pid C229` | Exit 0; FEAT 01/04/05/06/07/08 gelesen, Startwerte FEAT 05 `00`, FEAT 07 `FF00FF` |
| `g19lcd libusbk list/info` | Exit 0; `VID_046D&PID_C229&MI_00`, Interface 0 claimed, im Info-Lauf kein Transfer |
| `g19lcd libusbk push FF0000` | Exit 0; `sent 154112 bytes in 8 ms` – echtes LCD-Frame über libusbK |
| `g19hid watch --seconds 6` + `setfeature 05 80` | `00 → 80 → 00`, 3 Änderungen im Watch-Log; M1-LED-Maske am Gerät per Set/Get bestätigt |
| `g19hid setfeature 07 00FF00`, danach Restore | `FF00FF → 00FF00 → FF00FF`, `set=True err=0`; RGB-Kanal bestätigt, Originalfarbe wiederhergestellt |
| `g19macro containerread <Temp>` | Exit 0; 65536 Bytes gelesen, 46 belegte Seiten, gültiger Container (Modus AB, Generation 1, UUID `11112222-3333-4444-5555-666677778888`, 3 Profile); dieser Lauf **nur gelesen**, kein Write/Commit; bytegenaue Sicherung (65536 Bytes) |
| Onboard-Write auf User-Wunsch: `g19hid setfeature 06 C8 <256×A5>`, `setfeature 04 030000` | Exit 0; freie Seite 200 mit 256× `A5` beschrieben und committet, genau 256 Bytes im 64-KiB-Abbild geändert, Container blieb gültig |
| Restore: `g19hid setfeature 04 010100`, 23 belegte Seiten aus der Sicherung zurückgeschrieben, `setfeature 04 030000` | Exit 0; erneuter 64-KiB-Read-back bytegenau identisch mit der Sicherung (SHA256 `7CAFC980…`, 0 abweichende Bytes), 46 belegte Seiten, 3 Profile unverändert |
| `g19hid keys --seconds 10` | Exit 0; auf User-Aufforderung am Gerät echte G1–G12- und M1–M3-Ereignisse mit down/up und Masken protokolliert |
| Live-App `g19control.exe --lcd-libusbk` | PID 29284, Fenster `G19 Control`, 9 s `Responding=True`; Status `LCD ok · Beleuchtung ok · G-Tasten ok · LGS-Shim aktiv`, `aktiv 2/3 · Arbeit · #FF00FF · LCD 100 % · Tasten 100 %`; echte `LcdLeft`/`LcdRight` down/up im KeyLog; Reload-Button per UIAutomation ausgelöst: `Plugins neu geladen · 5 Plugin(s)` mit den zwei bekannten nativen DLL-Fehlern; danach weiter `Responding=True`; sauber via `CloseMainWindow()` beendet |
| `tests\native\lgs-shim-bridge\run-native-proof.ps1` | Exit 0; nativer Fremdprozess ohne G19Control-Referenz, alle acht `LogiLcd*`-Exporte, `LogiLcdInit -> 1`, ungültige Masken/Aufrufe korrekt abgelehnt, `LogiLcdUpdate` mit `real=1 transport=LibusbK` auf echtes Display geschrieben, `Fremdprozess-Test bestanden: 0 Fehler` |
| User-Bestätigungen am .NET-10-Build | Nach dem Wechsel von der alten net8-Instanz (PID 14288) auf die net10-Instanz (PID 27404, `net10.0-windows`, `Responding=True`, STDERR leer) bestätigt der User am Gerät: **LGS-Applets funktionieren**, **Audio-/Videowiedergabe auf dem LCD läuft**, **roter Frame sichtbar**. Das **`pr0gram`-Python-Plugin** läuft mit **Bildern, Video und Ton**; damit sind die Python-PCM-/Video-/`ILcdCanvas`-Pfade am Gerät bestätigt (`KNOWN_ISSUES` 43–45 geschlossen). Reconnect/Standby ist nach langer Beobachtung ohne Befund und damit kein Todo mehr. Eigene Latenzmessungen wurden nicht vorgenommen. |
| Treiberpriorisierung libusbK → LGPBTDD | Nach der Umstellung erneuter `dotnet clean`/`dotnet build -c Release`: 0 Warnungen, 0 Fehler; `selftest`, `shimtest`, `pluginapitest` erneut Exit 0. App-Start **ohne** `--lcd-libusbk` (PID 19716, `Responding=True`, STDERR leer): Fenster `G19 Control`, Status `verbunden · libusbK (Standard) · vid=046D pid=C229 ver=0000`, `LCD ok · Beleuchtung ok · G-Tasten ok · LGS-Shim aktiv`, 10 aktive Applet-Registrierungen. Damit ist libusbK der Standardpfad, LGPBTDD nur Fallback. |

Einordnung (keine offenen Punkte aus Abschnitt 0a; AppContainer siehe Abschnitt 0):

- `run-applet-proof.ps1` ist ein **Debug-Skript** mit zeitweiliger HKLM-Umleitung und kein
  Bestandteil des g19control-Produktionspfads. Es wurde nicht ausgeführt; die **Funktion** der
  LGS-Applets ist vom User am laufenden .NET-10-Build bestätigt. Damit besteht hier kein Todo.
- libusbK ist der **Standardtreiber**; LGPBTDD bleibt nur Fallback und ist auf dieser Maschine
  nicht geladen. `g19hid descriptor` (Exit 1, `win32=2`) und `g19lcd info`/`strings` (Exit 1)
  sind daher keine offenen Prüfpunkte.
- Audio/Video am LCD und der sichtbare rote Frame sind vom User am .NET-10-Build bestätigt;
  eigene Latenzmessungen liegen nicht vor. Reconnect/Standby ist nach eigener Beobachtung des
  Users langfristig fehlerfrei und wird nicht mehr als Todo geführt.
- Der erste Onboard-Lauf war read-only. Der anschließende Schreib-/Lösch-/Commit-Zyklus wurde
  ausdrücklich vom User angefordert und endete in einer bytegenauen Wiederherstellung; es sind
  keine Profildaten dauerhaft verändert. Simulierte Eingaben aus Softwaretests werden nicht als
  Hardwarenachweis gezählt.

## 1. Teststufen

| Stufe | Braucht Gerät | Braucht Eingabe | Was sie abdeckt |
|---|---|---|---|
| Build | nein | nein | Kompilierung, Warnungen, Abhängigkeiten |
| Headless-Render | nein | nein | Layouts, Widgets, Plugins, Pixelausgabe |
| Engine-Selbsttest | nein | nein | Tasten, Aktionen, Speicher, Wiedergabe/Ketten, Layouts, Video, OSD |
| Sicherheitstest | nein | nein | Validierung von Prozessstart-Zielen und Layout-Dateinamen (`LaunchTarget`, `LcdLayout.SafeFileName`) |
| Shim-Test | nein | nein | Registry, UI-Policy, SDK-Konstanten, Shim-Ablauf, Fehlerfälle und Exporttabelle (`g19macro shimtest`) |
| Applet-Beendigungs-Test | nein | nein | Job-Object-Bindung, Idempotenz, `Terminate`, Kill-on-close, AIDA64-Ausnahme (`g19macro jobtest`) |
| Plugin-API-Test | nein | nein | Press/Release, D-Pad, zentrale Longpress-Schwelle, Zustellung, Fehlerisolierung, Persistenz, direkter Renderpfad, Python-Input- und Host-Protokoll (`g19macro pluginapitest`) |
| State-Engine-Test | nein | nein | Zentrale Regeln, Capabilities/Scopes, Simulation, Rekursion, Abbruch, Timer, asynchrone Antworten, E2E-Szenarien und Persistenz (`g19macro stateenginetest`) |
| Recorder-Test | nein | ja (synthetisch) | Low-Level-Hooks, Maus/Tastatur-Aufnahme |
| Geräte-Probe | ja | nein | LCD-Transport, HID, Feature-Reports |
| Manuell am Gerät | ja | ja | Bedienung, Spiegelung, Video, Reconnect, LEDs |

Die ersten fünf laufen ohne angeschlossene G19. Sie sind die Pflichtprüfung nach jeder Änderung;
der Shim-Test ist ausdrücklich **nicht** der ältere `selftest`.

## 2. Automatisierte Prüfungen

### 2.1 Build

```powershell
cd G19Control
Get-Process g19control -ErrorAction SilentlyContinue | Stop-Process
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release
```

Erwartung: `Der Buildvorgang wurde erfolgreich ausgeführt.` mit `0 Warnung(en)`, `0 Fehler`.

**Zuletzt geprüft: 2026-11-21** – 0 Warnungen, 0 Fehler, alle zehn Projekte gebaut (inkl.
`G19Control.LgsShim`, LGS-Autostopp, CPU-Glättung, Standby-Entschärfung, der
G/F-Tasten-Korrektur und der erweiterten Plugin-API in `LcdSdk`, `Core`, `App` und `MacroProbe`).

### 2.2 Layout rendern

```powershell
$app = "src\G19Control.App\bin\Release\net10.0-windows\g19control.exe"
& $app --render "$env:APPDATA\G19Control\lcd\Standard.json"
```

Erwartung: Exitcode 0 und eine Zeile wie
`Layout "Standard": 6 Widget(s), Mittelwert …, helle Punkte …/19200, Farben …`.

**Zuletzt geprüft: 2026-11-19** – `--render` erneut mit Exitcode 0. Die Detailwerte vom Lauf am
2026-11-17 mit `samples\lcd-demo.json`: `8 Widget(s)`, Mittelwert ≈ 26, helle Punkte ≈
2760/19200, 215 Farben. Das Demo-Layout deckt Ebenen, Laufschrift, Verlaufsbalken und Blinken ab.
Die genauen Pixelwerte schwanken, weil Uhr- und System-Widgets von der Uhrzeit abhängen;
entscheidend sind Exitcode, Widget-Zahl und „mehr als eine Farbe“.

Mit PNG-Ausgabe:

```powershell
& $app --render "$env:APPDATA\G19Control\lcd\Standard.json" "$env:TEMP\layout.png"
```

Erwartung: Datei entsteht, Exitcode 0. Das PNG ist 320 × 240 und kein einfarbiges Bild.

### 2.3 Plugins laden und rendern

```powershell
& $app --plugins
& $app --plugins "$env:TEMP\g19plugins"
```

Erwartung: Liste der Plugins, `0 Fehler.`, Exitcode 0. Mit Zielordner wird pro Plugin ein PNG
gerendert.

**Zuletzt geprüft: 2026-11-21** – `3 Plugin(s), 0 Fehler.`, Exitcode 0, drei PNGs
(`Beispiel.png`, `Speichertest (Plugin).png`, `GB_GBC_GBA Emulator.png`) gerendert. Die genaue
Dateigröße von `Beispiel.png` schwankt mit der Uhrzeit. Das Beispielprojekt baut weiterhin gegen
die unveränderte `ILcdCanvas`-API
(`Video`, `GradientBar`, `GradientRect`); die additiven Plugin-Dienste benötigt es nicht.

### 2.4 Makro-Engine-Selbsttest

```powershell
$m = "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe"
& $m selftest
```

Erwartung: alle Zeilen `[ok  ]`, am Ende `Selbsttest bestanden.`, Exitcode 0.

Der Selbsttest öffnet kein Fenster und sendet keine synthetischen Tastatur- oder Mausereignisse;
er ist damit unabhängig vom Vordergrundfenster und kann nicht mit einer laufenden Aufnahme oder
einem laufenden Makro der App kollidieren.

**Aktuell (2026-11-26):** 196/196 `[ok]`, `Selbsttest bestanden.`, Exitcode 0, auch aus der nicht
interaktiven Tool-Shell. Echte Geräteprüfungen bleiben bewusst getrennt und erfordern Freigabe.

Abgedeckte Gruppen (aus der Ausgabe):

| Gruppe | Inhalt |
|---|---|
| Tastenkürzel | Lesen/Schreiben, deutsche und englische Namen, Ablehnung von Unsinn |
| Aktionen | Makro, Tasten, Profil, Programmstart, leere und kaputte Texte |
| Speicher | Speichern, Laden, Hotkey, Zweige, getrennte Schritte, Wiedergabeoptionen, G-Tasten-Felder, unvollständige Felder, kaputte Datei, doppelte Ids |
| Wiedergabe, Wiederholung und Ketten | 1×/N×/∞, Toggle stoppen vs. neu starten, G-Tasten-Override, Folgemakro, Kreiswarnung, Ignorierung mit 128-Glieder-Grenze |
| LCD-Layouts, Videosteuerung und Overlay | alte Layouts mit Standardwerten, Roundtrip von `HostAudioEnabled`/`Volume`/`SeekSeconds`/Overlay-Geometrie, Klemmen illegaler Werte, alle LCD-Tasten, Tastenlabels, Overlay ersetzen/verfallen/löschen |
| LCD-Video-Koordinator | Zielwahl in stabiler Reihenfolge, eindeutige Markierung, sofortige Lautstärke + Ereignis, Seek-Modus, Stopp/Seitenwechsel-Reset, Navigation, Overlay-Verfall, Audio-Sync nach Layout-Speichern |
| Tastenwiederholung | Wiederholbare Aktionen, 400 ms Erstverzögerung, 120 ms Intervall, verspätete Ticks ohne Burst, Release/Clear, Navigation nur mit Seek |

### 2.4a Sicherheitstest (2026-11-20)

```powershell
& "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe" securitytest
```

Erwartung: alle Zeilen `[ok  ]`, am Ende `Sicherheitstest bestanden.`, Exitcode 0. Der Test
braucht kein Gerät, keine Mediendatei und sendet keine synthetischen Eingaben. Er ist bewusst vom
`selftest` getrennt, damit eine Sicherheitsregression eigenständig sichtbar wird; der
Selbsttest umfasst inzwischen 196 Prüfungen.

| Prüfung | Erwartung |
|---|---|
| leeres Ziel | abgelehnt |
| relativer Name (`notepad.exe`) | abgelehnt |
| Shell-Kommando (`cmd /c calc.exe`) | abgelehnt |
| Platzhalter/NUL im Pfad | abgelehnt |
| vorhandenes Programm | als kanonischer Pfad akzeptiert |
| Layout-Dateiname aus `..\..\Windows\System32\evil` | ohne Pfadtrenner |
| Layout-Ziel im Basisordner | bleibt unter dem Basisordner |

**Zuletzt geprüft: 2026-11-21** – 7/7 Prüfungen, alle `[ok]`, `Sicherheitstest bestanden.`,
Exitcode 0. Bewertung und Hintergrund: `docs/KNOWN_ISSUES.md` 12.

### 2.4b Shimtest (2026-11-20)

```powershell
& "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe" shimtest
```

Erwartung: 111 Zeilen `[ok]`, 0 Fehler, `Shimtest bestanden.`, Exitcode 0. Der Test ist
gerätefrei, sendet keine Eingaben und schreibt nicht auf den Onboard-Speicher. Er ist bewusst ein
eigener Befehl und **nicht** mit `g19macro selftest` zu verwechseln. Der Shimtest prüft:

| Gruppe | Inhalt |
|---|---|
| Registry und Profile | Capability-Profile, Reifegrade und `DeviceUiPolicy.For(...)` |
| SDK-Grundlagen | `LgsSdk`-Konstanten, `LgsSdkError`, `LcdTextRenderer` und `SdkExportDefinition` |
| Lebensdauer | `LogiLcdInit`/`LogiLcdShutdown`, mehrfacher Initialisierungsaufruf, Applet-Wechsel, Dispose |
| Eingaben und Ausgaben | Button-Masken, LCD-Textausgabe, Leserichtung, `allowDisplayWrites` |
| Beleuchtung | Hintergrund-, Titel- und Textfarben, M-LEDs, Fallback ohne Freigabe |
| Fehler und Transport | Callback/Reconnect über `FakeLgsCompatBackend`, Unsupported-Fehler, Exporttabelle mit genau acht Einträgen |
| Vorschau-Frame | komponiertes BGRA32-Bild aus `G19CompatBackend`, private Kopie im `FakeLgsCompatBackend`, Sichtbarkeit trotz Sendefehler, `ShowLgsApplet` nur bei nutzbarem Farbdisplay |
| LGS-Auto-Stop | `LgsGuard.IsKeepAliveProcess` schont Shim-PIDs; fremde PIDs und `null` bleiben ungeschützt |

**Zuletzt geprüft: 2026-11-21 (Stand 521576a)** – 111 `[ok]`, 0 Fehler, `Shimtest bestanden.`, Exitcode 0.
`ConnectionLost` wird dabei über `FakeLgsCompatBackend.ReportConnectionLost()` geprüft; ein
Hardwarepfad dafür existiert nicht (`docs/KNOWN_ISSUES.md` 2.23).

### 2.4c Applet-Beendigungs-Test (2026-11-20)

```powershell
& "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe" jobtest
```

Erwartung: 13 Zeilen `[ok]`, 0 Fehler, `Jobtest bestanden.`, Exitcode 0. Der Test ist gerätefrei,
braucht keine Registry und keine Privilegien. Er startet einen kurzlebigen `cmd.exe`-Kindprozess,
bindet ihn an ein `AppletProcessJob` und prüft:

| Prüfung | Erwartung |
|---|---|
| AIDA64-Erkennung | Prozessname, `appFriendlyName`, `.exe`-Suffix und Großschreibung werden erkannt; `LCDClock` nicht |
| Bindung | `Track` liefert keinen Fehler, ein zweiter Aufruf ist idempotent, das Kind läuft weiter |
| `Terminate` | `TerminateJobObject` beendet das Kind; `WaitForExit(5000)` ist erfolgreich |
| Kill-on-close | Nach `Dispose()` des Jobs beendet der Kernel das Kind ohne explizites `Terminate` |

**Zuletzt geprüft: 2026-11-21** – 13/13 `[ok]`, `Jobtest bestanden.`, Exitcode 0. Der erste Lauf
zeigte einen Fehler bei `AIDA64.EXE`; `IsSelfContainedName` wurde daraufhin um das Entfernen des
`.exe`-Suffix ergänzt (`docs/KNOWN_ISSUES.md` 2.25).

### 2.4d Plugin-API-Test (2026-11-20, zuletzt geprüft 2026-11-25)

```powershell
& "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe" pluginapitest
```

Erwartung (Stand 2026-11-25): 111 Zeilen `[ok]`, 0 Fehler, `Plugin-API-Test bestanden.`, Exitcode 0.
Der Test ist gerätefrei und braucht keinen Plugin-Ordner, keine Registry und keine UI. Er prüft:

| Bereich | Prüfungen |
|---|---|
| Öffentlicher Vertrag | `ILcdPlugin`/`ILcdCanvas` unverändert, API-Version 1.4, Background-Opt-out und Host-Audio additiv, eindeutige Tastenwerte |
| Press/Release | alle 23 Tasten, UTC-Normalisierung, Dauer, Maske, Duplikate, 30 Paare ohne Verlust |
| D-Pad | zwei Richtungen gleichzeitig, Held-State, Teil- und Gesamt-Release |
| Longpress | Schwelle 300 ms im Test, genau ein Ereignis, kein Repeat, Release behält Gesamtdauer |
| Zustellung | aktiver Empfänger, Kontext, Abmeldung, Seitenwechsel mit Deaktivierung |
| Fehlerisolierung | Ausnahme-Fencing nach 3 Fehlern, `Publish` blockiert nicht, Überlauf deaktiviert Empfänger |
| Persistenz | stabile IDs, Lesen/Schreiben/Update/Löschen, Isolation, Pfadtrenner abgelehnt, Quarantäne bei kaputtem JSON, `LastPageKey` Roundtrip und alte `profiles.json` ohne Feld |
| Rendering | 250 direkte BGRA32-Frames, Pufferprüfung, vier parallele Frame-Aktualisierungen |
| Python-Protokoll | Input-Snapshot mit zwei gleichzeitig gedrückten Tasten, Host-Nachrichten (Initialize/Event/Shutdown/Response), Speicheranfrage, Manifest-Layer |
| PCM-Stream | `PcmAudioFormat`, SDK-Vertrag, Ringpuffer FIFO/Überlauf/Wrap, Latenzklampfe ohne Gerätezugriff, Python-`audio_open`/`audio_close` und `Audio`-Frame-Typ |
| Python-Video | additive `video`/`video_stop`-Nachrichten mit ID, Rechteck und Loop-Flag; Stop einzelner Clip oder aller Clips; keine Änderung an `ILcdCanvas` |
| Python-Video-Lebensdauer | `PythonVideoLifetime<THandle>` mit Zähler-Handle: Öffnen, Geometrie ohne Neustart, Quellwechsel mit Freigabe, `video_stop` je ID/aller, unbekannte ID, `Clear` beim Entladen; `SameSource` für Datei und Loop-Flag |
| Gemeinsamer Medien-Cache | `BoundedResourceCache<TValue>` mit Zählerwert: Kapazität, LRU-Verdrängung, Treffer ohne Neustart, ungültiger Eintrag mit einmaliger Freigabe, `Clear` und Ablehnung einer Kapazität 0 |
| Python-Canvas-Parität | `canvas`-Nachrichten für alle `ILcdCanvas`-Zeichenmethoden, `context`-Anfrage als `LcdRenderContext`-Snapshot, camelCase-Serialisierung, `invalidate_render`, Audio-/PCM-Introspektion |

**Zuletzt geprüft: 2026-11-25** – 111/111 `[ok]`, `Plugin-API-Test bestanden.`, Exitcode 0. Der Test
verwendet keine simulierten Geräte-Eingaben; die Python-Prüfungen serialisieren nur Protokollframes,
lesen ein temporäres Manifest und zählen Freigaben von Referenztypen ohne WPF/LCD. Die historischen
104/104, 93/93, 88/88, 85/85, 71/71, 58/58 und 56/56 stehen weiterhin für die damaligen Läufe.

### 2.4e Layer-/Ereignis-Test (2026-11-21)

```powershell
& "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe" layereventtest
```

Erwartung: 65 Zeilen `PASS`, 0 `FAIL`, `Layer-/Ereignis-Test bestanden.`, Exitcode 0. Der Test
ist gerätefrei und braucht weder Plugin-Ordner noch UI. Er prüft:

| Bereich | Prüfungen |
|---|---|
| Event-Bus | drei Empfänger, Ausnahme-Isolation, Zustellung, Abmeldung |
| Regeln und JSON | fehlende Datei, zwei gelesene Regeln, globale und kartenbezogene Zuordnung |
| Globale Layer | `show`/`toggle`/`update`, Text, Z-Reihenfolge, `HideAll` |
| Plugin-Layer | Registry leer/registriert/filtert/sortiert, `AvailableSources`, `TryResolve`, Abmeldung, API-Version 1.2 |
| Registrierungsdatei | `*.layer.json` lesen, ungültige Datei melden, Installationsentscheidung übernehmen |
| User-Layer-Katalog | `globallayers.json` speichern/laden, vier Quelltypen, `CreateLayer`, `AllowWhen` |
| Installationsregistrierung | `Origin`, einmalige Übernahme, dauerhafte Ablehnung, Widerruf und manuelle Freigabe, JSON-Roundtrip |

**Zuletzt geprüft: 2026-11-21 (Stand 521576a)** – 65/65 `PASS`, Exitcode 0 (Release und Debug). Details stehen in 26; Abschnitt 15 ist historisch.

### 2.5 Recorder-Test

```powershell
& $m recordtest
```

Erwartung: Recorder startet, Ereignisse kommen an, `A`, eine Kombination, Mausklick und
Mausbewegung werden erkannt. Aus jedem Drücken wird ein `KeyDown`/`MouseButtonDown`, aus jedem
Loslassen ein `KeyUp`/`MouseButtonUp`; dazwischen muss eine `Pause` mit der gemessenen Haltezeit
liegen. Modifikatoren allein ergeben keinen Schritt, `Win+E` wird als Kombination aufgenommen.

**Zuletzt geprüft: 2026-11-17** – 16 Prüfungen, alle `[ok]`, `Recorder-Test bestanden.`, Exitcode 0.
Gemessene Haltezeiten (leicht schwankend, letzter Lauf): Taste ~73 ms, Kombination ~61 ms,
Klick ~92 ms.

### 2.6 LCD-Editor (UI)

Der Editor wurde per UI Automation end-to-end bedient: `Neu` → Name `Testlayout` → `+ Widget` →
`Speichern` → `Seite anzeigen`. Ergebnis: 7 Widgets auf der Seite, Status
`6 Seiten · 2 Layout(s) · 1 Plugin(s)`. Die Testdatei wurde danach gelöscht.

**Zuletzt geprüft: 2026-11-13.** Ein erneuter Lauf ist sinnvoll, wenn sich `LcdEditorWindow`
oder `WidgetScreen` ändern.

### 2.7 GIF-Compositing und Video-Takt

```powershell
& $app --gif test.gif "$env:TEMP\gifframes"
& $m video "film.mp4" --play 10 --fps 30
& $m video "film.mp4" --play 8 --fps 15
```

`--gif` dekodiert mit demselben Compositor wie die Widgets und schreibt jedes fertige Bild als
PNG. Damit lassen sich Disposal, Transparenz und Interlacing ohne LCD prüfen. `video --play`
misst dieselbe Taktung wie die App (`VideoPacer`) und meldet Zielrate, gemessene Rate,
Medienzeit, Wanduhr, gezeigte und verworfene Bilder.

**Zuletzt geprüft: 2026-11-17**

| Prüfung | Ergebnis |
|---|---|
| Disposal 2 löscht das vorige Bild | Frame 2: rote Fläche verschwunden, grüne sichtbar |
| Disposal 1 behält das vorige Bild | Frame 3: grüne und blaue Fläche gleichzeitig |
| Transparenz | transparente Pixel bleiben `alpha=0`, Layout-Hintergrund `#203040` scheint durch |
| Interlacing | alle 37 Zeilen in richtiger Reihenfolge (Streifen jede 3. Zeile) |
| 24-fps-MP4, Ziel 30 | 24,1 fps gemessen, 8,00 s in 8,00 s Wanduhr (Faktor 1,00) |
| 24-fps-MP4, Ziel 15 | 15,1 fps gemessen, 8,00 s in 8,00 s Wanduhr (Faktor 1,00), 72 verworfen |
| 25-fps-AVI, Ziel 10 | 10,1 fps gemessen, 8,00 s in 8,00 s Wanduhr (Faktor 1,00), 119 verworfen |

Die Rate ist eine Obergrenze: Eine 24-fps-Datei wird bei Ziel 30 nicht schneller. Der alte
15-fps-Deckel und der Sekundentakt der Oberfläche sind damit ersetzt; offen bleibt die Sichtung
auf dem echten LCD (Punkte 17/18/30 in Abschnitt 4).

Die GIF-Zeilen stammen vom 2026-11-16. Am 2026-11-17 wurden nur die Videozeilen wiederholt
(24-fps-MP4 mit Ziel 30: 24,1 fps; 25-fps-AVI mit Ziel 10: 10,1 fps, jeweils Faktor 1,00); der
GIF-Compositor blieb unverändert und die temporären Testdateien wurden nicht erneut erzeugt.

### 2.8 Vollständiger headless-Regressionslauf 2026-11-18

Nach der Dokumentation des direkten Treiberpfads (ohne Codeänderung) erneut ausgeführt,
08:24 Uhr, ohne Hardware. Exakte Ausgaben:

| Prüfung | Ergebnis |
|---|---|
| `dotnet build -c Release` | `Der Buildvorgang wurde erfolgreich ausgeführt.`, `0 Warnung(en)`, `0 Fehler` (4,63 s im vorigen Lauf) |
| `g19control --render samples\lcd-demo.json` | Exitcode 0, `8 Widget(s)`, Mittelwert 26,8, helle Punkte 2989/19200, Farben 231 |
| `g19control --plugins` | `1 Plugin(s), 0 Fehler.`, Exitcode 0 (Beispiel-SamplePlugin), Plugin-PNG gerendert |
| `g19macro selftest` | 59 `[ok]`, 0 Fehler, `Selbsttest bestanden.`, Exitcode 0 |
| `g19macro recordtest` | 16 `[ok]`, `Recorder-Test bestanden.`, Exitcode 0 |
| `g19control --gif disposal-test.gif` | Exitcode 0, `3 Bild(er)`, kürzeste Verzögerung 200 ms, 3 PNG-Dateien |

`g19macro video ... --play ...` wurde **nicht** wiederholt: im Temp-Verzeichnis liegt keine
MP4/AVI-Testdatei mehr. Die Werte vom 2026-11-17 in 2.7 bleiben gültig. Alle obigen Läufe
sind headless; über Hardware ist hier nichts ausgesagt.

**Wiederholung nach den Diagnose-Tool-Änderungen, 08:33–08:34 Uhr:** der erste Gesamtbuild
scheiterte an `MSB3027` – das laufende `g19control.exe` (PID 19244) hielt `G19Control.Core.dll`
und `G19Control.LcdSdk.dll` gesperrt. Nach Freigabe zum Schließen und Neustart der App:
`dotnet build -c Release` 0 Warnungen, 0 Fehler; `--render` Exit 0, 8 Widgets, Mittelwert 26,4,
2897/19200 helle Punkte, 237 Farben; `--plugins` `1 Plugin(s), 0 Fehler.`, Exit 0;
`selftest` 59/59 `[ok]` (historisch; aktuell 196/196); `recordtest` 16/16 `[ok]`; alle Exitcodes 0. Die App wurde danach
wieder gestartet (neue PID 26776). Der GIF-Test wurde bei dieser Wiederholung nicht erneut
ausgeführt; die Werte oben bleiben gültig.

## 3. Lesende Hardware-Proben

Diese Befehle brauchen die Tastatur, aber keine Bedienung. Sie sind **lesend**, außer den
ausdrücklich schreibenden.

```powershell
$hid = "src\G19Control.HidSpy\bin\Release\net10.0-windows\g19hid.exe"
$lcd = "src\G19Control.LcdProbe\bin\Release\net10.0-windows\g19lcd.exe"

& $lcd info                     # vid=046D pid=C229, Interface-Klasse "Logitech LCDs"
& $hid list                     # C228/C229-Collections inkl. Report-Längen
& $hid features --all-ids       # Feature-Reports 01, 04, 05, 06, 07, 08
& $lcd push FF0000              # rotes Vollbild über WriteFile
& $lcd write 0A00000000000000 64  # Helligkeit 100
& $hid pages --count 300        # Onboard-Speicher lesen, 256 Seiten, Zähler läuft 255 → 0
```

Erwartung bei `pages` auf einer unbenutzten Tastatur: alle Bytes `0xFF`, `used=0`, Umlauf nach 256
Seiten. **`pages` schreibt keine Daten.** Erase/Commit sind seit 2026-11-19 im dokumentierten
`Onboard-Test` der App umgesetzt (4.14), bleiben aber CLI-seitig absichtlich ohne Schreibbefehl und
dürfen nicht improvisiert werden.

Am 2026-11-14 lieferte `g19lcd info` `bcdDevice 0x0023`, `g19lcd strings` den Produktstring
`G19 Gaming Keyboard (Display interface)`. Die Werte stehen auch in
`docs/TESTING.md`; sie identifizieren das USB-Gerät, nicht den SoC dahinter.

Diese Proben wurden am 2026-10-28 und danach am Gerät ausgeführt; die Messwerte stehen in
`docs/TESTING.md`. Nach Treiber- oder Firmware-Änderungen sind sie zu wiederholen.
Der Onboard-Lesevorgang (`g19hid pages --count 300 --pid C229`) wurde am 2026-11-19 erneut
ausgeführt und ist bestanden; Kurzausgabe und Rahmenbedingungen stehen in 4.13.

## 4. Manuelle Hardware-Prüfung

Diese Liste ist die Abnahme am echten Gerät. Sie ist **noch nicht vollständig durchgeführt**;
die Spalte „Stand“ nennt nur, was aus früheren Läufen belegt ist. Die restlichen Punkte werden
nach und nach am Gerät abgehakt.

Die datierten Unterabschnitte 4.1–4.16 sind **historische Messprotokolle** (u. a. `g19hid pages`,
`g19hid lcdkeys`, SDK-Modus und WinUSB-Binding). Sie dokumentieren den Erkennungsweg, sind aber
keine heutigen Prüfschritte mehr: `MI_01` läuft auf `HidUsb`, LCD-Tasten kommen aus `MI_00`/`0x81`,
und Onboard-Speicher wird mit `g19macro containerread` gelesen. Aktuell ist Abschnitt 7.

| # | Prüfung | Erwartung | Stand |
|---|---|---|---|
| 1 | Start ohne LGS | Statuszeile `LCD ok · Beleuchtung ok · G-Tasten ok` | am Gerät gesehen |
| 2 | Start mit laufendem LGS | G19Control übernimmt das LCD direkt; LCore und die `LCD*`-Applets werden vollständig beendet, G HUB bleibt unberührt | am 2026-11-19 bestätigt (P35); der frühere SDK-Modus ist überholt |
| 3 | Helligkeit 0/50/100 | sichtbar unterschiedlich, Wert überlebt Neustart | am Gerät gesehen |
| 4 | Backlight-Farbe setzen | Farbe ändert sich sofort, bleibt im Profil | am Gerät gesehen |
| 5 | M1/M3 | Profil zurück/vor, LEDs zeigen Nummer binär | am Gerät gesehen |
| 6 | M2 + Ziffern + Enter | springt auf Profilnummer, Esc bricht ab | am Gerät bestätigt 2026-11-16 |
| 7 | G1–G12 mit Makro/Tasten/Profil/Programm | Aktion läuft, erneutes Drücken bricht Makro ab | am Gerät gesehen (Masken) |
| 8 | Globaler Hotkey | Makro startet, Konflikt wird gemeldet | 2026-11-19 vom Benutzer als funktionierend gemeldet; genauer Testzweck blieb unklar |
| 9 | Makro-Aufnahme mit F9 | Ereignisse inkl. Maus, F9 nicht enthalten | Windows-Aufnahme 9/9 |
| 10 | Makro mit `Wenn-Farbe` | Then/Else korrekt, Timeout bricht mit Meldung ab | Engine-Selbsttest |
| 11 | LCD-Seite aus JSON | Widgets erscheinen wie in der Vorschau | Editor-Test 2026-11-13 |
| 12 | Plugin-Seite | „Beispiel“ erscheint, Fehler wird als Seite gezeigt | am Gerät bestätigt 2026-11-16 (inkl. `Plugin-Ordner öffnen`) |
| 13 | Spiegelung Hauptbildschirm | ~10 fps, Seitenverhältnis mit Rändern | am Gerät gesehen |
| 14 | Spiegelung GPU-Fenster (Browser) | mit `Automatisch`/`Duplication` sichtbar | am Gerät visuell bestätigt 2026-11-16 |
| 15 | Exklusives Vollbild | per `Duplication` sichtbar | am Gerät visuell bestätigt 2026-11-16 |
| 16 | Minimiertes Fenster | letztes Bild bleibt, kein Uhr-Fallback | am Gerät gesehen |
| 17 | Video H.264/MP4 | flüssig, loopend, ohne Ton, Zielrate wählbar | am Gerät gesehen; Takt headless 24,1 fps bei Ziel 30 |
| 18 | Video Xvid/AVI | flüssig | am Gerät gesehen; Takt headless 25,0 fps bei Ziel 30 |
| 19 | Standby/Resume | Reconnect ≤ 3 s, Spiegelung/Video laufen weiter, kein Absturz | **2026-11-19 Nachtest bestanden:** 3× mit aktiver Spiegelung, kein Neustart, LCD kam zurück, Spiegelung lief weiter; keine kritischen Ereignisse/Minidumps |
| 20 | Kabel ziehen/stecken | Reconnect, Profil wird wiederhergestellt | am Gerät gesehen |
| 21 | Paralleler Betrieb mit G HUB (G915) | G915 bleibt nutzbar, G19-Funktionen laufen | am Gerät bestätigt 2026-11-16 |
| 22 | Autostart | Eintrag in `HKCU\...\Run`, Start nach Anmeldung | 2026-11-19 am Gerät bestätigt (funktioniert) |
| 23 | Schließen des Fensters | Prozess endet, Tray-Symbol verschwindet | am Gerät bestätigt 2026-11-16 |
| 24 | Deinstallation | keine Dienste/Treiber/Dateien außer `%APPDATA%\G19Control` | damals nicht möglich – kein Installer vorhanden; heute über `g19install.exe uninstall` (Abschnitt 49) |
| 25 | Monitorwahl (zweiter Monitor) | LCD zeigt genau den gewählten Monitor | am Gerät bestätigt 2026-11-16 |
| 26 | Fenster parken | Fenster verschwindet, LCD läuft weiter, `Stop` stellt Position her | 2026-11-19 am Gerät bestätigt (funktioniert) |
| 27 | Ebene per G-Taste | `layer:toggle` blendet Ebene sofort ein/aus | 2026-11-19 am Gerät bestätigt (Ebenen-Video im Layout ein-/ausgeblendet) |
| 28 | Ebenen-Bedingung | `process:`/`time:`/`page:`/`profile:` wirken wie dokumentiert | 2026-11-19 teilweise geprüft; **UI nicht klar genug definiert** – Bedienführung muss überarbeitet werden |
| 29 | GIF-Widget | Animation läuft im Editor und auf dem LCD, keine schwarzen Löcher | am Gerät bestätigt 2026-11-16 |
| 30 | Video-Widget/-Hintergrund | bewegtes Logo, kein Ton, gewählte Bildrate (Standard 30) hält Echtzeit | am Gerät bestätigt 2026-11-16 (30 fps) |
| 31 | Laufschrift/Blinken/Verlauf | Text scrollt, blinkt im Takt, Balken hat Verlauf | per Headless-Render belegt |
| 32 | Tasten-Helligkeit | 0/50/100 % sichtbar, Wert bleibt im Profil | 2026-11-19 am Gerät bestätigt (funktioniert) |
| 33 | LCD-Navigationstasten | D-Pad/OK/Menü/Zurück/Einstellungen im App-KeyLog sichtbar | 2026-11-19 direkt aus `MI_00`/`0x81` gemessen und dekodiert (4.11); sieben Tasten im laufenden App-KeyLog bestätigt, Sichtprüfung für Einstellungen noch offen |
| 34 | Sperrbildschirm/Nutzerwechsel | Duplication wird neu aufgebaut, Bild kommt zurück, kein Absturz | **2026-11-19 Nachtest bestanden:** 3× Sperren/Entsperren und Benutzerwechsel, kein Neustart, Bild kam zurück; keine kritischen Ereignisse/Minidumps |
| 35 | LGS automatisch beenden | LGS-Prozesse und Applets enden, LCD bleibt bei G19Control, G HUB/G915 unberührt | 2026-11-19 am Gerät bestätigt (funktioniert); G HUB/G915 blieben unberührt |
| 36 | CPU-Anzeige (Layout 4) | Wert folgt der echten Last, kein Flackern | 2026-11-19 bestätigt; Layout 4 existiert in dieser Form nicht mehr, die CPU-Anzeige funktionierte jedoch |

Punkte 14 und 15 sind am 2026-11-16 visuell am LCD bestätigt. Die Desktop-Duplication wurde
zusätzlich per `g19macro dup` und Frame-Statistik geprüft.

### 4.1 Befunde vom 2026-11-16

Diese Ergebnisse sind am Gerät aufgetreten und ersetzen ältere, optimistischere Einträge:

| Befund | Beobachtung | Einordnung |
|---|---|---|
| Reconnect ohne Duplication | Uhr-/System-Seite verbindet sich nach Standby ohne Klick neu, LCD-Inhalt und M-LEDs kommen zurück | bestanden, aber der nächste Standby endete in einem Neustart |
| Standby-Absturz | Nach dem Aufwachen startete Windows komplett neu, auch als nur die Uhr-/System-Seite lief | **kritisch**, siehe `KNOWN_ISSUES.md` 2.18 |
| Reconnect mit Duplication | Sperrbildschirm erscheint auf dem LCD; nach der Anmeldung schwarz, anschließend Rechner-Neustart | **kritisch**, siehe `KNOWN_ISSUES.md` 2.18 |
| LGS parallel | App bleibt bedienbar, aber das LCD wechselt beim LGS-Start zwischen beiden Schreibern hin und her | behoben durch automatisches Beenden (Punkt 35), am Gerät offen |
| CPU-Anzeige | Wert sprang mehrfach pro Sekunde und zeigte nicht die reale Last | behoben durch 500-ms-Referenz und Glättung; P36 am 2026-11-19 bestätigt, das alte Layout 4 gibt es nicht mehr |
| M2-Sprungmodus | Profilnummer + Enter springt, Esc bricht ab | bestanden |
| Fenster schließen | Prozess endet, Tray-Symbol verschwindet | bestanden |
| G HUB + G915 parallel | G915 bleibt nutzbar, G19-Funktionen laufen | bestanden |
| Duplication GPU-Fenster/Vollbild | Bild sichtbar, auch im exklusiven Vollbild | bestanden |
| Plugin-Seite | Uhr, CPU/RAM-Balken und Profilzeile erscheinen; `Plugin-Ordner öffnen` funktioniert | bestanden |
| Zweiter Monitor als Quelle | LCD zeigt genau den ausgewählten Monitor, alle Monitore auswählbar | bestanden 2026-11-16 |
| GIF-Widget auf dem LCD | Animation läuft ohne schwarze Löcher | bestanden 2026-11-16 |
| Video-Widget auf dem LCD | bewegtes Bild, Zielrate 30 fps am LCD plausibel | bestanden 2026-11-16 |
| Onboard lesen | noch nicht erneut ausgeführt | offen |

**Stand nach der Abnahme vom 2026-11-19:** Punkt 33 läuft direkt aus `MI_00`/`0x81`; sieben
Tasten sind im App-KeyLog bestätigt, die Sichtprüfung für `Einstellungen` steht noch aus (4.11).
P19/P34 (je 3×), P32 und P36 sind bestanden (4.9). Punkt 35 war im SDK-Modus teilbestanden:
LCore blieb aktiv, G HUB unberührt, LCD gehörte G19Control; das Beenden tatsächlich laufender
LCD-Applets wurde beim Test nicht ausgelöst. Ohne SDK greift der Voll-Stopp von LGS, falls der
Haken gesetzt ist. Aus der Geräteliste bleiben M4, M8 und P28/M2 offen; P24 und der
Onboard-Lesevorgang sind blockiert.

**Nachkontrolle zur Entschärfung vom 2026-11-17:** Punkt 19 (Standby/Resume) und Punkt 34
(Sperrbildschirm/Nutzerwechsel) endeten am 2026-11-16 ursprünglich in einem Neustart. In der
Abnahme vom 2026-11-19 wurden beide Punkte je 3× mit aktiver Duplication bestanden; keine
Neustarts, Minidumps oder Abstürze (4.9).

**Ohne Ergebnis in der Notiz vom 2026-11-16:** minimiertes Fenster (Punkt 16), Video MP4/AVI
(Punkte 17/18), automatische Umschaltung bei schwarzem GDI-Bild und der LCD-Editor-Durchlauf
(Punkt 11, Neu/Speichern/Anzeigen/Löschen). Diese Punkte bleiben offen, bis das Ergebnis
ausdrücklich bestätigt ist; sie werden nicht als bestanden eingetragen.

Punkte 14 und 15 sind ausdrücklich **nicht** mehr „nur per Probe“: beide wurden am 2026-11-16
visuell gesehen.

### 4.2 LCD-Tasten (D-Pad, OK, Menü, Zurück) – 2026-11-17

`g19hid lcdkeys --seconds 120` mit `G19_LCD_SDK` auf `LogitechLcdEnginesWrapper.dll` aus
`G19AppletLuncher` (MIT, Marc Kimpel). Die installierte `LogitechLcd.dll` aus dem LGS-SDK
lieferte trotz erfolgreichem `LogiLcdInit`, `IsConnected(2)=True`, sichtbarem Applet und
Nachrichtenpumpe **keine** Tastenereignisse. Mit dem Wrapper kamen die Ereignisse sofort.

| Taste | Gemessene Maske | Zeitstempel im Mitschnitt |
|---|---|---|
| Hoch | `0x001000` | 13:32:40.754 |
| Runter | `0x002000` | 13:32:41.672 |
| Links | `0x000100` | 13:32:42.280 |
| Rechts | `0x000200` | 13:32:42.887 |
| Menü | `0x004000` | 13:32:43.560 |
| Zurück/Cancel | `0x000800` | 13:32:44.078 |
| OK | `0x000400` | 13:33:14.354 |
| Einstellungen | keine Maske | LCore wechselt zur Programmansicht; kein Applet-Event |

Bedingungen und Grenzen:

- `LogiLcdInit(name, LOGI_LCD_TYPE_COLOR)`; `init(3)` (Mono+Color) meldet auf diesem G19
  `IsConnected=False` und darf nicht verwendet werden.
- LCore muss laufen; ohne LCore ist `IsConnected(2)=False`. Der Wrapper ist also **kein**
  Ersatz für den LGS-Dienst, sondern nur ein anderer Client desselben Kanals.
- Nach mehreren schnellen Init/Shutdown-Zyklen meldet LGS temporär `IsConnected=False`;
  ein LCore-Neustart stellt den Zustand wieder her.
- Die Applet-Registrierung liegt nur einmal in
  `%LOCALAPPDATA%\Logitech\Logitech Gaming Software\settings.json` mit dem Pfad von
  `g19hid.exe`; es gibt keine doppelten Einträge.
- Einstellungen wird von LCore selbst verarbeitet (Wechsel zur Programmansicht) und ist
  über diesen Kanal nicht abfragbar.
- Der Benutzer hat am 2026-11-18 die Designentscheidung geändert; die App integriert den Kanal
  jetzt über `LgsLcdOutput` und beendet im SDK-Modus nur die Applets (siehe 4.5/4.6).

### 4.3 LCD-Tasten ohne LCore – beide Wege gemessen, beide negativ (2026-11-18)

Designentscheidung vom 2026-11-17: Button-Quelle ist der **direkte Treiberpfad**, nicht der
Nachbau der LCore-Pipe (siehe `docs/KNOWN_ISSUES.md` 2.1b und
`docs/research/lgs-lcd-channel-re.md`). LCore nutzt laut Disassembly `HidD_GetInputReport`
(13-Byte-Report, `PID=C24F`) und **nicht** IOCTL `0x220010`.

Die Messung wurde am 2026-11-18 nach ausdrücklicher Freigabe („Ja, beide Wege“) ausgeführt.
Vorher geprüft: kein `LCore`/`LCD*`-Prozess, kein `G19_LCD_SDK` im Environment; `lghub_*`
lief weiter und blieb unberührt. `g19control.exe` war während der Messung aktiv. Alle Befehle
sind lesend. Der Nutzer hat die sieben Tasten während der Fenster einzeln gedrückt.

```powershell
$hid = "src\G19Control.HidSpy\bin\Release\net10.0-windows\g19hid.exe"
$lcd = "src\G19Control.LcdProbe\bin\Release\net10.0-windows\g19lcd.exe"

& $hid list --all
& $hid listen --poll --all --seconds 120 --out lcd-hidpoll.jsonl
& $lcd info
& $lcd read 0000000000000000 13
& $lcd readloop 0000000000000000 13 --seconds 15 --out lcd-ioctl-readloop.jsonl
```

**Tool-Korrektur vor Weg A:** der erste Start brach mit
`ArgumentException: An item with the same key has already been added. Key: 1100 COL00` ab,
weil drei physisch verschiedene Kartenleser dieselbe `ShortId` haben. `g19hid listen --all`
vergibt jetzt eindeutige Labels (`1100 COL00#2`, `#3`) und schlüsselt die Status-Maps nach
Geräteobjekten statt nach `ShortId` auf. Der 3-s-Smoketest danach lief fehlerfrei.

#### Weg A – `HidD_GetInputReport`, 08:28:42–08:30:42

- `list --all`: 17 Collections, davon 12 öffenbar und 5 nicht öffenbar. Nicht öffenbar:
  `2E2C MI_00/COL01`, `2E2C MI_01`, `C228 MI_00`, `C232 COL00`, **`C229 MI_01/COL01`**
  (`Keypad`, `in=7`, `inIds=[03]`). Das gleiche Muster wie bei den anderen vom System
  beanspruchten Tastatur-Collections: ein zweiter Handle per `CreateFile` ist dort nicht
  möglich.
- Keine öffenbare Collection hat `in=13`. Reportlängen: 193 (3× Kartenleser), 16, 8, 5, 4, 3
  und 2 Byte. Die 13-Byte-Report-Signatur aus LCore passt auf diesem G19 (`PID=C229`) zu
  keiner erreichbaren Collection.
- 1.914 Polls je Report-ID. In allen Gruppen mit Ausnahme einer einzigen gab es **exakt einen**
  Wert. Einzige Änderung: `2E2C MI_00/COL04`, RID `03`, `[3] 00>11` um 08:28:43.077 direkt
  beim Start – ein Maus-/Kartenleser-Report ohne Bezug zu den sieben Tasten.
- **Ergebnis: keine der sieben LCD-Tasten erzeugt eine Byte-Änderung in einem öffenbaren
  HID-Input-Report.** Weg A ist damit als Button-Quelle für dieses Gerät ausgeschlossen.
  Offen bleibt die nicht öffenbare `C229 MI_01/COL01`; sie braucht einen anderen Zugriffsweg
  (z. B. Raw Input), der nicht Teil dieser Freigabe war.

#### Weg B – LGPBTDD-IOCTL `0x220010`, 08:31:12–08:31:38

| Befehl | Ergebnis |
|---|---|
| `g19lcd info` | `ok=True err=0 returned=8`, raw `6D 04 29 C2 23 00 02 00`, `vid=046D`, `pid=C229`, `bcdDevice=0023`, `word @6=0002` |
| `g19lcd read 0000000000000000 13` | `ok=False err=31 returned=0` (`ERROR_GEN_FAILURE`) |
| `g19lcd readloop 0000000000000000 13 --seconds 15` | `ok=0 err=670 firstErr=31` |

Für die Dauerbeobachtung wurde der in der alten Fassung angekündigte `readloop`-Unterbefehl
nachgereicht: er gibt nur Änderungen aus, zählt Fehler und schreibt optional JSONL.

Der All-Null-Header ist kein gültiger USB-Kontrollrequest: laut `docs/TESTING.md` ist der
8-Byte-Header `bRequest`, Pad, `wValue`, `wIndex`, `wLength`; `bRequest=0` wird vom Gerät mit
`ERROR_GEN_FAILURE` abgelehnt. **Ergebnis: der geprüfte IOCTL-Header liefert keine Tastendaten.**
Das ist kein Beweis gegen einen anderen `bRequest`; dazu ist statische Analyse des
`LGPBTDD`-Lesehandlers nötig.

#### Entscheidung

Keiner der beiden vorbereiteten Wege zeigt die sieben Tasten. Es wird **kein Button-Code auf
Vermutung implementiert**. Nächste Kandidaten, alle ohne Hardwarewirkung: Aufrufer von LCore
`0x140239740`, die `0x2224xx`-IOCTL-Familie, ein gültiger `bRequest` für `0x220010` und der
Raw-Input-Weg für die nicht öffenbare Keypad-Collection. Für weitere Hardwareproben ist erneut
Freigabe nötig.

### 4.4 Raw Input der G19-Collections – ausgeführt, negativ (2026-11-18)

Die KEYPAD-Collection `C229 MI_01/COL01` lässt sich per `CreateFile` nicht öffnen; Raw Input
war der letzte freigegebene Kanal, der sie trotzdem sehen könnte. Dafür wurde `g19hid rawin`
erweitert: registriert werden zusätzlich `UsagePage=0x01`/`Usage=0x04` (Game Pad), HID-Rohpakete
werden als `RAWHID` mit Hexdump ausgegeben, `--g19` filtert auf VID `046D` und PID
`C228`/`C229`, `--out FILE` schreibt JSONL.

Voraussetzungen geprüft: kein `LCore`/`LCD*`-Prozess, kein `G19_LCD_SDK`; `lghub_*` lief weiter
und blieb unberührt. Der 3-s-Smoketest ohne Tastendruck lief fehlerfrei. Danach wurde nach
ausdrücklicher Freigabe die 120-s-Aufnahme gefahren:

```powershell
$hid = "src\G19Control.HidSpy\bin\Release\net10.0-windows\g19hid.exe"
& $hid rawin --g19 --seconds 120 --out "C:\Users\DeLuXX-Haupt\AppData\Local\Temp\opencode\lcd-rawin.jsonl"
```

Der Nutzer hat die sieben LCD-Tasten (Hoch/Runter/Links/Rechts/Menü/Zurück/OK) in diesem
Zeitfenster physisch gedrückt (auf Nachfrage ausdrücklich bestätigt).

**Ergebnis:**

| Befund | Wert |
|---|---|
| JSONL-Zeilen | 18 |
| `kind=hid` (`RAWHID`-Pakete von `C228`/`C229`) | **0** |
| `kind=keyboard` von `C228/MI00` | 18 |
| Zeitraum der Keyboard-Ereignisse | 08:48:44.030–08:48:45.808 |
| danach bis Aufnahmeende (~08:50:20) | keine weiteren Ereignisse |

Die 18 Tastatureingaben sind das getippte Wort `G E D R Ü C K T` + Enter (Make-Codes
`0x22, 0x12, 0x20, 0x13, 0x1A, 0x2E, 0x25, 0x14, 0x1C`) – normale Tastatur, nicht die LCD-
Navigation. Es gibt **keinen** HID-Rohdatensatz, in dem sich ein Byte pro LCD-Taste ändern
würde. Damit ist auch der dritte direkte Kanal (neben 4.3 Weg A/B) negativ: Die sieben Tasten
sind weder über öffenbare HID-Input-Reports, noch über den geprüften LGPBTDD-IOCTL, noch über
Raw Input sichtbar.

**Konsequenz:** Es wird weiterhin kein Button-Code auf Vermutung implementiert. Die drei direkten
Kanäle sind negativ. Am 2026-11-18 hat der Benutzer die Vorgabe „LCore-frei" aufgehoben: Der
erfolgreiche SDK-Kanal aus 4.2 wird jetzt als Button-Quelle übernommen (siehe 4.5).

### 4.5 Statische Klärung des SDK-Kanals und Designwechsel – 2026-11-18

Reine Binäranalyse, **keine neue Hardwareprobe**:

- `HKLM\SOFTWARE\Classes\CLSID\{D0E790A5-01A7-49AE-AE0B-E986BDD0C21B}\ServerBinary` zeigt auf
  `C:\Program Files\Logitech Gaming Software\SDK\LCD\x64\LogitechLcd.dll` (SHA256
  `5C198041…`). Der von `G19AppletLuncher` stammende Wrapper lädt genau diese DLL per
  `RegOpenKeyExW`/`RegQueryValueExW`/`LoadLibraryW` und forwardet alle 14 `LogiLcd*`-Exporte.
  Es gibt **keine zweite Engine**; der Unterschied zum direkten Test war der aktive
  Button-Kanal in LCore, nicht die DLL.
- `LogitechLcd.dll` registriert bei `LogiLcdInit` einen Callback (`0x1800063F0`), der die
  Masken in die Globale `0x180024628` schreibt. `LogiLcdIsButtonPressed` testet nur diese
  Globale. Das versteckte Fenster der DLL erfordert eine Win32-Nachrichtenschleife auf dem
  Init-Thread.
- `LgLcdApi.dll` ist ein reiner Named-Pipe-Client: Importe `CreateNamedPipeW`,
  `ConnectNamedPipe`, `WaitNamedPipeW`, `ReadFileEx`, `WriteFileEx`; Pipe-Name `LGLCDPIPE`.
  Kein `DeviceIoControl`, kein `HidD_*`. Die Maske kommt aus LCore.
- `LGPBTDD.sys` (ImageBase `0x10000`): Dispatch bei `0x12000`; `0x220010` ist USB-Control-IN
  über Helper `0x11EDC`. `wLength` steht in Byte 6/7 des 8-Byte-Headers. Der Messaufruf mit
  lauter Nullen hatte `bRequest=0`, `wLength=0` und war damit ungültig; `err=31` ist kein
  Beweis gegen den Kanal, aber dieser Kanal ist ein Control-Transfer und keine
  Button-Benachrichtigung. Die `0x2224xx`-IOCTLs von LCore sind reine Writes.

**Designentscheidung (2026-11-18):** Der SDK-Kanal wird nicht mehr nur diagnostiziert, sondern
in G19Control integriert. LCore bleibt laufen; nur die LCD-Applets werden beendet. Im SDK-Modus
geht auch das LCD über `LogiLcdColorSetBackground`/`LogiLcdUpdate` (320 × 240, 32 bpp,
Schritt 1280), damit LCore der einzige Display-Schreiber ist. Ohne LGS bleibt der direkte
HID-Pfad als Fallback. Die Integration ist am 2026-11-18 gebaut (Build 0/0, Headless-
Regression 0/0) und anschließend mit ausdrücklicher Freigabe am Gerät geprüft (siehe 4.6).

### 4.6 SDK-Integration am Gerät – 2026-11-18 (freigegeben)

Voraussetzung: G19Control wurde beendet, danach `LCore.exe` gestartet und anschließend
G19Control erneut gestartet. Ohne LCore beendet der Fallback LGS vollständig; das ist der
erwartete Zustand und wurde dabei beobachtet.

| Prüfung | Ergebnis |
|---|---|
| App-Status | `verbunden · LCore-SDK`, Pfad `…\SDK\LCD\x64\LogitechLcd.dll`, `LCD-Tasten aktiv`, Status `LCD ok (LCore-SDK)` |
| LCD-Betrieb | `LogiLcdColorSetBackground`/`LogiLcdUpdate` liefern Bilder; Frame-Zähler steigt, ~29 fps effektiv |
| LCore | blieb während des gesamten Tests unter PID 9844 aktiv |
| G HUB | `lghub_agent`, `lghub_system_tray`, `lghub_updater` blieben aktiv |
| Sieben Tasten | alle Down/Up-Ereignisse im KeyLog der App, jede Maske genau wie in 4.2 gemessen |

Gemessene Ereignisse (UTC, KeyLog der App):

| Taste | Maske | Beispiel |
|---|---|---|
| Hoch | `0x1000` | `08:24:36.000 LcdUp down mask=0x1000` |
| Runter | `0x2000` | `08:24:37.121 LcdDown down mask=0x2000` |
| Links | `0x0100` | `08:24:38.096 LcdLeft down mask=0x0100` |
| Rechts | `0x0200` | `08:24:39.017 LcdRight down mask=0x0200` |
| Menü | `0x4000` | `08:24:40.207 LcdMenu down mask=0x4000` |
| Zurück | `0x0800` | `08:24:40.801 LcdBack down mask=0x0800` |
| OK | `0x0400` | `08:24:41.499 LcdOk down mask=0x0400` |

Nach dem Test wurde die Anzeige korrigiert: `MKeyBits` liefert für LCD-Tasten jetzt 0, und das
KeyLog zeigt dort `M-Bits=-`, weil die SDK-Maske kein HID-M-Byte ist. Der korrigierte Build
wurde erneut gebaut (0/0), durchlief die Headless-Regression (alle Exit 0) und startete wieder
im SDK-Modus. `Einstellungen` wurde bewusst nicht gedrückt (kein SDK-Event, LCore schaltet die
Programmansicht um).

### 4.7 WinUSB auf `MI_01`, SDK-Tod und LCD-Durchsatz – 2026-11-18

**Messdiziplin:** Für die hier genannten FPS-Messungen lief `g19control.exe` mit PID 15960
durchgehend. Es wurden keine Prozesse beendet oder neu gestartet; die Werte wurden per
UI-Automation und `Win32_Process.WriteTransferCount` aus dem laufenden Prozess gelesen. Für eine
vorgelagerte WinUSB-Deskriptorprobe war die App einmal beendet worden, weil `CreateFileW` auf
dem WinUSB-Pfad ohne diesen Schritt `win32=0` lieferte. Nach der ausdrücklichen Anweisung, nur
noch zu messen, gab es keinen weiteren Prozesseingriff.

#### 4.7.1 Installierter Treiberpfad

| Knoten | Dienst (2026-11-18) | Treiber | Rolle |
|---|---|---|---|
| `USB\VID_046D&PID_C229&MI_01` | `WinUSB` | `oem71.inf` (Microsoft-Inbox-WinUSB) | G/M-Tasten, Interrupt-IN `0x83` |
| `USB\VID_046D&PID_C229&MI_00` | `LGPBTDD` | Logitech-signiert | LCD, Bulk-OUT `0x02`, Navigationstasten `0x81` |

**Stand 2026-11-19 (neu geprüft):** `MI_00\8&4AC32CF&0&0000` hat Dienst `libusbK`, Klasse
`libusbk devices`, `oem72.inf`, Version 3.1.0.0 (Zadig). `MI_01\8&4AC32CF&0&0001` hat Dienst
`HidUsb`, Klasse `HIDClass`, `input.inf`; der WinUSB-Binding ist derzeit nicht aktiv. Die
HID-Vendor-Collection `MI_01/COL02` ist dadurch wieder öffenbar. Es wurden keine Bindings
geändert.

WinUSB-Pfad:
`\\?\USB#VID_046D&PID_C229&MI_01#9&371398d1&0&0001#{78de6852-c537-4a71-aadc-3bbd23cf0fd9}`.

`g19hid winusb --seconds 1` lieferte unverändert:

```text
Device-Descriptor (18 Bytes): 12010002000000406D0429C2230001060001 bcdUSB=0200 class=00 maxPacket0=64
Konfigurationsdescriptor (34 Bytes): 09022200010104C00009040100010300000609211101210122610007058303070008
  IF#1 alt=0 eps=1 class=03/00
    EP 0x83 attr=03 max=7 interval=8
pipe[0] ep=0x83 type=3 interval=8 maxPacket=7
```

Damit ist belegt, dass der ehemalige HID-Vendor-Collection-Pfad durch den WinUSB-Binding
verschwunden ist und die Tasten aus dem Interrupt-Pipe kommen müssen.

#### 4.7.2 G/M-Tasten über WinUSB – bestanden

Neue Dateien `WinUsbKeyProtocol.cs` und `WinUsbKeyDevice.cs` zerlegen den `0x83`-Stream in
dieselben Report-`0x02`-Strukturen wie der bisherige HID-Reader. `G19Device` startet die WinUSB-
Quelle nur, wenn keine öffenbare HID-Tastatur-Collection vorhanden ist. `g19hid winusbopen`
prüft den Pfad direkt, `g19hid winusb` zeigt Deskriptoren und dekodierte Ereignisse.

| Prüfung | Ergebnis |
|---|---|
| App-Status | `G-Tasten ok` |
| G-Taste down | `mask=0x0020` (damals als G11 gedeutet; **2026-11-19 korrigiert: physisch G6**, siehe 4.10) |
| G12 down | `mask=0x0800` |
| M2 down | `mask=0x2000` (unverändert korrekt) |
| Benutzerurteil | „G tasten funktioenren genau wie m tasten“ |

Die acht LCD-Tasten liegen nicht auf `MI_01`/`0x83`, sondern auf `MI_00`/`0x81`.
Die erste Annahme, dafür sei ein zusätzlicher WinUSB-Binding nötig, war falsch: `0x81` ist am
bereits libusbK-gebundenen `MI_00` lesbar (4.11). Es wurde kein Binding geändert.

Mit dem Binding weggefallen war zeitweise auch die HID-Vendor-Collection `MI_01/COL02` mit den
Feature-Reports `0x05` (M-State-LEDs) und `0x07` (RGB-Beleuchtung); die App meldete dann
`Beleuchtung fehlt`. Ein WinUSB-Feature-Requests-Pfad ist weder implementiert noch freigegeben.
Stand 2026-11-19: Die Collection ist wieder öffenbar. Der Benutzer hat die M-State-LEDs sowie
die RGB-Farb- und Helligkeitswerte mit den aktuellen Treibern als voll funktionsfähig und korrekt
bestätigt (4.9); die alten Messwerte aus 4.1 sind damit nicht mehr nur historisch zu verstehen.

#### 4.7.3 SDK-Brücke nach dem Binding tot

```powershell
& "src\G19Control.HidSpy\bin\Release\net10.0-windows\g19hid.exe" lcdkeys --seconds 5
```

```text
SDK-Diagnose: init=True, connected(1)=False, connected(2)=False, connected(3)=False
```

Die App zeigt entsprechend nur noch `LCD ok`, nicht mehr `LCD ok (LCore-SDK)`. `LCore.exe`
läuft zwar noch (PID 9844), hält aber nach der gezielten Handle-Enumeration nur seine Named Pipes
(`LGLCDPIPE`, `LCore_V1.00_localserver`, `LGS_*_SDK`) und **keinen** Handle auf den LCD-PDO
`\Device\00000106`. `g19control.exe` hielt genau zwei Handles auf `\Device\00000106`
(Control und Frame). Ein vollständiger alle-Prozesse-Lauf mit `NtQuerySystemInformation` war
nicht erfolgreich (Timeout); der Befund gilt daher für die geprüften Logitech-/G19-Prozesse,
nicht als absoluter Nachweis über jeden Prozess des Systems.

#### 4.7.4 USB-Geschwindigkeit und Roh-Frame-Durchsatz

Mit `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX` am Hub ausgelesen (read-only, ohne
Treiberwechsel und ohne die App zu beenden):

```text
19.11.2026  port=2 link=\\?\USB#VID_05E3&PID_0607#6&2f27204&0&8#{f18a0e88-c30c-11d0-8815-00a0c906bed8}
            vid=046D pid=C229 bcdUsb=0200 speed=2 status=1
            port=1 ... vid=046D pid=C228 bcdUsb=0200 speed=0 status=1
18.11.2026  port=2 ... vid=046D pid=C229 bcdUsb=0200 speed=1 status=1
```

Der `Speed`-Wert ist eine `USB_DEVICE_SPEED`-Enumeration: `0=Low`, `1=Full`, `2=High`, `3=Super`.
Die aktuelle Verbindung ist also **High Speed (480 Mbit/s)**, nicht mehr Full Speed (12 Mbit/s)
wie noch am 18.11.2026. Die laufende App meldet `LCD Frame 7 ms` (~22 MB/s), was dazu passt. Bei
154.112 Byte pro vollem RGB565-Frame sind 30 fps mit 4,6 MB/s möglich.

Messwerte vom 18.11.2026 (Full-Speed-Zustand, nicht mehr die aktuelle Verbindung):

| Befehl | Ergebnis |
|---|---|
| `g19lcd stream 000000 --frames 200 --inflight 4` | 143,97 ms/Frame, 6,9 fps |
| `g19lcd stream 000000 --frames 100 --inflight 8` | 146,22 ms/Frame, 6,8 fps |
| `g19lcd stream 000000 --frames 100 --inflight 8` (zweiter Lauf) | 146,22 ms/Frame, 6,8 fps |

Historisch wurden am High-Speed-Port 12,9 ms/Frame (~77 fps, ~11,9 MB/s) gemessen. Die alte
Aussage „30/60 fps nur am High-Speed-Port" ist damit erfüllt: die Grenze lag in der
Full-Speed-Leitung, nicht im Binding. Die frühere Vermutung, LGS erreiche 25 fps nur durch
Kompression, Delta-Teilupdates oder On-Device-Rendering, ist hinfällig. Der Benutzer hat die
30-fps-Wiedergabe am Display am 2026-11-19 geprüft und bestätigt.

#### 4.7.5 Sichtbarer LCD-Durchsatz bei Video und Duplication

Videowiedergabe, 10,41-s-Fenster, App lief unverändert:

| Zähler | Delta | Rate |
|---|---|---|
| Video-Bilder (Decoder/Producer) | 274 | 26,3 fps |
| LCD `gesendet` | 69 | **6,63 fps** |
| LCD `übersprungen` | 0 | – |

Anzeige danach: `läuft · 640×352 · Ziel 30 fps · 24–25,0 fps · 1951 Bilder` und
`LCD Frame 141/142 ms · 6,8 fps effektiv · gesendet 707→776 / übersprungen 2893`.

Desktop-Duplication, 12,62-s-Fenster, selber laufender Prozess:

| Zähler | Delta | Rate |
|---|---|---|
| LCD `gesendet` | 89 | **7,05 fps** |
| LCD `übersprungen` | 0 | – |
| `WriteTransferCount` | 13.457.655 Byte | 1.066.646 Byte/s ≈ **6,92 volle Frames/s** |

Anzeige: `LCD Frame 142–146 ms · 7,0 fps effektiv · gesendet 10786→10875`. Ein früheres
10,54-s-Fenster mit aktiver Duplication zeigte 46 gesendete und 76 verworfene Frames
(4,36 fps gesendet, 11,57 fps erzeugt); der Unterschied liegt in der unregelmäßigen Ankunft der
DXGI-Frames.

**Benutzerbeobachtung:** Das LCD zeigt vollständige Bilder, flüssige Bewegungen und mehr als
6 Bilder/s; kein Gestotter bei Videowiedergabe. Die Messung von 6,6–7,1 vollständigen Frames/s
widerspricht „mehr als 6“ nicht. Die 25 fps sind der Videoproduzent, nicht die Anzahl der
154-KB-LCD-Transfers. Der Unterschied zwischen Video und Duplication ist die Kadenz:
`VideoMirror`/`VideoPacer` arbeiten mit Decoder-Timestamps und gleichmäßigen Intervallen,
`ScreenMirror` mit fester Wartezeit (`Math.Max(50, 1000 / fps)`, bei 25 fps also 20 fps) und
DXGI-Ankünften; `LcdDisplay` behält jeweils nur das neueste Bild.

Die CPU-Differenz über 5 s war `g19control=1,453 s`, `LCore=0,047 s`,
`lghub_agent=0,031 s`. Zusammen mit den Handle-Befunden gibt es keinen Beleg für einen zweiten
LCD-Schreiber.

### 4.8 libusbK-Pfad auf `MI_00` – 2026-11-19 (Frames und Helligkeit bestanden)

`MI_00` ist inzwischen ein aktiver libusbK-Knoten (`Status OK`, Dienst `libusbK`, `oem72.inf`):

```text
USB\VID_046D&PID_C229&MI_00\8&4AC32CF&0&0000
\\?\usb#vid_046d&pid_c229&mi_00#8&4ac32cf&0&0000#{f8c9b41e-2bfa-445f-bccc-5f2073b323e7}
```

Zuerst liefen folgende Prüfungen in einer temporären Kopie, ohne die laufende App oder die
Hardware zu verändern:

| Befehl | Ergebnis |
|---|---|
| `dotnet build -c Release` (Temp-Kopie) | Exit 0, 0 Warnungen, 0 Fehler |
| `g19control --render samples\lcd-demo.json` | Exit 0, 8 Widgets |
| `g19control --plugins` | Exit 0, 1 Plugin, 0 Fehler |
| `g19macro selftest` | Exit 0, alle `[ok]` |
| `g19lcd libusbk list` | Exit 0, `vid=046D pid=C229 mi=0 service=libusbK` mit obigem Pfad |
| `g19lcd libusbk info` | Exit 0, `opened: vid=046D pid=C229 ver=0000`, `interface 0 claimed; no transfer was sent` |

Danach wurde die bestehende Instanz geschlossen, der Originalordner neu gebaut (0 Warnungen,
0 Fehler) und `g19control.exe --lcd-libusbk` gestartet. Die App blieb responsive; die
UI-Auslese über UI Automation zeigte:

```text
verbunden · libusbK-Testpfad · vid=046D pid=C229 ver=0000
\\?\usb#vid_046d&pid_c229&mi_00#8&4ac32cf&0&0000#{f8c9b41e-2bfa-445f-bccc-5f2073b323e7}
LCD ok  ·  Beleuchtung ok  ·  G-Tasten ok
LCD Frame 7 ms · 1,0 fps effektiv · gesendet 16 / übersprungen 0
```

Damit ist `UsbK_WritePipe` auf Endpunkt `0x02` am Gerät bestätigt: 16 vollständige Frames, keine
Fehlermeldung, und der Benutzer hat das Bild auf dem LCD visuell bestätigt. Die 1,0 fps sind die
Startereignisse ohne aktive Spiegelung, kein Durchsatzwert.

Anschließend wurde die automatische Pfadwahl eingebaut und erneut gebaut (0 Warnungen, 0 Fehler).
Die Regressionsläufe `--render`, `--plugins`, `g19macro selftest` und `g19lcd libusbk info`
blieben grün. Die App wurde ohne Schalter gestartet (PID 4256); UI Automation zeigte:

```text
verbunden · libusbK-Testpfad (automatisch) · vid=046D pid=C229 ver=0000
LCD ok  ·  Beleuchtung ok  ·  G-Tasten ok
LCD Frame 6 ms · 1,0 fps effektiv · gesendet 9 / übersprungen 0
```

Es gab keine Fehler- oder Getrennt-Meldungen. Damit wählt die App ohne Zutun den libusbK-Pfad,
sobald der LGPBTDD-Knoten fehlt.

**Helligkeit:** Der erste CLI-Versuch lief, während die App Interface 0 bereits geclaimt hatte,
und scheiterte erwartungsgemäß mit `UsbK_ClaimInterface(0) failed (Win32 error 183)`, Exit 1.
Nach dem Schließen der App lieferte `g19lcd libusbk brightness 50` dann `brightness 50: ok=True`,
Exit 0. `UsbK_ControlTransfer` mit `bmRequestType 0x41`, `bRequest 0x0A`, `wLength 1` ist damit am
Gerät bestätigt. Nach dem Neustart der App im Auto-Modus wurde der Slider `Brightness` per UI
Automation von 50 auf 100 zurückgestellt; das Profil zeigte anschließend wieder `LCD 100 %`,
ohne Fehlermeldung. Die App blieb mit auto-ausgewähltem libusbK-Pfad und gesendeten Frames
responsiv.

Nach dem Abschlussbau wurde die App erneut ohne Schalter gestartet (PID 11140); Status
`libusbK-Testpfad (automatisch)`, `LCD 100 %` und gesendete Frames blieben unverändert, ebenfalls
ohne Fehlermeldung.

Der explizite CLI-Befehl `g19lcd libusbk push` wurde weiterhin nicht einzeln ausgeführt; der
Frame-Pfad wurde stattdessen über die App benutzt.

`g19macro recordtest` meldete in derselben Sitzung 14 Fehler, weil kein Fenster in den
Vordergrund geholt werden konnte (Sperrbildschirm oder anderes Programm). Das betrifft den
Low-Level-Hook-Test, nicht den LCD-Transport und ist kein Beleg gegen diese Änderung.

### 4.9 Abnahme-Runde mit dem Benutzer – 2026-11-19

Der Benutzer hat die Liste aus Abschnitt 7 am Gerät abgearbeitet. Die Ergebnisse sind
Rückmeldungen aus dieser Sitzung; sie ersetzen die früheren „offen“-Markierungen in der Tabelle
oben.

**Sicherheitskritische Punkte (zuerst geprüft):**

| Punkt | Ergebnis |
|---|---|
| P19 – Standby/Resume mit Spiegelung, 3× | funktioniert; kein Neustart, LCD kam zurück, Spiegelung lief weiter |
| P34 – Sperren/Entsperren und Benutzerwechsel, 3× | funktioniert; kein Neustart, Bild kam zurück |
| P19/P34 Nachkontrolle | keine kritischen Ereignisse, keine Minidumps, keine Abstürze, keine Neustarts |

**App-Abnahme:**

| Punkt | Ergebnis |
|---|---|
| P8 – Globaler Hotkey | funktioniert; genauer Testzweck blieb unklar |
| P22 – Autostart | funktioniert |
| P24 – Deinstallation | damals nicht möglich, kein Installer vorhanden; heute umgesetzt |
| P26 – Fenster parken | funktioniert |
| P27 – Ebene per G-Taste | funktioniert; Ebenen-Video im Layout wurde ein-/ausgeblendet |
| P28 – Ebenen-Bedingungen | **UI nicht klar genug definiert** – Bedienführung überarbeiten |
| P32 – Tasten-Helligkeit | funktioniert |
| P35 – LGS automatisch beenden | funktioniert; G HUB/G915 blieben unberührt |
| P36 – CPU-Anzeige | funktionierte; Layout 4 existiert in dieser Form nicht mehr |
| M-State-LEDs (Feature `0x05`) | vom Benutzer 2026-11-19 als voll funktionsfähig und korrekt bestätigt, nachdem die HID-Collection `MI_01/COL02` wieder öffenbar war |
| RGB-Farben und Helligkeit (Feature `0x07`) | vom Benutzer 2026-11-19 mit den aktuellen Treibern als in Ordnung bestätigt |
| 30 fps am LCD | vom Benutzer 2026-11-19 am Display geprüft und bestätigt; High Speed und 7 ms/Frame als technische Grundlage (`README.md` „Technische Eigenschaften") |
| Onboard-Lesevorgang | nicht möglich |

**Makro-Tests manuell am Gerät:**

| Punkt | Ergebnis |
|---|---|
| M1 – Down/Pause/Up im Editor | funktioniert |
| M2 – Recorder mit Haltezeit | funktioniert, aber **wichtiger UI-Hinweis fehlt**: während der Aufnahme bleibt die Oberfläche leer; die aufgenommenen Schritte erscheinen erst nach dem Stopp |
| M3 – Gemischte Schritte | funktioniert |
| M4 – Abbruch bei gehaltener Taste | **funktioniert nicht** – Gerätefehler, siehe `docs/KNOWN_ISSUES.md` 2.21 |
| M5 – Toggle | funktioniert |
| M6 – Wiederholung | funktioniert |
| M7 – G-Tasten-Belegung | funktioniert |
| M8 – Ketten | sollte funktionieren, muss aber genauer getestet werden |
| M9 – Kreis-Warnung | funktioniert |

**Dauerbetrieb / Plattform:**

| Punkt | Ergebnis |
|---|---|
| L1 – Dauerbetrieb libusbK | in progress (läuft noch) |
| G1 – G HUB / G915 Dauerbetrieb | schon lange durchgeführt |
| V1 – GIF-/Video-Dauerbetrieb | schon lange durchgeführt |
| Windows 10 | funktioniert (vom Benutzer gemeldet) |

**G-Tasten-Zuordnung:** Der Benutzer meldete einen Konflikt (`G6 ist G11 im Programm`). Eine
Neumessung am 2026-11-19 bestätigte einen echten Fehler in `G19KeyMap`: die alte Tabelle stammte
aus einem Durchlauf mit falscher Drückreihenfolge. Sie wurde korrigiert (siehe 4.10). M1–M3 waren
davon nicht betroffen und bleiben unverändert.

**Offen aus dieser Runde:** M4 (Gerätefehler), M8 (genauer testen), P28 und M2 (UI-Klarheit),
L1 (Dauerbetrieb) und P24 (damals kein Installer, heute umgesetzt); die Sichtprüfung von `Einstellungen` im App-KeyLog
steht ebenfalls noch aus (4.11). Onboard-Lesen und der kontrollierte Muster-Test wurden am selben
Tag nachgeholt und bestanden (4.13/4.14).

### 4.10 G-Tasten-Neumessung – 2026-11-19 (Bit-Zuordnung korrigiert)

Der Benutzer meldete `G6 ist G11 im Programm`. Zur Klärung wurde die App kurz geschlossen und
`g19hid keys --seconds 300` als Roh-Logger gestartet (HID-Report `0x02` auf `C229 MI_01/COL02`;
der WinUSB-Pfad war in dieser Sitzung nicht öffenbar). Der Benutzer drückte die **physischen**
Tasten G1–G12 der Reihe nach, jede einzeln mit Loslassen. Ausgabe (gekürzt um die `up`-Zeilen):

```text
09:31:35.799  DOWN  mask=0x0001
09:31:36.546  DOWN  mask=0x0002
09:31:37.146  DOWN  mask=0x0004
09:31:37.766  DOWN  mask=0x0008
09:31:38.498  DOWN  mask=0x0010
09:31:39.158  DOWN  mask=0x0020
09:31:39.958  DOWN  mask=0x0040
09:31:40.619  DOWN  mask=0x0080
09:31:41.207  DOWN  mask=0x0100
09:31:41.847  DOWN  mask=0x0200
09:31:42.459  DOWN  mask=0x0400
09:31:43.047  DOWN  mask=0x0800
```

Der Benutzer bestätigte: „1. Taste G1, 2. Taste G2 usw., 9. Taste G9." Damit ist die Zuordnung
**Bit 0–11 = G1–G12** eindeutig. Die bisherige Tabelle (Bits 0–5 = G1/G3/G5…, Bits 6–11 =
G2/G4/G6…) ging auf einen älteren Durchlauf mit falscher Drückreihenfolge zurück und war falsch:

| Maske | alt (falsch) | neu (korrekt) |
|---|---|---|
| `0x0020` | G11 | **G6** |
| `0x0100` | G6 | **G9** |
| `0x0400` | – | **G11** |

`G19KeyMap.FromBit`/`ToBit` und `docs/TESTING.md` sind entsprechend geändert. M1–M3
behalten Bits 12–14 (`0x1000`/`0x2000`/`0x4000`); M2 `0x2000` war am 2026-11-18 bereits
unabhängig bestätigt und wurde vom Benutzer ausdrücklich als korrekt bestätigt („M-Tasten waren
immer korrekt und brauchen keine Korrektur").

**Hardware-Gegenprobe nach der Korrektur:** Build 0/0, `--render`, `--plugins`, `g19macro selftest`
grün. App ohne Schalter gestartet (PID 4348), Status `libusbK-Testpfad (automatisch)`, `LCD ok ·
Beleuchtung ok · G-Tasten ok`, keine Fehlermeldung. Der Benutzer drückte G1, G6, G9 und G12; das
KeyLog zeigte per UI Automation:

```text
G6  down  mask=0x0020
G9  down  mask=0x0100
G11 down  mask=0x0400
G12 down  mask=0x0800
```

Damit ist die korrigierte Zuordnung am Gerät bestätigt.

### 4.11 LCD-Navigationstasten über `MI_00`/`0x81` – 2026-11-19 (gemessen und dekodiert)

Der SDK-Kanal aus 4.6/4.7.3 war nach dem WinUSB-Binding auf `MI_01` weggefallen, die drei
direkten Wege aus 4.3/4.4 waren negativ. Ein erster Lesversuch mit 32-Byte-Puffer lieferte keine
Pakete. Die Deskriptorprobe über `g19lcd libusbk descriptors` zeigte am bereits libusbK-gebundenen
`MI_00`:

```text
Device-Descriptor (18 Bytes): 12010002000000406D0429C2230001050001  bcdUSB=0200
  IF#0 alt=0 eps=2 class=FF/00
    EP 0x81 attr=03 max=2 interval=7
    EP 0x02 attr=02 max=512 interval=1
```

`0x81` ist Interrupt-IN mit **2 Byte** Maximalpaket; der 32-Byte-Puffer war zu groß. `libg19`
verwendet ebenfalls einen 2-Byte-Transfer. Ein weiterer Treiberwechsel war **nicht** nötig; es
wurden keine Bindings geändert. `MI_01` hat nur `0x83` und bleibt HidUsb.

**Vorgehen:** Die App wurde für die Messung geschlossen (ein libusbK-Handle ist exklusiv, sonst
`Win32 error 183`), `g19lcd libusbk lcdkeys --out …` gestartet und der Benutzer drückte die acht
Tasten in der vorgegebenen Reihenfolge, jeweils einzeln mit kurzem Loslassen. LCore/LGS waren
dabei nicht aktiv.

**Rohprotokoll** (`C:\Users\DeLuXX-Haupt\AppData\Local\Temp\opencode\lcdkeys-20261119.txt`;
Bytes in Ausgabereihenfolge):

| Zeit Druck | Roh | Zeit Los | Roh | Taste |
|---|---|---|---|---|
| 10:30:20.535 | `8080` | 10:30:20.663 | `0080` | Hoch |
| 10:30:21.243 | `4080` | 10:30:21.363 | `0080` | Runter |
| 10:30:21.783 | `2080` | 10:30:21.943 | `0080` | Links |
| 10:30:22.583 | `1080` | 10:30:22.695 | `0080` | Rechts |
| 10:30:23.115 | `0880` | 10:30:23.235 | `0080` | OK |
| 10:30:23.763 | `0480` | 10:30:23.823 | `0080` | Menü |
| 10:30:24.263 | `0280` | 10:30:24.415 | `0080` | Zurück |

**Einstellungen** wurde in einem zweiten Lauf gemessen
(`C:\Users\DeLuXX-Haupt\AppData\Local\Temp\opencode\lcdkeys-settings-20261119.txt`), weil der
SDK-Kanal dafür nie eine Maske lieferte (LCore schaltet auf die Programmansicht um):

| Zeit Druck | Roh | Zeit Los | Roh | Taste |
|---|---|---|---|---|
| 10:45:51.851 | `0180` | 10:45:52.015 | `0080` | Einstellungen |

**Abgeleitete Zuordnung** (ausschließlich aus diesen Paketen, nicht aus SDK-Masken):

| Taste | Byte 0 | Bit im Little-Endian-u16 |
|---|---|---|
| Hoch | `0x80` | 7 |
| Runter | `0x40` | 6 |
| Links | `0x20` | 5 |
| Rechts | `0x10` | 4 |
| OK | `0x08` | 3 |
| Menü | `0x04` | 2 |
| Zurück | `0x02` | 1 |
| Einstellungen | `0x01` | 0 |
| alle los | `0x00` | – |

Byte 1 ist in allen 16 Paketen konstant `0x80`. Als Little-Endian-u16 gelesen liegt dieses
Markierungsbyte in Bit 15 und fällt beim XOR zweier aufeinanderfolgender Reports heraus; die
Bits 0–7 sind die Tastenübergänge. Die SDK-Masken aus 4.6 (`Hoch=0x1000`, `OK=0x0400`, …) sind
eine **andere** Nummerierung und werden dafür nicht verwendet. `G19KeyEvent.Mask` trägt im
libusbK-Pfad den rohen 2-Byte-Report.

**Umsetzung und Prüfung:**

| Prüfung | Ergebnis |
|---|---|
| `LcdNavKeyMap` / `LcdNavKeyDecoder` in `G19KeyMap.cs` | Zuordnung wie oben; Down/Up aus Report-Änderung |
| `LibusbKDevice.StartNavKeyMonitor` | Hintergrundleser auf `0x81`, derselbe geclaimte Handle wie die Frames; `UsbK_AbortPipe` zum sauberen Stopp |
| `G19Device.HasLcdNavKeys`, `StartKeyMonitor(includeLcdNavKeys: …)` | Aktiv nur ohne LCore-SDK, damit keine doppelten Ereignisse entstehen |
| `g19lcd libusbk lcdkeys --verify` | 16 gespeicherte Pakete durch den Produktivdekoder geschickt: 16 Ereignisse inkl. `LcdSettings`, PASS |
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler |
| App-Neustart nach Settings-Erweiterung | PID 26124, ohne Fehlermeldung gestartet |

Der Dekoder ist damit deterministisch gegen die gemessenen Pakete geprüft. Die sieben ursprünglichen
Tasten wurden im laufenden App-KeyLog vom Benutzer als korrekt bestätigt; für die neu ergänzte
Settings-Taste steht die Sichtprüfung im KeyLog noch aus.

### 4.12 Makro-G-Tasten ohne parallele F-Taste – 2026-11-19 (gemessen und verifiziert)

**Problem:** Ohne LGS meldet die G19 zusätzlich zur Vendor-Collection `C229 MI_01/COL02` auch
über die Standard-Tastatur-Collection `C229 MI_01/COL01`. Ein Druck auf G11 löste im aktiven Profil
das Makro und gleichzeitig F11 aus. Gewünscht: F1–F12 nur dort unterdrücken, wo ein Makro auf dem
G-Key liegt; bei leerer Belegung soll die F-Taste wie bisher durchgehen.

**Quellerkennung:** Zwei parallele Mitschnitte (`g19hid keys` und `g19hid rawin`) mit
`C:\Users\DeLuXX-Haupt\AppData\Local\Temp\opencode\gkey-vendor-20261119.txt` und
`gkey-rawin2-20261119.jsonl`:

| Vendor-Report | F-Taste (Raw Input) | Versatz |
|---|---|---|
| `11:00:09.703  G11 DOWN mask=0400` | `11:00:09.719  C229/MI01 F11 down` | +16 ms |
| `11:00:09.822  G11 up` | `11:00:09.831  C229/MI01 F11 up` | +9 ms |
| `11:00:10.622  G12 DOWN mask=0800` | `11:00:10.631  C229/MI01 F12 down` | +9 ms |
| `11:00:10.743  G12 up` | `11:00:10.751  C229/MI01 F12 up` | +8 ms |

Der Low-Level-Hook sieht für die G19-F-Taste denselben VK, denselben Scancode (`0x57`/`0x58`) und
dieselben Flags wie für die normale F-Taste der Haupttastatur `C228 MI_00`; `ExtraInfo` ist ebenfalls
0. `WM_INPUT` liefert zwar das Gerät, kommt aber erst **nach** dem Low-Level-Hook an und kann das
Ereignis nicht mehr zurückhalten. Die Unterdrückung nutzt deshalb den gemessenen zeitlichen
Zusammenhang: Der Vendor-Report armt vor dem Dispatch sofort einen Guard für die passende F-Taste.
Der Hook schluckt nur dieses eine, nicht injizierte VK – Down, Auto-Repeat und das zugehörige Up.
Ein Makro darf weiterhin selbst F-Tasten senden (`LLKHF_INJECTED` bleibt unangetastet).

**Geräte-Abnahme nach dem Build:** Die App wurde mit dem neuen Build neu gestartet (PID 1828,
ohne Startparameter). Profil M3 hatte G12 = `macro:K2` und G11 = `layer:toggle:Ebene 2`. Der Benutzer
drückte in dieser Reihenfolge G12, normale F12, G11, normale F11. Raw Input
(`C:\Users\DeLuXX-Haupt\AppData\Local\Temp\opencode\gkey-verify-20261119.txt`):

| Zeit | Gerät | Ereignis | Bewertung |
|---|---|---|---|
| 11:04:48.269 | `C228/MI00` | F12 down/up | normale F12 – muss ankommen ✅ |
| – | `C229/MI01` | F12 | **fehlt** – G12-Makro hat kein F12 ausgelöst ✅ |
| 11:04:49.432 | `C229/MI01` | F11 down/up | G11 ohne Makro – wie gewünscht unverändert ✅ |
| 11:04:50.725 | `C228/MI00` | F11 down/up | normale F11 – muss ankommen ✅ |

**Weitere Prüfungen:**

| Prüfung | Ergebnis |
|---|---|
| `G19KeyMap.ToFunctionKeyVirtualKey`/`FromFunctionKeyVirtualKey` | G1→F1 … G12→F12; M-/LCD-Tasten → 0; im `g19macro selftest` abgedeckt |
| `GKeyFunctionKeyGuard` | pro F-Taste eigener Zustand; 2 s Halte-Timeout, 150 ms Release-Timeout; Only-Down-Schutz gegen hängende Tasten |
| Dauerhafter Hook | ab `Loaded` installiert, in `OnClosed` entfernt; Profil-Sprung-Modus nutzt denselben Hook |
| Benutzer-Sichtprüfung | G12 führte das Makro weiterhin normal aus; M2 → `3` (Profil-Sprung) funktionierte wie vorher |
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler |
| `--render`, `--plugins`, `g19macro selftest`, LCD-Decoder-`--verify` | Exit 0, alle Prüfungen grün |

### 4.13 Onboard-Speicher erneut gelesen – 2026-11-19 (read-only)

Voraussetzung: `g19control` war für die Dauer der Proben geschlossen (PID 1828 wurde sauber
beendet), `C229 MI_01/COL02` war über `HidUsb` öffenbar. Es gab **keinen** Treiberwechsel, kein
Erase, kein Commit und keine Daten-Schreiboperation. Der Aufruf erfolgte aus dem
`bin\Release\net10.0-windows`-Verzeichnis von `G19Control.HidSpy`; ein vorheriger Versuch mit
absolutem DLL-Pfad scheiterte an der PowerShell-Argumenttrennung und erreichte das Gerät nicht.

| Zeit (MEZ) | Befehl | Exit | Kurzausgabe |
|---|---|---:|---|
| 12:05:00 | `g19hid list` | 0 | 5 Collections; `C229 MI_01/COL02` mit `in=4`, `feat=258`, `inIds=[02]` |
| 12:05:01 | `g19hid features --all-ids --pid C229` | 0 | `FEAT 01` = `3A..45`, `04` = `04 00 00`, `05` = `05 00`, `06` = `06 00 FF…`, `07` = `07 FF 00 FF`, `08` = `08 6E FF 6E` |
| 12:05:02 | `g19hid pages --count 300 --pid C229` | 0 | `page counter wrapped: 255 -> 0`; `256 page(s) read, numbers 0..255, wraps=1, used=0`; `capacity: 256 page(s) × 256 B = 65536 B (64 KiB)` |
| 12:05:14 | `g19hid pages --count 8 --start 0 --pid C229` | 0 | `read pointer -> page 0`; `8 page(s) read, numbers 0..7, wraps=0, used=0` |
| 12:05:15 | `g19hid pages --count 8 --start 255 --pid C229` | 0 | `read pointer -> page 255`; `255 -> 0`; `8 page(s) read, numbers 0..255, wraps=1, used=0` |

Stderr war bei allen fünf Läufen leer. Der Release-Build unmittelbar davor meldete
0 Warnungen, 0 Fehler. Die beiden `--start`-Läufe setzen nur über Feature `0x04 02 <page> 00`
den Lesezeiger; sie beschreiben keinen Speicherinhalt.

**Abweichung zur Baseline 2026-10-28:** Damals standen `252 page(s) read` in der Notiz, jetzt
`256 page(s) read`. Die Geräteaussage ist identisch: voller 8-Bit-Adressraum, Wrap `255 → 0`,
alle Seiten `FF`, also `used=0`. Die heutige Zählung ist die vollständigere; frühere Läufe
brachen wohl eine Runde später ab. `FEAT 05`/`07` zeigen den Zustand nach App-Ende (`LEDs aus`,
`FF 00 FF`) und sind nicht als Protokolländerung zu lesen.

### 4.14 Kontrollierter Onboard-Muster-Test mit Live-LCD – 2026-11-19

Ziel war **kein** LGS-kompatibles Image und kein Superblock, sondern nur der Nachweis, dass die
vorhandene `C229 MI_01/COL02` eine einzelne dokumentierte Seite schreiben und fehlerfrei
zurücklesen kann. Zielbereich war ausschließlich **Seite 254 in der oberen Speicherhälfte**
(`04 01 03 00`; damals als „Sektor 3“ bezeichnet, siehe aber Abschnitt 4.15).
Geschrieben wurden nur die Muster `00`, `FF`, `01`, `55`, `AA` und `INC` (`00..FF`); keine
Profil-, Makro- oder Layout-Daten. Vor jedem Muster wurde die obere Hälfte gelöscht, danach wurde
die Seite beschrieben, committet und zurückgelesen. Es gab keinen Treiberwechsel, kein Admin,
keinen zweiten Handle in der App und keine Änderung an `MI_00`/`MI_01`.

**Vorlauf:**

| Prüfung | Ergebnis |
|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler, alle sieben Projekte |
| Sample-Plugin nach `%APPDATA%\G19Control\plugins` kopiert | `G19Control.SamplePlugin.dll`, 15360 Byte |
| `g19control.dll --plugins <plugins>` | 2 Plugin(s), 0 Fehler: `Speichertest (Plugin)`, `Beispiel`; PNGs gerendert |
| App-Start ohne Schalter | PID 32224, 12:34:14 MEZ; `LCD ok · Beleuchtung ok · G-Tasten ok` |

Die Plugin-Seite `Speichertest (Plugin)` erhält nur einen `LcdRenderContext`-Snapshot. Sie zeigt
Muster, Phase, Heartbeat, `PASS`/`FAIL` je Zeile und das Gesamt-`PASS`/`FAIL`; sie besitzt keinen
`Core`-Handle und kann selbst nichts schreiben. Als Fallback ist die eingebaute Seite
`Speichertest` registriert. Das headless gerenderte Belegbild liegt unter
`%APPDATA%\G19Control\plugins\Speichertest (Plugin).png`.

**Erster Lauf – FAIL, Ursache analysiert:** Der Knopf wurde um 12:31:57.320 MEZ per UI Automation
ausgelöst. Die Statuszeile meldete nach einem Sekundenintervall:

```text
Onboard-Test FAIL · 00: FAIL Byte 0: FF | 01: FAIL Byte 0: FF | 55: FAIL Byte 0: FF
```

Das war der Auszug der ersten drei Fehlerzeilen: Die Seite blieb nach dem Write gelöscht (`FF`).
Die erste Implementierung hatte die Seitendaten mit einem `0x04`-Header gesendet. Nach App-Ende
wurden die Schreibkommandos mit `g19hid` isoliert nachgemessen (App geschlossen, Exitcode immer 0):

| Befehl (Auszug) | Beobachtung |
|---|---|
| `setfeature 04 01030000 --pid C229` | `set=True`, danach `used=0` (Erase wirkt; `03` wählt die obere Hälfte, nicht „Sektor 3“) |
| `setfeature 04 02FE0000<253×00> --pid C229` und Varianten `00..0F` als Subbefehl | `set=True`, aber Seite bleibt `FF`; `04` übernimmt keine Nutzdaten |
| `setfeature 06 FE<256×00> --pid C229` | `set=True`, danach `page 254 USED first= 0 00 00 …` |
| `setfeature 04 03000000 --pid C229` | `set=True`, Daten bleiben lesbar |
| erneutes `setfeature 04 01030000 --pid C229` | wieder `used=0` |

Damit ist gemessen: Feature `0x04` trägt nur `01 <half>`, `02 <page>` und `03` (Commit); die
256 Datenbytes gehören in Feature `0x06` als `<page> + 256 B`. Die spätere Feinuntersuchung
(Abschnitt 4.15) hat gezeigt, dass `<half>` mit `00` die untere und mit jedem nonzero-Wert die
obere Hälfte meint. `docs/TESTING.md` ist entsprechend korrigiert.

**Korrigierter Lauf – PASS:** Nach Neubau (0/0), erneutem Plugin-Kopieren und App-Start um
12:34:14 MEZ wurde `Onboard-Test` um **12:34:23.225 MEZ** per UI Automation ausgelöst. Die
Statuszeile lautete von `t+1s` bis `t+12s` unverändert:

```text
Onboard-Test PASS · Seite 254
```

Alle sechs Muster waren `PASS`; jeder Zyklus Erase → Pointer → Write → Commit → Read-back
vergleich 256/256 Bytes. Die App blieb während des Laufs und danach ohne Crash, Absturz oder
Fehlermeldung aktiv; die untere Statuszeile blieb `LCD ok · Beleuchtung ok · G-Tasten ok`.
Zur abschließenden Sichtprüfung wurde derselbe Lauf um **12:42:34 MEZ** wiederholt: erneut
`Onboard-Test PASS · Seite 254`, Plugin-Seite aktiv, Status unverändert `LCD ok · Beleuchtung ok ·
G-Tasten ok`.

**Post-Read nach App-Ende:**

```text
g19hid pages --count 64 --start 192 --pid C229
  read pointer -> page 192
  page 254 USED first=  0 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 11 12 13 14 15 16 17
  64 page(s) read, numbers 192..255, wraps=0, used=1
exit=0
```

Innerhalb des gelesenen Bereichs war nur die Scratch-Seite 254 beschrieben; der Rest der oberen
Hälfte blieb `FF`. Der letzte Inhalt entspricht `INC`. Die Musterdaten sind ausdrücklich **kein**
Profil.

**Ergebnis:** Go für den kontrollierten Muster-Schreib-/Lesetest mit Live-Anzeige. Nicht geprüft
sind Langzeitpersistenz über Stromausfall/Replug, Superblock, eigenes G19Control-Format samt Loader
sowie die Bedeutung von `0x08`. Die Adressgrenze bei 256 Seiten/64 KiB wird als Arbeitsgröße
übernommen; eine größere Kapazität wird ohne Hinweis nicht angenommen. Aus diesem Test wird kein
Onboard-Profilformat abgeleitet.

### 4.15 Erase-Granularität des Onboard-Speichers – 2026-11-19

Abschnitt 4.14 ging noch von 64 Seiten = 16 KiB pro „Sektor“ aus. Eine anschließende
Messreihe mit entbehrlichen Markerseiten in allen vier 64-Seiten-Bereichen hat diese Deutung
widerlegt. Das vollständige Protokoll inklusive Rohdaten liegt unter
`docs/research/onboard-erase-granularity.md`; die wichtigsten Messwerte:

| Befehl | Gemessene Wirkung |
|---|---|
| `04 01 00 00` | löscht Seiten 0–127 (32 KiB) |
| `04 01 XX 00`, `XX ≠ 00` | löscht Seiten 128–255 (32 KiB) |
| `04 01 XX YY ZZ`, `YY/ZZ` beliebig | gleiche Wirkung wie ohne `YY/ZZ` |
| `04 00 00 00`, `04 02 …`, `04 03 00 00`, `04 04 00 00`–`04 1F 00 00` | kein Erase |

Subbefehl `01` ist der einzige Erase-Befehl; das Ziel hängt nicht vom gesetzten Read-Pointer ab.
Die kleinste reproduzierbar nachgewiesene Erase-Einheit ist damit **32 KiB pro Hälfte**, nicht
16 KiB pro Sektor. Die App war während der Messungen geschlossen; es gab keinen Treiberwechsel,
kein Admin und keine Codeänderung. Nach der Messung wurden alle Marker gelöscht und Seite 254
bytegenau auf `00 01 … FF` zurückgesetzt; der finale Read-back zeigt nur diese eine `USED`-Seite.

Ergänzend wurde das seitenweise Überschreiben ohne Erase direkt nachgewiesen: Seite 64 wurde mit
`AA`, `55` und `33` beschrieben, während die Nachbarseite 65 als Marker unverändert blieb. Alle
zwölf 256-Byte-Vergleiche waren korrekt; danach wurde die untere Hälfte gelöscht und der
Ausgangszustand erneut verifiziert. Rohdaten:
`docs/research/captures/onboard-page-rewrite-2026-11-19/`.

### 4.16 Profiles-to-Go: erster echter Container auf der G19 – 2026-11-19

Ziel war der erste Schreibzugriff des eigenen Containers auf die echte G19, mit Pflicht-Backup,
vollständigem Read-back und bytegenauer Verifikation. Die App war geschlossen; es gab keinen
Treiberwechsel, kein Admin und keine Änderung an `MI_01`.

**Ausgangszustand (read-only):** `g19macro containerread` las 65.536 Bytes. Belegt war nur
Scratch-Seite 254; auf Seite 0 und 128 stand kein gültiger Header
(`Magic does not match G19CTP01`). Bytegenaue Ausgangssicherungen:

- `%APPDATA%\G19Control\recovery\onboard-before-profiles-20261119-164120.bin`
- `%APPDATA%\G19Control\recovery\onboard-before-apply-20261119-165300.bin`

Dabei fiel ein echter Transportfehler auf: `HidOnboardMemoryAccess.TryReadImage` las alle Seiten,
wies das Ergebnis aber nie dem `out`-Parameter zu und meldete trotzdem Erfolg. Die Fake-Transport-
Selbsttests hatten das nicht gesehen. Korrektur: `image = result;` vor dem Rückgabewert.

**Host-Export:** `g19macro containerexport` erzeugte ein A/B-Abbild der Generation 1 mit drei
Profilen. Zwei Größenmaßnahmen waren nötig, weil die echten Hostdaten sonst 134.912 Bytes
brauchten:

1. Jedes Profil enthält nur die von ihm tatsächlich gebundenen Makros inklusive
   `NextMacroId`-Kette, nicht die komplette Bibliothek. Das 1.375-Schritte-Recording `K4`
   (rund 325 KB JSON) wird dadurch nicht in jedes Profil kopiert.
2. Die Makro-Schritte werden kompakt serialisiert: Nur vom Modellstandard abweichende Felder
   werden geschrieben; die Deserialisierung ergibt dank derselben Defaults wieder das gleiche
   Modell.

Ein 320×240-PNG (`baumalpha.png`) überschritt zusammen mit den Profilen weiterhin die 64 KiB.
Der Export wiederholte sich deshalb ohne eingebettete Medien und meldete das ausdrücklich:
Profile, Makros und Layouts sind vollständig enthalten, die drei Medienpfade bleiben extern.
Ergebnis: A/B, Generation 1, 65.536 Bytes, drei Profile, `K4` mit zwei weiteren Makros.

**Trockenlauf:** `g19macro containerprovision ABBILD` lief die vollständige Zustandsmaschine
gegen einen `PreviewMemory`-Wrapper mit dem echten Geräteinhalt: Backup, Erase Hälfte 1, Slot B,
Header zuletzt, Commit, Read-back, Invalidieren Seite 0, Slot A, vollständiger Read-back und
Loader-Auswahl. Es gab keinen Geräteschreibzugriff; die anschließende read-only Kontrolle zeigte
weiterhin nur Seite 254.

**Echter Schreibzugriff:** `g19macro containerprovision ABBILD --apply` schrieb zuerst die
bytegenaue Sicherung
`%APPDATA%\G19Control\recovery\onboard-before-profiles-apply-20261119-165500.bin` und danach den
Container. Alle Schritte endeten mit `OK`; der Rollback-Pfad wurde nicht benötigt.

**Unabhängige Verifikation:** Ein separater `g19macro containerread` nach dem Schreiben meldete:

```text
Seiten belegt: 46 (0,1,3,4,5,6,7,8,9,10,11,12,13,14,15,16,…)
Gültiger Container: Modus AB, Generation 1, UUID 11112222-3333-4444-5555-666677778888
Profile: 3 · Ressourcen: 0
         Standard · 0 Makros
  ACTIVE Arbeit · 0 Makros
         WICHSMODUS · 3 Makros
```

Der SHA-256 des Geräte-Read-backs ist identisch mit dem Zielabbild:
`7CAFC9806A4A651BBFDED325923C768BB55A744462FE57BDE2D643829902C9D7`.

**Headless vor dem Gerätelauf:** Release-Build 0 Warnungen/0 Fehler;
`g19macro containertest` 148/148 PASS, darunter neue Provision-Prüfungen für A/B-Reihenfolge
(Hälfte 1 zuerst, Seite 0 zuletzt), bytegenaues Backup, Abbruch bei bereits gültigem Container,
Ablehnung eines ungültigen Ziels und Rollback nach simuliertem Schreibfehler.

**Nicht geprüft:** Langzeitpersistenz über Stromausfall/Replug, Verhalten eines zweiten
Geräts, `0x08`, sowie das Laden der externen Medien auf einem anderen Rechner. Der Gerätelauf
belegt Format, Schreibreihenfolge, Commit, Read-back und Byte-Gleichheit, nicht die
Dauerhaftigkeit über einen Stromausfall.

## 5. Regressionsliste für Änderungen

Nach jeder Änderung mindestens:

- [ ] Build 0/0.
- [ ] `--render` mit `Standard.json` → Exitcode 0, mehrere Widgets, mehrere Farben.
- [ ] `--render` mit `samples\lcd-demo.json` → Exitcode 0 (Ebenen, Laufschrift, Verlauf, Blinken).
- [ ] `--plugins` → Exitcode 0, 0 Fehler.
- [ ] `--gif` mit einer Datei, die Disposal 2 und Transparenz nutzt → Exitcode 0, Frames ohne Schwarz.
- [ ] `g19macro video DATEI --play 5` → Faktor ≥ 0,9, Zielrate plausibel.
- [ ] `g19macro selftest` → alle `[ok]` (196 Prüfungen, inkl. Layout-Felder, Overlay-Geometrie, Tasten, Audio-Sync, Tastenwiederholung, `SeekGate` mit `Anchor`/`Continuous`, Dunkelbild-Guard, LCD-Entprellung und `Bgra32`-Packung des Farbrads). Headless, 196/196 mit Exit 0 (2026-11-26).
- [ ] `g19macro securitytest` → alle `[ok]` (7 Prüfungen: Prozessstart-Ziele und Layout-Dateinamen, ohne Gerät und ohne synthetische Eingaben).
- [ ] `g19macro shimtest` → 111 `[ok]`, 0 Fehler, `Shimtest bestanden.`, Exitcode 0. Gerätefrei und nicht mit `selftest` identisch; bei Capability-/Shim-Änderungen Pflichtprüfung. Enthält Overlay-Theme mit Alpha-Blending, zwei gleichzeitige Backends mit Vordergrund-Gating, `Repaint()`, die komplette Applet-Ausgabe als Layerquelle, den begrenzten Bildausschnitt und den Rückfall bei leerem Ausschnitt.
- [ ] `g19macro layereventtest` → 65 `PASS`, 0 `FAIL`, `Layer-/Ereignis-Test bestanden.`, Exitcode 0. Gerätefrei; Pflichtprüfung bei Änderungen an Layern, Hintergrunderkennung und Compositing.
- [ ] `g19macro stateenginetest` → 39 `PASS`, 0 Fehler, `State-Engine-Test bestanden.`, Exitcode 0. Bei Änderungen an `Core/StateEngine`, `App/Rules` oder registrierten Capabilities Pflichtprüfung.
- [ ] `g19macro ipctest` → 46 `[ok]`, 0 Fehler, `IPC-Test bestanden.`, Exitcode 0. Enthält Configure+Tastenmaske im selben Frame, Loslassen/leere Maske, Settings ohne SDK-Maske, Client-PID-Erkennung, Applet-Ende, Idempotenz der Session-Bereinigung, eine Session pro PID und den exakten Request-Code in `Close`/`Disconnect`-Antworten.
- [ ] `g19macro pluginapitest` → 130 `[ok]`, 0 Fehler, `Plugin-API-Test bestanden.`, Exitcode 0. Bei Änderungen an `LcdSdk`, `PluginRuntime`, `PluginDataStore`, `PluginScreen`, Python-Brücke, Audio-Host oder `MainWindow`-Eingabe-/Renderpfad Pflichtprüfung.
- [ ] `tests\native\lgs-shim-bridge\run-native-proof.ps1` → `Fremdprozess-Test bestanden: 0 Fehler`, Exitcode 0, echtes Frame über libusbK; nur mit freiem Display und ausdrücklicher Hardwarefreigabe ausführen.
- [ ] `g19macro seektest DATEI --seconds 10` für MP4 und AVI → Dauer > 0, `Bewertung: ok`.
- [ ] `g19macro seektest DATEI --seconds 10 --hold 6` → `Dauerseek:` meldet neue Bilder und eine fortlaufende Position, `Bewertung: ok`; `geprüft` zählt **jedes** neue Bild (nicht nur eines je Puls), `schwarz=0` für MP4 und AVI.
- [ ] `g19macro seekprobe DATEI --seconds 2.5 --hold 8` → zeigt `Landung`, `Δ` und `schwarz`-Folgebilder je rohem Sprung. Ein Keyframe-Vorlauf von ~1,9 s im MP4 ist erwartet und kein Fehler; bei der AVI-Testdatei bleiben Landungen ab ~19 s auf dem letzten Bild (Datei-Index).
- [ ] `g19macro sessiontest DATEI --seconds 2` → deutlich mehr als ein Bildwechsel.
- [ ] Betroffenes Format (Profil/Makro/Layout) mit unvollständiger Datei geöffnet.
- [ ] Fehlerfall: Datei fehlt, JSON kaputt, Gerät nicht angeschlossen.
- [ ] Neue Ebenen-/Widget-Felder fehlen in einer unvollständigen JSON-Datei → Standardwerte greifen
      (`HostAudioEnabled=false`, `Volume=70`, `SeekSeconds=10`, Overlay automatisch; im Selftest abgedeckt).
- [ ] Bei Änderungen an Audio/Tasten/Overlay: Release-Build 0/0, `containertest` und `selftest`
      grün; Gerätetests erst nach ausdrücklicher Freigabe.

Nach Änderungen an Gerätekommunikation zusätzlich die Proben aus Abschnitt 3.

## 6. Ergebnis festhalten

Neue Prüfungen werden mit Datum, Befehl und Kurzausgabe in `docs/RELEASE_NOTES_1.0.md` eingetragen. Beispiel:

```text
2026-11-16  build Release            0 Warnungen, 0 Fehler
2026-11-16  g19control --render      Exit 0, 8 Widgets (Demo-Layout)
2026-11-16  g19control --plugins     Exit 0, 1 Plugin, 0 Fehler
2026-11-16  g19control --gif         Exit 0, 3 Frames, Disposal/Transparenz/Interlacing korrekt
2026-11-16  g19macro video --play    Exit 0, 24,1 fps bei Ziel 30, Faktor 1,00
2026-11-16  g19macro selftest        Exit 0, 38/38 ok  (historisch; aktuell 196/196)
2026-11-16  g19macro recordtest       Exit 0, 16/16 ok
2026-11-19  build Release            0 Warnungen, 0 Fehler
2026-11-19  g19macro selftest        Exit 0, 180/180 ok
2026-11-19  g19macro containertest   Exit 0, Containertest: OK
2026-11-19  g19macro seektest DATEI --seconds 10 --hold 6
                                    Exit 0, Bewertung: ok (MP4/AVI)
2026-11-19  g19macro seekprobe DATEI --seconds 2.5 --hold 8
                                    Exit 0 (MP4), AVI: Landung ab ~19 s am letzten Bild
2026-11-19  g19control --render      Exit 0 (Demo und Standard, je 8 Widgets)
 2026-11-19  build Release            0 Warnungen, 0 Fehler
                                     (Ringpuffer, Dunkelbild-Guard, LCD-Entprellung)
 2026-11-19  g19macro selftest        Exit 0, 182/182 ok
 2026-11-19  g19macro containertest   Exit 0, 148 PASS
 2026-11-19  g19macro seektest MP4 --seconds 10 --hold 6
                                     Exit 0, 243 neue Bilder, geprüft=112, schwarz=0
 2026-11-19  g19macro seektest AVI --seconds 10 --hold 6
                                     Exit 0, 158 neue Bilder, geprüft=98, schwarz=0
 2026-11-19  g19macro sessiontest     Exit 0, MP4 54 / AVI 47 Bildwechsel in 2 s
 2026-11-19  g19macro audiocheck      Exit 0, MP4/AVI waveOutWrite 0x00000000
 2026-11-20  build Release            0 Warnungen, 0 Fehler (9 Projekte)
 2026-11-20  g19macro securitytest    Exit 0, 7/7 ok
 2026-11-20  g19macro shimtest        Exit 0, 95/95 ok, Shimtest bestanden.
 2026-11-20  g19macro ipctest         Exit 0, 46/46 ok, IPC-Test bestanden.
 2026-11-20  g19macro containertest   Exit 0, Containertest: OK
 2026-11-20  run-native-proof.ps1     Exit 0, 0 Fehler, echtes LCD-Frame (libusbK)
 2026-11-20  g19macro selftest        Exit 0, 182/182 ok, Selbsttest bestanden.
 2026-11-20  build Release            0 Warnungen, 0 Fehler (Deadlock-Fix Host/IPC)
 2026-11-20  g19macro selftest        Exit 0, 182/182 ok
 2026-11-20  g19macro shimtest        Exit 0, 95/95 ok
 2026-11-20  g19macro ipctest         Exit 0, 46/46 ok
 2026-11-20  g19macro securitytest    Exit 0, 7/7 ok
 2026-11-20  g19macro containertest   Exit 0, Containertest: OK
 2026-11-20  g19control --plugins     Exit 0, 2 Plugin(s), 0 Fehler
```

Keine geschätzten Zahlen, keine „sollte funktionieren“-Einträge. Wenn ein Test nicht lief,
steht das ausdrücklich dabei. Der Selftest ist seit 2026-11-26 headless und reagiert nicht auf
parallele Desktop-Eingaben; der letzte Lauf war mit 182/182 und Exit 0 grün. Alle Werte sind real gemessen;
der Shimtest ist unabhängig davon zuletzt mit 111/111 und Exit 0 belegt (Abschnitt 26, Stand
521576a). Ältere, datierte Abschnitte nennen noch 92/92, 95/95, 39/39 und 62/62 aus früheren
Läufen; die 95/95 aus Abschnitt 9 sind historisch, nicht der aktuelle Stand.

## 7. Offene Abnahme

Die Abnahme am Gerät (Abschnitt 4) ist weitgehend gelaufen. Am 2026-11-16 wurden die Punkte 6,
12, 14, 15, 21, 23, 25, 29 und 30 bestanden. Punkt 19
war damals teilweise bestanden; Punkt 19 und Punkt 34 endeten seinerzeit in einem Neustart des
Rechners. In der Abnahme-Runde vom 2026-11-19 wurden beide Punkte je dreimal wiederholt und
bestanden – ohne Neustart, Minidump oder Absturz (4.9). Ebenfalls bestanden: P8, P22, P26, P27,
P32, P35, P36, die Makro-Punkte M1, M3, M5–M7 und M9, die G/M-Tasten nach der Korrektur (4.10),
die G/F-Tasten-Unterdrückung (4.12), die acht gemessenen LCD-Navigationstasten (4.11) sowie
Windows 10.

**Noch offen:** M4 (Abbruch bei gehaltener Taste – echter Fehler), M8 (Ketten genauer testen),
P28 und M2 (UI-Klarheit), L1 (Dauerbetrieb libusbK) und P24 (damals kein Installer, heute
`g19install.exe`). Der Onboard-Lesevorgang ist am 2026-11-19 nachgeholt und bestanden (4.13); die
frühere Meldung „nicht möglich“ war eine fehlende Ausgabe, kein Gerätefehler. Der kontrollierte
Muster-Schreibtest mit Live-LCD lief ebenfalls erfolgreich (4.14); der erste echte Container-Apply
mit Superblock und A/B ist bestanden (4.16). Offen bleibt nur die Langzeitpersistenz über
Stromausfall/Replug und die Bedeutung von `0x08`. Es gibt keine alten Makro-Dateien und
keine Rückwärtskompatibilitäts-Anforderung; M10 ist deshalb aus dem Prüfumfang entfernt.

**Punkt 37 (funktional abgeschlossen):** LGS und LCore vollständig ablösen. Der SDK-Modus war nur
ein Zwischenschritt aus der Erkennungsphase (4.6/4.7.3) und wird heute nicht mehr verwendet;
`MI_01` läuft über `HidUsb`. G/M-Tasten kommen aus der HID-Collection, das LCD über den
automatisch gewählten Pfad (`LGPBTDD` oder libusbK) und alle acht LCD-Tasten aus `MI_00`/`0x81`
(4.11) – ohne LCore und ohne Treiberwechsel. LGS wird bei Bedarf weiterhin vollständig beendet,
G HUB bleibt unberührt. Die 30-fps-Frage ist geklärt: High Speed, 30 fps am Display (4.7.4).

**Reihenfolge für die nächste Geräterunde:**

1. M4 – Abbruch bei gehaltener Taste reproduzieren und beheben; danach darf keine Taste kleben
   bleiben.
2. M8 – Ketten mit Wiederholungen und Stopp während des Folgemakros genauer prüfen.
3. P28 und M2 – Bedienführung der Ebenen-Bedingungen klarer definieren und einen Hinweis für den
   leeren Recorder-Bildschirm während der Aufnahme ergänzen.
4. L1 – Dauerbetrieb des libusbK-Pfads über Stunden beobachten.
5. Punkt 33 – Sichtprüfung der OSD-Quellenumschaltung über `Einstellungen`; die Tastenmaske selbst
   ist bestätigt (4.11, `docs/KNOWN_ISSUES.md` 2.1b).
6. P24 – Installer und Deinstallation sind bewusst nicht vorgesehen; der Punkt bleibt ohne Test.

### Neue Geräteabnahme: Host-Audio, LCD-Tasten, Overlay (offen)

Die folgende Abnahme ist **ausdrücklich noch nicht am Gerät gelaufen**. Sie ist nur im Release-Build
und headless vorbereitet (`g19macro selftest`: 182/182 inklusive Layout-Roundtrip,
Abschnitt 2.4). Gerätezugriff
und Onboard-Schreibzugriffe bleiben bis zur ausdrücklichen Freigabe gesperrt. Headless vorab
geprüft ist der Ausgabepfad mit `g19macro audiocheck DATEI`: Decoder, `waveOutOpen`,
`waveOutPrepareHeader` und `waveOutWrite` (`0x00000000 (Ausgabe bereit)`, Puffer `WHDR_DONE`).
Ein stummer Ausgabepfad ist damit vom Gerätefehler zu trennen. Zu prüfen ist:

| Nr. | Prüfung | Erwartung |
|---|---|---|
| A1 | Video-Widget ohne `HostAudioEnabled` (oder false) | LCD-Bild wie zuvor, **kein** Host-Audio |
| A2 | `HostAudioEnabled=true` in genau einem Video-Widget | Ton auf dem PC, Bild unverändert auf dem LCD |
| A3 | Mehrere Video-Widgets, nur eines aktiv | ausschließlich das aktive LCD-Ziel gibt Ton aus; kein Doppelton |
| A4 | Video wechseln, Seite wechseln, App stoppen | alte Audioausgabe endet sofort; keine verwaiste Wiedergabe |
| A5 | „Video auf LCD“ mit `Ton auf Host` starten / stoppen, Haken auch während der Wiedergabe umschalten | direkte Datei gibt Ton aus, Haken und Slider wirken sofort, beim Stopp kein Restton; kein Doppelton mit Widget-Audio |
| V1 | Lautstärke 0 / 1 / 70 / 100 im Editor und per LCD-Tasten | 0 = stumm, sofort wirksam, Slider und Tasten teilen denselben Wert |
| V2 | Lautstärketasten mehrfach drücken | Schritt 5 %, Klemmen bei 0/100, Speicherung nach 700 ms ohne `RefreshScreens()` je Tastendruck |
| V3 | Video-Widget mit MP4/AVI auf einer Layout-Seite | Das Bild läuft am Gerät flüssig statt nur das erste Bild zu zeigen; `g19macro sessiontest DATEI --seconds 2` meldet > 5 Bildwechsel ohne LCD-Zugriff |
| K1 | Alle acht LCD-Tasten im Videokontext | Play/Pause/Stop, Lautstärke, Vor/Zurück, Navigation und Seek-Modus wie in `docs/USAGE.md` 11.1 |
| K2 | G-/M-Tasten während Videosteuerung | unverändert wie zuvor, keine Interaktion mit dem Medienpfad |
| K3 | `▲`/`▼` und `◀`/`▶` gedrückt halten – **sowohl bei „Video auf LCD“ als auch im Layout-Widget-Seek-Modus** | erste Wiederholung nach ~0,4 s, danach alle ~0,12 s; Lautstärke läuft weiter, Seek springt weiter; nach Loslassen sofort Schluss; `OK`/`Zurück`/`Menü`/`Einstellungen` nur einmal. Der Widget-Pfad war vor dem `SeekIsActive`-Fix stumm |
| K4 | `▼` (LcdDown) lange halten und loslassen | Lautstärke sinkt alle 120 ms um 5 %; beim Loslassen darf **kein** Play/Pause auslösen (der Rocker prellt durch die Mitte). Der KeyLog zeigt `LcdDown down/up → VolumeDown`; ein dabei entstehender `LcdOk` ist als `Prellen ignoriert` markiert und das Video läuft weiter |
| S1 | Seek-Schritt 10 s (Standard) und abweichend 1/60 s im Layout | Sprung exakt um den konfigurierten Betrag; alte Layouts nutzen 10 s |
| S2 | Seek-Modus an/aus | Sprung nur im aktivierten Modus, eindeutiger Zustand im Overlay |
| S3 | `g19macro seektest DATEI --seconds 10` für das Layout-MP4 und die direkte AVI | Dauer > 0, `Decoder.Seek: True`, Session landet beim Ziel, `Bewertung: ok` |
| S4 | `◀`/`▶` im Seek-Modus dauerhaft halten (Layout-MP4 und direkte AVI) | Das Bild bleibt in Bewegung: mehrere gelieferte Bilder je Sprung, kein Einfrieren durch Flush-before-Frame; Position läuft über den AVI-Seek-Index hinaus weiter (`SkipTo`/`Anchor`); nach Loslassen Ende |
| S5 | Einzelnen Sprung im MP4 auslösen, dann Dauerseek | Keine schwarzen Zwischenbilder: der harte `Flush` verwirft das erste Bild, der Dunkelbild-Guard hält weitere 250 ms; der Widget-Pfad veröffentlicht Bilder aus einem Ringpuffer, damit der Renderer nie ein halb überschriebenes Bild sieht. `seektest --hold 6` meldet `geprüft=112, schwarz=0` für MP4 |
| S6 | Sprung mit `Ton auf Host` / Widget-Audio | Der Ton folgt dem Bild; bei gehaltenem Vorwärtssprung einmalig nach dem Landen, nicht pro Puls |
| O1 | G19 Control starten, kein aktives Video | Kein OSD sichtbar; erst eine Medienaktion oder eine Lautstärkeänderung blendet es ein, danach verschwindet es wieder |
| O2 | Medienaktion auslösen | OSD zeigt passendes Symbol und Tastenlabel; kein Stapeln mehrerer Overlays |
| O3 | Zweite Aktion vor Ablauf | Overlay wird aktualisiert statt gestapelt |
| O4 | ~2,2 s ohne Aktion / Stopp / Seitenwechsel | Die komplette OSD-Leiste verschwindet; kein dauerhafter Rest, kein Zurückfallen auf eine Lautstärkezeile |
| O5 | Windows-Lautstärke extern ändern (Systemregler, andere App) | Bei Quelle „Windows“ oder „Beide“ erscheint das OSD innerhalb von ~400 ms mit dem neuen Wert; Mute zeigt „stumm“ und roten Balken; danach verschwindet es wieder |
| O6 | Overlay-X/Y/Breite/Höhe im LCD-Editor setzen | Explizite Geometrie hat Vorrang: OSD erscheint genau an der 320×240-Position in der angegebenen Größe; leere Felder = globaler unterer Streifen; im Zwei-Zeilen-Modus wird nur die Höhe vergrößert |
| O7 | „Video auf LCD“ und Bildschirmspiegel starten | Beim Start kein Dauer-OSD; nach einer Aktion erscheint es über dem laufenden Bild und verschwindet nach der Dauer auch bei statischem Desktop wieder |
| O8 | Medientasten Lautstärke hoch/runter und Mute | Lautstärke-OSD erscheint; Windows ändert die Systemlautstärke weiterhin (kein Schlucken im Hook) |
| O9 | Medientasten Play/Pause, Stopp, Vor/Zurück | Passendes Medien-OSD, sofern ein Videoziel vorhanden ist; die eigentliche Mediensteuerung in Windows/dem aktiven Player läuft weiterhin parallel |
| O10 | Medientasten während „Video auf LCD“ | Steuerung wirkt auf die direkt gewählte Datei (Pause/Weiter, 10-s-Sprung), das OSD erscheint über dem Bild und verschwindet danach wieder |
| O11 | OSD-Quelle im Hauptfenster auf „Video + Windows“ stellen | Zwei beschriftete Zeilen mit zwei Balken: oben die Video-Lautstärke, unten „Win … %“ |
| O12 | LCD-Taste „Einstellungen“ mehrfach drücken | Quelle wechselt Video → Windows → Beide → Video; Auswahl wird im OSD kurz bestätigt und in `profiles.json` gespeichert |
| O13 | Regler „Einblendung“ auf 0,6 s und 10 s stellen | Aktionsmeldung erscheint kürzer bzw. länger; danach ist das LCD wieder frei |
| O14 | Medientasten-Test: Play/Pause, Vor/Zurück, Mute, Volume-Scroll drücken | Im Tastenprotokoll erscheinen `HOOK VK=0x… scan=0x…` und/oder `APPCOMMAND cmd=…`; die Symbole reagieren; Windows-Funktion bleibt erhalten |
| O15 | OSD-Symbole bei laufender Aktion ansehen | Lautsprecher, Pfeile und Play/Pause sind vollständig und nicht abgeschnitten |

**Stand 2026-11-26:** O5 ist im Release mit der festen Video-Quelle (Windows-Fallback) zu prüfen.
O11 und O13 sind im Release obsolet; in einem Debug-Build sind Quellenauswahl und Dauerregler
weiterhin in der Karte `Anzeige` vorhanden und mit O11/O13 prüfbar. O12 ist in beiden Builds
obsolet: `Einstellungen` wechselt nicht mehr die Quelle, sondern zeigt die aktuelle Ansicht – im
Release Video/3 s, im Debug die gewählte Quelle und Dauer (Nachweis 44).

**Historische Prüflisten (2026-11-17):** Die beiden folgenden Blöcke sind als damaliger
Planungsstand festgehalten. Die Ergebnisse aus 4.9 ersetzen die „noch nicht ausgeführt"-Marker
für M1–M9; offen bleiben nur die oben genannten Punkte.

**Zuletzt ergänzt (2026-11-17): getrennte Drück-/Loslass-Ereignisse.** Die Build-, Selbsttest-
und Recorder-Proben hierfür sind gelaufen und in Abschnitt 2.4/2.5 sowie in `docs/RELEASE_NOTES_1.0.md`
vermerkt. Die folgenden Prüfungen stehen bewusst am Ende und sind noch **nicht** ausgeführt:

8. Editor: `Taste drücken`, `Pause`, `Taste loslassen` sowie `Maustaste drücken`/`loslassen`
   anlegen, bearbeiten, duplizieren, speichern, neu laden und abspielen.
9. Aufnahme: eine Taste und eine Maustaste jeweils mit spürbarer Haltezeit drücken; im Ergebnis
   muss `Down → Pause (gemessene ms) → Up` stehen. Auto-Repeat darf keinen zweiten Down-Schritt
   erzeugen.
10. Freie Kombination: zwischen Down und Up zusätzlich `Maus bewegen`, `Auf Farbe warten` und eine
    `Wenn-Farbe`-Verzweigung einfügen; Reihenfolge und Haltezeit müssen erhalten bleiben.
11. Abbruch: Makro mit gedrückter Taste/Maustaste stoppen; danach darf keine Taste kleben bleiben.

**Zuletzt ergänzt (2026-11-17): Wiedergabeoptionen, G-Tasten-Felder und Ketten.** Die Build-,
Selbsttest- und Recorder-Proben sind gelaufen und in Abschnitt 2.4/2.5 sowie in `docs/RELEASE_NOTES_1.0.md`
vermerkt. Die folgenden Prüfungen stehen bewusst am Ende und sind noch **nicht** ausgeführt:

13. Editor: Toggle an/aus setzen, speichern, neu laden und auslösen. Mit Toggle muss der zweite
    Auslöser stoppen; ohne Toggle muss er von vorn starten. „■ Stop“ muss in beiden Fällen
    funktionieren.
14. Wiederholung: dasselbe Makro nacheinander mit `einmalig`, `x-mal = 3` und `unbegrenzt`
    abspielen. Die Schrittzahl muss 1/3/beliebig bis Stopp sein; bei `unbegrenzt` dürfen nach dem
    Stopp keine Tasten oder Maustasten kleben bleiben.
15. G-Tasten-Belegung: für G1 `macro:K1` mit `x-mal = 3` zuweisen, in `profiles.json` den Eintrag
    unter `MacroBindings.G1` prüfen, Profil wechseln und zurückkehren. Danach eine
    `profiles.json` ohne `MacroBindings` laden – die G-Taste muss die Makro-Einstellung nutzen.
16. Kette: Makro A bekommt Makro B als Folgemakro. Nach A (inklusive seiner Wiederholungen) muss B
    mit **seinen eigenen** Einstellungen starten. Stopp während B muss die ganze Kette beenden.
17. Kreis: A → B → A im Editor auswählen. Die Warnung muss erscheinen; „Nein“ lässt die alte
    Auswahl stehen, „Ja“ setzt `IgnoreCycleWarning`. Eine per Hand ohne Ignorierung erzeugte
    Kreiskette muss den Start mit Meldung verweigern; eine ignorierte Kette muss nach 128 Gliedern
    stoppen.
**Zuletzt ergänzt (2026-11-17): HID-Key-Reader.** Vor dem Fix zeigte die App „G-Tasten ok“, das
KeyLog blieb aber leer; ein parallel gestartetes `g19hid keys` sah denselben G12-Druck. Ursache war
die wiederverwendete, nicht genullte `OVERLAPPED`-Struktur im Overlapped-Read. Der Reader nullt sie
jetzt vor jeder Operation und wertet einen beim Timeout rechtzeitig eingetroffenen Report noch aus.

19. **Am Gerät bestanden:** App neu gestartet, G12 einmal gedrückt. KeyLog zeigt
    `G12 down`/`G12 up`, der Status wechselt auf „Makro … läuft …“, und die gehaltene linke
    Maustaste aus `K2` wird wie unter LGS bis zum zweiten G12-Druck gehalten. Danach ist der
    Status „Makro fertig.“ und die Taste ist losgelassen. Build 0/0, `selftest` 59/59
    (historisch; aktuell 196/196), `recordtest` 16/16.

Es gilt weiterhin: keine Aussage „alles getestet“, nur die belegten Einzelergebnisse oben.

## 8. Gerätefreier Shimtest im Detail (2026-11-20)

`g19macro shimtest` deckt die Kette
`Fremdaufruf → LgsSdkShim → ILgsCompatBackend → Core` ohne angeschlossene G19 ab. Geprüft sind
Registry beziehungsweise Capability-Profile, `DeviceUiPolicy.For(...)`, SDK-Konstanten und
`LcdTextRenderer`, `LogiLcdInit`/`LogiLcdShutdown`, der Applet-Wechsel, Button-Masken, LCD-Ausgabe
und -Eingabe, Beleuchtung und M-LEDs, Callback/Reconnect/Dispose über `FakeLgsCompatBackend`,
`Unsupported`-Fehler sowie die Exporttabelle mit genau acht Einträgen.

```text
[ok]   Capability-Profile und UI-Policy
[ok]   SDK-Konstanten und Textrenderer
[ok]   Init/Shutdown und Applet-Wechsel
[ok]   Button-Masken und LCD-Ausgabe
[ok]   Beleuchtung, LEDs und Fehlerfälle
[ok]   Exporttabelle: 8 Einträge
[ok]   LGS-Auto-Stop schont Shim-Applets
...
95 Prüfungen, 0 Fehler
Shimtest bestanden.
```

**Nicht durch diesen gerätefreien Test abgedeckt:** echte Hardware- und Onboard-Schreibzugriffe,
C228/C232/G29 am Gerät und ein Hardware-`ConnectionLost`. Der Logikpfad von `ConnectionLost` ist
dagegen über den Fake-Backend geprüft. Der Fremdprozessnachweis und der echte Display-Schreibvorgang
folgen in 8b. Details in `docs/KNOWN_ISSUES.md` 2.23.

## 8b. Nativer Fremdprozessnachweis mit echter G19 (2026-11-20)

**Warum nicht die Original-Applets selbst:** Alle neun EXEs unter
`C:\Program Files\Logitech Gaming Software\Applets` (`LCDClock`, `LCDCountdown`, `LCDMedia`,
`LCDMovieViewer`, `LCDPictureViewer`, `LCDPOP3`, `LCDRSS`, `LCDWebCam`, `LCDYouTube`) wurden mit
vollständiger Freigabe am realen System gestartet. Sie beenden sich ohne `LCore.exe` sofort mit
Exit 0 und laufen mit `LCore.exe` stabil. Eine Modulauflistung mit 32-Bit-PowerShell zeigt bei
allen neun Prozessen `LgLcdApi.dll`, bei keinem `LogitechLcd.dll`. `LgLcdApi.dll` exportiert nur
`GetInterface`, `DllRegisterServer` und `DllUnregisterServer` und spricht über COM/Pipe
(`\\.\pipe\LGLCDPIPE`) mit LCore. Die Applets sind damit **keine** `LogiLcd*`-Clients und können
die Shimschnittstelle nicht direkt aufrufen. Ein unsigned Ersatz von `LgLcdApi.dll` wurde bewusst
nicht in den LGS-Installationsordner kopiert. LCore und alle Applets wurden nach dem Test beendet.

**Aufbau des Nachweises:** `tests/native/lgs-shim-bridge/` enthält `bridge.c` (eine native
`LogiLcd.dll` mit exakt den acht belegten Exporten) und `client.c` (einen echten Fremdprozess ohne
jeden G19Control-Verweis). Die Brücke lädt hostfxr, startet den verwalteten Host
`g19lgsnativehost.dll` und ruft dessen `[UnmanagedCallersOnly]`-Einstiegspunkte auf. Der Host
öffnet ausschließlich bei explizitem `G19_SHIM_REAL=1` die echte G19 über den libusbK-Knoten und
übergibt sie mit `allowDisplayWrites: true` an `G19CompatBackend`. Der Shim selbst bleibt
treiberfrei.

```text
& tests\native\lgs-shim-bridge\run-native-proof.ps1
```

**Ergebnis 2026-11-20:** `LogiLcdInit`, `IsConnected(2)=1`, `IsConnected(1)=0` (Mono nicht
vorhanden), `IsButtonPressed(0x1000)=0`, `IsButtonPressed(0xABCDEF)=0` (als `InvalidArgument`
protokolliert), `ColorSetBackground`, `ColorSetTitle`, zwei `ColorSetText`, `Update` und
`Shutdown` liefen erfolgreich. `LogiLcdUpdate -> true error=''`; der Host loggte
`transport=LibusbK hasLcd=True allowDisplayWrites=True profile=G19`. Der native Client meldete
`Fremdprozess-Test bestanden: 0 Fehler`, Exitcode 0. Die Kette war dabei
`client.exe → LogiLcd.dll → hostfxr → LgsSdkShim → G19CompatBackend → G19Control-API → Kern →
Hardwareabstraktion → Gerät`. Das `LogiLcd*` kompatible Exportverhalten ist damit von einem
echten Fremdprozess belegt. Nicht belegt ist damit weiterhin nur ein Aufruf durch die originalen
LGS-Applets selbst, Onboard-Schreiben und ein `ConnectionLost` an echter Hardware; der
Applet-Nachweis folgt in 8c.

## 8c. Echtes LGS-Applet gegen den In-Prozess-Shim (2026-11-20)

**Warum 8b nicht genügt:** Der native `LogiLcd*`-Fremdprozess belegt die Übersetzungsschicht, aber
die originalen neun LGS-Applets laden ausschließlich `LgLcdApi.dll`/LCore (siehe 8b). Der geforderte
Nachweis ist deshalb ein **echtes altes Logitech-Applet**, das unverändert gegen den in
`g19control.exe` gehosteten Shim läuft.

**Aufbau:** `tests/native/lgs-applet-bridge/` enthält eine x86- und eine x64-Kompatibilitäts-DLL
`LgLcdApi.dll` (`bin\x86`, `bin\x64`), beide aus derselben Quelle. Sie stellen `GetInterface(int)`
und die von den Applets genutzten Vtable-Slots bereit, sprechen keine Hardware an und übertragen
jeden Aufruf über die benannte Pipe `\\.\pipe\G19Control.LgsApplet` an
`LgsIpcServer`/`LgLcdApiSession` in der laufenden App. Beide teilen denselben CLSID-Relativpfad
`CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary` im jeweiligen Registry-View und
dasselbe `priority`-Feld im keyed Bitmap-Header; es gibt keine Architektur-Sonderstufe. Der Host
(`Shell/LgsAppletHost.cs`) lebt für die gesamte App-Lebensdauer; bei Reconnect wird nur das Gerät
per `SetDevice(...)` neu gebunden, nicht der Server neu gestartet. `g19control.exe` läuft dabei
unelevated; nur der Runner braucht Administratorrechte, um den x86-CLSID-`ServerBinary`
vorübergehend umzustellen:

```text
HKLM\SOFTWARE\WOW6432Node\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary
HKLM\SOFTWARE\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary
```

Der zweite Pfad ist der x64-View und zeigt auf `bin\x64\LgLcdApi.dll`. Beide Views benutzen also
denselben Relativpfad und dieselbe Prioritätsübertragung; nur die Bitness des Registry-Views und
der DLL unterscheidet sich. Es wird **keine** Datei im LGS-Installationsordner ersetzt. Der Runner sichert den Originalwert,
stellt ihn in `finally` wieder her und verifiziert ihn. Mit `-UseRunningApp` bleibt eine bereits
laufende App (und damit die gewählte Anzeige, z. B. „Schwarz") unangetastet. Für die
Dauerbetriebsprüfung hat der Benutzer anschließend ausdrücklich erlaubt, den Redirect auf diesem
Host aktiv zu lassen; dieser Zustand und sein Backup stehen im neuen Abschnitt weiter unten.

**Wesentliche Protokollfeststellung:** Der Original-Slot 13 hat die Signatur
`UpdateBitmap(device, bitmap)` – das Format steht im ersten DWORD desselben Puffers, die
320 × 240 × 4 Pixel folgen unmittelbar danach. Eine frühere Annahme `(device, header, pixels)`
lieferte einen ungültigen dritten Zeiger und ließ das Applet vor dem IPC-Aufruf abstürzen. Die
Brücke kopiert den Frame in einen Heap-Puffer (kein ~300-KB-Stack-Puffer im Render-Thread) und
schreibt Header und Payload getrennt in die Pipe.

```powershell
& tests\native\lgs-applet-bridge\run-applet-proof.ps1 -AppletName 'LCDClock.exe' -UseRunningApp
```

**Ergebnis 2026-11-20:** `LCDClock.exe` (original, unverändert) meldete
`Init('LCDClock.exe') ok · VID_046D&PID_C229 · KnownTested · 320x240 Rgb565 · G12 M3`,
zwei `Connect -> 1`, zwei `Open -> 2` und
`UpdateBitmap(format=3, 307200 Byte) ok`. Exitcode 0. Der Nutzer hat die Uhr **visuell auf der
echten G19 gesehen**. Der Runner beendet das Applet nach zwei Sekunden absichtlich; das danach
stehen bleibende Bild ist der letzte vom Applet gelieferte Frame, kein Absturz. g19control lief
nach dem Test unverändert weiter (PID 26656), die Registry war korrekt wiederhergestellt.

**Applet-Vorschau und Anzeigeziel:** Der sechste Seitenknopf „Applet" ist capability-getrieben
(`DeviceUiPolicy.ShowLgsApplet`, nur bei nutzbarem Farbdisplay). Er stoppt Spiegelung und Video,
setzt den normalen LCD-Pump aus und zeigt das letzte komponierte Applet-Frame in der
Vorschau – inklusive Titel und Textzeilen. Ohne aktives Applet erscheint ein Platzhalter. Im
Applet-Modus sendet ausschließlich der Shim an das LCD; Seitenwechsel, Auto, Manuell, Video und
Spiegelung beenden den Modus wieder. Der UI-Automation-Auslese nach dem Nachweis zeigte die
Buttons `Auto … Applet`, `Anzeige: LGS-Applet` und den Status
`Applet aktiv: LCDClock.exe · Generation 1` während des Laufs beziehungsweise
`Applet beendet · letztes Frame bleibt in der Vorschau` danach.

**Applet-Ende:** Die x86-Brücke öffnet für jeden SDK-Aufruf eine eigene Pipe; ein Pipe-Ende ist
deshalb kein Applet-Ende. Ein mit `Stop-Process -Force` beendetes Applet sendet auch kein
`DeInit`. `LgsIpcServer` liest daher die Client-PID mit `GetNamedPipeClientProcessId` (ohne
Administratorrechte) und meldet sie an `App/Shell/LgsAppletHost`. Der Host überwacht den Prozess;
nach dessen Ende ruft er `LgLcdApiSession.ClientDisconnected()` auf. Das beendet die Shim-Session
einmalig und erhöht die `AppletGeneration`, sodass die Statuszeile umschaltet. Der Pfad ist im
`ipctest` gerätefrei geprüft (`Client-PID erkannt`, `Pipe-Ende lässt Session bestehen`,
`Applet-Ende beendet Session`, `Applet-Ende idempotent`). Im IPC-Log des Nachweises standen
`Applet-Prozess beendet · Shutdown durchgeführt` und
`Applet-Prozess 27920 beendet · Shim-Session geschlossen`.

**Mehrere Applets gleichzeitig (2026-11-20):** `LgsAppletSessionRouter` erzeugt pro Client-PID eine
eigene `LgLcdApiSession`, einen eigenen `LgsSdkShim` und ein eigenes `G19CompatBackend`. Der
`ipctest` prüft gerätefrei, dass zwei PIDs getrennte Sessions erhalten, dass `Init` nur den jeweiligen
Shim erreicht und dass `Remove` sowie die Diagnostics pro PID funktionieren. Der `shimtest` prüft
mit zwei Real-Backends und einem `RecordingLcdDevice`, dass **beide** Applets Vorschau-Frames
liefern, aber nur das Vordergrund-Backend auf das LCD schreibt; nach `SetAsForegroundApp(false/true)`
sendet `Repaint()` genau den letzten Frame des neu gewählten Applets erneut.

**Zusatzbeobachtung 2026-11-20:** Mit temporär aktiver Brücke wurden `LCDClock.exe` (PID 22100)
und `LCDCountdown.exe` (PID 2204) **gleichzeitig** registriert. Das IPC-Log zeigt beide
`Init(...)`-Einträge, wobei nur der Clock als Anzeigeziel gewählt wurde; der Countdown lief als
Hintergrund-Session. Beide Original-Applets beendeten sich danach selbst (Countdown sofort, Clock
nach ~3,8 s), weshalb die UI-Liste nicht dauerhaft gefüllt blieb. Der Registry-Redirect wurde
anschließend wiederhergestellt. Damit war die gleichzeitige Registrierung am Shim belegt, aber
noch kein dauerhafter Betrieb. Der spätere Dauerbetrieb mit vier Applets steht im nächsten Absatz.

**Dauerhaft aktive Brücke und vier Original-Applets (2026-11-20):** Der Benutzer hat die dauerhafte
Aktivierung auf diesem Host freigegeben („Darf auf diesem host dauerhaft aktiv sein sonst könnte
ich den shim ja nicht einmal in ruhe testen"). Der Wert

```text
HKLM\SOFTWARE\WOW6432Node\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary
= C:\Users\DeLuXX-Haupt\Documents\Default Project\G19Control\tests\native\lgs-applet-bridge\bin\x86\LgLcdApi.dll
HKLM\SOFTWARE\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary
= C:\Users\DeLuXX-Haupt\Documents\Default Project\G19Control\tests\native\lgs-applet-bridge\bin\x64\LgLcdApi.dll
```

Beide Werte bleiben bewusst gesetzt, solange die Brücken getestet werden. Die Backups der
Originalwerte (`…\SDK\LCD\x86\LgLcdApi.dll` und `…\SDK\LCD\x64\LgLcdApi.dll`) liegen in
`lgs-applet-bridge-registry-backup.json` beziehungsweise
`lgs-applet-bridge-registry-backup-x64.json` unter `tests\native\lgs-applet-bridge\logs\`.
Keine Datei im LGS-Installationsordner wurde ersetzt.

Vor diesem Dauerbetrieb zeigten die Applets zwei echte ABI-Fehler der Brücke, die durch Analyse der
originalen `LgLcdApi.dll` behoben wurden: `lgLcdInit` liefert bei Erfolg **0** (die Brücke lieferte 1,
weshalb Applets mit `Init() == ERROR_SUCCESS` sofort beendeten), und `lgLcdUpdateBitmap` ist
`__stdcall` mit **drei** Argumenten (`ret $0xc`; die Brücke reinigte nur 8 Byte, sodass pro Frame
4 Byte Stack Leak entstanden und `LCDClock.exe` mit `0xc0000005` bei Offset `0x00005d66` abstürzte).
Weiterhin ist Notification-Code `5 = APPLET_ENABLED` und `4 = APPLET_DISABLED`; die Brücke sendet
wieder `5`. Die Slots 3, 6, 7, 9, 15 und 25 wurden anhand der Original-vtable korrigiert, und
`open_pipe_with_retry()` überbrückt bis zu 2 s, wenn beim parallelen Start noch keine Pipe-Instanz
frei ist. Die Windows-Ereignisanzeige zeigt seit 17:17 keine neuen `LCD*`-Abstürze mehr.

Nach dem Rebuild mit `build-applet-bridge.ps1` (`BRIDGE_BUILD_EXIT=0`) liefen die vier **unveränderten
Original-Applets** `LCDClock.exe`, `LCDMedia.exe`, `LCDRSS.exe` und `LCDPictureViewer.exe`
gleichzeitig. Nach 30 s und nach 120 s waren alle vier Prozesse noch alive; kein neues
`Application Error`-Ereignis für `LCD*`. `logs\permanent-bridge-ipc.log` zeigt kontinuierlich
`UpdateBitmap(format=3, 307200 Byte) ok`. Die UI-Automation meldete vier `LgsAppletInfo`-Einträge,
alle mit `HasFrame = True`. Nach Auswahl von `LCDMedia.exe` und Klick auf „Anzeigen" wechselte
`IsForeground = True` auf LCDMedia und `Clock` auf `False`. Damit sind Mehr-Applet-Betrieb,
Vorschau-Frames und die UI-Umschaltung am echten G19 dauerhaft belegt, nicht nur die Registrierung.

Damit der LGS-Auto-Stop diese Shim-Clients nicht wieder beendet, liefert `LgsAppletHost.ManagedProcessIds`
die registrierten PIDs einschließlich der PID aus `_pendingForeground` (heute als identitätsgenaue
Route). `MainWindow.EnsureLgsStopped` übergibt sie als `keepAlive` an
`LgsGuard.AreAppletsRunning`/`IsRunning`/`StopApplets`/`Stop`; `LgsGuard.IsKeepAliveProcess` ist im
`shimtest` mit drei Prüfungen abgedeckt (95/95).

Die WPF-Applet-Karte listet laufende Applets mit PID, Name, Generation und Vordergrundkennung.
„Starten" legt eine aus der App gestartete Session als nächstes Anzeigeziel fest; „Anzeigen" wählt
ein bereits laufendes Applet, „Beenden" beendet den Prozess und räumt die Session sofort auf. Die
Umschaltung läuft zusätzlich über die LCD-Menütaste vorwärts bis zur G19Control-Systemseite.
LCD-Tasten erreichen nur das aktive Vordergrund-Applet: als Polling-Maske für
`LogiLcdIsButtonPressed` und als `OnSoftbuttonsChanged`-Ereignis im nächsten Frame; die Systemseite
bekommt sie weiterhin parallel. Der Installer mit demselben CLSID-Redirect,
Backup/Restore und dem Kopieren von Applets/Ressourcen/Profilen vor einer LGS-Deinstallation war
in diesem historischen Lauf **Nur Planung**; er ist heute als `g19install.exe` umgesetzt (Abschnitt 49).

Damit ist die Kette
`originales LGS-Applet → LgLcdApi-Brücke → benannte Pipe → LgsIpcServer → Shim →
G19Control-API → Kern → Hardwareabstraktion → echte G19` belegt. Nicht Gegenstand dieses Tests
sind Onboard-Schreiben und ein `ConnectionLost` an echter Hardware; alle weiteren LCD-Applets
deckt der Volllauf unten ab.

## 9. Verifikationslauf 2026-11-20

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` (10 Projekte) | 0 Warnungen, 0 Fehler | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.`, inkl. Configure+Tastenmaske im selben Frame, Loslassen, leere Maske, Settings-Ignorieren, Applet-Ende, Session-Router pro PID und Request-Code-Echo in `Close`/`Disconnect` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro shimtest` | 95/95 `[ok]`, `Shimtest bestanden.`, inkl. Overlay-Theme/Alpha-Blending, Zwei-Applet-Vordergrund-Gating und LGS-Auto-Stop-Schutz | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `run-native-proof.ps1` | `Fremdprozess-Test bestanden: 0 Fehler`, echtes LCD-Frame über libusbK | 0 |
| `run-applet-proof.ps1 -AppletName 'LCDClock.exe'` | `Applet-Nachweis bestanden`, `UpdateBitmap(format=3, 307200 Byte) ok`, Uhr in der Vorschau und am LCD bestätigt, Status nach Applet-Ende `Applet beendet · letztes Frame bleibt in der Vorschau` | 0 |
| Vier Original-Applets mit dauerhaft aktiver Brücke | `LCDClock`, `LCDMedia`, `LCDRSS`, `LCDPictureViewer` nach 30 s und 120 s alive; `logs\permanent-bridge-ipc.log` mit `UpdateBitmap(format=3, 307200 Byte) ok`; vier `LgsAppletInfo` mit `HasFrame = True`; „Anzeigen" schaltet `LCDMedia.exe` auf `IsForeground = True` | 0 |
| Volllauf mit dauerhaft aktiver x86-Brücke | `logs\final4-live-ipc.log`: 10 Identitäten aus 9 Applet-Prozessen, getrennte FNV-Keys inkl. `Logitech LCD-Uhr` (3466341551) und `Logitech Leistungsanzeige` (4127023137); alle 9 PIDs mit `UpdateBitmap(...) ok`; keine `BadResponse`, kein `Shim nicht initialisiert`. `LCDMedia`/`LCDPOP3` rendern nach Zuordnung des LGS-Sentinels `-1` | 0 |
| LCD-Menütaste an echter Hardware | `logs\final5-smoke-ipc.log`: 11 Wechsel ohne Fehler, Reihenfolge YouTube → Bildanzeige → Countdown → Filmwiedergabe → RSS → Webcam → POP3 → Medienanzeige → Uhr → Leistungsanzeige → `G19Control · System`; CPU-/Leistungsanzeige wieder aktiv | 0 |
| LGS-Configure-Overlay an echter Hardware | `logs\config1-live-ipc.log`: 7 `OnConfigure-Callback des Applets registriert`, Overlay und Auswahl, `Konfiguration an Applet gesendet: PID 3128, Schlüssel 122904743`, `OnConfigure-Signal an Applet`; `logs\config1-live-trace.log`: `OnConfigure 122904743`; Applet-Fenster geöffnet, 0 Fehler | 0 |
| `tests\native\lgs-applet-bridge\build-applet-bridge.ps1` (letzter Lauf 21:04) | x86- und x64-`LgLcdApi.dll` gebaut, Exporte `GetInterface`, `DllRegisterServer`, `DllUnregisterServer` in beiden Architekturen per `nm` geprüft; `BRIDGE_BUILD_EXIT=0`. Binaries stehen in `bin\x86` und `bin\x64` | 0 |
| Softbutton-Probe ohne Gerät | `softbutton-probe.exe` in `bin\x86` und `bin\x64` je 10× ausgeführt: 20/20 Exit 0, `Softbutton-Callback: 2 Aufrufe, Gerät 1934329621, Masken 0x1000/0x0000`. Der Fake-Pipe-Host legt die nächste Instanz an, bevor er die vorherige schließt; damit ist der Nachweis nicht mehr von Scheduler-Zeit abhängig (`logs\softbutton-probe-x86-trace.log`, `logs\softbutton-probe-x64-trace.log`) | 0 |
| AIDA64-PlUGIN nach x64-Brücken-Umstellung | Vorher `Error: LCD connect failed`, API `LgLcdApi`, Schnittstelle `USB`; nach UAC-gestützter Umstellung des x64-CLSID-`ServerBinary` auf `bin\x64\LgLcdApi.dll` und Beenden der zweiten g19control-Instanz: `Logitech Init OK (LGS Version 9.04.49)`, `Applet aktiv: AIDA64 Extreme`, LCD-Startbildschirm sichtbar. Ein späterer Neustart blieb nach `ConnectName AIDA64 Extreme` hängen: AIDA64 `Responding=False`, IPC-Log stumm. Ursache war ein Lock-Zyklus (Host-`_gate` ↔ Session-`_gate`, zusätzlich Log-`_gate` über `SessionResolver`); nach dem Fix (getrennte Route-/Log-Gates, lockfreies `SupportsConfigure`, Tastenweiterleitung außerhalb des Host-Gates) läuft AIDA64 dauerhaft: PID 380, `Responding=True`, `Applet angemeldet`, `Init('aida64.exe') ok`, `Applet-Identität: AIDA64 Extreme`, `Connect('AIDA64 Extreme')`, `Open -> 2`, fortlaufend `UpdateBitmap(format=3, priority=128, 307200 Byte) ok` in `logs\aida64-deadlock-fix-ipc.log`; Bridge-Trace `logs\aida64-x64-bridge-trace.log` zeigt `Open`, `SoftbuttonRegistered`, `UpdateBitmap 13`. Backup des Originalwerts in `logs\lgs-applet-bridge-registry-backup-x64.json` | 0 |
| x86/x64-Brücken-Parität (2026-11-27) | `tests\native\lgs-applet-bridge\check-bridge-registration.ps1` lesend: x86-`ServerBinary` → `bin\x86\LgLcdApi.dll`, x64-`ServerBinary` → `bin\x64\LgLcdApi.dll`, beide DLLs vorhanden, gemeinsame Quelle und genau ein `priority`-Feld (`put_u32(payload + 12, priority)`, Offset 12) | 0 |
| Applet-Neustart nach Host-Neustart | Nach einem g19control-Neustart bei weiterlaufenden Applets zeigte die UI nur „unbekannt" und bot keine Anzeige an. Fix: `LgsAppletHost.Applets` blendet nicht initialisierte Sessions aus, `LgsIpcServer.ClientLoop` serialisiert `SessionResolver` im Route-Gate. Nach Neustart aller Applets und von AIDA64 meldet `logs\applet-restart-ipc.log` 10 echte Identitäten (inkl. `AIDA64 Extreme`, PID 2964) und fortlaufend `UpdateBitmap(...) ok`. UI-Automatisierung: echte Namen, aktivierte Listeneinträge, „Anzeigen" aktiviert, keine „unbekannt"-Zeile. Abschließend `selftest` 182/182, `shimtest` 95/95, `ipctest` 46/46, `securitytest` 7/7, `containertest` OK, Release-Build 0/0 | 0 |

**LCD-Tasten und Configure-Signal im Antwortwert.** Der `ipctest` deckt den Transport vollständig
ab: Configure und Tastenmaske können im selben `UpdateBitmap`-Frame stehen, ein zweiter Tastenrand
kommt im nächsten Frame, Loslassen liefert die reduzierte Maske bis `0`, eine leere Änderung sendet
kein Ereignis, und die Einstellungstaste wird ohne SDK-Maske verworfen. Der `shimtest` prüft die
Vordergrund-Gate und das austauschbare Overlay-Theme inklusive Alpha-Mischung. Die native
Softbutton-Kette ist zusätzlich mit den beiden gerätefreien Probes belegt. Der Live-Nachweis wurde
inzwischen erbracht: Nach dem Setzen von `LCDMovieViewer.exe` (PID 12948) als Anzeigeziel meldet
`logs\softbutton-live-ipc.log` für die Pfeiltaste `Tastenereignis für Applet vorgemerkt: Maske
0x2000`, `UpdateBitmap(...) ok · Tastenmaske 0x2000 an Applet` und beim Loslassen `Maske 0x0000`
beziehungsweise `Tastenmaske 0x0000 an Applet`; `logs\softbutton-live-trace.log` zeigt
`SoftbuttonCallback 8192` und `SoftbuttonCallback 0`. Weitere `0x1000`-Ereignisse wurden korrekt nur
für PID 12948 vorgemerkt, aber nicht zugestellt, weil der Filmwiedergabe-Applet danach keine
Frames mehr rendert. Das ist kein Routing-Fehler: Ohne frisches `UpdateBitmap` gibt es keinen
Antwortrahmen, in dem der Host das Ereignis an das Applet liefern könnte.

**„unbekannt" nach Host-Neustart.** LGS-Applets registrieren ihren `appFriendlyName` nur beim
eigenen Start. Wird g19control neu gestartet, während die Applets weiterlaufen, kommen nur noch
`UpdateBitmap`-Frames mit `key=0`/`-1` ohne `Init`/`Connect` an; der Host erzeugte daraus
uninitialisierte Sessions, die als „unbekannt" in der WPF-Liste standen. `LgsAppletHost.Applets`
filtert diese jetzt heraus, und `LgsIpcServer.ClientLoop` ruft `SessionResolver` wieder innerhalb
des Route-Gates auf, damit parallele First-Frames keine Doppel-Sessions erzeugen. Nach Neustart
aller Applets und von AIDA64 sind im IPC-Log wieder alle echten Identitäten und numerisch
verschiedene Session-Keys sichtbar (`logs\applet-restart-ipc.log`); die UI-Automatisierung findet
ausschließlich benannte, aktivierte Listeneinträge. Ein Host-Neustart erfordert also immer einen
Applet-Neustart (`docs/KNOWN_ISSUES.md` 2.24). Ein zwischenzeitlicher `selftest`-Lauf mit 184
ok/9 Fehlern fiel in das laufende Neustarten der Applets; der ruhige Abschlusslauf war 182/182
mit Exit 0.

**Grenzen der Menütaste (bewusst so belassen):** Die Rotation läuft nur vorwärts und nur im
Applet-Modus. Nach dem letzten Applet übernimmt die G19Control-Systemseite das LCD; danach hat die
Menütaste wieder ihre normale G19Control-Funktion. Es gibt kein Rückwärts, kein Wrap-around und
keinen Wiedereinstieg in die Applet-Liste über die LCD-Taste. Das ist keine komplette
Applet-Steuerung, sondern der dokumentierte LGS-„Switch to next applet"-Nachbau
(`docs/KNOWN_ISSUES.md` 36).

**LGS-Configure-Overlay an echter Hardware.** Sieben Applets registrieren `OnConfigure`; die
Brücke meldet das über `LgsIpcCode.ConfigureAvailable` an die jeweilige Session. Mit
`Logitech LCD-Filmwiedergabe` im Vordergrund: Einstellungstaste → Overlay „Konfigurieren/Abbrechen"
auf dem LCD, Auswahl mit den Pfeiltasten, OK → genau ein `OnConfigure-Signal an Applet` im nächsten
Frame, `OnConfigure 122904743` im Bridge-Trace und Öffnen des Applet-Fensters. Abbrechen über
ZURÜCK oder Einstellungstaste schließt das Overlay ohne Signal. `logs\config1-live-ipc.log` und
`logs\config1-live-trace.log` zeigen 0 Fehler. Die Optik liegt in `ConfigureOverlayTheme`:
dunkles Grau mit Alpha 216, roter Rahmen, rote Schrift und roter Auswahlbalken, gezeichnet mit
`FillRectangleBlended` und dem 5×7-Bitmapfont. Sie ist damit austauschbar, aber weiterhin nicht die
exakte Optik des Originals; eine Theme-Engine oder UI-Umschaltung gibt es nicht
(`docs/KNOWN_ISSUES.md` 37).
| `g19macro selftest` | 182/182 `[ok]`, `Selbsttest bestanden.`, headless | 0 |

Der `securitytest` ist aus dem Repo-Verzeichnis zu starten. Aus einem elevated Prompt mit
Arbeitsverzeichnis `System32` heraus wird `notepad.exe` von `Path.GetFullPath` zu einer
existierenden Datei aufgelöst und die Zeile „relativer Name abgelehnt" schlägt fehl; das ist ein
CWD-Artefakt des Testlaufs, keine Codeänderung. Aus dem Repo-Verzeichnis ist der Test 7/7 grün.

Der Selftest dieses Stands ist headless und war zuletzt mit 182/182 und Exitcode 0 grün
(Abschnitt 2.4).

## 10. Applet-Beendigung 2026-11-20

Nach der Einführung des `AppletProcessJob` wurde der komplette Regressionslauf erneut ausgeführt
und das Beendigungsverhalten mit den echten Original-Applets am Gerät geprüft.

### 10.1 Headless-Regression nach der Änderung

```powershell
cd G19Control
Get-Process g19control -ErrorAction SilentlyContinue | Stop-Process
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release
$m = "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe"
& $m selftest
& $m shimtest
& $m ipctest
& $m securitytest
& $m containertest
& $m jobtest
```

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler, alle Projekte gebaut | 0 |
| `g19macro selftest` | 182/182 `[ok]`, `Selbsttest bestanden.` | 0 |
| `g19macro shimtest` | 95/95 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins` | `2 Plugin(s), 0 Fehler.` | 0 |

### 10.2 Normales Schließen

Vor dem Test wurden alle acht Applets hart beendet und g19control mit
`G19_LGS_IPC_LOG=...\g19-close-test2.log` sowie `--lcd-libusbk` gestartet. Danach wurden alle acht
Original-Applets frisch aus `C:\Program Files\Logitech Gaming Software\Applets` gestartet und
acht Sekunden registrieren lassen. `CloseMainWindow()` auf g19control (PID aus dem Lauf) führte zu:

```
Applet 30140 nach WM_CLOSE zwangsweise beendet
Applet 12968 nach WM_CLOSE zwangsweise beendet
Applet 2972 nach WM_CLOSE zwangsweise beendet
Applet 26660 nach WM_CLOSE zwangsweise beendet
Applet 12532 nach WM_CLOSE zwangsweise beendet
Applet 27940 nach WM_CLOSE zwangsweise beendet
Applet 28504 nach WM_CLOSE zwangsweise beendet
Applet 29844 nach WM_CLOSE zwangsweise beendet
Applet-Beendigung: 8 geschlossen, 8 davon zwangsweise, 1 eigenständig (AIDA64) weiterlaufend, 0 nicht ohne Privilegien beendbar
```

Nach dem Ende waren **alle acht Applets weg**, AIDA64 (PID 2964) lief unverändert weiter. Alle
acht Applets hatten keine eigenen Fenster, die `WM_CLOSE` annahmen; der Force-Pfad nach 1500 ms
war der wirksame. Das ist der erwartete Fall für die LGS-Applets.

### 10.3 Crash-/Taskkill-Pfad

Neuer Lauf mit `G19_LGS_IPC_LOG=...\g19-taskkill-test.log`, wieder acht frisch gestartete Applets.
`taskkill /PID <g19control> /F` meldete `ERFOLGREICH: Der Prozess … wurde beendet.` Drei Sekunden
später waren **alle acht Applets beendet** und nur noch AIDA64 (PID 2964) im Prozessbild. Das IPC-Log
enthielt die Pipe-PIDs aller Applets; der Kernel hat das Job-Handle beim Process-Exit geschlossen und
`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` ausgeführt, ohne dass g19control noch Code ausführen konnte.
Damit sind beide Pfade belegt: geordnet (`WM_CLOSE` → Force) und hart (Job-Object).

Details und Privilegien-Grenze: `docs/KNOWN_ISSUES.md` 2.25, Kette in `docs/KNOWN_ISSUES.md` 4.

## 11. Plugin-API-Erweiterung 2026-11-20

Die additive API-Erweiterung (Tastenereignisse, hostverwaltete Persistenz, direkter Renderpfad)
wurde mit dem exakten Release-Build und folgenden Läufen abgenommen. Alle Prüfungen sind
gerätefrei.

```powershell
cd G19Control
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release
$m = "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe"
& $m pluginapitest
& $m selftest
& $m securitytest
& $m ipctest
& $m shimtest
& $m containertest
& $m jobtest
& "src\G19Control.App\bin\Release\net10.0-windows\g19control.exe" --plugins "$env:TEMP\g19plugins"
```

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler, alle zehn Projekte | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro selftest` | 182/182 `[ok]`, `Selbsttest bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro shimtest` | 95/95 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `2 Plugin(s), 0 Fehler.`, zwei PNGs | 0 |

Die in diesem Batch ausgeführten `selftest`-Läufe waren jeweils mit 182/182 und Exitcode 0
grün (headless, Abschnitt 2.4).

**Grenzen der Prüfung:** Tracker, Dispatcher, Speicher und Frame-Pfad werden mit den echten
SDK-Klassen im Test-Harness geprüft. Die Hardware-Kopplung (`MainWindow.OnKeyChanged` →
`PluginRuntime`) und der Animation-Timer sind über Build und Code-Review abgedeckt; ein Lauf mit
angeschlossener G19 und sichtbarer Plugin-Seite ist nicht Teil dieses gerätefreien Laufs. Die
Plugin-API bleibt eine Konvention im Host-Prozess, keine Sandbox (`docs/KNOWN_ISSUES.md`).

Weiter: `docs/KNOWN_ISSUES.md`, `docs/BUILD.md`, `docs/USAGE.md`.

## 12. Karten-, Ebenen-, Layer- und Ereignissystem 2026-11-21

Die additive Erweiterung wurde mit dem exakten Release-Build und folgenden Läufen abgenommen. Sie
ändert keine bestehenden Karten oder Plugins und benötigt kein Gerät. Der user-verwaltete Layer-
Katalog (`globallayers.json`) mit den Quelltypen `Text`, `Card`, `Plugin` und `Applet` ist in
`layereventtest` enthalten; Plugin-Registrierung gilt dort ausdrücklich nur als Angebot. Die
Installationsdatei `*.layer.json` wird als initiale User-Entscheidung geprüft: Dateilesen,
einmalige Übernahme, `Origin`, Widerruf, gespeicherte Ablehnung und manuelle Freigabe.

```powershell
cd G19Control
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release
$m = "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe"
& $m layereventtest
& $m pluginapitest
& $m securitytest
& $m ipctest
& $m shimtest
& $m containertest
& $m jobtest
& $m selftest
& "src\G19Control.App\bin\Release\net10.0-windows\g19control.exe" --plugins "$env:TEMP\g19plugins"
```

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 36/36 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro pluginapitest` | `Plugin-API-Test bestanden.` (API 1.2) | 0 |
| `g19macro securitytest` | `Sicherheitstest bestanden.` | 0 |
| `g19macro ipctest` | `IPC-Test bestanden.` | 0 |
| `g19macro shimtest` | `Shimtest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | `Jobtest bestanden.` | 0 |
| `g19control --plugins <ausgabeordner>` | 3 Plugin(s), 0 Fehler; SamplePlugin und zusätzliches Emulator-Plugin laden | 0 |
| `g19macro selftest` | 182/182 `[ok]`, headless, `Selbsttest bestanden.` | 0 |

Der `selftest` lief im Verifizierungslauf 2026-11-26 headless mit 182/182 `[ok]` (Exit 0). Er
öffnet kein Fenster und hängt nicht vom Vordergrundfenster ab (siehe 2.4).

**Hinweis zum Plugin-Befehl:** Das zweite Argument von `--plugins` ist der *Ausgabeordner* für die
PNG-Proben, nicht der Plugin-Ordner. Geladen wird unverändert aus
`%APPDATA%\G19Control\plugins`. Im Prüflauf lagen dort `G19Control.SamplePlugin.dll`
(`Speichertest (Plugin)`, `Beispiel`) und `G19EmuPlugin.dll`
(`GB/GBC/GBA Emulator`); alle drei Seiten wurden ohne Fehler gerendert. Das belegt, dass auch ein
zusätzliches, älteres Plugin mit API 1.2 unverändert lädt.

**Grenzen der Prüfung:** Event-Bus, Regeln, Layer-State, Registrierungsdatei, Installationsübernahme,
Widerruf und der user-verwaltete Katalog sind headless geprüft (Datei-Roundtrip, Quelltypen,
`TryResolve`, `AllowWhen`, `Origin`, `RejectedPluginSources`). Der Compositor, der
Layer-Dialog und die Verkabelung in `RenderScreen`, `ScreenMirror`, `VideoMirror` und
`G19CompatBackend` sind über den Release-Build und Code-Review abgedeckt; ein Lauf mit
angeschlossener G19, aktivem Applet oder laufender Spiegelung ist nicht Teil dieser gerätefreien
Runde. HTTP-/Home-Assistant-Trigger sind bewusst nicht implementiert.

## 13. Zentrale State Engine 2026-11-21

Die Engine und der visuelle Editor wurden im selben Arbeitsschritt umgesetzt. Der Nachweis läuft
ohne Gerät, Plugin-Ordner, UI oder `%APPDATA%`-Zugriff: Der Test erzeugt eine temporäre
`state-engine.json`, registriert Bausteine in einer eigenen Engine-Instanz und räumt die Datei
danach weg.

```powershell
& "src\G19Control.MacroProbe\bin\Release\net10.0-windows\g19macro.exe" stateenginetest
```

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro layereventtest` | 36/36 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro shimtest` | 106/106 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro containertest` | 148/148 `[ok]`, `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19macro selftest` | 182/182 `[ok]`, headless, `Selbsttest bestanden.` | 0 |
| `g19control --plugins` | 3 Plugin(s), 0 Fehler | 0 |

**UI-Rundlauf des Block-Editors (2026-11-21):** Mit gestartetem Release-Build wurde der Knopf
**Abläufe** per UI-Automation betätigt. Der Editor öffnete mit der vollständigen Registry-Palette
(Host-Taste, Kartenwechsel, Layer- und Plugin-Ereignisse, Bedingungen, Aktionen, Zustände). Nach
Auswahl von `Host-Taste`, `+ Block`, `Anwenden` und `Speichern` entstand eine gültige
`state-engine.json` mit Trigger `host.key` und `callerScope: RuleEditor`; die Testdatei wurde
danach entfernt. Der Formular-Editor blieb unverändert erreichbar.

**Sichtprüfung der Applet-Layer-Quellen (2026-11-21, historisch):** Eine frühere Sichtprüfung bei
`SourceKind: Applet`, Quelle `Logitech LCD-Uhr`, zeigte eine hostgezeichnete Uhrzeit. Dieses Verhalten
ist ausdrücklich zurückgenommen. Maßgeblich ist Abschnitt 14: Die Quelle ist jetzt die komplette
Ausgabe des registrierten Applets; ein Applet-Layer bleibt auf die Layer-Fläche begrenzt, das
vollständige Quellbild wird in diese Fläche skaliert und ein gesetzter Ausschnitt entsprechend
verkleinert. `g19macro shimtest` prüft den vollständigen Frame-Pfad und den begrenzten Bildausschnitt
(`LayerFrameCrop`); die Konfigurationsdatei wird unverändert gelassen.

Der State-Engine-Test deckt insbesondere ab: Registrierung und Scope-Filter, Ablehnung nicht
freigegebener Aktionen **zur Laufzeit**, Pflichtparameter und Dependencies, Normal- und Fehlerfall,
Simulation ohne Nebenwirkungen, Zustandsübergänge, Rekursionserkennung, Timer und Abbruch,
asynchrone Antwort mit `awaitReply`, die sechs Ende-zu-Ende-Szenarien aus dem Auftrag sowie
Speichern/Neuladen inklusive Zuständen.

**Grenzen der Prüfung:** Der WPF-Editor selbst ist über den sauberen Release-Build und die
verdrahteten Host-Adapter abgedeckt, aber nicht per UI-Automatisierung geklickt. Hardwarezugriffe
bleiben beim Host; die Engine kennt kein Gerät. Ein Lauf mit angeschlossener G19 ist für die State
Engine nicht erforderlich und wurde in dieser Runde nicht durchgeführt.

## 14. Echte Applet-Ausgabe und Identitätsrouting 2026-11-21

Nach Entfernung des Clock-Helfers wurde die komplette gerätefreie Suite erneut gefahren. Der Build
lief nach `Stop-Process -Name g19control` mit dem vorgeschriebenen Aufruf; die Zahlen stammen aus
diesem Lauf, nicht aus früheren Abschnitten.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 36/36 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 106/106 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |

**Layer-Quelle:** `G19CompatBackend.TryGetAppletFrame` liefert jetzt BGRA32 mit Alpha `0xFF`, das
aus SDK-Hintergrund, Titel und allen Textzeilen besteht. Globale Host-Layer und das
Einstellungs-Overlay bleiben außerhalb dieser Quelle, sonst würde sich der Overlay bei jedem
Refresh selbst überlagern. `g19macro shimtest` vergleicht die Quelle bytegenau mit einer Referenz,
die aus dem rohen Bitmap und denselben Textzeilen gerendert wurde; der Host-Overlay wird dabei
bewusst schwarz gesetzt und darf in der Quelle nicht auftauchen. Ein Applet-Layer skaliert das
vollständige Bild oder den gewählten `LayerFrameCrop` in die Layer-Fläche und übernimmt nie die
LCD-Hoheit. `FullFrame` bleibt aus Definition, Laufzeit-Layer, Layer-Dialog und Compositor entfernt.
Die damaligen Zahlen (36 statt 37 `PASS`, `shimtest` 106) sind historisch; aktuell: `layereventtest`
65/65 `PASS`, `shimtest` 111/111 `[ok]` (Abschnitt 26).

**Clock-Identität und Anzeigen:** `IsClockSource`, `ForegroundFrameComposer` und der
hostgezeichnete `ClockScreen`-Override im Applet-Modus sind entfernt. `RequestForegroundOnRegister`
erhält den `appFriendlyName` des LGS-Katalogs beziehungsweise den daraus berechneten Session-Key;
`TryActivatePending` aktiviert nur diese Registrierung. `OnAppletFrame` folgt dem Host-Vordergrund
und lässt das zuerst eintreffende Frame einer zweiten Identität derselben PID nicht gewinnen.
`Anzeigen` aktiviert die ausgewählte Registrierung, öffnet danach das Schreib-Gate und erzwingt
einen Repaint. IPC/Bridge und die Registrierung selbst sind unverändert; ein Hardwarelauf mit
angeschlossener G19 ist in dieser Runde nicht enthalten.

## 15. Layer-Quellen und Bildausschnitte 2026-11-21

Die gemeldeten Fälle „Applet-Layer zeigt nur einen schwarzen Kasten" und „Kartenlayer zeigt nichts"
wurden im Release-Build nach dem vorgeschriebenen `Stop-Process`/`dotnet build -c Release` geprüft.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 39/39 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |

**Kartenquelle:** `GlobalLayerSourceName.Normalize` entfernt den `(...)`-Suffix nur noch bei
`Plugin`. Ein Kartenname wie `Speichertest (Plugin)` bleibt damit exakt erhalten und wird von
`LayerManager._findCard` gefunden. `RefreshGlobalLayerOverlay` baut im Applet-Modus über
`CreateScreenData()` ebenfalls echte `LcdScreenData`; Kartenlayer werden nicht mehr wegen `data ==
null` ausgeblendet.

**Applet-Ausschnitt:** `LayerFrameCrop.IsBlank` erkennt einen einfarbigen Ausschnitt. Der Compositor
ersetzt ihn durch das vollständige Applet-Bild, wenn dieses Kontrast enthält. Der Ausschnitt bleibt
weiterhin transformierbar; ein bewusst gewählter, inhaltsreicher Bereich wird nicht verändert. Die
neuen Prüfungen liegen in `shimtest` (Ausschnitterkennung) und `layereventtest` (Quellnamen).

**Grenzen der Prüfung:** Die Pixelausgabe auf der angeschlossenen G19 und im laufenden LGS-Applet
ist weiterhin nur durch die Beobachtung mit dem echten Gerät belegt. Die headless Tests prüfen die
Quellpfade, Namensnormalisierung und Ausschnitt-Entscheidung bytegenau beziehungsweise als
Hellwertvergleich; der WPF-Compositor selbst ist über den sauberen Release-Build abgedeckt.

## 16. Halbtransparente Layer 2026-11-21

Der erneute Report „nur leicht transparente Box“ wurde im Release-Build auf die Blende
zurückgeführt. `LcdOverlayCompositor.Apply` teilte den bereits premultiplizierten PBGRA32-Wert bei
`alpha < 255` mit `>> 8` noch einmal durch 256. Bei `Deckkraft = 210` wurde aus einem weißen
Applet-Pixel damit `210 >> 8 = 0`; nur der Alpha-Kanal blieb erhalten. Die Box war also zwar im
Overlay, ihr Bild wurde aber beim Aufblenden fast vollständig gelöscht.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| Headless-Compositor-Probe, volles grünes Quellbild, `Deckkraft = 210`, Crop `0/0/180/80` | Overlay-Sample `0,210,0,210`, Ziel-Sample `0,210,0,0`, 14.400 sichtbare Pixel | 0 |
| `g19macro layereventtest` | 39/39 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |

**Korrektur:** Die Blende nutzt jetzt `overlay + target * (255 - alpha) / 255`. Für `alpha = 255`
bleibt der bisherige Direktpfad. Damit erscheinen Karten- und Applet-Layer bei jeder Deckkraft mit
dem echten Quellbild; Geometrie, Bildausschnitt und Farben bleiben unverändert transformierbar.
Zusätzlich ist der Quellnamen-Dropdown im Layer-Dialog auf 360 px Popup-Höhe und 24 px Mindesthöhe
pro Eintrag eingestellt, damit lange Namen vollständig lesbar sind.

**Grenzen der Prüfung:** Die Compositor-Probe läuft außerhalb des Repositories gegen die gebaute
`g19control.dll`; sie ist kein ersetzender Headless-Test. Der Beweis auf Vorschau und LCD bleibt die
Beobachtung mit dem echten Gerät beziehungsweise dem laufenden LGS-Applet.

## 17. Layer-Editor mit mehreren Einträgen 2026-11-21

Der Report „nur `Layer 1` ist auswählbar“ wurde im Auswahlpfad des Layer-Dialogs gefunden. `Commit()`
setzte `LayerList.ItemsSource = null`, danach erneut auf `_definitions` und schließlich
`SelectedItem = _current`. Beim Anlegen von `Layer 2` oder beim Klick darauf löste dieses Rebinding
ein weiteres `SelectionChanged` aus, das wieder `Layer 1` in die Felder lud.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 39/39 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |

**Korrektur:** `Commit()` schreibt nur noch die Felder des aktuellen Eintrags und ruft
`LayerList.Items.Refresh()` ausschließlich bei einer Namensänderung auf. `+ Layer` setzt `_current`
vor der Auswahl des neuen Eintrags; `Löschen` lädt den nächsten verbleibenden Eintrag. Damit bleibt
die Liste bei mehreren Layern bedienbar.

**Grenzen der Prüfung:** Für den WPF-Dialog gibt es keinen Headless-Automatisierungstest. Die
Korrektur ist über den beschriebenen Ereignispfad und den sauberen Release-Build belegt; die
tatsächliche Klickfolge muss im laufenden Dialog geprüft werden.

## 18. Animierte Ladeanzeige 2026-11-21

Der Platzhalter für noch nicht gelieferte Applet-Frames wurde von `Quelle nicht aktiv: …` auf
`Laden .`, `Laden . .` und `Laden . . .` umgestellt. Die drei Zustände wechseln alle 333 ms.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 39/39 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |

**Ablauf:** `LayerManager.Prepare` setzt `HasLoadingSources`, solange eine sichtbare Quelle kein
Frame hat, und wählt den Text über `now.Millisecond / 333`. Das Hauptfenster startet dafür einen
eigenen 333-ms-Timer und stops ihn wieder nach dem ersten Frame. Im Applet-Modus wird nach jedem
Animationsschritt `RepaintForeground()` aufgerufen, damit Vorschau und LCD die Punkte sehen.

**Grenzen der Prüfung:** Die sichtbare Animation ist nur im laufenden Fenster mit einem noch nicht
geladenen Applet beurteilbar. Die Headless-Suiten prüfen unverändert die Quellpfade; der Release-Build
deckt den neuen Timer- und Textpfad ab.

## 19. Plugin-Seiten als Layer-Quelle 2026-11-21

Der Layer-Dialog bietet jetzt zusätzlich zu den registrierten Plugin-Layern jede geladene
Plugin-Seite als Quelle an. Der gespeicherte Alias `Titel (Plugin-Seite)` bleibt erhalten; ein
registrierter Layer bleibt statisch und providergezeichnet, während die Benutzerquelle live vom Host
gerendert wird.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 41/41 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |

**Ablauf:** `GlobalLayerSourceName.PluginPageAlias` erzeugt den Dropdown-Eintrag,
`TryGetPluginPageTitle` löst ihn beim Rendern wieder auf. `LayerManager.Prepare` erkennt anhand der
registrierten Quellen, ob ein Plugin-Layer statisch bleibt, und rendert alle anderen Plugin-Quellen
über `LayerSourceCapture.RenderCard`. `SourceRefreshInterval` übernimmt
`PluginScreen.PreferredFrameInterval` (begrenzt auf 33–500 ms); das Hauptfenster startet dafür
`_layerSourceTimer` und stoppt ihn beim Schließen. `GlobalLayerCompositor` überspringt Einträge mit
einem providergezeichneten Binding und zeichnet Plugin-Seiten aus ihren Pixern. Zwei neue
`layereventtest`-Prüfungen sichern den Suffix und die Titelauflösung.

**Grenzen der Prüfung:** Die Dropdown-Auswahl und die sichtbare Live-Aktualisierung sind nur im
laufenden WPF-Fenster mit geladenen Plugins beurteilbar. Die Headless-Suiten und der Release-Build
decken Alias, Quellpfad und Timer-Verdrahtung ab; die tatsächliche Bildfolge bleibt eine manuelle
Prüfung.

## 20. Background-Layer: getrennte Snapshots 2026-11-21

Schritt 1 aus `docs/KNOWN_ISSUES.md` führt das persistierte Flag `IsBackground` ein und
teilt den Compositor in einen Background- und einen Foreground-Snapshot. Alle bestehenden Layer
bleiben standardmäßig im Foreground; `Compose` verändert sein Verhalten nicht. `ComposeBackground`
war in diesem Schritt noch nicht mit den Ausgabepfaden verdrahtet; heute laufen Karten, Video,
Spiegel und Applets über `ComposeAll` (Background, aktives Frame, Foreground; Abschnitte 21–26).

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 42/42 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |

**Ablauf:** `GlobalLayerDefinition.IsBackground` überlebt den JSON-Rundlauf und wird in
`CreateLayer()` sowie in `LayerManager.Prepare` in den Laufzeit-Layer kopiert. Der neue
`layereventtest` prüft sowohl den gesetzten Wert als auch den unveränderten Default `false`.
`GlobalLayerCompositor.Refresh` sortiert sichtbare Host-Layer und Plugin-Bindungen in zwei Gruppen
und erzeugt zwei unveränderliche Snapshots. `HasBackgroundLayers` zeigt an, ob die Background-Gruppe
nicht leer ist.

**Grenzen der Prüfung (historisch, Schritt 1):** Verdrahtung, Layer-Dialog-UI und
Background-Erkennung (`ColorKey`, `ManualMask`, `Automatic`) sind in späteren Schritten desselben
Tages implementiert (Abschnitte 21–26); unverändert bleibt nur, dass das Originalframe nicht
verändert wird.

## 21. Background-Layer: Compositing-Pipeline 2026-11-21

Schritt 2 aus `docs/KNOWN_ISSUES.md` verdrahtet die getrennten Snapshots in alle
Ausgabepfade. `ComposeAll` mischt Background, aktives Frame und Foreground in dieser Reihenfolge.
Der Quellframe behält seinen straight-alpha-Bildinhalt; das Ergebnis entsteht in einer separaten
Compositing-Kopie. Solange kein Erkennungsmodus Transparenz erzeugt, bleibt das aktive Frame deckend
und das Bild unverändert.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 42/42 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |
| `g19control --render` | ohne Ausgabe und ohne Fehler | 0 |

**Ablauf:** `RenderScreen` prüft nach dem Aktualisieren der Snapshots `HasBackgroundLayers` und klont
das wiederverwendete `LcdSceneRenderer`-Buffer nur bei aktiven Background-Layern. Danach läuft der
gemeinsame Pfad `ComposeAll`. Spiegel, Video und LGS-Applets übergeben bereits Kopien an ihren
Composer und benötigen kein zusätzliches Klonen. `LcdOverlayCompositor.ApplyStraight` blendet das
aktive Frame mit seinem eigenen Alpha auf den vorbereiteten Hintergrund; die vorhandenen Overlays
bleiben bei der premultiplierten WPF-Mischung.

**Grenzen der Prüfung:** Ein sichtbarer Hintergrund entsteht erst, wenn ein Erkennungsmodus Teile des
aktiven Frames transparent schaltet. Bis dahin prüfen die Suiten nur, dass alle Ausgabepfade fehlerfrei
laufen und das bestehende Bild unverändert bleibt. Die tatsächliche LCD-Darstellung mit einem
manuell in `globallayers.json` gesetzten `isBackground` bleibt eine hardwareabhängige Sichtprüfung.

## 22. Background-Layer: ColorKey und ManualMask 2026-11-21

Schritt 3 aus `docs/KNOWN_ISSUES.md` ergänzt das Erkennungsdatenmodell und die damals
beiden verfügbaren Modi (`ColorKey`, `ManualMask`); `Automatic` kam in Schritt 4 hinzu
(Abschnitte 23/26). Die Erkennung läuft zentral in `BackgroundKeyer` auf der bereits vorhandenen
Compositing-Kopie. Der Layer-Dialog enthält die zugehörigen Felder und die Liste der manuellen
Maskenbereiche.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 45/45 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |
| `g19control --render` | ohne Ausgabe und ohne Fehler | 0 |

**Ablauf:** Der JSON-Rundlauf prüft Modus, Key-Farbe und Maskenbereiche sowie die Defaults eines
normalen Layers. `BackgroundKeyer` wird headless mit einem 5×5-Frame geprüft: Der randverbundene
Key-Hintergrund wird transparent, eine eingeschlossene Insel bleibt deckend. Ein 4×4-Frame prüft,
dass ein geschützter Bereich einen überlappenden transparenten ManualMask-Bereich überschreibt.
`GlobalLayerCompositor` übernimmt die Konfiguration des ersten sichtbaren Background-Layers mit
aktivem Modus und wendet sie vor dem Blenden des aktiven Frames an.

**Grenzen der Prüfung (historisch, Schritt 3):** `Automatic` ist inzwischen implementiert und greift
auch auf ruhenden Karten (adaptive Stabilisierung, Lernbereich 500 ms–5 s, Haltezeit skaliert mit;
Abschnitte 23/26). `RemoveBg` und Quellenklassifizierung sind in Abschnitt 24/25 umgesetzt. Die
Dialogfelder und die sichtbare Keying-Wirkung bleiben Sichtprüfungen im laufenden WPF-Fenster/am LCD.

## 23. Background-Layer: Automatic und Stabilisierung 2026-11-21

Schritt 4 aus `docs/KNOWN_ISSUES.md` ergänzt die automatische Farberkennung und die
zeitliche Stabilisierung. `GlobalLayerCompositor` löst pro Frame den ersten sichtbaren
Background-Layer mit aktivem Modus auf, übergibt den Erkennungsschlüssel an den Stabilisator und
wendet den gehaltenen Key auf die Compositing-Kopie an.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` | 53/53 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |
| `g19control --render` | ohne Ausgabe und ohne Fehler | 0 |

**Ablauf:** Ein 7×7-Frame mit einem 3×3-Vordergrundblock prüft, dass `DetectAutomatic` den
randverbundenen Hintergrund findet, die Flächenschwelle überschreitet und die repräsentative Farbe
aus den echten Pixeln stammt. Der anschließende Key macht nur den Hintergrund transparent; der
Quell-Frame bleibt deckend. Ein 9×9-Frame mit schwarzer Kontur prüft, dass ein eingeschlossener
gleichfarbiger Bereich bei `ProtectEnclosed = false` durch die Konturfarbe geschützt bleibt und ohne
passende Konturfarbe transparent wird. Der Stabilisator wird mit festen Zeitstempeln geprüft:
Bestätigung erst nach drei Frames, Halten bei kurzen Fehlschlägen, Verwerfen nach Dauerfehler oder
Zeitablauf, übernommener Wechsel erst nach Bestätigung und `Reset` eines unbestätigten Kandidaten.

**Grenzen der Prüfung:** Die Suiten prüfen den Algorithmus und den Zustandsautomaten headless, aber
nicht das tatsächliche LCD-Bild. Das Verhalten bei wechselnden Applet-Inhalten, besonders bei
Konturen und Anti-Aliasing, bleibt eine Sichtprüfung am Gerät. `RemoveBg`, Quellenklassifizierung und
Debug-Override sind in den Abschnitten 24/25 umgesetzt; die Aussage oben gilt für Schritt 4.
Screen-Mirror, Program Capture und direkte Video-Wiedergabe behalten ihre Ausgabe unverändert.

## 24. Background-Layer: RemoveBg und Quellfreigabe 2026-11-21

Schritt 5 aus `docs/KNOWN_ISSUES.md` ergänzt die Quellmetadaten und die zentrale
`RemoveBg`-Auflösung. `GlobalLayerCompositor.ComposeAll` erhält den Quellschlüssel und überspringt
Erkennung sowie Stabilisierung, sobald die Quelle gesperrt oder hart ausgeschlossen ist. Karten,
Widget-Karten, Plugin-Seiten und Applets übermitteln eine interne Identität; Screen-Mirror,
Programmaufnahme und direkte Video-Wiedergabe übermitteln eine harte Sperre.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` (Release) | 57/57 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 109/109 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro containertest` | `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |
| `g19control --render` | ohne Ausgabe und ohne Fehler | 0 |
| `dotnet build -c Debug` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` (Debug) | 57/57 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |

**Ablauf:** Die vier neuen headless Prüfungen bestätigen, dass ein fehlender `RemoveBg`-Wert und
`RemoveBg = 1` interne Quellen erlauben, `RemoveBg = 0` sie auch bei aktivem Background-Layer
sperren und die drei harten Ausschlüsse immer unwirksam bleiben. Im Debug-Build wird zusätzlich
geprüft, dass eine Überschreibung genau eine Quelle freischaltet, nach dem Entfernen wieder die
Quellkonfiguration gilt und die Videoquelle durch die Überschreibung nicht freigeschaltet wird. Im
Release-Build bleibt eine gesetzte Überschreibung wirkungslos. Die alte `ComposeAll(byte[])`-Signatur
bleibt als Kompatibilitätspfad erhalten; alle Produktionspfade übergeben ihre Quelle ausdrücklich.

**Grenzen der Prüfung:** Der nicht persistente Debug-Override wurde headless und über den
Kompilierungsweg geprüft; das tatsächliche Klicken im WPF-Dialog ist weiterhin eine manuelle
Prüfung. Ebenso bleibt die sichtbare Wirkung bei echten Webcam-, Film-, YouTube- und Bildapplets
sowie bei wechselnden Applet-Inhalten eine Sichtprüfung am Gerät. Screen-Mirror, Programmaufnahme
und Video behalten ihre Ausgabe unverändert; die vollständige Quellenklassifizierung und
umfassende Regressionstests sind in Abschnitt 25 dokumentiert. Trigger- und Ereignisregeln sind hier
nicht geprüft.

## 25. Background-Layer: Quellenklassifizierung und Regression 2026-11-21

Schritt 6 aus `docs/KNOWN_ISSUES.md` schließt die Quellenklassifizierung ab. Die Tests
unterscheiden nicht nach der technischen Herkunft des angezeigten Inhalts, sondern nach der
verantwortlichen Pipeline. Ein Applet bleibt auch dann eine Applet-Quelle, wenn es eine Webcam,
einen Film, YouTube oder ein Bild zeigt.

| Quelle | Kategorie | `RemoveBg` | Ergebnis |
|---|---|---|---|
| Standardkarte, Widget-Karte | `Internal` | nicht definiert | Erkennung erlaubt |
| Plugin-Seite, Plugin-Applet-Frame | `Internal` | nicht definiert | Erkennung erlaubt |
| LGS-Standalone-Applet | `Applet` | nicht definiert | Erkennung erlaubt |
| Logitech Webcam, Film, YouTube, Bildanzeige | `Applet` | nicht definiert | Erkennung erlaubt, kein Sonderfall |
| Interne Karte oder Applet mit expliziter Sperre | `Internal` / `Applet` | `0` | Erkennung gesperrt |
| Screen-Mirror | `ScreenMirror` | immer `0` | hart ausgeschlossen |
| Programmaufnahme | `ProgramCapture` | immer `0` | hart ausgeschlossen |
| Direkte Video-Wiedergabe | `Video` | immer `0` | hart ausgeschlossen |

**Neue Prüfungen:** `layereventtest` prüft die Klassifizierung der oben genannten internen und
Applet-Quellen, die identische Wirkung von `RemoveBg = 0` auf Karten und Applets, die drei eigenen
Kategorien und festen Sperren der harten Ausschlüsse sowie getrimmte, stabile und getrennte
Quellschlüssel. `shimtest` prüft zusätzlich, dass `G19CompatBackend` die Applet-Identität über
`SourcedFrameComposer` an den Host weitergibt und den Legacy-`FrameComposer` dabei nicht zusätzlich
aufruft. Der Debug-Override verwendet jetzt den rohen Applet-FriendlyName statt des Anzeigenamens,
damit eine Einstellung für ein reales Applet nicht ins Leere läuft.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro selftest` | 182/182 `PASS`, `Selbsttest bestanden.` | 0 |
| `g19macro layereventtest` | 62/62 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 111/111 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `[ok]`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro recordtest` | 16/16 `[ok]`, `Recorder-Test bestanden.` | 0 |
| `g19macro containertest` | 148/148 `[ok]`, `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |
| `g19control --render` | ohne Ausgabe und ohne Fehler | 0 |
| `dotnet build -c Debug` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` (Debug) | 62/62 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` (Debug) | 111/111 `[ok]`, `Shimtest bestanden.` | 0 |

**Grenzen der Prüfung:** Alle aufgeführten Läufe sind headless. Sie beweisen keine sichtbare
Korrektur auf dem LCD, keine echte Webcam- oder Videoapplet-Wiedergabe und keine vollständige
Beurteilung von Konturen, Anti-Aliasing oder wechselnden Applet-Inhalten. Das tatsächliche Klicken
im WPF-Dialog und die LCD-Darstellung bleiben Sichtprüfungen am Gerät. In den Worten der
Anforderung: „trigger und andere punkten müssen noch getestet werden aber grundsätzlich ist das
feature nutzbar“. Es wurde keine zweite Automatisierungs-Engine eingeführt; vorhandene Editoren
bleiben unabhängig, und Applet-Layer übernehmen niemals den LCD-Besitz.

## 26. Background-Layer: Automatic auf statischen Karten 2026-11-21

Damalige Benutzeranzeige: `Automatic` und `ManualMask` bewirken nichts, während `ColorKey`
funktioniert. `Automatic` ist in diesem Schritt behoben (adaptive Stabilisierung, 500 ms–5 s);
`ManualMask` benötigt definitionsgemäß mindestens einen `Transparent`-Bereich (Abschnitte 22/26).
Ursache für `Automatic` war der Render-Takt: Eine ruhende Karte wird nur vom Ein-Sekunden-Takt des
Hauptfensters neu composiert. Das Bestätigungsfenster endete aber nach 500 ms, bevor der dritte
Bestätigungsframe eintraf. Der Kandidat wurde verworfen und nie angewendet. `ColorKey` benötigt
keine Stabilisierung und griff sofort.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro selftest` | 182/182 `PASS`, `Selbsttest bestanden.` | 0 |
| `g19macro layereventtest` | 65/65 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` | 111/111 `[ok]`, `Shimtest bestanden.` | 0 |
| `g19macro stateenginetest` | 39/39 `PASS`, `State-Engine-Test bestanden.` | 0 |
| `g19macro pluginapitest` | 56/56 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `g19macro ipctest` | 46/46 `[ok]`, `IPC-Test bestanden.` | 0 |
| `g19macro securitytest` | 7/7 `[ok]`, `Sicherheitstest bestanden.` | 0 |
| `g19macro recordtest` | 16/16 `[ok]`, `Recorder-Test bestanden.` | 0 |
| `g19macro containertest` | 148/148 `[ok]`, `Containertest: OK` | 0 |
| `g19macro jobtest` | 13/13 `[ok]`, `Jobtest bestanden.` | 0 |
| `g19control --plugins <ordner>` | `3 Plugin(s), 0 Fehler.`, drei PNGs | 0 |
| `g19control --render` | ohne Ausgabe und ohne Fehler | 0 |
| `dotnet build -c Debug` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro layereventtest` (Debug) | 65/65 `PASS`, `Layer-/Ereignis-Test bestanden.` | 0 |
| `g19macro shimtest` (Debug) | 111/111 `[ok]`, `Shimtest bestanden.` | 0 |

**Neue Prüfungen:** Der Stabilisator lernt das Frame-Intervall aus dem ersten bestätigten
Wiederholungsabstand. Drei Prüfungen bestätigen den Key aus 1-Sekunden-Frames, tolerieren leichte
Farbstreuung zwischen Kandidaten und halten den akzeptierten Key bei einem langsamen Takt länger als
die feste 1,2-Sekunden-Grenze. Der akzeptierte Key entspricht dem Durchschnitt der Bestätigungen.
Der Layer-Dialog weist ausdrücklich darauf hin, dass `ManualMask` ohne mindestens einen
`Transparent`-Bereich definitionsgemäß nichts ändert.

**Grenzen der Prüfung:** Alle Läufe sind headless. Die sichtbare Korrektur auf dem LCD, echte Klicks
im WPF-Dialog und die ManualMask-Bedienung bleiben Sichtprüfungen am Gerät. Trigger und andere
Punkte müssen noch getestet werden, aber grundsätzlich ist das Feature nutzbar.

## 27. Plugin-API, Python-Seiten und Host-Audio 2026-11-23

Stand `c918c53` (`b79ed0c` für Background-Schutz und Python, `c918c53` für Host-Audio). Die API ist
additiv auf `1.4.0.0` gestiegen; `ILcdPlugin` und `ILcdCanvas` sind unverändert. Neu sind der
pluginseitige Background-Opt-out, Python-Seiten ohne C# und der optionale `ILcdAudioHost`.

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build G19Control.sln -c Debug` | 0 Warnungen, 0 Fehler | 0 |
| `dotnet build G19Control.sln -c Release` (beendet laufende App automatisch) | 0 Warnungen, 0 Fehler | 0 |
| `g19macro pluginapitest` | 58/58 `[ok]`, `Plugin-API-Test bestanden.` | 0 |

Der Plugin-API-Test ist gerätefrei und verzichtet auf simulierte Eingaben; er prüft unter anderem
die API-Version und die Additivität von Background-Opt-out und Host-Audio. Python-Seiten und
Host-Audio wurden in diesem Schritt **nicht** am Gerät und nicht mit Eingabe-Simulation geprüft;
die Geräteabnahme aus „Neue Geräteabnahme: Host-Audio, LCD-Tasten, Overlay (offen)“ bleibt offen.
Die Prüfzahlen der Abschnitte 1–26 sind historische Läufe und wurden nicht überschrieben.

## 28. Volle Python-API-Brücke und LCD-Multitasten 2026-11-23

Stand: alle Änderungen dieses Tages sind **uncommitted**. Die C#-SDK-Version bleibt `1.4.0.0`;
`ILcdPlugin`, `ILcdCanvas` und alle bestehenden Interfaces sind unverändert. Erweitert wurde nur
das additive Python-Protokoll (`Input`-Frame, `Host`-Frame, Protokollversion 2).

| Prüfung | Ergebnis | Exitcode |
|---|---|---|
| `dotnet build G19Control.sln -c Release` | 0 Warnungen, 0 Fehler | 0 |
| `g19macro pluginapitest` | 71/71 `[ok]`, `Plugin-API-Test bestanden.` | 0 |
| `python -m py_compile` für `g19_lcd.py`, `samples/python/hello.py`, `samples/python/overlay.py` | ohne Fehler (Python 3.14.6) | 0 |
| Protokoll-Treiber für `g19_lcd.py` (Legacy-Frames via `stdin`/`stdout`) | Input-Multitasten, Host-Ereignis, Initialize, Speicheranfrage/-antwort, `publish_event`, Layer-Sichtbarkeit OK | 0 |

Die Prüfungen sind headless. Es wurden **keine** simulierten Geräte-Eingaben und keine neuen
Hardwaretests ausgeführt. Der Protokoll-Treiber speist nur Host→Kind-Nachrichten in das Hilfsmodul
und kontrolliert die ausgehenden JSON-Nachrichten; das ist eine Serialisierungsprüfung, keine
Eingabe-Simulation im Host.

### 28.1 C#-Pfad: Multitasten bereits vollständig

`LcdNavKeyDecoder` erzeugt pro geändertem Bit ein eigenes Event, `PluginRuntime.MapKey` bildet alle
acht LCD-Tasten ab, `LcdKeyStateTracker` speichert pro Taste den Zustand und `LcdInputSnapshot`
liefert `Events`, `PressedKeys`, `HeldKeys` und `IsDown`. `docs/plugins.md` zeigt
`IsDown(LcdLeft) && IsDown(LcdUp)`. Für C#-Plugins war keine Änderung nötig.

### 28.2 Gerätemessung vom 2026-11-23, 14:21 Uhr

Mit `g19lcd libusbk lcdkeys` wurden echte Tastendrücke protokolliert (Rohdaten:
`%LOCALAPPDATA%\Temp\opencode\lcdkeys-simultaneous-20261123.txt`):

| Report | Bedeutung |
|---|---|
| `8080` | Hoch |
| `A080` | Hoch + Links (2 gleichzeitig) |
| `A880` | Hoch + Links + OK (3) |
| `E880` | Hoch + Runter + Links + OK (4, gegenüberliegende D-Pad-Richtungen) |
| `6880` | Runter + Links + OK (3) |
| `2880` | Links + OK (2) |
| `8880` | Hoch + OK (2) |
| `0080` | alle los |

`E880` belegt vier gleichzeitige Tasten einschließlich Hoch+Runter; es gibt kein Ghosting und keine
„eine Taste“-Begrenzung bis vier. Die Bitmaske hat acht Bits; alle acht gleichzeitig wurden nicht
gemessen. Geplante saubere Reports `C080` (Hoch+Runter) und `0C80` (OK+Menü) wurden nicht
aufgezeichnet – die Aussage stützt sich auf `E880`.

### 28.3 Python-Brücke

Neu sind `PythonInputState`/`PythonInputSerializer`, `PythonHostMessages` und der
`Host`-Frame-Typ. Der Adapter registriert sich als `ILcdInputReceiver` und `ILcdHostEventReceiver`
und reicht den unveränderten Host-Snapshot an das Kind weiter. Speicheranfragen laufen über IDs und
Antworten durch denselben Kanal und benutzen den `IPluginStorage` des Hosts. Globale Layer werden
nur bei Deklaration im Manifest registriert; der User muss sie weiterhin im Layer-Dialog aktivieren.
`storage_update` ist über die Prozessgrenze nicht atomar. Ein Python-Absturz trifft nicht den Host;
eine Sandbox ist es weiterhin nicht.

## 29. Core-PCM-Stream-Schnittstelle und Python-PCM 2026-11-23

Für die Plugin-API wurde eine zweite, additively Audio-Schnittstelle ergänzt: Statt einer
Mediendatei im Host zu dekodieren, schiebt der Producer (z. B. ein Emulator-Core) fortlaufend
16-Bit-PCM-Samples. Der C#-Vertrag `ILcdPcmAudioHost`/`ILcdPcmAudioStream` liegt im SDK, die
Implementierung im Core (`Audio/PcmRingBuffer`, `Audio/PcmStreamAudioOutput`) und wird in
`PluginRuntime.PluginHostContext` pro Plugin verdrahtet. `ILcdPlugin`, `ILcdCanvas` und
`LcdPluginApi.Current = 1.4.0.0` bleiben unverändert.

| Prüfung | Befund |
|---|---|
| `dotnet build G19Control.sln -c Release --nologo` | 0 Warnungen, 0 Fehler |
| `g19macro pluginapitest` | 85 `[ok]`, 0 `[FEHL]`/`[FAIL]`, `Plugin-API-Test bestanden.`, Exitcode 0 |
| Ringpuffer FIFO | `[1,2,3,4,5]` schreiben, 4 lesen → `[1,2,3,4]`; nach Fix mit getrennten Lese-/Schreibzeigern bestanden |
| Ringpuffer-Überlauf | 10 Samples in Kapazität 8 → 3 verworfen, `[12..19]` bleibt; `DroppedSamples == 3` |
| Ringpuffer-Wrap | Lesen/Schreiben über Puffergrenze → `[5,6,7,8,9,10,11,12]` |
| Latenz/Validierung | `PcmStreamAudioOutput` lehnt 1 kHz/0 Kanäle ab, clampet 5000 ms auf 1000 ms, öffnet **kein** Gerät |
| Python-Helfer `py_compile` | ohne Fehler (Python 3.14.6); Hilfsmodul aus `PythonPluginInfrastructure.HelperSource` extrahiert |
| Python-Protokoll-Treiber | `audio_open` (48 kHz/2/60 ms → ID 41), binärer `A`-Frame mit Stream-ID und 4 Samples, `audio_close`; alle Requests/Antwort-IDs geprüft |

Der anfängliche Fehler (`[FEHL] PCM-Ringpuffer liefert FIFO`/`läuft korrekt um`) lag in der
Ringpuffer-Implementierung: `Write` setzte einen einzigen `_head` als Schreibposition, den `Read`
als Leseposition interpretierte. Jetzt gibt es `_read` und `_write`; der Überlauf rückt `_read`
entsprechend vor. Die Fehlerzählung der Probe berücksichtigt inzwischen auch `[FEHL` (nicht nur
`[FAIL`).

**Nicht geprüft:** Es wurde keine `waveOut`-Wiedergabe an einem Audiogerät gestartet, kein Core
angeschlossen und keine simulierte Hardware-Eingabe verwendet. Die Geräteabnahme aus Abschnitt 7
bleibt offen; Nachweise sind rein headless (Serialisierung, Ringpuffer, Build, Verträge).

## 30. Letzte Karten-/Plugin-Seite merken 2026-11-23

Die explizit gewählte Karten- oder Plugin-Seite wird als stabiler `LastPageKey` in
`%APPDATA%\G19Control\profiles.json` gespeichert und nach dem Aufbau der Seitenliste beim Start
wiederhergestellt. Layouts nutzen `layout:<Dateipfad>`, Plugins `plugin:<PluginId>`; der Key bleibt
damit auch bei neu sortierten Seiten stabil. Auto, Applet, Video, Spiegelung, Testmuster, Schwarzbild
und der Onboard-Test speichern nichts. Ist die gemerkte Seite gelöscht oder umbenannt, wird der Key
beim Start verworfen und der Auto-Modus bleibt aktiv.

| Prüfung | Befund |
|---|---|
| `dotnet build G19Control.sln -c Release --nologo` | 0 Warnungen, 0 Fehler |
| `g19macro pluginapitest` | 85 `[ok]`, 0 `[FEHL]`/`[FAIL]`, `Plugin-API-Test bestanden.`, Exitcode 0 |
| `LastPageKey` Roundtrip | gespeicherter `layout:C:\G19\Meine Karte.json` wird ohne Warnung wieder geladen |
| alte `profiles.json` | Datei ohne `LastPageKey` lädt ohne Warnung, Wert ist `null` → Auto-Default |

**Nicht geprüft:** Der tatsächliche Neustart mit angeschlossenem LCD und eine visuelle Prüfung der
wiederhergestellten Seite stehen noch aus; die Nachweise sind headless (Persistenz, Build, Tests).

## 31. Python-Video-Overlay 2026-11-25

Die C#-API bot `ILcdCanvas.Video(path, x, y, width, height, loop)` bereits; Python konnte nur BGRA
publizieren und Audio abspielen. Das Python-Hilfsmodul `g19_lcd.py` kennt jetzt zusätzlich
`video(path, x, y, width, height, loop=True) -> id`, den Alias `play_video` sowie
`stop_video(video_id=None)`. Die Funktionen senden additive JSON-Nachrichten (`video`, `video_stop`);
das decodierte Bild wird vom Host über das veröffentlichte BGRA-Frame gelegt. Ein neues
`ILcdCanvas`-Surface für Python gibt es nicht, `LcdPluginApi.Current` bleibt `1.4.0.0`. Relative
Dateipfade werden wie bei `play_audio` relativ zum Skriptverzeichnis aufgelöst. `stop_video()` ohne
ID entfernt alle Clips des Plugins, beim Deaktivieren/Dispose werden sie ebenfalls verworfen.

| Prüfung | Befund |
|---|---|
| `dotnet build G19Control.sln -c Release --nologo` | 0 Warnungen, 0 Fehler (laufende `g19control.exe` wurden vorher automatisch geschlossen) |
| `g19macro pluginapitest` | 88 `[ok]`, 0 `[FEHL]`/`[FAIL]`, `Plugin-API-Test bestanden.`, Exitcode 0 |
| Parser `video` | ID 3, Pfad `intro.mp4`, `x=10.5`, `y=20`, `160×120`, `loop=false` korrekt erkannt |
| Parser `video_stop` | mit ID 3 wird genau dieser Clip gestoppt; ohne ID (`0`) alle |
| Python-Helfer `py_compile` | ohne Fehler; `HelperSource` aus `PythonPluginInfrastructure` extrahiert, `video`/`play_video`/`stop_video` und `_video_ids` vorhanden |

**Nicht geprüft:** Kein Video wurde auf einem angeschlossenen LCD abgespielt, kein Audiogerät und
keine simulierte Hardware-Eingabe verwendet. Der Host-Overlaypfad ist headless über Parser,
Protokollserialisierung und den unveränderten `ILcdCanvas.Video`-Decoder nachgewiesen; die visuelle
Abnahme am Gerät bleibt offen.

## 32. Python-ILcdCanvas-Parität 2026-11-25

Die Python-Brücke hatte bisher nur `publish_bgra` und `video`, aber keine der Zeichenmethoden des
C#-`ILcdCanvas`. `g19_lcd.py` kennt jetzt `clear`, `fill_rect`, `stroke_rect`, `line`, `text`,
`text_right`, `bar`, `gradient_bar`, `gradient_rect` und `image` – zusätzlich unter den exakten
C#-Namen `Clear`, `FillRect`, `StrokeRect`, `Line`, `Text`, `TextRight`, `Bar`, `GradientBar`,
`GradientRect` und `Image` (`Video` ist ein Alias von `video`). Die Aufrufe werden als additive
`canvas`-JSON-Nachrichten in eine Warteschlange gestellt (maximal 2048 Einträge) und auf dem
Render-Thread über `WpfLcdCanvas` ausgeführt. Damit sind Text, Farben, Verläufe, Balken und Bilder
pixelgleich zur C#-Seite; `publish_bgra` bleibt zusätzlich für eigene Pixel verfügbar.

Ebenfalls additiv: `context()` liefert einen `LcdRenderContext`-Snapshot inklusive `Now`,
`ProfileText`, `ProfileName`, `LcdConnected`, `LastKey`, CPU/RAM/Speicher/Uptime, `PageIndex`,
`PageCount`, Input-Snapshot und Onboard-Test-State. `invalidate_render()` entspricht
`ILcdPluginHost.InvalidateRender()`, `audio_playing(id)` dem `IsPlaying` eines Audio-Playbacks und
`pcm_info(id)` den Zustandsfeldern eines PCM-Streams. Der `PythonVideoCompositor` wird jetzt auch im
Global-Layer-Pfad angewendet; vorher wirkten Video-Overlays nur auf der sichtbaren Seite.

| Prüfung | Befund |
|---|---|
| `dotnet build G19Control.sln -c Release --nologo` | 0 Warnungen, 0 Fehler (laufende `g19control.exe` wurden vorher automatisch geschlossen) |
| `g19macro pluginapitest` | 93 `[ok]`, 0 `[FEHL]`/`[FAIL]`, `Plugin-API-Test bestanden.`, Exitcode 0 |
| Parser `canvas` | `fill_rect` mit `x=10.5`, `color=#FF0000` und geclonten Argumenten korrekt erkannt |
| Ablehnung | `status` wird nicht als `canvas`-Anfrage interpretiert |
| Parser `context` | Request-ID 21 erkannt, falsche Info-Art abgelehnt |
| Kontext-Serialisierung | `profileName`, `pageIndex`, `onboardTest` als camelCase im JSON enthalten |
| Python-Helfer `py_compile` | ohne Fehler; snake_case-Funktionen und PascalCase-Aliase vorhanden |

**Nicht geprüft:** Kein LCD, kein Audiogerät und keine simulierte Eingabe verwendet. Die
Canvas-Ausführung, der Layer-Pfad und die Kontextübergabe sind headless über Parser, Serialisierung,
Build und die unveränderte `WpfLcdCanvas`-Implementierung nachgewiesen; die visuelle Abnahme am
Gerät bleibt offen.

## 33. Python-Video-Decoder und gemeinsamer Medien-Cache 2026-11-25

**Befund vor dem Fix:** Ein laufender `g19control.exe` (PID 11828) lag bei etwa 2,05–2,37 GB
Working Set beziehungsweise 2,28–2,48 GB Private Bytes und hielt 15 `BelowNormal`-Decoderthreads
sowie 16 gecachte MP4-Dateien unter `%APPDATA%\G19Control\plugins\__pr0gramm_cache`. Der
Python-Kindprozess `pr0gramm.py` selbst belegte nur etwa 50 MB. Ursache war der Host-Pfad:
`PythonPluginAdapter.ApplyVideo()` entfernte bei `video_stop` nur den Eintrag aus `_videos`, und
`Shutdown()` löschte nur diese Liste. Der gemeinsame `MediaCache.VideoEntry` mit Decoder-Thread und
letztem Bitmap wurde nie disposet; `MediaCache.Clear()` läuft nur über `WpfLcdCanvas.ClearCaches()`.

**Änderung Python:** Python-Clips öffnen einen eigenen `MediaCache.VideoHandle` statt eines Eintrags
im gemeinsamen Cache. `PythonVideoLifetime<THandle>` verwaltet die Handles transportunabhängig und
gibt sie bei `video_stop(id)`, `video_stop()` (ID 0), Quellwechsel, `Clear` und `Dispose` frei.
`PythonVideoClip.SameSource` verhindert einen Decoder-Neustart bei reinen Rechteckänderungen.
`VideoEntry.Dispose` ist idempotent, beendet den Thread und setzt das letzte Frame auf null.
`WpfLcdCanvas.DrawVideoFrame` zeichnet ein bereits dekodiertes Bild; der Compositor bekommt Frames
statt Pfade. Zusätzlich sind Video-/Tonstart und -stopp in `pr0gramm.py` unter `_media_lock` mit
Epochenzähler serialisiert, damit ein langsamer `_prepare` einer älteren Navigation keine veralteten
Overlays startet.

**Änderung C#-Pfad:** `MediaCache` legt Bilder und Videos jetzt in zwei begrenzten
`BoundedResourceCache<Entry>`-Instanzen ab (64 Bilder, 8 Videos). Die Richtlinie liegt WPF-frei in
`G19Control.Core.Capture`, verdrängt bei Überlauf den am längsten nicht mehr benutzten Eintrag und
gibt ihn samt Decoder-Thread frei. Jeder Treffer aktualisiert die Nutzung, sodass aktive Widgets und
Hintergründe erhalten bleiben. Damit ist auch ein C#-Plugin mit laufend neuen Pfaden begrenzt; die
öffentliche API bleibt bei `1.4.0.0`.

| Prüfung | Befund |
|---|---|
| `dotnet build G19Control.sln -c Release --nologo` | 0 Warnungen, 0 Fehler (laufender `g19control.exe` PID 11828 wurde vorher beendet) |
| `g19macro pluginapitest` | 111 `[ok]`, 0 `[FEHL]`/`[FAIL]`, `Plugin-API-Test bestanden.`, Exitcode 0 |
| Lebensdauer-Test | 11 neue Prüfungen: Öffnen, Geometrie ohne Neustart, Loop-/Pfadwechsel mit genau einer Freigabe, Stop je ID und alle, unbekannte ID, Freigabe beim Entladen |
| Cache-Test | 7 neue Prüfungen der Core-Richtlinie: Kapazität, LRU, Treffer ohne Neustart, ungültiger Eintrag mit einmaliger Freigabe, `Clear`, positive Kapazität |
| Python-Helfer `py_compile` | ohne Fehler |
| `pr0gramm.py` `py_compile` | ohne Fehler (Datei in `%APPDATA%`, nicht im Repo) |

**Nicht geprüft:** Es wurde kein neuer Live-Prozess mit dem Plugin gestartet und der Speicher danach
nicht erneut gemessen; ein LCD, ein Audiogerät und simulierte Eingaben wurden nicht verwendet. Der
Nachweis der Freigaben ist headless über Zählertypen geführt. `G19Control.MacroProbe` referenziert
`G19Control.App` nicht: geprüft ist die WPF-freie Cache-Richtlinie im Core, nicht `MediaCache` selbst
oder `WpfLcdCanvas`. Die tatsächliche Speicherentlastung im Dauerbetrieb bleibt offen.

## 34. Plugin-Sandbox-Primitives und blockierter AppContainer-Start 2026-11-25

**Befehl:** `g19macro sandboxtest` (gerätefrei, keine simulierten Eingaben, kein Audio, kein LCD).

| Prüfung | Befund |
|---|---|
| AppContainer-Profilname stabil, präfixiert, ohne Plugin-Text | `[ok]` |
| Plugin-ID bleibt hostseitig; Environment ist Whitelist ohne `USERPROFILE`/`APPDATA`/`PATH` | `[ok]` |
| CPU- und Commit-Limits bis Messung `null`; IPC-Defaults gesetzt | `[ok]` |
| Nachrichtenrate, parallele Requests, freigewordener Slot, JSON-Tiefe | `[ok]` (4/4) |
| Medienpfad-Broker: erlaubt, außerhalb, Traversierung, UNC, ADS, Gerätename, Platzhalter, relativ | `[ok]` (8/8) |
| Reparse Point | `[skip ]` – kein Symlink-Recht in dieser Umgebung |
| Python-Start ohne Richtlinie verweigert | `[ok]` – `Sandbox-Richtlinie fehlt; Python-Start verweigert.` |
| AppContainer-Profil erstellt und erneut geöffnet | `[ok]` – stabile `S-1-15-2-…`-SID |
| Pipe-DACL geschützt, nur Host/Worker, ohne `WRITE_DAC` | `[ok]` (3/3) |
| **AppContainer-Launch** | **`[FEHL]` – `Worker konnte nicht gestartet werden (Win32=575)`** |

**Gesamt:** 22 `[ok]`, 1 `[skip ]`, 1 `[FEHL]`, Exitcode 1. `g19macro pluginapitest` bleibt
unabhängig davon bei 111/111 mit Exitcode 0. Release-Builds von Core und MacroProbe: 0 Warnungen,
0 Fehler.

**Fehlersuche zu `575` (`ERROR_APP_INIT_FAILURE`):** Ein Minimal-Repro außerhalb des Repositories
startet `where.exe` mit `PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES` exakt nach der
Microsoft-Dokumentation und scheitert ebenfalls mit `575`. Elf Varianten liefern dasselbe Ergebnis:
mit/ohne `CREATE_SUSPENDED`, mit/ohne `CREATE_NO_WINDOW`, mit/ohne Unicode-Environment,
Minimal-Environment, `lpApplicationName` gesetzt oder `NULL`, Image mit/ohne Anführungszeichen,
Capability `S-1-15-3-1`, unbekannte Capability, lokales Image mit expliziter ACL, `cwd` gleich
`System32`, `Windows` oder sandbox-privates Temp. Ein Start über `Win32_Process.Create` außerhalb
des Harness-Jobs ändert nichts. Profil, SID und Registry-Hive sind vorhanden; `C:\Windows` und
`C:\Windows\System32` gewähren `ALLE ANWENDUNGSPAKETE` Lese-/Ausführungsrecht. Es gibt keinen
Ereignis- oder WER-Eintrag, der auf einen Fehler im Launcher hindeutet. Installierte Version:
`10.0.26300` (`26H2`).

**Einordnung:** Der Laufzeitnachweis für Token, Peer-PID und Job-Terminierung ist **nicht erbracht**.
Es gibt keinen ungeschützten Fallback: `Launch` bricht ab, der Worker bleibt suspendiert und wird
beendet, das Plugin startet nicht. Details und nächster Schritt in
`docs/TESTING.md` Abschnitt 13.2. C#-Plugins laufen unverändert im Host; kein
Render-Watchdog, keine gemessenen CPU-/Speicherbudgets, keine Hardware-, Audio- oder
Eingabetests in diesem Abschnitt.

## 35. C#-Worker-Proxy-Fundament, headless 2026-11-25

**Befehl:** `g19macro pluginapitest` (gerätefrei; kein Worker-Prozess, keine Pipe, kein
AppContainer, kein LCD, kein Audio, keine simulierte Eingabe).

| Prüfung | Befund |
|---|---|
| Framing Roundtrip und unvollständiger Puffer | `[ok]` (2/2) |
| Worker-`ILcdCanvas`: alle 11 Aufrufe mit Argumenten im Kompositor-Schema | `[ok]` (2/2) |
| Speicher: schreiben, lesen, Schlüssel, fehlender Schlüssel, `TryUpdate`, löschen | `[ok]` (6/6) |
| Host: Ereignis, Redraw, Input-Snapshot, Registrierung, Identität/Version | `[ok]` (5/5) |
| Echte `ILcdPlugin`-Instanz hinter den Proxys: Lifecycle, optionale Verträge, Render, BGRA-Frame, Shutdown | `[ok]` (5/5) |

**Gesamt:** `pluginapitest` **130/130** `[ok]`, Exit 0 (davon 19 neue Prüfungen). Release-Build
von `G19Control.PluginSandbox` und MacroProbe: 0 Warnungen, 0 Fehler. `g19macro sandboxtest`
bleibt unverändert bei 22 `[ok]`, 1 `[skip ]`, 1 `[FEHL]` (AppContainer `Win32=575`), Exit 1.

**Einordnung:** Damit ist nur die **Vertrags-Treue der Proxys im In-Process-Loopback** nachgewiesen.
Ein C#-Worker-Prozess existiert nicht; der Host-Loader lädt C#-DLLs unverändert direkt. Audio/PCM,
globale Layer, Host-Ereignisempfänger, Video-Decoder-Brücke und der hostseitige `ILcdPlugin`-Proxy
sind offen, `TryUpdate` ist nicht atomar. Siehe `docs/TESTING.md` Abschnitt 13.4.

## 36. Worker-Prozess und Named-Pipe-Transport, headless 2026-11-25

**Befehl:** `g19macro workertest` (gerätefrei; kein Loader-Umstieg, kein LCD, kein Audio, keine
simulierte Eingabe).

| Prüfung | Befund |
|---|---|
| Worker-Dispatcher: Ping, Echo, unbekannte Methode, Shutdown, Kanalantwort | `[ok]` (5/5) |
| Echte Named Pipe mit expliziter DACL; Peer-PID über `GetNamedPipeClientProcessId` | `[ok]` (2/2) |
| Request/Response mit Korrelations-ID und Echo über die Pipe | `[ok]` (2/2) |
| Timeout, CancellationToken, fremde Korrelations-ID, ungültiges JSON, ungültige Länge | `[ok]` (5/5) |
| Worker-Start fail-closed (`Win32=575`), keine PID/kein Peer, Pipe nicht erreichbar, sicheres `Stop()` | `[ok]` (5/5) |

**Gesamt:** `workertest` **19/19** `[ok]`, Exit 0. Release-Build von `G19Control.PluginSandbox`,
`G19Control.PluginWorker` und MacroProbe: 0 Warnungen, 0 Fehler. `pluginapitest` bleibt 130/130
(Exit 0); `sandboxtest` bleibt 22 `[ok]`/1 `[skip ]`/1 `[FEHL]` (Exit 1). Der Test übergibt
`grantAccess: false` und verändert daher keine Dateisystem-ACLs.

**Einordnung:** Der Transport ist echt, der Worker-Prozess ist es nicht: Der Client im
Transporttest ist der Testprozess selbst. Der AppContainer-Start scheitert maschinenweit mit
`Win32=575`, daher sind laufender Worker, Job-Terminierung und Token-Eigenschaften nicht
nachgewiesen. Es gibt keinen ungeschützten Fallback. Der Loader lädt C#-Plugins unverändert im
Host. Siehe `docs/TESTING.md` Abschnitt 13.5.

## 37. Hostseitiger ILcdPlugin-Proxy, headless 2026-11-25

**Befehl:** `g19macro proxytest` (gerätefrei; Loopback, kein Loader-Umstieg, kein LCD, kein
Audiogerät, keine simulierte Eingabe).

| Prüfung | Befund |
|---|---|
| Capabilities, Titel und Lifecycle der echten Plugin-Instanz im Worker | `[ok]` (2/2) |
| Storage-/Event-Requests des Workers und Audio-Fail-Closed ohne Dienst | `[ok]` (2/2) |
| Render-Replay mit Argumenten, Fehler-Rückreichung, letzter gültiger Frame | `[ok]` (3/3) |
| `ILcdFrameSource`: 307.200 BGRA-Bytes mit korrektem Inhalt | `[ok]` (1/1) |
| `OnInput`, `OnHostEvent`, `ILcdGlobalLayer`, `Shutdown`/`Dispose` | `[ok]` (3/3) |
| Begrenzter Render-Wait, Shutdown, Fault-Fail-Fast, Last-Frame-Fallback, idempotentes Dispose | `[ok]` (5/5) |

Gemessene Zeiten: hängender IPC-Aufruf 81 ms bei 80 ms konfiguriertem Timeout; Absturzpfad
0,05 ms. Das sind Obergrenzen für den UI-Thread, keine Durchsatzaussage.

**Gesamt:** `proxytest` **16/16** `[ok]`, Exit 0. Release-Build von `G19Control.PluginSandbox`,
`G19Control.PluginWorker` und MacroProbe: 0 Warnungen, 0 Fehler. `workertest` bleibt 19/19,
`pluginapitest` 130/130 (jeweils Exit 0); `sandboxtest` unverändert 22 `[ok]`/1 `[skip ]`/1
`[FEHL]` (Exit 1). `git diff --check` sauber.

**Einordnung:** Die Plugin-Instanz ist echt, der Prozess ist es nicht: Der Test verbindet Host und
Worker über `LoopbackChannelPair` im selben Prozess. Der AppContainer-Start scheitert weiterhin mit
`Win32=575`. Audio/PCM sind als Verträge abgebildet, aber ohne Audiogerät geprüft; `TryUpdate`
bleibt nicht atomar, die Video-Decoder-Brücke bleibt unfertig. Der Loader lädt C#-Plugins
unverändert im Host; der Proxy ist nicht aktiviert. Siehe
`docs/TESTING.md` Abschnitt 13.6.

## 38. Eingrenzung von `Win32=575`, headless 2026-11-25

**Befehle:** `g19macro sandboxtest`; zusätzlich ein eigenständiger C#-Minimal-Repro unter
`%TEMP%\opencode\acprobe` (außerhalb des Repositories, kein Gerät, kein Audio, keine simulierte
Eingabe).

| Prüfung | Befund |
|---|---|
| Baseline `g19macro sandboxtest` | 22 `[ok]`/1 `[skip ]`/1 `[FEHL]`, Exit 1; `Win32=575` beim AppContainer-Start |
| `HKCU\Console\LowBoxConsoleEnabled = 1` wie im Microsoft-Beispiel | weiterhin `Win32=575`; Wert danach wieder entfernt |
| Acht Startvarianten des Launchers: Suspend, No-Window, Unicode-Env, geerbte Env, `lpApplicationName = NULL`, `CreateProcessAsUser(NULL, …)` | alle `Win32=575` |
| `notepad.exe` statt `cmd.exe` (GUI-Subsystem) | `Win32=575` |
| SID eines installierten Pakets statt neu erzeugtem AppContainer-Profil | `Win32=575` |
| Kontrolle ohne `PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES` | `[ok]`, `cmd.exe` startet |

**Gesamt:** Der Fehler tritt beim AppContainer-Attribut selbst auf, nicht in unseren Flags, der
Environment-Whitelist, den ACLs, der Konsolen-Variante oder der Profil-SID. Der Start ist auf
Windows `10.0.26300` maschinenweit blockiert. `sandboxtest` bleibt bewusst rot, der Proxy bleibt
inaktiv, es gibt keinen ungeschützten Fallback. Die Probe hat keine tracked Dateien geändert.
Siehe `docs/TESTING.md` Abschnitt 13.2 und `docs/KNOWN_ISSUES.md` Nr. 47.

## 39. Portabler AppContainer-Laufzeitnachweis, 2026-11-25

**Zweck:** Ein ausführbares Paket, das ohne Agent, ohne Tastatur, LCD, Audio oder HID auf einer
anderen Windows-Maschine läuft und genau einen Log schreibt. Der Loader bleibt unverändert;
`RemoteLcdPlugin` wird nur im Test konstruiert, nicht in `PluginRuntime` aktiviert.

**Quellen:** `g19macro appcontainerproof [--log DATEI]` in
`src/G19Control.MacroProbe/Program.cs`; Probe-Plugin
`samples/G19Control.SandboxProbePlugin/SandboxProbePlugin.cs`; Paket
`appcontainerproof.zip` mit `appcontainerproof.exe`, `G19Control.PluginWorker.exe`,
`G19Control.SandboxProbePlugin.dll` und den selbst enthaltenen .NET-Runtime-Dateien.

**Ausführung fremd:** ZIP in einen **beschreibbaren** Ordner entpacken (nicht `C:\Program Files`,
weil der Test `grantAccess: true` ACLs setzt), `appcontainerproof.exe` doppelklicken,
`appcontainerproof.log` an den Agenten zurückgeben. Ohne Argument schreibt die exe das Log neben
sich; mit `--log <pfad>` dorthin. Ausgabe geht immer auch auf die Konsole.

**Ablauf:**

1. Environment-Gate: eigenes AppContainer-Profil, suspendierter `cmd.exe`-Start über
   `PluginSandboxLauncher`, Job-Zuweisung vor Resume, Tokenprüfung
   (`IsAppContainer`, 0 Capabilities), Process-Exit. Bei `Win32=575` oder einem anderen
   Startfehler: `[skip ]`, **Exit 2**, kein Plugin-Start, kein ACL-Zugriff.
2. Echter `PluginWorkerHost` mit `grantAccess: true`, `SandboxProbePlugin` als assemblyseitiger
   Instanz im Worker, `RemoteLcdPlugin` im Host: Peer-PID gegen Worker-PID, Capabilities, Titel,
   API-Version, Storage-Request, `Render`-Kommandos, `TryRenderFrame` mit 307.200 BGRA-Bytes.
3. Echter Prozessabsturz via `Process.Kill()`: Kanalfehler, fail-fast beim nächsten Render, letzter
   gültiger Frame, `Dispose` idempotent.

Exit-Codes: `0` = alle Nachweise bestanden, `2` = AppContainer-Umgebung nicht verfügbar/nicht
ausgeführt (`Win32=575` auf dieser Maschine), `1` = echter Fehler. Exit 2 ist **kein** Erfolg.

**Lokaler Befund (Windows `10.0.26300`):**

```text
== AppContainer-Laufzeitnachweis ==
  [skip ] AppContainer-Umgebung nicht ausführbar — Win32=575: Worker konnte nicht gestartet werden (Win32=575).
Exit 2: Kein Laufzeitnachweis erbracht.
```

`g19macro appcontainerproof --log …` liefert exakt diese Zeilen, Exit 2; die Logdatei enthält
dieselben Zeilen. Kein Worker, kein Plugin und keine ACL-Änderung ausgeführt. Release-Build der
Solution: 0 Warnungen, 0 Fehler. Keine Hardware-, Audio- oder Input-Tests.

**Erwartung auf einer Maschine mit funktionierendem AppContainer (Auszug):**

```text
  [ok  ] AppContainer-Umgebung ausführbar — SID=S-1-15-2-…, Token=AppContainer/0 Capabilities, PID=…
  [ok  ] Worker-Prozess gestartet — …
  [ok  ] Peer-PID ist der Worker-Prozess — Peer=…, Worker=…
  [ok  ] Capabilities stammen von der echten Plugin-Instanz — FrameSource/Animated/RemoveBg
  [ok  ] Render-Kommandos der echten Instanz im Worker erzeugt — clear:#101018 | fill_rect:9;9;10;10;#00FF00
  [ok  ] Frame-Inhalt geprüft — 9,2,1,255
  [ok  ] Kanal meldet den echten Absturz
  [ok  ] Render nach Absturz fail-fast — <100 ms
  [ok  ] Letzter gültiger Frame bleibt erhalten — fill_rect:9;9;10;10;#00FF00
AppContainer-Laufzeitnachweis bestanden. Exit 0.
```

Der Nachweis bestätigt dann einen echten AppContainer-Prozess mit korrektem Peer und Job, nicht
nur einen Loopback-Test. CPU-/Commit-Limits bleiben bis zu eigener Messung `null`; `TryUpdate`
bleibt über die Prozessgrenze nicht atomar; Audio/Video/HID sind nicht Teil dieses Tests. Siehe
`docs/TESTING.md` Abschnitt 13.7.

## 40. Einklappbare Karten, Settings-Dialog und Release-Gate, 2026-11-26

**Build und automatisierte Prüfungen:** `dotnet build G19Control.sln -c Release --nologo` und
`dotnet build G19Control.sln -c Debug --nologo` liefen mit SDK 10.0.404 jeweils mit **0 Warnungen,
0 Fehlern**. Danach: `g19macro selftest` **182/182 `[ok]`**, Exit 0; `g19macro shimtest`
**111/111**, Exit 0; `g19macro pluginapitest` Exit 0. Vor dem Release-Build wurde eine noch
laufende Testinstanz (`g19control`, PID 24068) beendet, weil sie DLLs im Ausgabeordner sperrte.

**Plugin-Gate (`--plugins`):** Mit der neu gebauten Sample-DLL im Pluginordner listet der
Release-Build 4 Plugins (`Beispiel`, `GB/GBC/GBA Emulator`, `pr0gram`, `pr0gramm`), der Debug-Build
5 Plugins (zusätzlich `Speichertest (Plugin)`). Beide Läufe melden dieselben zwei bekannten
`Bad IL format`-Fehler für die nativen `libmgba.dll` und `mgba_shim.dll`; das ist kein neuer
Fehler. Der Filter sitzt im Loader und greift über einen internen Marker, nicht über den
Plugin-Titel. Die vorher installierte Sample-DLL wurde vor dem Überschreiben unter
`%LOCALAPPDATA%\Temp\opencode\g19-plugin-backup\G19Control.SamplePlugin.dll.bak` gesichert.

**UI-Nachweis im Release:** `g19control.exe` (PID 10720), Fenster `G19 Control`. UI-Automation
über `AutomationElement.FromHandle` fand `SettingsButton`, aber keine Buttons `Testmuster` oder
`Schwarz`. `AppletCard`, `OsdCard` und `CaptureCard` lagen mit X-Koordinaten 804/1121/1439 in
getrennten Spalten auf gleicher Höhe; `BrightnessCard` war vorhanden. Für `BrightnessCard`,
`AppletCard`, `OsdCard`, `CaptureCard` und `VideoCard` wurde jeweils
`Expanded → Collapsed → Expanded` bestätigt. Der Settings-Dialog öffnete sich über den Knopf;
die Änderung `Deutsch → English → Übernehmen` übersetzte Hauptfenster und Dialog (u. a.
`Settings`, `General`, `Brightness`, `LCD brightness`, `Key brightness (RGB)`, `Apply`, `Close`),
die Rückkehr `English → Deutsch → Apply` stellte den deutschen Zustand wieder her. Danach wurde
`%APPDATA%\G19Control\profiles.json` auf den Stand ohne `Language`-Feld zurückgesetzt.

**Nicht geprüft:** Kein LCD-, Audio- oder Hardware-Eingabetest und keine simulierte Eingabe in
diesem Schritt; die Sichtbarkeit im Release und die Karten-/Sprachfunktion sind nur per
UI-Automation und Screenshot bestätigt. Die Nichtverfügbarkeit von AppContainer (`Win32=575`,
Abschnitt 39) bleibt unverändert.

## 41. Applet-Seiten und Pluginordner mit eigener ALC, 2026-11-26

**Build und automatisierte Prüfungen:** `dotnet build G19Control.sln -c Release --nologo` und
`dotnet build G19Control.sln -c Debug --nologo` liefen jeweils mit **0 Warnungen, 0 Fehlern**.
Danach: `g19macro selftest`, `g19macro shimtest` und `g19macro pluginapitest` jeweils **Exit 0**.
Vor dem Build wurde eine noch laufende UI-Testinstanz beendet, damit keine DLL im Ausgabeordner
gesperrt blieb.

**Plugin-Lader (`--plugins`):** Der Release-Build meldete
`3 Plugin(s), 0 Fehler` mit `GB/GBC/GBA Emulator (G19EmuPlugin.dll)`, `Beispiel
(G19Control.SamplePlugin.dll)` und `pr0gramm (pr0gramm.py)`. Der Debug-Build meldete
`4 Plugin(s), 0 Fehler` und zusätzlich `Speichertest (Plugin)
(G19Control.SamplePlugin.dll)`. Die früheren `Bad IL format`-Fehler für `libmgba.dll` und
`mgba_shim.dll` traten nicht mehr auf: Beide liegen mit der Einstiegs-DLL und `plugin.json` unter
`%APPDATA%\G19Control\plugins\G19Emu`, das Sample unter `...\plugins\Sample`. Python-Skripte und
`*.py.json` blieben im Plugin-Stamm; `plugin-data` blieb unverändert der Zustandsordner. Ein
Headless-Lauf `g19control.exe --plugins %LOCALAPPDATA%\Temp\opencode\g19-plugin-render` rendert alle
drei Release-Seiten (`GB_GBC_GBA Emulator.png`, `Beispiel.png`, `pr0gramm.png`) und meldet
**0 Rendertest-Fehler**. `LcdPluginApi.Current` blieb `1.4.0.0`; `ILcdPlugin` und `ILcdCanvas`
wurden nicht geändert.

**UI-Nachweis im Release:** Eine frische `g19control.exe`-Instanz (PID 27980) wurde per
UI-Automation geprüft. `AppletCard`, `AppletExecutable`, `RunningApplets`, `AppletPreview`,
`AppletPreviewHint` und `AutoRegisterApplets` waren **nicht** vorhanden. `ReloadAppletsButton`
hatte den Namen `Applets neu laden`, `ReloadPluginsButton` den Namen `Plugins neu laden`.
`AppletStatus` zeigte `10 Applet-Registrierung(en) aktiv … Applet-Seite wählt das Anzeigeziel`.
Die Seitenbuttons waren genau die zehn Registrierungen `Logitech Leistungsanzeige`,
`Logitech LCD-Uhr`, `Logitech LCD-Bildanzeige`, `Logitech LCD-Countdown-Zeitgeber`,
`Logitech LCD-Videoplayer für YouTubeT`, `Logitech LCD-POP3-Monitor`,
`Logitech LCD-RSS-Reader`, `Logitech LCD-Webcamanzeige`, `Logitech Medienanzeige` und
`Logitech LCD-Filmwiedergabe`; danach folgten `pr0gramm`, `Beispiel` und `GB/GBC/GBA Emulator`
sowie die eingebauten Seiten. Die Testinstanz wurde anschließend beendet.

**Nicht geprüft:** Keine Applet-Aktivierung am LCD, kein Hardware- oder Eingabetest und keine
simulierte Eingabe. Die UIA war ausschließlich eine Oberflächenprüfung. Das tatsächliche Entladen
eines collectible ALC kann durch native Handles oder laufende Threads verzögert werden; geprüft
wurde nur, dass `Unload()` angefordert wird.

## 42. Stabile Applet-Seitenbuttons bei Frame-Ereignissen, 2026-11-26

**Befund:** Im Test der vorherigen Fassung schienen die LGS-Applets nicht mit einem Klick
verfügbar zu sein. `LgsAppletHost.OnBackendFrameArrived` ruft je Frame `RaiseAppletsChanged()`; der
UI-Handler baute daraufhin `PagePanel` neu. Bei 5–20 fps wurde der Button unter dem Cursor
mehrfach pro Sekunde entfernt und neu erzeugt. Ein Klick konnte dabei verloren gehen oder erst nach
einem späteren Rebuild wirken. Zusätzlich war die Registrierung asynchron: Vor dem ersten
`lgLcdInit` gab es noch keine Seite, die angeklickt werden konnte.

**Fix und Nachweis:** `BuildPageButtons()` berechnet jetzt eine Signatur aus allen Seitentiteln
und Tags und überspringt den Aufbau, wenn sie unverändert ist. `AppletsChanged` aktualisiert den
Frame-Cache und die Statuszeile, nicht aber die Button-Elemente; `ApplyDevicePolicy`,
`RefreshScreens`, `OnReloadPlugins` und `OnReloadApplets` bauen weiterhin explizit neu. Release-
und Debug-Build liefen mit **0 Warnungen, 0 Fehlern**. Per UI-Automation wurde der Button
`Logitech LCD-Uhr` über mehrere Samples während laufender Applet-Frames gelesen; alle Samples
hatten dieselbe `RuntimeId` (`UNIQUE_RUNTIME_IDS=1`). Die Testinstanz (PID 30280) wurde danach
beendet.

**Nicht geprüft:** Kein Klick auf eine Applet-Seite, keine Applet-Aktivierung am LCD, kein
Hardware- oder Eingabetest. Der Nachweis betrifft nur die Stabilität der Oberflächenelemente.

## 43. Oberfläche entschlackt und Farbrad, 2026-11-26

**Änderung:** Die Karte `Start & Infobereich` wurde auf den Knopf `Einstellungen` reduziert; Sprache,
Autostart und beide Helligkeiten liegen nur noch im Settings-Dialog. Die Karte
`Tasten (G/M/LCD · Medientasten-Diagnose)` ist neu `KeyDiagnosticsCard` und wird in einer Release-
Build mit `Visibility.Collapsed` ausgeblendet. `AppletStatus` und der Text
`Applet „…“ auf dem LCD.` wurden entfernt; als Rückmeldung bleibt `Anzeige: …` in `ActionStatus`.
Die Karte `Hintergrundbeleuchtung` enthält jetzt `ColorWheel` mit HSV-Konversion aus
`G19Control.Core.Lcd.HsvColor`. Winkel und Radius kommen aus Maus/Pointer oder den Pfeiltasten, die
Helligkeit aus dem Regler; `ColorChanged` feuert erst beim Abschluss der Auswahl und wird über
`Rgb565` quantisiert, gesendet und im Profil gespeichert.

**Nachweis:** Release- und Debug-Build liefen mit **0 Warnungen, 0 Fehlern**. `selftest`,
`shimtest` und `pluginapitest` endeten mit Exit 0; der Selbsttest enthält sieben neue Prüfungen für
Rot/Grün/Blau, Schwarz, Grau, RGB-Roundtrip und RGB565-Kompatibilität. Per UI-Automation in einer
frischen Release-Instanz (PID 26776) wurden 250 Elemente gelesen: `SETTINGS_BUTTON=2`,
`COLOR_WHEEL=1`, `DIAG_CARD=0`, `START_INFO_CARD=0`, `APPLET_COUNT_TEXT=0`,
`APPLET_ON_LCD_TEXT=0`, `AUTOSTART_TEXT=0`, `LANGUAGE_TEXT=0`. Der Aufruf des
Einstellungsbuttons öffnete den Dialog (PID 21388) mit Sprache, Autostart und `Übernehmen`. In einer
Debug-Instanz (PID 4780) waren `DIAG_CARD=3` und `DEBUG_BUTTONS=8` sichtbar. Alle Testinstanzen
wurden danach beendet.

**Nicht geprüft:** Kein Hardwaretest, kein Farbechtheitsvergleich am LCD, kein Maus-/Tastendrag am
Farbrad und keine echte Applet-Aktivierung. Die UIA war eine Oberflächenprüfung; die HSV-Konversion
wurde nur im Geräte-unabhängigen Selbsttest geprüft.

## 44. Farbrad-Hit-Test und OSD in Release fix / in Debug wählbar, 2026-11-26

**Änderung:** `ColorWheel._surface` bekam `Background = Brushes.Transparent`. Ohne diesen Pinsel
hat ein `Canvas` keine Trefferfläche; weil `Image` und Auswahlring `IsHitTestVisible = false` sind,
kam vorher kein `MouseLeftButtonDown` im Rad an. Die OSD-Auswahl (`OsdSource`, `OsdDuration`,
`OsdDurationLabel`, `LcdSettingsHint`) ist im Release aus `MainWindow.xaml` herausgeblendet; im
Debug-Build ist sie in der Karte `Anzeige` sichtbar und änderbar. Die Standardwerte bleiben
`LcdMediaOverlay.DefaultSource` = `Video` und `DefaultDuration` = 3 s. Der Release-Ladepfad ruft
`ProfileSettings.Normalize(enforceFixedOsd: true)` auf und migriert damit alte Profile von
`Windows`/`Both` oder 2,2 s auf Video/3000 ms; der Debug-Ladepfad behält eine bewusst gesetzte
Auswahl, verwirft ungültige Quellen und klemmt die Dauer auf 0,6–10 s. Die LCD-Taste
`Einstellungen` ruft nicht mehr `CycleVolumeSource()` auf, sondern zeigt mit
`Overlay.Show(Overlay.Current(now), now)` die aktuelle Ansicht – im Release Video/3 s, im Debug
die gewählte Quelle und Dauer.

**Nachweis:** Release- und Debug-Build liefen mit **0 Warnungen, 0 Fehlern**. `selftest`,
`shimtest` und `pluginapitest` endeten mit Exit 0. Der OSD-Teil des Selbsttests bestätigt
`Profil-OSD-Quelle = Video`, `Profil-OSD-Dauer = 3 s`, die Release-Migration von `Both`/2200 ms auf
Video/3000 ms, den Debug-Erhalt von `Windows`/1400 ms, das Klemmen auf 10 s,
`Overlay-Standarddauer = 00:00:03`, die Auto-Hide-Grenzen sowie die unveränderte
Tasten-/APPCOMMAND-Zuordnung. Per UI-Automation wurden frische Instanzen geprüft: Release
(PID 27224, 221 Elemente) mit `COLOR_WHEEL=1`, `OSD_SOURCE=0`, `OSD_DURATION=0`,
`LCD_SETTINGS_HINT=0`, `OSD_TEXT=0`; Debug (PID 7632, 247 Elemente) mit `COLOR_WHEEL=1`,
`OSD_SOURCE=1`, `OSD_DURATION=1`, `LCD_SETTINGS_HINT=1`, `OSD_TEXT=3`. Beide Testinstanzen wurden
danach beendet.

**Nicht geprüft:** Kein Hardwaretest, kein LCD-Frame und kein echter Maus-/Tastendruck am Farbrad
oder an der LCD-Taste `Einstellungen`. Die UIA prüft nur die Sichtbarkeit der Steuerelemente in den
beiden Builds; die Klickbarkeit des Farbrads wurde aus dem WPF-Hit-Testing-Pfad hergeleitet und
nicht am Gerät bestätigt. Frühere simulierte PostMessage-/Maus-Versuche erreichten das Fenster nicht
(`FG` war nicht das App-Fenster) und sind daher kein Nachweis.

## 45. Kartengruppen, stabile Applet-Karten und Farbrad-BGRA, 2026-11-26

**Änderung:** Die Kartenleiste hat drei getrennte `WrapPanel`s in einem `StackPanel`: eingebaute
Karten (`Auto`, Layouts, feste Karten), Plugin-Seiten und Applet-Registrierungen. Zwischen den
Gruppen steht genau eine Zeile Abstand; die deutsche Bezeichnung bleibt `Karte`, englisch `Card`.
`BuildPageButtons()` schreibt die drei Panels getrennt und nimmt die Gruppen in die
Signatur auf. `LgsAppletHost.Applets` sortiert nach `entry.Sequence` statt nach `IsForeground`,
damit eine aktivierte Applet-Karte ihren Platz nicht wechselt. `Externe neu laden` ersetzt
`Plugins neu laden` und `Applets neu laden`; die Profilkarte enthält nur `Neu`, `Löschen` und
`LED aus`, und die Meldung `N LCD-Applet(s) gestartet · N bekannt` wurde entfernt. Im Farbrad
packt `HsvColor.ToBgra32` die Kanäle jetzt als `0xAARRGGBB` statt mit vertauschtem R/B.

**Build und automatisierte Prüfungen:** `dotnet build G19Control.sln -c Release --nologo` und
`dotnet build G19Control.sln -c Debug --nologo` liefen mit SDK 10.0.404 jeweils mit **0 Warnungen,
0 Fehlern**. Danach: `g19macro selftest` **196/196 `[ok]`**, `Selbsttest bestanden.`, Exit 0;
`g19macro shimtest` und `g19macro pluginapitest` jeweils Exit 0. Der Selbsttest prüft zusätzlich
`0xFFFF0000`, `0xFF00FF00`, `0xFF0000FF` und `0xFF0800FF` für die `Bgra32`-Packung.

**UI-Nachweis im Release:** Eine frische `g19control.exe`-Instanz (PID 26840) wurde per
UI-Automation über `AutomationElement.FromHandle` geprüft: **233 Elemente**, `KARTE_LABELS=1`,
`SEITE_LABELS=0`, `EXTERNAL_BTN=2`, `OLD_PLUGIN_BTN=0`, `OLD_APPLET_BTN=0`,
`PROFILE_M1/M2/M3=0`, `NEU/LOESCHEN/LED_AUS=2` und `OLD_APPLET_STATUS=0`. Die Buttons lagen in
drei getrennten Zeilen: `Auto`/`Uhr` auf Y=606 (eingebaut), `Beispiel`/`pr0gramm` auf Y=639
(Plugin), die Applet-Karten darunter. Nach fünf stabilen Samples wurden zehn Applet-Karten erfasst
und `Logitech LCD-POP3-Monitor` per UI-Automation `InvokePattern` aktiviert. Vorher und nachher
waren Namen, Reihenfolge und Bounding-Rectangles identisch (`ORDER_AND_POSITION_STABLE=True`);
die Statuszeile meldete `Anzeige: Logitech LCD-POP3-Monitor`. Die Testinstanz wurde danach
beendet.

**Nicht geprüft:** Kein Hardware-, LCD- oder echter Maus-/Tastaturtest. Die UIA-Invoke-Aktivierung
ist eine Oberflächenprüfung und kein Nachweis für das Anzeigeziel am Gerät. Die Applet-Registrierung
kam asynchron; der Vergleich startete erst nach fünf unveränderten Samples, damit späte
Registrierungen das Ergebnis nicht verfälschen.

## 46. Entfernte Einstellungen im Debug-Build wieder verfügbar, 2026-11-26

**Änderung:** Die ehemaligen Steuerelemente der Karte `Start & Infobereich` sind im Debug-Build in
einer eigenen, per `Visibility.Collapsed` im XAML vorbereiteten Karte `Start & Infobereich (Debug)`
wieder vorhanden: Sprachauswahl, `Mit Windows starten`, Autostart-Status inklusive Pfad-Tooltip und
der Hinweis zum Tray-Symbol. Die Kopplung erfolgt erst im Debug-Zweig des Konstruktors; die
Handler `OnDebugLanguageChanged` und `OnDebugAutostartToggled` rufen `SetUiLanguage` plus
`SaveProfiles` beziehungsweise `ApplyAutostart` auf und benutzen dieselben Sperrflags wie früher.
`ApplyAutostart` und `SetUiLanguage` spiegeln den Wert zurück in die Debug-Karte, auch wenn er aus
dem Settings-Dialog kam. Die OSD-Quelle/-Dauer und der LCD-Tasten-Hinweis bleiben unverändert
Debug-only; der Release bleibt schlank.

**Build und automatisierte Prüfungen:** `dotnet build G19Control.sln -c Release --nologo` und
`dotnet build G19Control.sln -c Debug --nologo` liefen mit SDK 10.0.404 jeweils mit **0 Warnungen,
0 Fehlern**. Danach: `g19macro selftest` **196/196 `[ok]`**, Exit 0; `g19macro shimtest` und
`g19macro pluginapitest` jeweils Exit 0. `git diff --check` meldete keine Whitespace-Fehler.

**UI-Nachweis:** Frische Instanzen wurden per UI-Automation geprüft. Release (PID 3228, 231
Elemente): `StartInfoDebugCard=0`, `DebugLanguageSelect=0`, `DebugAutostartCheck=0`,
`OSD_SOURCE=0`, `OSD_DURATION=0`. Debug (PID 17316, 266 Elemente): `StartInfoDebugCard=1`
(visible), `DebugLanguageSelect=1` (visible), `DebugAutostartCheck=1` (visible),
`START_INFO_HEADER=3`, `OSD_SOURCE=1`, `OSD_DURATION=1`. Beide Instanzen wurden danach beendet.

**Nicht geprüft:** Kein Hardwaretest und keine Registry-Änderung. Die Autostart-Checkbox und die
Sprachauswahl wurden nicht per UIA betätigt; der Nachweis betrifft nur Sichtbarkeit und Verdrahtung
im Code. Das Wiederherstellen betrifft ausschließlich Debug-Einstellungen; der Haken
`Applets beim Start registrieren` und `AutoRegisterLgsApplets` bleiben weiterhin entfernt.

## 47. Video-Status in der Lautstärkezeile, Helligkeit und M-LED-Probe nur im Debug, 2026-11-26

**Änderung:** `VideoStatus` wurde aus der eigenen Zeile unter der Video-Steuerung in die horizontale
`Lautstärke`-Zeile verschoben (`Margin="12,0,0,0"`, `MaxWidth="110"`, `TextTrimming="CharacterEllipsis"`
und Tooltip mit dem vollen Text). Die Karte `Helligkeit` mit LCD- und Tasten-Helligkeit, die
Tasten-Helligkeit im Settings-Dialog sowie die M-LED-Zeilen `Kurz` / `Lang` / `Ziffer` mit
`Übernehmen` und die Probe `Zahl → LEDs` sind per XAML `Visibility="Collapsed"` vorbereitet und
werden nur im Debug-Zweig des Konstruktors beziehungsweise des Settings-Dialogs sichtbar
geschaltet. Die Release-Oberfläche nutzt für die LCD-Helligkeit weiterhin den Dialog
`Einstellungen` (oder ein Makro) und für die M-LED-Zeiten die Defaults 120 / 600 / 1000 ms aus
`Profile.Led`. Die Device-Policy schaltet die Debug-Karten weiterhin nach Fähigkeit ein oder aus.

**Build und automatisierte Prüfungen:** `dotnet build G19Control.sln -c Release --nologo` und
`dotnet build G19Control.sln -c Debug --nologo` liefen mit SDK 10.0.404 jeweils mit **0 Warnungen,
0 Fehlern**. Danach: `g19macro selftest` **196/196 `[ok]`**, Exit 0; `g19macro shimtest` und
`g19macro pluginapitest` jeweils Exit 0. `git diff --check` meldete keine Whitespace-Fehler.

**UI-Nachweis:** Frische Release- und Debug-Instanzen wurden per UI-Automation geprüft. In beiden
Builds lag `VideoStatus` auf derselben Zeile wie `VideoVolumeLabel` (`DY=1`) und rechts davon
(`STATUS_RIGHT=True`, Text `aus`). Release: `DebugDisplayBrightnessSlider=0`,
`DebugKeyBrightnessSlider=0`, `DebugLedShortPulse=0`, `DebugLedProbe=0`,
`SettingsDebugKeyBrightnessSlider=0`, `StartInfoDebugCard=0`. Debug: alle sechs genannten Elemente
`PRESENT=True` und `VISIBLE=True`. Der Settings-Dialog wurde per `InvokePattern` geöffnet und über
`SettingsCloseButton` wieder geschlossen, ohne `Übernehmen` zu betätigen. Beide Instanzen wurden
danach beendet.

**Nicht geprüft:** Kein Hardware-, LCD-, Registry- oder echter Maus-/Tastaturtest. Die Änderung
betrifft nur Anordnung und Sichtbarkeit; die Hardwarepfade für Helligkeit und Beleuchtung blieben
unverändert. Simulierte Eingaben aus früheren Runden erreichten das Fenster nicht und gelten nicht
als Nachweis.

## 48. Rechte Spalte mit sichtbarem Scrollbalken und eingeklappten Modulen, 2026-11-26

**Änderung:** Der rechte `ScrollViewer` hat jetzt `VerticalScrollBarVisibility="Visible"` statt
`Auto`. Alle Expander in der rechten Spalte (`VideoCard`, `BacklightCard`, `ProfileCard`,
`GKeyCard`, `ModeLedCard`, `BrightnessCard`, `StartInfoDebugCard`, `KeyDiagnosticsCard`) starten mit
`IsExpanded="False"`; die linke `Anzeige` bleibt `Expanded`. Damit stehen die Kopfzeilen bis zum
Button `Einstellungen` ohne Scrollen im Fenster, während der Scroll-Indikator weiterhin dauerhaft
sichtbar ist. In der Fußzeile trägt `LcdStatusBadge` jetzt einen abschließenden Trennpunkt, und
`StatusBar` hat 6 px linken Abstand; damit erscheint `LCD ok · Beleuchtung ok …` statt
`LCD okBeleuchtung ok …`.

**Build und automatisierte Prüfungen:** Nach dem Stopp einer verbliebenen Testinstanz liefen
`dotnet build G19Control.sln -c Release --nologo` und `dotnet build G19Control.sln -c Debug --nologo`
mit SDK 10.0.404 jeweils mit **0 Warnungen, 0 Fehlern**. Danach: `g19macro selftest` **196/196
`[ok]`**, Exit 0; `g19macro shimtest` und `g19macro pluginapitest` jeweils Exit 0.
`git diff --check` meldete keine Whitespace-Fehler. Ein erster Buildlauf scheiterte nur daran, dass
eine zuvor gestartete `g19control.exe`-Testinstanz noch DLLs im `bin/Release`-Ordner hielt; nach dem
Beenden der Testinstanz war der Build sauber.

**UI-Nachweis:** Frische Instanzen wurden per UI-Automation geprüft. Release: 92 Elemente, ein
sichtbarer vertikaler `ScrollBar` (X=1771), Header `Video auf LCD` (Y=287),
`Hintergrundbeleuchtung` (Y=338), `Profile …` (Y=389), `G-Tasten …` (Y=440) und `M-LEDs …`
(Y=491) alle `STATE=Collapsed` und `IN_WINDOW=True`; `SettingsButton` `VISIBLE=True`,
`IN_WINDOW=True` (Y=555). Debug: 122 Elemente, ebenfalls ein sichtbarer vertikaler Scrollbalken;
dieselben fünf Header plus `Helligkeit` (Y=542), `Start & Infobereich (Debug)` (Y=662) und
`Tasten (G/M/LCD · Medientasten-Diagnose)` (Y=713) alle `Collapsed` und im Fenster;
`SettingsButton` bei Y=606 sichtbar. Die linke `Anzeige` blieb in beiden Builds `Expanded`. Die
Fußzeile lautete in beiden Builds `LCD ok ·` / `Beleuchtung ok  ·  G-Tasten ok  ·  LGS-Shim aktiv`.
Die Testinstanzen wurden danach beendet.

**Nicht geprüft:** Kein Hardware-, LCD- oder echter Maus-/Tastaturtest. Die UIA prüft nur Sichtbarkeit,
Position und ExpandCollapse-Zustand. Die Anordnung des Video-Status aus Abschnitt 47 bleibt erhalten,
wird aber erst nach dem Aufklappen von `Video auf LCD` sichtbar.

## 49. Windows-Installer 1.0, Beispielplugins und LGS-Applet-Migration, 2026-11-26

**Änderung (historisch):** In einem früheren Entwicklungszweig kam das Projekt
`installer/G19Control.Installer` mit `g19install.exe` hinzu. Es installiert und deinstalliert
Core/UI, die drei Beispielplugins und Verzeichnisse, schreibt Add/Remove-Eintrag und
Startmenü-Verknüpfung, inventarisiert LGS, sichert Applets additiv und registriert sie im
bestehenden Applet-Loader. `MainWindow.xaml.cs` liest
`%ProgramData%\G19Control\Applets\applets.json` innerhalb von `DiscoverAppletExecutables()` mit;
es gibt keine zweite Lade- oder Registrierlogik. Der feste Payload liegt unter
`installer/payload`, das Paketierungsskript unter `scripts/package.ps1`. `main` blieb unverändert.

**Build und automatisierte Prüfungen:** Nach dem Stopp verbliebener Testinstanzen liefen
`dotnet build G19Control.sln -c Release --nologo` und `-c Debug --nologo` mit SDK 10.0.404
jeweils mit **0 Warnungen, 0 Fehlern**. Danach: `g19macro selftest` **196/196 `[ok]`**, Exit 0;
`g19macro shimtest` und `g19macro pluginapitest` jeweils Exit 0. `g19install scenarios` lieferte
**Alle 11 Szenarien bestanden**, Exit 0. Neu gegenüber der ersten Fassung ist die Prüfung des
JSON-Vertrags: der Installer serialisiert camelCase (`applets`, `appPath`, `friendlyName`), weil
der bestehende Loader genau diese Schlüssel liest. Während der Entwicklung wurden dabei zwei
Fehler gefunden und behoben: PascalCase-Schlüssel hätten registrierte Applets unsichtbar gemacht,
und eine fehlende Verzeichniserzeugung ließ Szenario 2 scheitern. `git diff --check` meldete keine
Whitespace-Fehler.

**Lesende Realinventur:** `g19install inventory` erkannte auf diesem Rechner
`Logitech Gaming Software 9.04.49` in `C:\Program Files\Logitech Gaming Software` mit den
Komponenten `LCore.exe`, `RestartLCore.exe`, `Applets` und `uninstallhlpr.exe`. Aus
`settings.json` wurden 16 Einträge gelesen: zehn autostartfähige Identitäten auf neun eindeutigen
`LCD*.exe`-Dateien (`LCDClock.exe` mit zwei Anzeigenamen) sowie sechs nicht autostartfähige
Einträge, die nicht registriert werden. Der Lauf war rein lesend; es wurde keine LGS-Datei,
keine Registry und kein Gerät verändert. `MI_00` ist bereits an libusbK gebunden, `MI_01` an
HidUsb; der Installer erkennt das als „keine Treiberänderung nötig“.

**Paketierung:** `scripts/package.ps1 -Version 1.0.0` baute erneut, prüfte die fest verdrahteten
Plugin- und Zadig-Prüfsummen, legte `Core/` aus dem Release-Ausgabeverzeichnis an, verweigerte
Cache/Python-Bytecode und erzeugte `artifacts\G19Control-1.0.0-x64.zip` (damals 36 Einträge,
heute 45 mit Bridge-Payload, `LICENSE` und `SOURCE_OFFER.md`) sowie `artifacts\SHA256SUMS.txt`. An `libmgba.LICENSE` wurde vor dem Paketieren nur
abschließender Leerraum einer Zeile entfernt; die Prüfsumme in `installer\payload\README.md` wurde
entsprechend aktualisiert. Die Brücken-Parität aus Abschnitt 50 und die Erläuterung zum
ADIG/WHQL-Mismatch (`INSTALLER.md` 5, `RELEASE_NOTES_1.0.md`) änderten die paketierten Docs
(`INSTALLER.md`, `KNOWN_ISSUES.md`, `LGS_MIGRATION.md`, `RELEASE_NOTES_1.0.md`), daher wurde das
Paket erneut erzeugt. Die erste Fassung nutzte `Compress-Archive` und war **nicht**
byte-reproduzierbar (zwei Läufe: `9245BE…` und `96088F…`, später `E54472…`), weil die
ZIP-Einträge aktuelle Zeitstempel trugen. `scripts/package.ps1` wurde deshalb auf ein sortiertes
`ZipArchive` mit festem Zeitstempel (`2026-11-26T00:00:00Z`) umgestellt. Die beiden letzten Läufe
lieferten bytegleiche Pakete; der Stand vor dem Zadig-Bündel hatte die SHA256
`3EB4788D836B6C5C49EE954E1EB3BD337C2DA2B37B476153E3EAC72CD86CCE05`. Nach Aufnahme des
Zadig-Payloads (Abschnitt 51) wurden erneut zwei bytegleiche Läufe durchgeführt; der aktuelle
Hash war `5077E506ED673B8A599608FF250647FFE641926F546A40EE0792F6F58F8E2193` (historischer Stand,
identisch mit dem damaligen `artifacts\SHA256SUMS.txt`); die aktuellen Werte stehen in Abschnitt 62. Die ZIP-Liste wurde
geprüft: keine PDBs, keine Testwerkzeuge (`g19macro`, `g19hid`, `g19lcd`), keine Logs, keine
Cookies und kein Medien-Cache. Der Skript-Gate lehnt hart ab: Pfade ohne `bin\Release`,
Debug-Artefakte, PDBs, `*.session.json` sowie literale `ppuid=…`-, Private-Key-, Bearer- und
Session-Werte. Damit sind nur freigegebene Release-Artefakte im Paket; die drei Beispielplugins
bleiben enthalten (die `G19EmuPlugin.dll` enthält nachweislich einen `obj\Release`-Pfad).
Das Benutzerprofil und untracked Audit-/Auftragsdateien wurden nicht verändert.

**Szenarien im Einzelnen:** S1 LGS abwesend, S2 LGS ohne Applets, S3 drei Applets mit
erfolgreicher Sicherung, S4 zwei Identitäten derselben EXE, S5 fehlende deklarierte Abhängigkeit
(gesichert, aber nicht registriert), S6 echte exklusive Dateisperre mit fehlgeschlagener
Sicherung (nicht als Erfolg ausgegeben), S7 vorhandene Registrierung bleibt erhalten und wird
ergänzt, plus der camelCase-Lader-Vertrag. Alle Szenarien laufen in temporären Fixture-Bäumen
unter `%LOCALAPPDATA%\Temp\g19install-tests-*` ohne Registry-Schreibzugriff, ohne LGS-Änderung
und ohne Hardware.

**Nicht geprüft:** Kein Hardware-, LCD-, Beleuchtungs-, G-/M-Tasten-, Replug- oder echter
Eingabetest; kein Schreibzugriff auf eine echte LGS-Installation und kein Eingriff in die
Registry. `install`, `uninstall` und `driver --install/--restore` wurden nicht gegen das
Produktionssystem ausgeführt, sondern nur die Szenarien und die lesenden Kommandos. Die
tatsächliche Ausführbarkeit migrierter Applets kann erst der laufende LGS-Shim mit Hardware
zeigen; der Migrationsbericht behauptet nur Sicherung und statische Prüfung. M4 bleibt offen,
es gibt keine Codesignatur und keinen WHQL-Treiber. Die 1.0 ist als Public-Release ohne
Signatur und ohne WHQL-Freigabe veröffentlicht; die genannten Punkte bleiben bekannte Grenzen.

## 50. x86/x64-Brücken-Parität (2026-11-27)

**Ziel:** Die x64-Brücke ist nicht mehr nur ein AIDA64-Sonderfall, sondern steht der x86-Brücke
im Dokumentations- und Prüfumfang gleich. „Gleicher Ort“ bedeutet denselben CLSID-Relativpfad
`CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary` im jeweiligen Registry-View:

| Architektur | Registry-View | Ziel |
|---|---|---|
| x86 | `HKLM\SOFTWARE\WOW6432Node\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary` | `tests\native\lgs-applet-bridge\bin\x86\LgLcdApi.dll` |
| x64 | `HKLM\SOFTWARE\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary` | `tests\native\lgs-applet-bridge\bin\x64\LgLcdApi.dll` |

„Gleiche Prio“ bedeutet: Beide DLLs werden aus demselben `lgLcdApi.c` gebaut; `slot_update_bitmap`
übernimmt das dritte Argument `priority` unverändert und schreibt es im keyed Wire-Format an
Offset 12 (`put_u32(payload + 12, priority)`). Der managed Host liest dasselbe Feld für beide
Architekturen (`LgLcdApiSession.UpdateBitmap`), protokolliert es und wendet keine
architekturspezifische Prioritätsregel an. Die Vordergrundwahl bleibt Sache des Hosts und der
Registrierungsreihenfolge, nicht der Bitness.

**Nachweis:** `& tests\native\lgs-applet-bridge\check-bridge-registration.ps1` lief lesend mit
Exit 0. Es prüft beide `ServerBinary`-Ziele, die vorhandenen DLLs, die gemeinsame Quelle in
`build-applet-bridge.ps1` und genau ein `priority`-Feld im Code. Der Befund bestätigt den schon
auf diesem Host gesetzten x86- und x64-Redirect; es war keine Registry-Änderung nötig. Es wurde
keine LGS-Datei ersetzt und keine dritte Instanz von g19control gestartet. Die dynamische
Ausführbarkeit von AIDA64 bleibt an die Bedingungen aus Abschnitt 9 gebunden (genau **eine**
g19control-Instanz, laufender IPC-Host).

## 51. Zadig im Release-Paket, 2026-11-27

**Ziel:** Die libusbK-Bindung ist auch auf einem frischen Rechner vorbereitbar, ohne dass der
Anwender Zadig separat beschaffen muss. Umgesetzt wurde die vom Benutzer gewählte Variante
„Zadig ins ZIP bündeln“, nicht der stille Zertifikatsimport und nicht `wdi-simple`.

**Geprüfte Herkunft:** `zadig.exe` aus `G19-Research\tools\zadig` wurde unverändert nach
`installer/payload/Tools/Zadig/zadig.exe` kopiert. `Get-AuthenticodeSignature` meldet `Valid`,
Signer `CN=Akeo Consulting, …`, Issuer `CN=Sectigo Public Code Signing CA EV R36`,
Thumbprint `3DBC3A2A0E9CE8803B422CFDBC60ACD33164965D`. Version `2.9.788`,
5.334.088 Bytes, SHA256 `4ECAA95DF3DA3621486A043AEF8B3050B8BAFE7C901402871E816229EF82039B`.
Der Hash ist sowohl im Installer (`ZadigManager.ExpectedSha256`) als auch in
`scripts/package.ps1` fest verankert; eine abweichende Payload-Kopie bricht den Build ab.

**Upstream-Befund:** Zadig ist GUI-only („not and will never be designed to take commandline
arguments“). `zadig.ini` unterstützt `general.exit_on_success`, `device.list_all` und
`driver.default_driver=2` (libusbK), lädt aber kein Preset und wählt kein Gerät vor. Ein `*.cfg`
wird nur über `Device → Load Preset Device …` gelesen. Die internen `installer_x64.exe` und
`installer_x86.exe` lehnen einen direkten Start ab und werden nicht gebündelt. Der GUI-Klick
auf `Install Driver` bleibt daher bewusst erhalten; es gibt keinen stillen Zertifikatsimport
(`security.disable_cert_install_warning` wird nicht gesetzt).

**Payload und Gate:** `Tools/Zadig` enthält zusätzlich `zadig.ini`, `g19-mi00.cfg`
(`VID=0x046D`, `PID=0xC229`, `MI=0x00`, ohne Description-Filter), `README.md` und die
vollständigen GPLv3-/LGPLv3-Texte. `package.ps1` prüft alle sechs Dateien gegen feste
Prüfsummen und lehnt `installer_*.exe` sowie `Zadig.log` hart ab. Das ZIP hatte damals 36 Einträge
(heute 45); zwei aufeinanderfolgende Läufe waren bytegleich mit SHA256
`5077E506ED673B8A599608FF250647FFE641926F546A40EE0792F6F58F8E2193`
(historischer Stand; aktuelle Werte in Abschnitt 62).

**Installer-Verhalten:** `ZadigManager` sucht in der Reihenfolge `--zadig-path`, Payload,
installiertes `%ProgramFiles%\G19Control\Tools\Zadig`, `PATH` und bekannte Programmordner. Die
gefundene EXE wird in den installer-eigenen Tools-Ordner kopiert; `zadig.ini` und Preset liegen
im Arbeitsverzeichnis des erhöht gestarteten Prozesses. Nach dem Exit (oder dem konfigurierten
`--zadig-timeout`) verifiziert `DriverManager` unabhängig `MI_00 = libusbK` und `MI_01`
bitgleich zum vorher erfassten Snapshot. `--zadig` erzwingt den GUI-Pfad, `--no-zadig`
deaktiviert den Fallback. Der stille `pnputil`-Pfad und `driver --restore` bleiben unverändert.

**Build-/Testlauf:** `dotnet build G19Control.sln -c Release --nologo` 0 Warnungen/0 Fehler;
`g19install scenarios` erneut mit allen 11 Szenarien bestanden, Exit 0; `g19install driver --status` Exit 0 und
lesend; `git diff --check` ohne Whitespace-Fehler. `g19macro selftest`, `shimtest`,
`pluginapitest` und `check-bridge-registration.ps1` blieben in dieser Runde unverändert grün.

**Nicht geprüft:** Der Zadig-GUI-Klick wurde nicht ausgeführt; es gab keinen Treiberwechsel,
keinen Registry-Schreibzugriff und keinen Hardwaretest. Der Nachweis beschränkt sich auf
Signatur, Version, Hash, GUI-Konfiguration, Paketierung und die lesenden Installer-Prüfungen.
Die dynamische Applet-Ausführbarkeit und M4 bleiben offen; eine öffentliche Freigabe gibt es
weiterhin nicht.

## 52. Portable ZIP als Installer-Fallback, 2026-11-27

**Ziel:** Neben dem Installer gibt es ein zweites Release-Artefakt, mit dem sich G19Control auch
dann starten lässt, wenn `g19install.exe` nicht läuft, keine Adminrechte gewährt werden oder
`%ProgramFiles%` nicht beschreibbar ist.

**Aufbau:** `installer/portable/ANLEITUNG.md` beschreibt Entpacken nach `C:\Tools\G19Control`,
Kopieren der Plugins in den regulären Loader-Pfad `%APPDATA%\G19Control\plugins`, Start von
`g19control.exe`, `--plugins`/`--render`, die Zadig-GUI für `MI_00`, LGS-Hinweise und das
Aufräumen. Vorhandene `*.json`-Dateien werden dabei nicht überschrieben. `scripts/package.ps1`
legt das portable ZIP aus demselben Release-Build und denselben geprüften Payload-Quellen an:
Core/UI im Wurzelverzeichnis, `Plugins\`, `Drivers\libusbK\`, `Tools\Zadig\`, `Docs\` und
`ANLEITUNG.md`. Es enthält bewusst **kein** `g19install.exe`.

**Gemeinsame Gates:** Beide Stage-Bäume durchlaufen `Assert-ReleaseStage` gegen Debug-Pfade,
PDBs, Testwerkzeuge, Caches, Sitzungsdateien und Geheimnisse sowie `Assert-PayloadHashes` gegen
die festen Plugin-, libusbK- und Zadig-Prüfsummen. Neu pins das Skript auch die libusbK-INF,
CAT und SYS. Nach Aufnahme der Doku-Änderungen wurden zwei bytegleiche Läufe durchgeführt:

| Artefakt | Einträge | SHA256 |
|---|---|---|
| `G19Control-1.0.0-x64.zip` | 45 | `3BA514D1A1B50B524FC48C67B23462A3CA6949A968AE7C65AEDDD96C7358CB2F` |
| `G19Control-1.0.0-x64-portable.zip` | 46 | `DE068441C12E1EA76109DF06DB7ABF79AEBB4DF0A312E73619F2E87C2066AAB2` |

Beide Werte stehen in `artifacts\SHA256SUMS.txt` und wurden gegen die tatsächlichen Dateien
geprüft. Das Installer-ZIP enthält `g19install.exe`, aber kein `ANLEITUNG.md`; das portable ZIP
enthält `ANLEITUNG.md`, aber kein `g19install.exe`.

**Build-/Testlauf:** Ein zwischenzeitlicher Build scheiterte an einer noch laufenden
`g19control.exe` aus dem Release-Ausgabeverzeichnis (MSB3027, DLLs gesperrt). Der Prozess wurde
gestoppt; danach lief `dotnet build G19Control.sln -c Release --nologo` mit 0 Warnungen/
0 Fehlern, `g19macro selftest`, `shimtest`, `pluginapitest`, `check-bridge-registration.ps1`
und `g19install scenarios` weiterhin mit Exit 0. `git diff --check` blieb sauber.

**Nicht geprüft:** Die portable Variante wurde nicht auf einem frischen Rechner ausgeführt; es
gab keinen echten Plugin-Kopierlauf in ein fremdes Benutzerprofil, keinen Zadig-Klick, keine
Hardwareabnahme und keine LGS-Migration im portablen Modus. `pr0gramm.py` benötigt weiterhin
CPython 3.14, Pillow und optional Playwright/Chromium mit Netzwerkzugriff auf pr0gramm.com;
der Core bleibt ohne Netzwerkzugriff. M4 bleibt offen, eine öffentliche Freigabe gibt es nicht.

## 53. Neue Hauptnavigation im Hauptfenster, 2026-11-27

**Ziel:** Eine linke Navigationsleiste mit genau `LCD`, `Steuerung` und `Einstellungen`. Der
Hauptbereich zeigt zu jedem Punkt die im Antrag genannten Themen; bestehende Karten und Handler
bleiben erhalten.

**Umsetzung:** `MainWindow.xaml` hat jetzt eine 200 px Navigation plus einen Inhaltsbereich aus
zwei 500 px Spalten (Fensterbreite 1200 px). Die RadioButtons `NavLcd`, `NavControl` und
`NavSettings` rufen `OnNavigate` auf; dabei werden `LcdLeftColumn`, `LcdGroup`, `ControlGroup` und
`SettingsGroup` umgeschaltet und `MainColumn` für die beiden nicht-LCD-Bereiche über beide Spalten
gezogen. Die LCD-Gruppe enthält Vorschau, Plugin-Auswahl, Bildschirmspiegelung/Video,
Hintergrundbeleuchtung, LCD-Editor/Layouts sowie Layer/Regeln/Abläufe. `Steuerung` enthält
Profile, `Makro-Editor…`, G-Tasten und M-LEDs. `Einstellungen` enthält Geräte-/Treiberstatus,
`Neu verbinden`, den Einstellungen-Dialog, `Externe neu laden`, `Plugin-Ordner öffnen`,
`Datenordner öffnen` sowie Version und Pfade. Debug-Karten bleiben Debug-only.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. Die App
wurde aus dem Release-Ausgabeverzeichnis gestartet; per UI-Automation wurden die drei
Navigationsknöpfe mit echtem Tastaturfokus und Leertaste umgeschaltet. Danach waren sichtbar:

| Navigation | UIA-Nachweis (AutomationId) |
|---|---|
| `LCD` | `LcdLeftColumn`, `LcdEditorButton`, damals `VideoCard` (in der jetzt festen Karte: `VideoToggle`) – keine Steuerungs-/Einstellungs-IDs |
| `Steuerung` | `ProfileCard`, `ControlMacroButton`, `GKeyCard`, `ModeLedCard` – keine LCD-IDs |
| `Einstellungen` | `SettingsButton`, `OpenPluginsFolderButton`, `InfoVersionText` – keine LCD-IDs |

Hinweis: `SelectionItemPattern.Select()` ändert zwar `IsSelected`, löst aber keinen WPF-`Click`
aus; der Nachweis nutzte `SetFocus()` + `SendKeys(' ')`. Die App wurde nach der Prüfung beendet.

**Pakete:** Beide ZIPs wurden mit der neuen UI zweimal bytegleich gebaut; die aktualisierten
Hashes stehen in Abschnitt 52 und in `artifacts\SHA256SUMS.txt`.

**Nicht geprüft:** Kein Sichtabnahmetest am echten LCD, keine Mausklick-Prüfung im
Einstellungen-Dialog und keine Prüfung der neuen Ordner-Knöpfe in einem fremden Benutzerprofil.
Die Release-Entscheidung bleibt beim Auftraggeber.

## 54. LCD-Bereich: zentrierte Vorschau, Tabs, feste Video-Karte, 2026-11-27

**Ziel:** Die Hintergrundbeleuchtung gehört in `Steuerung`, die LCD-Vorschau ist der visuelle
Mittelpunkt, `Video auf LCD` ist nicht mehr einklappbar, und `Karten`, `Plugins`, `LGS-Applets`
sowie `LCD-Editor` (inklusive Layer/Regeln/Abläufe) liegen in Tabs **direkt unter der Vorschau**.

**Umsetzung:** In `MainWindow.xaml` sind `LcdTitle`, die Vorschau und `LcdStatus` zentriert. Der
Status steht jetzt hinter dem `TabControl`, damit die Tabs unmittelbar auf die Vorschau folgen.
`LcdTabs` enthält die vier genannten TabItems; `PagePanel`, `PluginPagePanel`, `AppletPagePanel`,
`LcdEditorButton`, `ContainerButton`, `LayerButton`, `RuleEditorButton` und `FlowEditorButton`
wurden in die passenden Tabs verschoben, `LcdActionsPanel` enthält nur noch Verbindungs-/Debug-Knöpfe.
`VideoCard` ist jetzt ein festes `Border` mit Titel statt eines `Expander`. `BacklightCard` mit
`BacklightWheel`, `ColorPanel`, `RgbPickerPanel`, `ColorHex` und `FixedBacklightHint` liegt unter
`ControlGroup`. Alle vorhandenen `x:Name`-Felder und Handler bleiben erhalten.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
aus dem Release-Build mit echtem Fokus + Leertaste:

| Prüfung | Ergebnis |
|---|---|
| Vorschau / Spalte | Mittelpunkt X 1138 = Mittelpunkt der 500 px LCD-Spalte |
| Tabs unter der Vorschau | Vorschau endet bei y=579, `LcdTabs` beginnt bei y=591 (12 px Abstand); `LcdStatus` erst unter den Tabs |
| Tab-Inhalte | `Karten`: `LcdButtonHint` und `PageStatus` (7 Karten · 1 Layout(s) · 3 Plugin(s)); `LCD-Editor`: `LcdEditorButton`, `LayerButton`, `RuleEditorButton`, `FlowEditorButton`; `Plugins`/`LGS-Applets`: keine Einträge in dieser Testumgebung |
| Video-Karte | Nur ein `HeaderSite` im ganzen Fenster (`Anzeige`); `VideoPath`, `VideoToggle`, `VideoFps`, `VideoHostAudio`, `VideoVolume` und `VideoStatus` dauerhaft sichtbar |
| Navigation | `LCD`: `LcdTabs` und `VideoToggle`, kein `BacklightCard`; `Steuerung`: `BacklightCard` und `ProfileCard`; `Einstellungen`: `SettingsButton`, `OpenPluginsFolderButton`, `InfoVersionText` |

Hinweis: Ein reines `Border` erscheint nicht als eigenes UIA-Element; der Nachweis für die feste
Video-Karte läuft über ihre Bedienelemente und das fehlende `HeaderSite`. `SelectionItemPattern.Select()`
löst bei den Navigations-RadioButtons keinen WPF-`Click` aus, daher `SetFocus()` + Leertaste.

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich
(historischer Lauf; aktuelle Werte in Abschnitt 62):

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `5077E506ED673B8A599608FF250647FFE641926F546A40EE0792F6F58F8E2193` |
| `G19Control-1.0.0-x64-portable.zip` | `05D1DFC4B571D8B9D9CB50110BC95FFD67FF4756658C29FB907FFA76A1FEFB60` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 55. Drei UI-Korrekturen am LCD-Bereich, 2026-11-27

**Ziel:** Die Vorschau im gesamten Hauptbereich zentrieren, den weißen Tab-Inhalt durch das Dark
Theme ersetzen und die Bildschirmspiegelung in einen eigenen Tab statt frei unter den Tabs zu legen.

**Umsetzung:** Der innere Grid des Hauptbereichs hat jetzt eine Auto-Zeile für `LcdHeaderPanel`,
die beide 500 px Spalten überspannt. `DisplayPanel` mit Vorschau und `LcdTabs` liegt dort; der
TabControl ist 1000 px breit und die Vorschau per `HorizontalAlignment="Center"` in diesem Bereich
zentriert. `LcdLeftColumn` (Status, Verbindungsaktionen) und `MainColumn` liegen in Zeile 1. In
`MainWindow.xaml/Resources` definieren `DarkTabControl` und `DarkTabItem` ein dunkles Template;
der Standard-ContentPresenter bleibt, bekommt aber `#232327` statt Weiß. Der neue Tab
`LcdTabMirror` enthält `DisplaySourceCard` mit `CaptureSection`; `OnNavigate` blendet die
Vorschauzeile mit um, wenn `Steuerung` oder `Einstellungen` aktiv ist.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
und Pixel-Sampling aus dem Release-Build:

| Prüfung | Ergebnis |
|---|---|
| Zentrierung | Vorschau-Mittelpunkt X=1388, TabControl-Mittelpunkt X=1388, Spaltenmitte (888 + 500) = 1388 |
| Tab-Abstand | Vorschau endet bei y=585, `LcdTabs` beginnt bei y=597 (12 px) |
| Dark Theme | Tab-Inhalt `R=35 G=35 B=39` (`#232327`) in `Karten` und `LCD-Editor`, Tab-Kopf `R=36 G=73 B=92` |
| Spiegelungs-Tab | `LcdTabMirror`, `DisplaySourceCard`, `CaptureToggle`, `CaptureTargetSelect`, `CaptureFps`, `CaptureMethod` und `CaptureStatus` vorhanden |
| Navigation | `Steuerung`: `BacklightCard`/`ProfileCard`, keine Vorschauzeile; `Einstellungen`: `SettingsButton`; `LCD`: `LcdTabs` und `VideoToggle` |

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich
(historischer Lauf; aktuelle Werte in Abschnitt 62):

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `5077E506ED673B8A599608FF250647FFE641926F546A40EE0792F6F58F8E2193` |
| `G19Control-1.0.0-x64-portable.zip` | `05D1DFC4B571D8B9D9CB50110BC95FFD67FF4756658C29FB907FFA76A1FEFB60` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 56. Externe Anzeige statt Spiegelungs-Tab, 2026-11-27

**Ziel:** `Video auf LCD` und `Bildschirmspiegelung` in einem gemeinsamen Funktionsbereich
`Externe Anzeige` zusammenführen. Kein zusätzlicher Tab, keine zweite Bedienoberfläche; je Quelle
nur die passenden Einstellungen. LCD-Karten, Plugins, Applets und Editor bleiben getrennt.

**Umsetzung:** Der Tab `LcdTabMirror` wurde entfernt; `LcdTabs` hat wieder genau vier Einträge
(`Karten`, `Plugins`, `LGS-Applets`, `LCD-Editor`). In `LcdGroup` steht jetzt die Karte
`Externe Anzeige` mit den RadioButtons `ExternalSourceVideo` und `ExternalSourceScreen`. Die
bisherige Video-Karte wurde zu `ExternalVideoPanel`, die Spiegelungskarte zu
`ExternalCapturePanel`; beide liegen in derselben Karte. `OnExternalSourceChanged` bzw.
`ApplyExternalSourceVisibility()` blendet je nach Auswahl und Geräte-Policy genau ein Panel ein.
`ApplyDeviceUi()` deaktiviert eine Quelle, wenn das Gerät sie nicht unterstützt, und wählt
automatisch die verfügbare. Ein Null-Guard verhindert, dass `IsChecked="True"` während
`InitializeComponent()` die noch nicht erzeugten Panels anspricht.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
aus dem Release-Build (`SetFocus()` + Leertaste, UIA-AutomationIds):

| Prüfung | Ergebnis |
|---|---|
| Tabs | `LcdTabCards`, `LcdTabPlugins`, `LcdTabApplets`, `LcdTabEditor` vorhanden; `LcdTabMirror` abwesend |
| Quellenwahl | `ExternalSourceVideo` und `ExternalSourceScreen` vorhanden |
| Video aktiv | `VideoPath`, `VideoToggle`, `VideoLoop`, `VideoFps`, `VideoHostAudio`, `VideoVolume`, `VideoStatus` sichtbar; `CaptureToggle` und `CaptureTargetSelect` verborgen |
| Spiegelung aktiv | `CaptureToggle`, `CaptureTargetSelect`, `CaptureFps`, `CaptureMethod`, `CapturePark`, `CaptureStatus` sichtbar; `VideoPath` und `VideoToggle` verborgen |
| Zurück zu Video | Video-Elemente wieder sichtbar, Spiegelungs-Elemente wieder verborgen |
| Navigation | `Steuerung`: `BacklightCard`; `Einstellungen`: `SettingsButton`; `LCD`: `LcdTabs` und `ExternalSourceVideo` |

Hinweis: `Border`/`StackPanel` erscheinen nicht als eigene UIA-Elemente; der Nachweis läuft über die
jeweiligen Bedienelemente. Beim ersten Start ohne Null-Guard beendete sich die App mit
`0xE0434352`; nach dem Guard startet sie normal. Das wurde im Build und in der Automation geprüft.

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich
(historischer Lauf; aktuelle Werte in Abschnitt 62):

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `5077E506ED673B8A599608FF250647FFE641926F546A40EE0792F6F58F8E2193` |
| `G19Control-1.0.0-x64-portable.zip` | `05D1DFC4B571D8B9D9CB50110BC95FFD67FF4756658C29FB907FFA76A1FEFB60` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 57. Steuerung als zweispaltiges Wireframe, 2026-11-27

**Ziel:** `Steuerung` nach dem Nutzerentwurf als zwei Spalten plus breiter Fußzeile bauen. Profile
und G-Tasten größer, Makros und M-LEDs kompakter, Hintergrundbeleuchtung über die gesamte Breite.
Die letzte Nutzerentscheidung lautet ausdrücklich **keine Einklappfunktion mehr**.

**Umsetzung:** Die vier `CardExpander` in `ControlGroup` wurden durch fest eingeblendete `Border`
mit `Card`-Style ersetzt; vorhandene `x:Name`-Felder und `Click`-Handler bleiben erhalten. Neues
`ControlGrid` mit `1.15*`/`0.85*` Spalten und drei Zeilen; Zeile 2 überspannt beide Spalten.
`OnNavigate` setzt jetzt zusätzlich `Grid.Column` auf 0, wenn `MainColumn` beide Spalten einnimmt
(vorher blieb der Span ab Spalte 1 auf 500 px begrenzt). Profileinträge lauten `1. Name`,
`2. Name`, …, G-Tasten `G1 · Frei`. Die Makro-Karte nutzt einen großen `AccentPillButton`; die
neuen `PillButton`-Styles erzeugen dunkle, abgerundete Farbbuttons mit farbigem Punkt. Die
`ListBoxItem`-Auswahl ist dunkelblau (`#24495C`). Ein ToggleButton zählt der Automationstest auf
der Seite `Steuerung` nicht mehr.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
aus dem Release-Build (`SetFocus()` + Leertaste, UIA-AutomationIds, Fenster 1200 × 880):

| Prüfung | Ergebnis |
|---|---|
| Hauptbereich | `MainColumn` auf `Steuerung` X=888, W=1000 (volle Breite); nach Rückkehr zu `LCD` wieder X=1388, W=500 |
| Obere Reihe | `ProfileList` X=901, W=539; `ControlMacroButton` X=1466, W=392, Name `Makro-Editor öffnen` |
| Mittlere Reihe | `GKeyList` X=901, W=539; `LedM1Label`…`LedMRLabel` X=1473…1560 |
| Fußzeile | `BacklightColorWheel` X=928 (links), `ColorPreset0`…`ColorPreset8` und `ColorHex` rechts |
| Einklapp-Regel | `TOGGLEBUTTONS=0`; keine Aufklapp-Köpfe mehr in `Steuerung` |
| Inhalte | `ProfileList`: `1. Standard`, `2. Arbeit`, …; `GKeyList`: `G1 · Frei`, `G2 · Frei`, … (12 Einträge) |
| Trennung | Auf `Steuerung` keine `LcdTabs`, kein `ExternalSourceVideo`, kein `SettingsButton`; nach `LCD` beide Spalten und `LcdTabs` wieder vorhanden |
| IDs | `ProfileList`, `ProfileName`, `ProfileStatus`, `ControlMacroButton`, `GKeyList`, `ActionStatus`, `LedM1Label`…`LedMRLabel`, `ColorHex`, `ColorPreset0`…`ColorPreset8` gefunden |

Hinweis: `Border`/`Grid` erscheinen nicht als eigene UIA-Elemente; der Nachweis läuft über die
Begrenzungsrechtecke der Bedienelemente. Beim Zwischenschritt mit `ColumnSpan=2` ab Spalte 1 blieb
`MainColumn.ActualWidth` bei 500 px; das wurde über den Debug-Titel sichtbar gemacht und durch
`Grid.SetColumn(MainColumn, 0)` behoben. Der Debug-Titel wurde wieder entfernt.

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich
(historischer Lauf; aktuelle Werte in Abschnitt 62):

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `5077E506ED673B8A599608FF250647FFE641926F546A40EE0792F6F58F8E2193` |
| `G19Control-1.0.0-x64-portable.zip` | `05D1DFC4B571D8B9D9CB50110BC95FFD67FF4756658C29FB907FFA76A1FEFB60` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 58. Kompakte Steuerung ohne HEX-Eingabe, 2026-11-27

**Ziel:** Die `Steuerung` nach dem neuen Nutzerentwurf umbauen: links zwei große Module, rechts
drei gleich breite kompakte Karten. `Hintergrundbeleuchtung` sitzt rechts unten statt über die
gesamte Breite; HEX-Feld und `Setzen`-Knopf entfallen.

**Umsetzung:** `ControlGrid` nutzt weiterhin `1.15*`/`0.85*`, aber die Zeilen sind `240/220/220`.
`ProfileCard` steht in Zeile 0 links, `GKeyCard` in Zeile 1 links mit `RowSpan=2`. Rechts stehen
`ModeLedCard` in Zeile 0, `MacroCard` in Zeile 1 und `BacklightCard` in Zeile 2 – ohne
`ColumnSpan`. `BacklightCard` enthält Titel, Hinweis `Farbwahl · Helligkeitsregler · Presets`,
ein per `ScaleTransform 0.65` verkleinertes `BacklightWheel`, die Presets rechts daneben und
`ColorStatus` als kleine Statuszeile. `ColorHex`, `RgbPickerPanel`, `OnApplyHex` und
`OnColorHexKeyDown` sind aus XAML und Code entfernt; `policy.ShowRgbPicker` steuert nur noch
`ColorPanel`. Die Preset-Pills sind 56 × 24 px minimal mit 4 px Abstand; `ApplyColor` bleibt der
gemeinsame Handler für Farbrad und Presets.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
aus dem Release-Build mit `SetForegroundWindow`, `SetFocus()` + Leertaste (Fenster 1200 × 880):

| Prüfung | Ergebnis |
|---|---|
| Hauptbereich | `MainColumn` auf `Steuerung` X=888, W=1000; nach `LCD` X=1388, W=500; zurück auf `Steuerung` wieder X=888, W=1000 |
| Linke Spalte | `ProfileList` X=901, Y=372, W=539; `GKeyList` X=901, Y=661, W=539 |
| Rechte Reihenfolge | `LedM1Label` Y=406, `ControlMacroButton` Y=697, `ColorPreset0`/`BacklightColorWheel` Y≈879 – also M-LEDs → Makros → Hintergrundbeleuchtung |
| Gleiche Kartenbreite | Rechte Bedienelemente durchgehend X=1466/1468, rechte Kante 1858; kein Preset überläuft `MainColumn` (rechte Kante 1888) |
| Kompaktes Farbrad | `BacklightColorWheel` W=104, H=134 (160 px Inhalt mit `ScaleTransform 0.65`) |
| HEX entfernt | `HEX_OR_SETZEN=0`; `ProfileName` ist das einzige Edit-Feld der Seite |
| Einklapp-Regel | `TOGGLEBUTTONS=0`; weiterhin keine Aufklapp-Köpfe in `Steuerung` |
| Presets | `ColorPreset0`…`ColorPreset8` gefunden, W=56…67, H=25 |

Hinweis: `Border`/`Grid`/`WrapPanel` erscheinen nicht als eigene UIA-Elemente; der Nachweis läuft
über die Bedienelemente und ihre Begrenzungsrechtecke. `SelectionItemPattern.Select()` löst auch
hier keinen WPF-`Click` aus; `SetFocus()` + Leertaste nach `SetForegroundWindow` funktioniert.
Die Testinstanz wurde nach der Prüfung beendet.

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich.
Die Tabellen in Abschnitt 52–57 zeigen die jeweiligen historischen Hashes; für den aktuellen
Zustand gelten diese Werte und `artifacts\SHA256SUMS.txt`:

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `3BA514D1A1B50B524FC48C67B23462A3CA6949A968AE7C65AEDDD96C7358CB2F` |
| `G19Control-1.0.0-x64-portable.zip` | `DE068441C12E1EA76109DF06DB7ABF79AEBB4DF0A312E73619F2E87C2066AAB2` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 59. M-LEDs und Makros direkt untereinander, größere Helligkeitssteuerung, 2026-11-27

**Ziel:** Den Zwischenraum zwischen `M-LEDs` und `Makros` in der rechten Spalte entfernen und die
frei gewordene Höhe für ein größeres Farbrad mit Helligkeitsregler nutzen.

**Umsetzung:** `ControlGrid` hat nur noch die beiden Spalten. Die linke Spalte ist ein
`StackPanel` mit `ProfileCard` und `GKeyCard`; die rechte ein `StackPanel` mit `ModeLedCard`,
`MacroCard` und `BacklightCard`. `ModeLedCard` und `MacroCard` haben `Margin="0"`, sodass ihre
Rahmen direkt aneinandergrenzen; die Kartenhöhen werden nicht mehr über gemeinsame Grid-Zeilen
gekoppelt. `BacklightCard` behält 12 px Abstand nach oben. Das `ScaleTransform` von
`BacklightWheel` ist entfernt; die Spalte für Farbrad/Regler/Farbbalken ist 180 px breit.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
aus dem Release-Build (`SetForegroundWindow`, `SetFocus()` + Leertaste, Fenster 1200 × 880):

| Prüfung | Ergebnis |
|---|---|
| Hauptbereich | `MainColumn` X=888, Y=287, W=1000, H=810 |
| Rechte Karten | Titel `M-LEDs` Y=330, `Makros` Y=449, `Hintergrundbeleuchtung` Y=609; gleiche Breite X=1466, W=392 |
| Kein Zwischenraum | `LedM1Label` bottom=419, `Makros`-Titel Y=449 (nur die 12 px Karten-Padding zu oben und unten); `ControlMacroButton` Y=527 statt vorher 697 |
| M-LED-Anzeige | `LedReadout` X=1646, W=160 neben den vier Indikatoren; Texte wie `Profil 2 · Ende-Signal (2× lang)` bleiben erhalten |
| Größeres Farbrad | `BacklightColorWheel` X=1471, Y=650, W=160, H=206 statt vorher 104 × 134 |
| Presets | `ColorPreset0` X=1646, `ColorPreset8` X=1790…1846; kein Überlauf über die Kartenkante 1858 bzw. `MainColumn`-Kante 1888 |
| Status | `ColorStatus` Y=863, W=392; `gesetzt: #FF00FF · 100 %` bleibt als Statuszeile erhalten |
| Unverändert | `TOGGLEBUTTONS=0`, `HEX_OR_SETZEN=0`, `MainColumn` auf `LCD` weiterhin 500 px breit |

Hinweis: `Border`/`StackPanel` erscheinen nicht als eigene UIA-Elemente; der Nachweis läuft über
die Texttitel und Bedienelemente der Karten. Die Testinstanz wurde nach der Prüfung beendet.

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich.
Die Tabellen in Abschnitt 52–58 zeigen die jeweiligen historischen Hashes; für den aktuellen
Zustand gelten diese Werte und `artifacts\SHA256SUMS.txt`:

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `3BA514D1A1B50B524FC48C67B23462A3CA6949A968AE7C65AEDDD96C7358CB2F` |
| `G19Control-1.0.0-x64-portable.zip` | `DE068441C12E1EA76109DF06DB7ABF79AEBB4DF0A312E73619F2E87C2066AAB2` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 60. Allgemeine Anwendungseinstellungen ohne eigenes Fenster, 2026-11-27

**Ziel:** Die allgemeinen Anwendungseinstellungen gehören auf die vorhandene `Einstellungen`-Seite;
ein zusätzliches Dialogfenster soll entfallen.

**Umsetzung:** `SettingsWindow.xaml` und `SettingsWindow.xaml.cs` sind gelöscht. Die `Einstellungen`-Seite
enthält jetzt die Karte `GeneralSettingsCard` mit `LanguageSelect`, `AutostartCheck`,
`AutostartStatus` und `DisplayBrightnessCard`/`DisplayBrightnessSlider`. Der Knopf `SettingsButton`
und die debug-only `StartInfoDebugCard` sind entfernt. `OnLanguageSelected` und
`OnAutostartToggled` sind in beiden Builds aktiv und nur über XAML verdrahtet; die
Guard-Felder `_updatingLanguage`/`_updatingAutostart` liegen außerhalb von `#if DEBUG`.
`ApplyDeviceUi()` steuert nur noch die Sichtbarkeit der LCD-Helligkeit; die redundante
Tasten-Helligkeit bleibt debug-only.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
aus dem Release-Build (`SetForegroundWindow`, `SetFocus()` + Leertaste, Fenster 1200 × 880):

| Prüfung | Ergebnis |
|---|---|
| Navigation | `LCD`: `MainColumn` 500 px, `LanguageSelect` nicht im Baum; `Steuerung`: 1000 px, `LanguageSelect` nicht im Baum; `Einstellungen`: 1000 px, alle Einstellungs-Controls sichtbar |
| Sprache | `LanguageSelect` (ComboBox) X=1021, Y=599, W=180; Text `Sprache` X=901, Y=602 |
| Autostart | `AutostartCheck` (CheckBox) X=901, Y=626, W=957; `AutostartStatus` X=901, Y=645; Text `Mit Windows starten` X=921, Y=625 |
| LCD-Helligkeit | `DisplayBrightnessSlider` (Slider) X=1021, Y=693, W=180; Text `LCD-Helligkeit` X=901, Y=695; `Helligkeit`-Überschrift Y=668 |
| Weitere Karten | `Geräte- und Treibereinstellungen` Y=317; `Allgemeine Anwendungseinstellungen` Y=561 |
| Entfernt | `SettingsButton=0`, `StartInfoDebugCard=0`, `DebugLanguageSelect=0`, `DebugAutostartCheck=0`, `DebugDisplayBrightnessCard=0`, `DebugKeyBrightnessSlider=0` |
| Kein zweites Fenster | `OWN_WINDOW_COUNT=1` (`G19 Control`) |
| Unverändert | Bedienoberfläche von `LCD` und `Steuerung` bleibt wie in Abschnitt 59 |

Hinweis: `Border`/`StackPanel` erscheinen nicht als eigene UIA-Elemente; `SettingsGroup` und
`DisplayBrightnessCard` sind daher nicht einzeln im Baum, ihre Bedienelemente sind es. Die
Testinstanz wurde nach der Prüfung beendet.

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich.
Für den aktuellen Zustand gelten diese Werte und `artifacts\SHA256SUMS.txt`:

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `3BA514D1A1B50B524FC48C67B23462A3CA6949A968AE7C65AEDDD96C7358CB2F` |
| `G19Control-1.0.0-x64-portable.zip` | `DE068441C12E1EA76109DF06DB7ABF79AEBB4DF0A312E73619F2E87C2066AAB2` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 61. Treiberanzeige ohne Redundanz, vollständig kopierbare Pfade, 2026-11-27

**Ziel:** Die Zeile `Treiber: …` soll entfallen, wenn sie nur den schon in `LCD: …` genannten
Treiber wiederholt. Versions- und Pfadangaben sollen für den Support vollständig und kopierbar sein.

**Umsetzung:** `RefreshSettingsDeviceInfo()` zeigt nur noch `LCD: {_lcdSummary}` und
`Beleuchtung: {_lightingSummary}`. Der zuvor nur im Debug-Tooltip enthaltene Pfad wird als neues
Feld `_lcdInterfacePath` in beiden Builds erfasst (bei direktem LCD `lcd.InterfacePath`, bei
LCore-SDK `sdk.DllPath`) und beim Trennen geleert. `RefreshInfoPaths()` schreibt ihn als dritte
Zeile `LCD-Schnittstelle: …` in das nun schreibgeschützte, aber markierbare `TextBox`
`InfoPathsText`. Der neue Knopf `Support-Info kopieren` legt Version, Geräteanzeige und alle
Pfade mit `Clipboard.SetText` in die Zwischenablage.

**Geprüft:** `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen/0 Fehler. UI-Automation
aus dem Release-Build mit angeschlossenem Gerät:

| Prüfung | Ergebnis |
|---|---|
| Geräteanzeige | `LCD: libusbK (Standard) · vid=046D pid=C229 ver=0000 \| Beleuchtung: C229 MI_01/COL02`, `DEVICE_HAS_TREIBER=False` |
| Versionsangabe | `InfoVersionText` (Text) X=901, Y=874, sichtbar |
| Pfadfeld | `InfoPathsText` jetzt `ControlType.Edit`, X=901, Y=895, W=957, H=39, `PATHS_READONLY=True` |
| Vollständige Pfade | `Daten: C:\Users\DeLuXX-Haupt\AppData\Roaming\G19Control`, `Plugins: …\plugins`, `LCD-Schnittstelle: \\?\usb#vid_046d&pid_c229&mi_00#…` – ungekürzt im ValuePattern |
| Redundanz | `PATHS_HAVE_TREIBER=False`; die Interface-Kennung steht nur im Pfadblock |
| Kopieren | `CopySupportInfoButton` (Button) X=901, Y=942; nach Invoke: `CLIPBOARD_CHARS=331`, `CLIPBOARD_HAS_VERSION=True`, `CLIPBOARD_HAS_DATA=True`, `CLIPBOARD_HAS_PLUGINS=True`, `CLIPBOARD_HAS_DEVICE=True` |
| Unverändert | `OpenDataFolderButton` bleibt neben dem Kopier-Button; Einstellungsseite und Navigation wie in Abschnitt 60 |

Hinweis: Die ausgewiesenen Pfade sind die der Testumgebung; sie enthalten keine Zugangsdaten.
Die Testinstanz wurde nach der Prüfung beendet.

**Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe bytegleich.
Für den aktuellen Zustand gelten diese Werte und `artifacts\SHA256SUMS.txt`:

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.0-x64.zip` | `3BA514D1A1B50B524FC48C67B23462A3CA6949A968AE7C65AEDDD96C7358CB2F` |
| `G19Control-1.0.0-x64-portable.zip` | `DE068441C12E1EA76109DF06DB7ABF79AEBB4DF0A312E73619F2E87C2066AAB2` |

**Nicht geprüft:** Kein Hardwaretest, kein Sichtabnahmetest am echten LCD, keine Zadig-GUI auf
echtem Gerät, keine portable Ausführung auf einem frischen Rechner, keine Codesignatur/WHQL und
keine öffentliche Freigabe. Die Entscheidung bleibt beim Auftraggeber.

## 62. Optionale LGS-Applet-Bridge in Installer und Portable (2026-11-27)

**Ziel:** einheitliches Verhalten ohne versteckte Registry-Änderung und ohne dauerhafte
Administratorrechte in G19Control.

| Prüfung | Ergebnis |
|---|---|
| Release-Build der Solution | `dotnet build G19Control.sln -c Release --nologo`: 0 Warnungen, 0 Fehler |
| Helper-Status ohne Admin | `g19bridge.exe status` und `g19install.exe bridge --status` liefern JSON mit `active`, `backupExists` und beiden Registry-Views; Exit 0 |
| Erkennung bereits aktiver Bridge | Die manuell registrierten x86-/x64-Test-DLLs werden als `isBridgeValue:true` erkannt; `matchesExpected:false` bleibt ohne Änderung |
| Installer-Szenarien | `g19install.exe scenarios`: **Alle 11 Szenarien bestanden.**, Exit 0 (S8 Backup/Aktivierung, S9 Restore, S10 Fremdwert, S11 simulierte Schreibfehler/Rollback) |
| Registry-Fremdwert | `C:\Other\Vendor\LgLcdApi.dll` wird als fremd abgelehnt; beide Werte bleiben unverändert (`docs/INSTALLER.md` 7) |
| Rollback | Bei simuliertem x64-Schreibfehler werden x86 und x64 auf den Ausgangszustand zurückgesetzt; kein aktiver Zustand |
| Portable-Marker | `scripts/package.ps1` legt `PORTABLE` nur in die portable Stage; die portable ZIP enthält kein `g19install.exe` |
| Bridge-Payload | Beide ZIPs enthalten `g19bridge.exe` plus Laufzeitdateien und `Bridge/x86/LgLcdApi.dll` sowie `Bridge/x64/LgLcdApi.dll`; `softbutton-probe.exe`, PDBs und Testprobes sind ausgeschlossen |

**Noch offen:** echte UAC-Aktivierung/-Deaktivierung auf einem frischen Rechner, UI-Abnahme der
Einstellungs-Karte und der nicht blockierenden Portable-Abfrage am Zielsystem. Der derzeitige
Entwicklungsrechner hat eine manuell aktive Bridge ohne `BridgeState.json`; der Helper erkennt
diesen Zustand lesend, ändert ihn aber nicht.

**Aktualisierte Pakete:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt, beide Läufe
bytegleich. `artifacts\SHA256SUMS.txt` enthält zusätzlich die SHA256 der beiden Brücken-DLLs. Die
Einträge `Bridge/x86/LgLcdApi.dll` und `Bridge/x64/LgLcdApi.dll` bezeichnen archive-interne Pfade
bzw. die Stage-Ordner `stage-1.0.0\payload\Core\Bridge\…` und `stage-portable-1.0.0\Bridge\…`,
nicht Dateien direkt unter `artifacts\`. Nach Aufnahme der eigenen Lizenzdateien gelten die Werte
aus Abschnitt 63.

## 63. GPL-Hinweise in den Release-Paketen (2026-11-27)

**Änderung:** `scripts/package.ps1` legt `LICENSE` (unveränderter GPLv3-Volltext, eigene Lizenz
GPL-3.0-or-later) und `SOURCE_OFFER.md` (schriftliches Angebot nach GPLv3 Abschnitt 6) in den
Stamm **beider** ZIPs. Beide Dateien kommen aus dem Repo-Stamm und werden beim Kopieren gegen ihre
Quellen gehasht. `Assert-ReleaseStage` prüft weiterhin gegen Debug-Ausgaben, Testwerkzeuge,
Caches, Python-Bytecode und Geheimnisse.

**Nachweis:** `scripts/package.ps1 -Version 1.0.0` zweimal ausgeführt. Release-Build beide Male
0 Warnungen / 0 Fehler, `Release- und Geheimnis-Prüfung bestanden` für Installer und Portable,
beide Läufe bytegleich. Die Werte unten beschreiben den zuletzt verifizierten Build; maßgeblich
für ausgelieferte Pakete ist `artifacts\SHA256SUMS.txt`.

| Artefakt | Einträge | SHA256 |
|---|---|---|
| `G19Control-1.0.0-x64.zip` | 45 | `3BA514D1A1B50B524FC48C67B23462A3CA6949A968AE7C65AEDDD96C7358CB2F` |
| `G19Control-1.0.0-x64-portable.zip` | 46 | `DE068441C12E1EA76109DF06DB7ABF79AEBB4DF0A312E73619F2E87C2066AAB2` |

`artifacts\SHA256SUMS.txt` enthält zusätzlich die SHA256 der Brücken-DLLs sowie von `LICENSE`
(`3972DC9744F6499F0F9B2DBF76696F2AE7AD8AF9B23DDE66D6AF86C9DFB36986`) und `SOURCE_OFFER.md`
(`CC423631FEE73EE73556B7C11119E069BB7F0D48DE6279E4E1665D3E6BB1CA57`). Beide ZIPs tragen
`LICENSE` und `SOURCE_OFFER.md` im Stamm. Das Installer-ZIP enthält weiterhin `g19install.exe`,
aber kein `PORTABLE`; das portable ZIP enthält `PORTABLE` und `ANLEITUNG.md`, aber kein
`g19install.exe`. Keine `.pdb`, kein `softbutton-probe.exe`, keine Testprobes.

**Nicht geprüft:** weiterhin die echte UAC-Aktivierung/-Deaktivierung auf einem frischen Rechner
und die UI-Abnahme am Zielsystem (Abschnitt 62); die Lizenzdateien sind Text und wurden nicht auf
einem Zielrechner visuell geprüft.

## 64. Korrekte 1.0.1-Veröffentlichung – vollständige EN-Übersetzung (2026-11-29)

**Anlass:** Die am 2026-11-29 veröffentlichte 1.0.0 enthielt viele deutsche Resttexte in der
englischen Oberfläche. Der Tag `v1.0.0` und seine Artefakte bleiben als historischer Stand
erhalten; `main` und der neue Tag `v1.0.1` zeigen den korrigierten Baum aus einem einzelnen
Root-Commit.

| Prüfung | Ergebnis |
|---|---|
| Gemeinsamer Übersetzungsdienst | `src/G19Control.Localization` mit eingebettetem `en.txt`; App, Core, Installer, Bridge und Python-Plugin nutzen dieselbe Tabelle. Die Datei hat 2.302 Einträge (2.246 exakt, 56 Phrasenregeln). |
| Phrasenregeln | Wortgrenzen verhindern Bruchwörter wie `activeieren`/`nicht saved`; semantisch notwendige Leerzeichen sind als `\u0020` kodiert und werden in C# und Python gleich dekodiert. |
| Statische Abdeckung | `find-missing-aliases.py`, `find-missing-tkeys.py` und der XAML-Schlüsselscan: jeweils `missing=0`. Verbleibende Treffer des rohen Deutsch-Scans sind Bezeichner, Tastenwerte, Test-Fixtures oder bewusst deutsche Fallback-Eingaben. |
| Release-Build | `dotnet build G19Control.sln -c Release --nologo` mit SDK 10.0.404: 0 Warnungen, 0 Fehler. |
| Headless-Selbsttests (en) | Externer Harness mit `Translator.Initialize("en")`: `SUITE_EXCEPTIONS=0`, keine `FAIL`-Zeilen. |
| Headless-Selbsttests (de) | Externer Harness mit `Translator.Initialize("de")`: `SUITE_EXCEPTIONS=0`, keine `FAIL`-Zeilen. Früher hartkodierte deutsche Erwartungen wurden auf übersetzte Meldungen umgestellt. |
| Opt-out-Logik | `GlobalLayerSelfTest` vergleicht jetzt dieselbe `? (bool?)false : null`-Entscheidung wie der Host; `StateEngineSelfTest` und `ProfileContainerSyncSelfTest` prüfen vollständig übersetzte Texte. |
| Installer-Szenarien (en) | `g19install scenarios --language en`: **All 11 scenarios passed.**, Exit 0. |
| Installer-Szenarien (de) | `g19install scenarios --language de`: **Alle 11 Szenarien bestanden.**, Exit 0. |
| Python-Plugin | `pr0gramm.py` lädt `en.txt` aus `%APPDATA%\G19Control\Localization`; Helper-Zeitüberschreitung und Fehlermeldungen folgen `G19CONTROL_LANGUAGE`. |
| `git diff --check` | Sauber. |

**Pakete:** `scripts/package.ps1 -Version 1.0.1` zweimal ausgeführt. Beide Läufe: 0 Warnungen /
0 Fehler, `Release- und Geheimnis-Prüfung bestanden` für Installer und Portable, bytegleiche ZIPs.
Das Installer-ZIP hat 46 Einträge, das portable 47 (jeweils ein Eintrag mehr als 1.0.0 durch
`G19Control.Localization.dll`). Keine PDBs, Testprobes, `__pycache__`, Logs oder Geheimnisse.

| Artefakt | Einträge | SHA256 |
|---|---|---|
| `G19Control-1.0.1-x64.zip` | 46 | `DEC7D07952A2D8F239973DB09024FF87D9ED8DD8C535D9F23D6AD645E09555D5` |
| `G19Control-1.0.1-x64-portable.zip` | 47 | `9A8D767B13FF34A894D80C3A158136F8D2FC39F2CDA0938E4D10B2051887B92E` |

`artifacts\SHA256SUMS.txt` enthält zusätzlich `Bridge/x86/LgLcdApi.dll`
(`614155D770A108199BDBC62C58853073F8C4A88691F00AAAE2D40EF80EF1CD02`),
`Bridge/x64/LgLcdApi.dll`
(`FFAB2C8250002FF5444DF918DDDF15F93A1A05C510D998EFB86233C0D19B7CDF`),
das unveränderte `LICENSE`
(`3972DC9744F6499F0F9B2DBF76696F2AE7AD8AF9B23DDE66D6AF86C9DFB36986`) und das auf 1.0.1
aktualisierte `SOURCE_OFFER.md`
(`D4230C22C84099996EC093174D99F2407ADE587DB25B111C3E86EFEDF9BB0D04`).

**Nicht geprüft:** Hardwareabnahme, Sichtabnahme der englischen Oberfläche auf einem Zielrechner,
UAC-Aktivierung der Bridge auf einem frischen System, Codesignatur/WHQL und Langzeitpersistenz
bleiben gegenüber 1.0.0 unverändert offen. Die Entscheidung bleibt beim Auftraggeber.
