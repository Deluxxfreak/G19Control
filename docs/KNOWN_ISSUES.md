# Bekannte Probleme und Grenzen

Stand: 2026-11-27 (Nachtrag Installer, optionale LGS-Applet-Bridge und aktuelle Prüfzahlen;
vorheriger Dokumentationsabgleich mit HEAD 521576a zur Python-`ILcdCanvas`-Parität).
Dieses Dokument trennt **Fehler** (etwas funktioniert nicht wie gedacht) von
**Grenzen** (etwas ist mit den verfügbaren Mitteln nicht möglich). Beides ist bewusst
dokumentiert, statt es zu verstecken.

**Geltungsbereich der 1.0-Quellveröffentlichung:** Dieses Dokument enthält historische Befunde.
Verweise auf nicht mehr enthaltene Entwicklungsdokumente, Diagnose-CLIs (`g19macro`, `g19hid`,
`g19lcd`), `docs/research/**`, `Vorschläge/**` oder `tools/re/**` bezeichnen Material, das nicht
Teil der veröffentlichten 1.0-Quellen ist.

Zielumfang ist die Parität zur LGS-/SDK-Funktionalität am G19. M4, M8, P28/M2 und L1 sind
Abnahme-, Test- oder UI-Punkte, keine LGS-/SDK-Paritätsblocker. Profiles-to-Go ist seit
2026-11-19 am Gerät bestanden (Nr. 4). Der verbleibende echte Paritätspunkt ist `0x08` mit
8-Bit-Adressierung (Nr. 5–6); die Langzeitpersistenz über Stromausfall/Replug ist noch nicht
geprüft. Ein direkter SoC-/DM355-Zugang ist bewusst ausgeschlossen und keine offene Anforderung an
die App.

## 1. Übersicht

| # | Thema | Art | Auswirkung | Umgehung |
|---|---|---|---|---|
| 1 | LGS überschreibt das LCD | behoben, mit Grenze | Nach dem SDK-Tod wird LGS wieder vollständig beendet; G HUB bleibt unberührt, `RestartLCore` und `LCore` werden mit beendet | LGS normal starten oder von Hand beenden |
| 2 | Minimiertes GPU-Fenster | Grenze | letztes Bild statt Livebild | Fenster sichtbar lassen |
| 3 | Exklusives DirectX-Vollbild / DRM | Grenze | Spiegelung schwarz, Farberkennung blind | Desktop Duplication für Bild; Farbe nur im Fenstermodus |
| 4 | Onboard-Profilformat mit Loader | am Gerät bestanden (2026-11-19) | Container (A/B, Generation 1, drei Profile) liegt auf der G19; Langzeitpersistenz über Stromausfall/Replug noch nicht geprüft | `profiles.json` bleibt Quelle; `g19macro containertest` 148/148, Gerätelauf `docs/TESTING.md` 4.16 |
| 5 | 8-Bit-Seitenadressierung | akzeptierte Grenze | keine; 64 KiB sind die Arbeitsgröße | nicht nötig |
| 6 | Feature `0x08` unklar | ungeklärt | keine Funktion darauf aufgebaut | ignorieren |
| 7 | Plugins im App-Prozess | Grenze (Audit P0/P1) | Full-Trust-Code ohne Sandbox/Unload/Ressourcenlimits; harter Absturz eines C#-Plugins trifft den Host. API `1.4.0.0` additiv: Eingabeempfänger auf eigenen Host-Threads mit Fehler-Fencing, Background-Opt-out und optionaler Host-Audio-Dienst, aber kein `Render`-Timeout. Python-Seiten laufen als gewöhnlicher Kindprozess mit normalen Benutzerrechten ohne OS-Sandbox, erhalten aber Eingaben, Ereignisse, Speicher, Layer, Audio, Video-Overlays und `ILcdCanvas`-Zeichenaufrufe über die Protokollbrücke | nur selbst geschriebene/geprüfte Plugins; Details in `docs/KNOWN_ISSUES.md` und `docs/plugins.md` |
| 8 | `SendInput`-Grenzen | Grenze | Makros wirken nicht überall | keine Raw-Input-Spiele, keine UAC-Dialoge |
| 9 | Hotkey-Konflikte | erwartbar | Makro startet nicht | Konfliktmeldung lesen, andere Kombination |
| 10 | Codec-Abhängigkeit | Grenze | manche Videos laufen nicht | H.264/MP4 oder Xvid/AVI verwenden |
| 11 | Keine Codesignatur | fehlt | SmartScreen-Warnung | selbst bauen oder Pfad vertrauen |
| 12 | M-Tasten nur einwertig | Hardware | keine M-Kombinationen | M1/M3-Navigation, M2-Sprung |
| 13 | Kein Logfile | bewusst | Diagnose aufwendiger | Statuszeilen und CLI-Proben |
| 14 | WPF-Speicherbedarf | Grenze | ~140 MB Working Set | akzeptiert; kein Rewrite geplant |
| 15 | Direkter SoC-Zugang (DM355) | außerhalb des LGS/SDK-Zielumfangs | App endet an der USB-Firmware; keine offene Anforderung | Recherche in `docs/research/display-hardware.md` |
| 16 | Minimiertes Fenster parken | Workaround | Fenster sichtbar verschoben | Haken `Ziel-Fenster … parken` |
| 17 | Karten-Ebenen-Zustand ist flüchtig | bewusst | `layer:toggle` auf dem geladenen `LcdLayout` gilt bis Neuladen | Bedingung `ShowWhen` statt Toggle; globale/Background-Layer werden dagegen in `globallayers.json` gespeichert |
| 18 | LCD-Tasten ohne LCore | behoben (2026-11-19) | SDK-Kanal nach dem WinUSB-Binding tot (`IsConnected=False`); die zuerst probierten direkten Wege waren negativ | Direkt aus `MI_00`/`0x81` mit 2-Byte-Report; alle acht Tasten inkl. Einstellungen gemessen (`docs/TESTING.md` 4.11) |
| 19 | Video-Widget kostet CPU | Grenze | ca. 1 Kern je 1080p-Stream bei 30 fps | kleine Widgets, kleinere Bildrate, `Loop` aus |
| 20 | Absturz bei Standby/Sperren | behoben (2026-11-19) | Rechner startete neu, wenn Duplication während Standby/Sperre weiterlief | Aufnahme pausiert, Gerät wird vor dem Schlafen geschlossen; P19/P34 je 3× bestanden (`docs/TESTING.md` 4.9) |
| 21 | Nach Anmeldung schwarz | Fehler, entschärft | Duplication liefert nach der Anmeldung kein Bild; mit Absturzrisiko | Aufnahme wird nach Verzögerung genau einmal neu aufgebaut |
| 22 | CPU-Anzeige springt | behoben | Anzeige zeigte Scheduler-Rauschen statt Last | 500-ms-Referenz und Glättung |
| 23 | Beleuchtung bei WinUSB-Binding | behoben (2026-11-19) | HID-Vendor-Collection `MI_01/COL02` zeitweise verdeckt („Beleuchtung fehlt“); 2026-11-19 wieder `Beleuchtung ok`, M-State-LEDs, RGB-Farben und Helligkeit vom Benutzer als korrekt bestätigt | keine; Feature-Requests über WinUSB nicht implementiert |
| 24 | LCD-Durchsatz | behoben (2026-11-19) | 6,6–7,1 vollständige Frames/s galten nur für den Full-Speed-Zustand am 2026-11-18; jetzt `speed=2` High Speed, 7 ms/Frame | 30 fps vom Benutzer am Display bestätigt (Bedarf 4,6 MB/s) |
| 25 | libusbK-Pfad | behoben | Frames und Helligkeit am Gerät bestätigt; libusbK ist seit 2026-11-26 der automatische Standardpfad, LGPBTDD nur Fallback | `--lcd-libusbk` erzwingt den Standardpfad; `docs/TESTING.md` 0a |
| 26 | M4 – Abbruch bei gehaltener Taste | offen (Gerätebefund 2026-11-19) | vom Benutzer als nicht funktionierend gemeldet; der Codepfad gibt gehaltene Eingaben frei, der konkrete Ablauf ist aber nicht bestanden | Reproduzieren, Ursache eingrenzen; `docs/TESTING.md` 4.9, Details unten 2.21 |
| 27 | Parallele F-Taste bei Makro-G-Tasten | behoben (2026-11-19) | G11/G12 lösten mit dem Makro auch F11/F12 aus; die Quelle ist im Low-Level-Hook nicht unterscheidbar | zeitkorrelierter Guard nur bei Makro-Belegung; `docs/TESTING.md` 4.12, Details unten 2.22 |
| 28 | Medienableitung im Export | akzeptierte Grenze | JPEG/WebP/BMP lassen sich ohne Bildbibliothek nicht auf 320×240 ableiten; sie bleiben mit Warnung extern. Videos sind in v1 grundsätzlich extern | PNG wird NuGet-frei abgeleitet und eingebettet; Originaldateien bleiben unverändert |
| 29 | Medien- und Kapazitätsgrenze im Export | akzeptierte Grenze | Passen Profile samt eingebetteten Medien nicht in 64 KiB, bleiben die Medien extern; der Export meldet das ausdrücklich | Profile, Makros und Layouts bleiben vollständig; Medienpfade extern lassen oder Medien verkleinern |
| 30 | Host-Audio hängt an `waveOut` und Decodern | Grenze | Optionaler Ton (Video-Widget und direkte Dateiwiedergabe) funktioniert nur mit installiertem Audio-Endpoint und passendem MF-Decoder; `Lautstärke=0` ist stumm | `HostAudioEnabled=false` lassen bzw. `Ton auf Host` abwählen oder H.264/MP4/Xvid/AVI verwenden |
| 31 | Lip-Sync nur best-effort | Grenze | Audio und LCD-Bild können leicht auseinanderlaufen; die Position kommt aus `VideoPlayer.LastTimestamp` | akzeptiert; kein-frame-genaue Synchronisation vorgesehen |
| 32 | Audio nur am aktiven Video-Ziel | bewusst | Bei mehreren Video-Widgets gibt nur das aktive LCD-Steuerziel Ton aus, kein Doppelton | gewünschtes Widget über Navigation zum aktiven Ziel machen |
| 33 | Host-Audio/LCD-Tasten/OSD/Medientasten am Gerät offen | offen (2026-11-19) | Build 0/0, 182/182 Selftest, `seektest` inkl. `--hold` (MP4/AVI), `seekprobe` und `audiocheck` für AVI/MP4 grün; Geräteabnahme der OSD-/Tastenpunkte, des Longpress im Widget-Pfad und des Dauerseeks noch nicht gelaufen | Gerätetests erst nach ausdrücklicher Freigabe (`docs/TESTING.md` 7) |
| 34 | OSD-Quelle und Medientasten-Codes am Gerät offen | offen (2026-11-19, OSD-Release seit 2026-11-26 fix) | Im Release ist die Quelle fix auf Video (Windows-Fallback) mit 3 s; Auswahl und Dauerregler sind dort ausgeblendet. Im Debug-Build bleiben sie änderbar und sind headless geprüft. Die `WM_APPCOMMAND`-Auswertung ist headless geprüft; die von der Tastatur gemeldeten Codes fehlen noch | Medientasten drücken und `HOOK VK=…`/`APPCOMMAND cmd=…` aus dem Tastenprotokoll liefern (`docs/TESTING.md` 7, O14); im Release sind O11–O13 obsolet, im Debug O11/O13 weiterhin prüfbar |
| 35 | LGS-Kompatibilitätsshim: Fremdprozess und alle Original-Applets belegt | für G19 gelöst (2026-11-20) | `g19macro shimtest` 111/111 (am 2026-11-20 waren es 95/95) und `ipctest` 46/46 grün; nativer `LogiLcd*`-Fremdprozess mit echter G19 bestanden (0 Fehler); alle vorhandenen LCD-Applets laufen unverändert über die optional aktivierbare x86-`LgLcdApi`-Brücke gegen den In-Prozess-Shim (`logs\final4-live-ipc.log`: 10 Identitäten aus 9 Prozessen, alle `UpdateBitmap(...) ok`, keine Fehler). `LCDClock.exe` registriert Uhr und Leistungsanzeige getrennt. UI- und LCD-Menü-Umschaltung verdrahtet; LGS-Auto-Stop schont Shim-PIDs. Kein Onboard-Zugriff, keine Gerätevalidierung für C228/C232/G29. Kein Plugin-API-Ersatz und keine Sandbox | Shim nur als Übersetzungsschicht nutzen; Plugins weiter über `G19Control.LcdSdk`; `ConnectionLost` nur im Fake-Backend geprüft (`docs/TESTING.md` 8b/8c/9, Details unten 2.23) |
| 36 | Applet-Wechsel über LCD-Menü nur vorwärts | bewusst so dokumentiert (2026-11-20) | `CycleForeground()` läuft in Registrierungsreihenfolge vorwärts und gibt nach dem letzten Applet das LCD an die G19Control-Systemseite zurück. Außerhalb des Applet-Modus ist die Menütaste wieder die normale G19Control-Taste; es gibt kein Rückwärts, kein Wrap-around und keinen Wiedereinstieg per LCD-Taste. Live mit 11 Wechseln und Rücksprung auf `G19Control · System` belegt (`logs\final5-smoke-ipc.log`). Keine komplette Applet-Steuerung geplant | Gewünschte Applet-Karte im Kartenmenü wählen; falls der Applet-Prozess fehlt, `Externe neu laden` verwenden. Die Karte bleibt auch bei Aktivierung an ihrer Position. Es gibt keine WPF-Applet-Verwaltungskarte mehr |
| 37 | LGS-Configure-Overlay und Applet-Einstellungsfenster | für G19 gelöst (2026-11-20), Theme ohne Engine | Die Brücke liest `OnConfigure` aus `lgLcdConnectContextEx` (`context+0x0C/+0x10`) und meldet es per `LgsIpcCode.ConfigureAvailable`. Einstellungstaste öffnet im Applet-Modus das Overlay „Konfigurieren/Abbrechen"; OK sendet genau ein Configure-Bit im nächsten `UpdateBitmap`, das Applet öffnet sein eigenes Host-Fenster. Live mit `Logitech LCD-Filmwiedergabe` bestätigt (`logs\config1-live-ipc.log`: `OnConfigure 122904743`, `OnConfigure-Signal an Applet`, 0 Fehler). Die Optik liegt jetzt in `ConfigureOverlayTheme` (dunkles Grau, Alpha 216, roter Rahmen/Text/Balken) statt im Zeichencode; gezeichnet wird mit `FillRectangleBlended` und dem 5×7-Bitmapfont. Es gibt noch keine Theme-Engine und keine UI-Umschaltung, und das Original bleibt ein leicht transparentes Schwarz mit roter Schrift | Funktional erledigt; Optik ist austauschbar, aber noch nicht als Theme-Engine angebunden (`docs/KNOWN_ISSUES.md` 4.4) |
| 38 | AIDA64-PlUGIN, mehrere g19control-Instanzen und IPC-Deadlock | für G19 gelöst (2026-11-20) | `Error: LCD connect failed` kam nicht vom Protokoll, sondern vom x64-CLSID-Ziel auf die originale `x64\LgLcdApi.dll` und zusätzlich von zwei parallelen g19control-Instanzen um dieselbe Pipe. Der Nutzer hat die UAC-gestützte Umstellung des x64-`ServerBinary` auf die eigene x64-Brücke freigegeben (Backup in `logs\lgs-applet-bridge-registry-backup-x64.json`); sie liegt unter demselben CLSID-Relativpfad wie die x86-Brücke im jeweiligen Registry-View und überträgt `priority` aus demselben Wire-Offset (`docs/TESTING.md` 50). Danach blieb ein AIDA64-Neustart nach `ConnectName AIDA64 Extreme` hängen (`Responding=False`, IPC-Log stumm): UI hielt den Host-`_gate` und wartete auf den Session-`_gate`, während `Connect` den Session-`_gate` hielt und über `AppletIdentityChanged` den Host-`_gate` brauchte. Zusätzlich hielt der IPC-Server den Log-`_gate`, während `SessionResolver` den Host-`_gate` nahm. Fix: getrennte Route-/Log-Gates, lockfreies `SupportsConfigure`, Tastenweiterleitung außerhalb des Host-Gates. Abschlusslauf: PID 380, `Responding=True`, `Applet angemeldet`, `Connect('AIDA64 Extreme')`, `Open -> 2`, dauerhaft `UpdateBitmap(...) ok` (`logs\aida64-deadlock-fix-ipc.log`), Bridge-Trace mit `SoftbuttonRegistered`/`UpdateBitmap 13`; `Logitech Init OK (LGS Version 9.04.49)` und `Applet aktiv: AIDA64 Extreme` im AIDA64-Status. Genau **eine** g19control-Instanz ist Voraussetzung | Nicht automatisch „reparieren": bei erneutem Connect-Fehler zuerst `aida64-x64-bridge-trace.log`, `aida64-deadlock-fix-ipc.log`, x64-CLSID-Ziel und die Anzahl der g19control-Prozesse prüfen. Keine automatische Registry-Änderung: die Bridge ist optional und wird nur nach ausdrücklicher Auswahl (Installer-Erstinstallation oder portable Erststart) über `g19bridge.exe` mit Backup gesetzt (`docs/INSTALLER.md` 7, `docs/TESTING.md` 50, 62) |
| 39 | Applet-Softbutton-Ereignisse brauchen frische Frames | akzeptierte Grenze (2026-11-20) | Der Live-Nachweis mit `LCDMovieViewer.exe` (PID 12948) ist erbracht: `Tastenereignis … Maske 0x2000`, `Tastenmaske 0x2000 an Applet`, `SoftbuttonCallback 8192` und beim Loslassen `0x0000`/`0`. Danach meldete der Applet weitere `0x1000`-Ränder, rendert aber keine Frames mehr; ohne `UpdateBitmap` gibt es keinen Antwortrahmen für die Zustellung | Applet muss weiterhin Frames rendern; das Routing ist korrekt, kein Codefehler (`docs/TESTING.md` 9) |
| 40 | Applets nach Host-Neustart als „unbekannt" und nicht verfügbar | behoben (2026-11-20) | LGS-Applets registrieren sich nur beim eigenen Start. Wurde g19control neu gestartet, während die Applets weiterliefen, sandten sie nur Frames mit `key=0`/`-1` und ohne `Init`/`Connect`; der Host legte dafür uninitialisierte Sessions an, die in der WPF-Liste als „unbekannt" erschienen und keine Anzeige zuließen. Zusätzlich konnten parallele First-Frames über `SessionResolver` Doppel-Sessions erzeugen. Fix: `LgsAppletHost.Applets` blendet `!Shim.IsInitialized` aus, und `LgsIpcServer.ClientLoop` serialisiert `SessionResolver` wieder innerhalb des Route-Gates. Nach Neustart aller Applets melden sich alle mit ihren echten Identitäten; UI-Liste und „Anzeigen" sind wieder aktiv (`logs\applet-restart-ipc.log`) | Nach einem Host-Neustart die LGS-Applets neu starten. Alte Prozesse registrieren sich nicht erneut; für AIDA64 gilt zusätzlich genau eine g19control-Instanz (Nr. 38) |
| 41 | Registrierte Applets bleiben nach g19control-Ende liegen | behoben (2026-11-20) | Beim normalen Schließen, Crash oder `taskkill /F` von g19control blieben die Original-Applets als verwaiste Prozesse zurück und schrieben ins Leere. Fix: `AppletProcessJob` mit `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` bindet jeden Applet-PID aus der IPC-/Start-Erkennung an ein Job-Object; `CloseManagedApplets()` sendet zuerst `WM_CLOSE`, wartet 1500 ms und erzwingt dann `Kill(entireProcessTree: true)` plus `TerminateJobObject`. Beim Crash/taskkill übernimmt der Kernel das Job-Handle. **AIDA64 ist ausdrücklich ausgenommen** und läuft eigenständig weiter (`IsSelfContainedName`). Live geprüft: 8/8 Applets zu, AIDA64 an (`logs\g19-close-test2.log`, `logs\g19-taskkill-test.log`, `g19macro jobtest` 13/13) | Keine; mit erhöhten Rechten gestartete Applets kann g19control ohne Privilegien nicht schließen – der Fehler wird ins IPC-Log geschrieben, nicht verschluckt (`docs/TESTING.md` 10) |
| 42 | Python-Plugins brauchen Interpreter und laufen außerhalb des Hosts | Grenze (2026-11-23) | `*.py`-Seiten starten einen Kindprozess; ohne `python`/`py` im `PATH`, `G19_PYTHON` oder Manifest-Feld `python` erscheint eine Fehlerseite. Die Brücke deckt jetzt den vollen SDK-Umfang ab: alle `ILcdCanvas`-Zeichenmethoden (snake_case und C#-Aliase), `context()`/`invalidate_render()`, Input-Multitasten, Host-Ereignisse, Speicher, globale Layer, Lebenszyklus und Audio-Steuerung inklusive Echtzeit-PCM und hostdecodierte Video-Overlays (`video`/`play_video`/`stop_video`/`Video`). Bewusste Grenzen: keine Sandbox, keine `ILcdCanvas`-Methode für einzelne Pixel (`publish_bgra` bleibt für ganze Frames) und `storage_update` ist über die Prozessgrenze nicht atomar | Interpreterpfad im `*.py.json` setzen; für atomare Updates ein C#-Plugin mit `TryUpdate` nutzen (`docs/plugins.md`) |
| 43 | PCM-Stream-Ausgabe aus Python-Plugins | am Gerät bestätigt (2026-11-26, .NET 10) | `ILcdPcmAudioHost`/`ILcdPcmAudioStream` und die Python-`Audio`-Frames sind implementiert und per `pluginapitest` (130/130) sowie Protokoll-Treiber geprüft. Der User bestätigt am .NET-10-Build, dass Ton aus dem `pr0gram`-Python-Plugin läuft | Kein Todo; eigene Latenzmessungen wurden nicht vorgenommen |
| 44 | Python-Video-Overlay | am Gerät bestätigt (2026-11-26, .NET 10) | `video()`/`play_video()`/`Video`/`stop_video()` sind implementiert und per `pluginapitest` (130/130) sowie Parser- und `py_compile`-Checks geprüft. Der Host nutzt den vorhandenen `ILcdCanvas.Video`-Decoder; der User bestätigt Video und Bilder aus dem `pr0gram`-Python-Plugin am LCD | Kein Todo; Nachweis in `docs/TESTING.md` Abschnitt 0a |
| 45 | Python-`ILcdCanvas`-Parität | am Gerät bestätigt (2026-11-26, .NET 10) | Alle Zeichenmethoden, `context()`, `invalidate_render()`, `audio_playing()` und `pcm_info()` sind implementiert; `pluginapitest` 130/130, Release 0/0 und `py_compile` grün. Die Befehle werden in eine auf 2048 Einträge begrenzte Queue gestellt und über `WpfLcdCanvas` auf dem Render-Thread ausgeführt. Der User bestätigt Bilder, Video und Ton aus dem `pr0gram`-Python-Plugin am LCD | Kein Todo; die Bestätigung umfasst die vom Plugin tatsächlich genutzten Zeichenpfade, nicht eine methodenweise Einzelabnahme |
| 46 | Video-Decoder-Leak im Python-Pfad und unbegrenzter Medien-Cache | behoben (2026-11-25), headless geprüft | `stop_video()` und das Entladen einer Python-Seite gaben den hostseitigen Decoder nicht frei; ein reales Plugin hielt 15 Decoderthreads und rund 2,0–2,4 GB im Host-Prozess. Python-Clips haben jetzt eigene Handles mit Freigabe bei Stop, Quellwechsel und Entladen. Der gemeinsame C#-Cache ist zusätzlich auf 64 Bilder/8 Videos mit LRU-Verdrängung begrenzt; die API bleibt `1.4.0.0`. Kein neuer Live-Speicherlauf und kein Gerätetest | `docs/TESTING.md` Abschnitt 33 als headless Nachweis nutzen; Speicherentlastung im Dauerbetrieb ist nicht erneut gemessen |
| 47 | AppContainer-Plugin-Start auf dieser Windows-Version blockiert | offen (2026-11-25) | Die Sandbox-Primitives sind implementiert, aber `CreateProcess` mit `PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES` scheitert mit `Win32=575` (`ERROR_APP_INIT_FAILURE`). Ein Minimal-Repro nach Microsoft-Dokumentation scheitert auf `10.0.26300` (`26H2`) in elf Varianten ebenfalls, auch außerhalb des Harness-Jobs; ergänzend scheitern `CreateProcessAsUser(NULL, …)`, ein GUI-Image und die SID eines bereits installierten Pakets, während `HKCU\Console\LowBoxConsoleEnabled = 1` wirkungslos bleibt und die Kontrolle ohne AppContainer-Attribut startet; Profil und Registry-Hive sind vorhanden. `g19macro sandboxtest` ist daher 1-fach rot. **Einordnung:** Diese Meldung betrifft nur den optionalen AppContainer-Pfad, nicht den veröffentlichten Build. Dort läuft Python als gewöhnlicher Kindprozess ohne OS-Sandbox; es gibt keinen automatischen Full-Trust-Fallback in den Host. C#-Plugins laufen weiterhin im Host; kein Render-Watchdog und keine gemessenen CPU-/Speicherlimits | Keine Umgehung innerhalb des freigegebenen Verfahrens. Nachweis und Variantenliste in `docs/TESTING.md` Abschnitt 39; portables Nachweispaket `appcontainerproof` (Exit 2 = Umgebung nicht verfügbar, kein Erfolg) auf einer Windows-Version mit funktionierendem AppContainer erneut führen |

## 2. Fehler und Einschränkungen im Detail

### 2.1 Logitech Gaming Software überschreibt das LCD

**Symptom:** Das Display zeigt nach dem Start der App wieder Uhr, Medien oder ein LGS-Applet;
Wellenmuster oder Flackern beim Wechsel. Läuft G19Control bereits und wird LGS gestartet, wechselt
das LCD zwischen beiden Anzeigen hin und her (am Gerät bestätigt 2026-11-16).

**Ursache:** `LCore.exe` und die LCD-Applets halten den LCD-Knoten und schreiben im
Millisekunden-Takt. Zwei Schreiber auf demselben Bulk-Endpunkt gewinnen abwechselnd.

**Verhalten seit dem WinUSB-Binding am 2026-11-18:** Der SDK-Kanal ist tot
(`IsConnected=False`), die App schreibt direkt über `LGPBTDD` und beendet LGS bei Bedarf
vollständig. Vor dem Binding lief kurzzeitig der SDK-Modus, in dem `LCore.exe` aktiv blieb
und nur die `LCD*`-Applets beendet wurden. Die Einstellung
Der Stopp ist nicht mehr abschaltbar und läuft bei jedem Start sowie im Reconnect-Tick. Im
Fallback werden diese Prozesse in dieser Reihenfolge beendet:

| Reihenfolge | Prozess | Grund |
|---|---|---|
| 1 | `RestartLCore` | würde `LCore` sofort wieder starten |
| 2 | `LCore`, `LGS`, `Logitech Game Integrations` | die eigentliche LGS-Oberfläche |
| 3 | `LCDClock`, `LCDCountdown`, `LCDMedia`, `LCDMovieViewer`, `LCDPictureViewer`, `LCDPOP3`, `LCDRSS`, `LCDWebCam`, `LCDYouTube` | die LCD-Applets |

Der Versuch läuft beim Verbinden und danach höchstens alle 10 s, damit ein geschütztes LGS nicht
in einer Endlosschleife attackiert wird. G HUB und die G915 werden nicht berührt: G HUB nutzt
`lghub_*.exe` und einen anderen Treiber, keiner der Namen oben gehört dazu (am 2026-11-17 auf dem
Testrechner geprüft).

**Grenze:** Läuft LGS als Administrator, verweigert Windows das Beenden aus einer normalen
Sitzung. Die App meldet das in der Statuszeile (`LGS läuft weiter (evtl. als Administrator)`) und
versucht es nicht im Sekundentakt. Ausweg: LGS ohne erhöhte Rechte starten oder über das
Infobereichssymbol beenden.

**Prüfen:**

```powershell
Get-Process LCore, LCDClock, LCDMedia, LCDMovieViewer -ErrorAction SilentlyContinue
```

**Status:** SDK-Modus am 2026-11-18 am Gerät bestätigt: LCore blieb aktiv, G HUB unberührt, das
LCD wurde über `LogiLcdColorSetBackground`/`LogiLcdUpdate` von G19Control beschrieben. Das
Beenden tatsächlich laufender Applets wurde beim Test nicht ausgelöst (siehe `docs/TESTING.md`
4.6). Ohne SDK gehört das LCD weiterhin eindeutig G19Control.

### 2.2 Minimiertes Fenster liefert kein Livebild

**Symptom:** Die Spiegelung zeigt weiter das letzte Bild, obwohl das Fenster minimiert ist.

**Ursache:** Windows stellt für ein minimiertes Fenster keinen neuen Fensterinhalt bereit.
`PrintWindow` liefert Schwarz, `BitBlt` ohnehin. Ein Livebild eines minimierten GPU-Fensters ist
mit OS-APIs nicht zu bekommen (getestet mit Notepad und `charmap` unter Windows 11).

**Verhalten:** Die App behält den letzten guten Frame, beendet die Spiegelung nicht und fällt
nicht auf die Uhr zurück. Ein ganzer Bildschirm gibt nach anhaltendem Fehlschlag auf, ein Fenster
läuft weiter.

**Umgehung:** Fenster sichtbar lassen oder in einen kleinen sichtbaren Bereich legen. Für ein
Fenster, das im Hintergrund weiterlaufen soll, gibt es den Haken `Ziel-Fenster neben den
Bildschirm parken`: das Fenster wird knapp außerhalb des Desktops verschoben, malt dort weiter
und wird beim Stoppen zurückgesetzt. Das ist ein Workaround, kein echtes Offscreen-Rendering –
manche Programme halten ihre Zeichnung trotzdem an, sobald sie nicht mehr sichtbar sind.

### 2.3 Exklusives Vollbild, DRM und geschützte Fenster

**Symptom:** Spiegelung bleibt schwarz; `Wenn-Farbe` erkennt nie die erwartete Farbe;
`g19macro sample` liefert `#000000`.

**Ursache:** GDI `BitBlt` sieht exklusive DirectX-Oberflächen nicht. DRM-geschützte Inhalte
liefern auch über Desktop Duplication kein Bild. Die Farberkennung nutzt ausschließlich GDI.

**Umgehung:** Für das Bild `Desktop Duplication` oder `Automatisch` wählen. Farberkennung nur im
Fenstermodus oder bei nicht geschützten Inhalten. Ein Duplication-basierter Farbsampler ist
nicht implementiert.

**Status:** als Grenze dokumentiert, nicht als Fehler geplant.

### 2.4 Onboard-Container ist noch nicht die Alltagsquelle

**Befund:** Seit 2026-11-19 liegt ein gültiger A/B-Container der Generation 1 mit drei Profilen auf
der G19; der Geräte-Read-back ist byte-identisch zum Zielabbild (`docs/TESTING.md` 4.16). Die App
liest den Onboard-Block beim Start aber noch nicht automatisch als primäre Profilquelle und
schreibt reguläre Änderungen weiterhin nach `%APPDATA%\G19Control\profiles.json`. Der Container
wurde bisher nur über die Erstinbetriebnahme (`g19macro containerprovision`) geschrieben; ein
regulärer Sync oder Moduswechsel lief noch nicht am Gerät.

**Ursache:** Die Host-JSON-Dateien bleiben bewusst die Quelle der Wahrheit. Der v1-Format-Core, die
Onboard-I/O-Schicht, der Sync-Dienst und die Erstinbetriebnahme (`src/G19Control.Core/
ProfileContainer/`, `src/G19Control.Core/Devices/OnboardMemoryAccess.cs`) sind implementiert.
Der kontrollierte Muster-Test bestätigte zusätzlich Erase, Pointer, Write über `0x06`, Commit und
Read-back auf Seite 254 (`docs/TESTING.md` 4.14). Entscheidung und Freigabe stehen in
`docs/KNOWN_ISSUES.md` 3.1.

**Umgehung:** Profile bleiben portabel über die JSON-Datei. Ohne G19Control auf einem anderen
Rechner bliebe der Onboard-Block wirkungslos. `g19macro containertest` (148/148) prüft Format,
Sync, Provision, Import, Export und Diagnose headless; der erste echte Gerätelauf ist in
`docs/TESTING.md` 4.16 dokumentiert. Abbruch- und Stromausfallverhalten sind in
`docs/BUILD.md` 8.1 beschrieben. Ob der Commit über Stromausfall/Replug hält, bleibt
ungeprüft.

### 2.5 Onboard-Größe gilt als 64 KiB

**Befund:** Der Seitenzähler läuft nach 255 auf 0 (`pages --count 300`), also 8-Bit-Adresse. Der
Muster-Test vom 2026-11-19 bestätigt 256 adressierbare Seiten mit 8-Bit-Wrap, also 256 × 256 B =
64 KiB. Es gibt keinen Hinweis auf einen zweiten Adressraum. Feature `0x08` mit dem Wert
`6E FF 6E` bleibt für sich unerklärt.

**Konsequenz:** 64 KiB sind die Arbeitsgröße. Eine größere Kapazität wird ohne konkreten Hinweis
nicht angenommen und nicht weiter untersucht; geschrieben wird nur im dokumentierten Zielbereich
(Seite 254). Details in `docs/TESTING.md` und `docs/TESTING.md` 4.14.

### 2.6 Plugins laufen im App-Prozess

**Symptom:** Ein Plugin mit Endlosschleife, unkontrolliertem Ressourcenverbrauch oder hartem
Absturz kann die App aufhängen oder beenden. Auch absichtlich bösartiger Code hätte vollen
Zugriff auf Dateien, Prozesse, Netzwerk und Hardware-Typen des Hosts.

**Ursache:** C#-Plugins laufen weiterhin mit vollen Host-Rechten im App-Prozess. Seit 2026-11-26
lädt `LcdPluginLoader` pro Pluginordner in einen collectible `AssemblyLoadContext` mit eigener
Dependency-Auflösung und fordert beim Neuladen/Schließen `Unload()` an; native Handles oder Threads
können das tatsächliche Entladen verzögern. Eine Sandbox, Prozessgrenze oder Ressourcenlimits gibt
es weiterhin nicht. Die „API-Grenze“ ist eine Konvention, keine technische Sicherheitsgrenze.
`plugin.json` und der ALC sind Ladeverträge; `LcdPluginApi.Current` bleibt `1.4.0.0`.

**Umgehung:** Nur selbst geschriebene oder geprüfte Plugins einsetzen. Ladefehler und Exceptions
in `Render` werden seit dem Audit abgefangen und als „Plugin-Fehler“-Seite bzw. Statusmeldung
sichtbar. Seit API `1.2.0.0` laufen Eingabeempfänger auf eigenen Host-Threads: nach drei
Ausnahmen oder bei Überlauf wird die Zustellung für das betroffene Plugin deaktiviert, ohne
andere Plugins oder den Geräte-Leser zu blockieren. Das gilt nicht für `Render`: Ein Plugin mit
Endlosschleife im Zeichnen hält den UI-Thread weiter an, und ein harter Absturz bleibt ein Absturz
der App. Die Architekturoptionen (Prozessisolation, Manifest/Broker, `Render`-Timeout) und die
Priorisierung stehen in `docs/KNOWN_ISSUES.md` (P0/P1). Diese Punkte sind bewusst **nicht**
umgesetzt.

### 2.7 `SendInput` erreicht nicht alle Programme

**Symptom:** Ein Makro läuft, das Ziel reagiert aber nicht.

**Ursache:** Spiele mit Raw Input oder eigenem Kernel-Treiber, UAC-Dialoge und einige
geschützte Anwendungen ignorieren `SendInput`. Das ist eine Windows-Sicherheitsgrenze, keine
Einstellung.

**Umgehung:** Keine allgemeine. Makros für Anwendungen bauen, die normale Windows-Eingaben
akzeptieren.

### 2.8 Hotkeys werden nicht registriert

**Symptom:** Der globale Hotkey löst nicht aus; die Statuszeile nennt einen Grund.

**Ursache:** `RegisterHotKey` schlägt fehl, wenn ein anderes Programm die Kombination hält, oder
wenn kein Modifikator angegeben ist.

**Umgehung:** Andere Kombination wählen. F9 ist während einer Aufnahme reserviert.

### 2.9 Video hängt von installierten Decodern ab

**Symptom:** `Start` bleibt ohne Bild, oder nur bestimmte Dateien laufen.

**Ursache:** Media Foundation nutzt die im System installierten Decoder. H.264/MP4 und Xvid/AVI
sind geprüft; exotische Container oder Codecs können fehlen. HEVC braucht eventuell eine
kostenpflichtige Erweiterung.

**Umgehung:** Auf H.264/MP4 oder Xvid/AVI umkodieren. Das LCD-Bild selbst bleibt stumm; Ton ist
seit 2026-11-19 optional – pro Widget (`HostAudioEnabled`, Standard `false`) und für die direkt
gewählte Datei über `Ton auf Host` im Hauptfenster. Beide Varianten brauchen einen funktionierenden
`waveOut`-Ausgabe-Endpoint; der Audio-Reader liefert 16-Bit-PCM über `waveOut`/`WAVE_MAPPER`
(kein WASAPI, kein NuGet). Die Synchronisation zum Bild ist best-effort über
`VideoPlayer.LastTimestamp`, nicht frame-genau (Nr. 31). Bei mehreren Video-Widgets gibt
ausschließlich das aktive LCD-Steuerziel Ton aus, und die direkte Dateiwiedergabe gibt ihren
Ausgang ab, damit keine doppelte Wiedergabe entsteht (Nr. 32). Der Gerätelauf dieser Funktionen
steht noch aus (Nr. 33).

### 2.10 Keine Codesignatur

**Symptom:** SmartScreen warnt beim ersten Start einer kopierten EXE.

**Ursache:** Die Binaries sind nicht signiert; ein signiertes Setup gibt es nicht.

**Umgehung:** Selbst bauen oder die Datei bewusst zulassen. Eine öffentliche Verteilung bleibt eine
bewusste Entscheidung; mit **GPL-3.0-or-later** erhält jeder Empfänger eines Binaries die Rechte aus
`LICENSE` und ein Quellenangebot.

### 2.11 M-Tasten sind hardwarebedingt einwertig

**Symptom:** M1+M2 gleichzeitig ergibt keine Kombination.

**Ursache:** Der Report `0x02` trägt immer nur ein M-Bit. Kombinationen sind nicht darstellbar.

**Verhalten:** M1 zurück, M3 vor, M2 Sprungmodus. Die Profile aus Schema-Version 1 (`M12`,
`M13`, `M23`, `M123`) werden beim Laden entfernt.

### 2.12 Kein dauerhaftes Logfile

**Symptom:** Nach einem Absturz gibt es keine App-eigene Protokolldatei.

**Ursache:** Bewusste Entscheidung gegen Hintergrund-I/O. `recording.log` entsteht nur während
einer Makroaufnahme.

**Umgehung:** Windows-Ereignisanzeige, Debug-Build, Statuszeilen, CLI-Proben.

### 2.13 Ressourcenverbrauch der WPF-Shell

**Symptom:** ~140 MB Working Set im Leerlauf, CPU bei Spiegelung ~6 %.

**Ursache:** WPF und die Vorschau-Pipeline. Für ein Werkzeug dieser Größe akzeptiert.

**Umgehung:** Keine geplant; ein Rewrite in eine schlankere UI ist nicht vorgesehen.

### 2.14 Direkter Zugang zum Display-SoC ist nicht implementiert

**Symptom:** Es gibt keinen Weg, vom PC aus Befehle auf dem ARM926EJ-S des DM355 auszuführen,
den NAND zu lesen oder eigene Firmware zu starten.

**Ursache:** `G19Control` nutzt ausschließlich das USB-Vendor-Protokoll der Display-Firmware.
UART-Boot, JTAG und NAND-Zugriff erfordern physischen Zugang zur Platine und sind nicht Teil
dieses Projekts.

**Status:** Recherche in `docs/research/display-hardware.md`. Jede Stufe kann die Displayeinheit
zerstören. Es gibt bewusst keine Flash-Anleitung und keinen Support für Bricking.

### 2.15 Karten-Ebenen-Zustand ist flüchtig

**Symptom:** Eine per G-Taste eingeblendete Ebene der sichtbaren Layout-Seite ist nach einem
Seitenwechsel oder Neustart wieder im Ausgangszustand.

**Ursache:** `layer:toggle` auf dem geladenen `LcdLayout` ändert nur den In-Memory-Zustand der
Layout-Seite. Die Layoutdatei bleibt unverändert, und beim Neuladen der Seite wird sie erneut
gelesen. Das ist Absicht: eine Testtaste soll die gespeicherte Kartenansicht nicht dauerhaft
verändern.

**Umgehung:** Wenn eine Karten-Ebene automatisch erscheinen soll, `ShowWhen` verwenden (z. B.
`process:game.exe` oder `time:22:00-06:00`); für manuelle Umschaltung ist der flüchtige Zustand
genau das gewünschte Verhalten.

**Abgrenzung:** Diese Aussage gilt nur für Karten-/Layout-Ebenen. Globale Ebenen einschließlich
Background-Layer, Erkennungsmodus und Source-Konfiguration liegen in
`%APPDATA%\G19Control\globallayers.json` und bleiben über Neuladen und Neustart erhalten. Die
State-Engine-Aktionen `layer.show`, `layer.hide` und `layer.toggle` schalten diese globalen Layer;
sie verändern nicht den flüchtigen `LcdLayout`-Zustand.

### 2.16 LCD-Tasten – behoben über `MI_00`/`0x81` (2026-11-19)

**Symptom (historisch):** D-Pad, `OK`, `Menü` und `Zurück` hatten nach dem WinUSB-Binding auf
`MI_01` keine Funktion; `Einstellungen` schaltet ohnehin LCore auf die Programmansicht um.

**Ursache der alten Sackgasse:** Die Tasten kamen weder als Tastatur-Usages (`g19hid vk`) noch über
Raw Input (`g19hid rawin`), Vendor-Report `0x02` (`g19hid keys`) oder LGPBTDD-IOCTLs. Der
LCore-SDK-Kanal mit den Masken aus `docs/TESTING.md` 4.2 war nach dem Binding tot
(`IsConnected=False`). Eine erste Messung am vermuteten Kanal `MI_00`/`0x81` scheiterte an einem
32-Byte-Puffer; das Endpoint-Maximalpaket sind aber nur **2 Byte**.

**Lösung:** `UsbK_ReadPipe` liest auf dem bereits libusbK-gebundenen `MI_00` einen 2-Byte-Report.
Alle acht Tasten wurden mit Loslassen gemessen und daraus `LcdNavKeyMap` abgeleitet; Einstellungen
liefert im Rohreport `0x01` (Bit 0), wofür der SDK-Kanal nie eine Maske hatte. Ein weiterer
Treiberwechsel war nicht nötig (`docs/TESTING.md` 4.11). Der Dekoder ist mit den
gespeicherten Paketen geprüft (`g19lcd libusbk lcdkeys --verify`). Nur die abschließende
Sichtprüfung im App-KeyLog steht noch aus. Eine eigene LCD-Menünavigation gibt es weiterhin
nicht; die Seitennavigation läuft über G-Tasten (`Seite`, `Ebene`) und die Knöpfe im
Hauptfenster (`docs/KNOWN_ISSUES.md` 2.1b).

### 2.17 Video-Widgets kosten CPU

**Symptom:** Bei mehreren Video-Widgets oder einem Video-Hintergrund steigt die CPU-Last.

**Ursache:** Jede Videodatei bekommt einen eigenen Decoder-Thread. Die Bilder werden auf 320 × 240
skaliert und zeitstempelbasiert auf die gewählte Zielrate gebracht (1–60, Standard 30). Media
Foundation kostet pro Stream spürbar Leistung, besonders bei 1080p-Quellen.

**Umgehung:** Nur ein Video gleichzeitig, kleine Widgets, niedrigere Bildrate im Editor oder in der
Dropdown-Liste, `Loop` nur wenn nötig. Standbild statt Video, wenn die Bewegung nicht gebraucht
wird. Zusätzlich kostet der optionale Host-Audio-Reader pro aktivem Ziel einen weiteren
Dekoder-/Ausgabe-Thread; auch hier gilt: nur ein Video mit `HostAudioEnabled` betreiben. Die
übrigen Video-Sessions bleiben stumm, aber ihre Decoder laufen weiter.

### 2.18 Nach Anmeldung schwarz und Absturz bei Standby/Sperren

**Symptom 1:** Nach Sperrbildschirm oder Standby zeigt die Desktop-Duplication kurz den
Sperrbildschirm und nach der Anmeldung ein schwarzes Bild, bis die Spiegelung neu gestartet wird.
Der Uhr-Screen läuft in dieser Zeit normal weiter.

**Symptom 2 (kritisch):** Beim Aufwachen aus dem Standby und nach der Anmeldung mit laufender
Duplication startet der ganze Rechner neu (am Gerät 2026-11-17 beobachtet, auch wenn nur die
Uhr-/System-Seite aktiv war). Das ist kein App-Absturz, sondern ein Fehler im Zusammenspiel mit
dem Display-/Grafiktreiber während des Energiezustandswechsels.

**Ursache:** Sperrbildschirm, UAC und Benutzerwechsel beenden den DXGI-Zugriff
(`DXGI_ERROR_ACCESS_LOST`). Nach der Anmeldung ist der Desktop noch nicht vollständig neu
aufgebaut, und ein bereits geöffneter Duplication-Output bleibt stumm. Wiederholtes Neuanlegen
von DXGI-Outputs auf dem sicheren Desktop und LCD-Schreibzugriffe, während Windows die USB- und
Grafiktreiber abschaltet, sind die plausiblen Auslöser für den Systemabsturz.

**Verhalten seit 2026-11-17:**

| Zeitpunkt | Reaktion |
|---|---|
| `PowerModes.Suspend` | Aufnahme pausiert, Video gestoppt, LCD-Pumpe und Reconnect-Timer angehalten, HID-/LCD-Handles geschlossen (`SuspendForSleep`) |
| `SessionSwitch` Sperren/Abmelden/Trennen | Duplication wird pausiert, DXGI-Objekt freigegeben; keine Aufnahme auf dem sicheren Desktop |
| `PowerModes.Resume` | 2,5 s Pause, dann genau ein Neuaufbau von Gerät und Aufnahme |
| `SessionSwitch` Entsperren/Anmelden | 3 s Pause, dann ein Neuaufbau der Aufnahme |
| `DisplaySettingsChanged` | Neuaufbau nur, wenn nicht pausiert |

Zusätzlich legt die Aufnahme nach fünf Duplication-Fehlern innerhalb einer Minute eine Pause von
60 s ein, statt den Treiber zehnmal pro Sekunde mit neuen DXGI-Objekten zu belasten. Wartepausen
sind unterbrechbar, damit `Stop`/`Resume` nicht auf das Ende eines Backoffs warten.

**Status:** Am 2026-11-19 verifiziert: P19 und P34 wurden je 3× mit aktiver Duplication
bestanden, ohne Neustart, Minidump oder Absturz (`docs/TESTING.md` 4.9). Bei einem später erneuten
Neustart Duplication nicht automatisch starten und den Zuverlässigkeitsverlauf bzw.
`C:\Windows\Minidump` sichern.

**Umgehung, falls es weiter abstürzt:** Verfahren `GDI` wählen oder die Spiegelung vor dem
Standby von Hand stoppen. Windows-Dump behalten und den Standby-Test ohne laufende App
wiederholen, um den Treiber einzugrenzen.

### 2.19 CPU-Anzeige sprang statt Last zu zeigen

**Symptom:** In Layout 4 wechselte die CPU-Anzeige mehrere Male pro Sekunde zwischen Werten, die
nicht zur tatsächlichen Auslastung passten.

**Ursache:** `GetSystemTimes` wurde bei jedem Bild neu abgefragt. Ein Abstand von 33 ms ist
kürzer als ein Scheduler-Zeitscheibenwechsel; das Ergebnis ist Rauschen (0 %, 100 %, 0 %), kein
Mittelwert.

**Verhalten seit 2026-11-17:** Der Sampler hält den Referenzpunkt mindestens 500 ms, verwirft
Werte nach einer zu langen Pause (Standby) und glättet mit Faktor 0,4. Die Anzeige folgt damit
der Last in rund zwei Sekunden, statt zu flackern.

**Status:** Umgesetzt, Build und Headless-Render bestanden; die Anzeige funktionierte am
2026-11-19 (P36 bestätigt). Das frühere Layout 4 existiert in dieser Form nicht mehr.

### 2.20 libusbK-Pfad automatisch erkannt

**Symptom (behoben):** Auf dieser Maschine ist `C229 MI_00` an libusbK statt an `LGPBTDD`
gebunden. Früher fand `g19control.exe` ohne Schalter kein LCD, weil der Standardpfad den
LGPBTDD-Knoten erwartete.

**Lösung:** Die Pfadwahl ist automatisch: libusbK ist seit 2026-11-26 der Standard, `LGPBTDD`
bleibt nur Fallback. `--lcd-libusbk` erzwingt den Standardpfad zusätzlich und schließt den
SDK-/LGPBTDD-Fallback aus. Es werden dabei keine Treiber gebunden oder gewechselt.

**Geprüft:** Enumeration, `libusbk info` (Open/Claim), App-Start mit `--lcd-libusbk` mit 16
Frames und sichtbarem Bild, danach App-Start ohne Schalter mit automatisch gewähltem
libusbK-Pfad und 9 gesendeten Frames. `g19lcd libusbk brightness 50` lieferte `ok=True`, Exit 0;
der Slider wurde auf 100 % zurückgestellt (`docs/TESTING.md` 4.8).

**Hinweis:** Ein zweites CLI-Handle auf das bereits von der App geclaimte Interface scheitert mit
Win32 183. Für `g19lcd libusbk push`/`brightness` die App vorher schließen oder den Regler in der
App benutzen.

### 2.21 M4 – Abbruch bei gehaltener Taste (offen)

**Symptom:** In der Abnahme-Runde 2026-11-19 meldete der Benutzer „Abbruch bei gehaltener Taste“
als **nicht funktionierend** (`docs/TESTING.md` 4.9). Erwartet ist: Wird ein laufendes Makro
gestoppt, während es eine Taste oder Maustaste gedrückt hält, darf danach nichts kleben bleiben.

**Befund zur codeinternen Freigabe:** `MacroPlayer.ReleaseHeldInputs()` läuft im `finally` eines
Laufs, also auch nach `Stop()`, Toggle-Stopp, Fehler und dem Ende einer Kette. Die Selbsttests
decken Stopp und Wiederholung ab; ein Hardwarebeleg speziell für M4 liegt **nicht** vor. Die
Gerätemeldung ist deshalb nicht als behoben markiert, sondern offen.

**Status:** Offen, kein LGS-/SDK-Paritätsblocker. Der konkrete Geräteablauf muss reproduziert und
mit KeyLog/`SendInput`-Protokoll eingegrenzt werden. Bis dahin gilt nur die codeinterne Freigabe
als belegt, nicht die Funktion am Gerät.

### 2.22 Parallele F-Taste bei Makro-G-Tasten – behoben (2026-11-19)

**Symptom (behoben):** Die Tastatur-Collection `C229 MI_01/COL01` sendet zu G1–G12 parallel
F1–F12. Ein G12-Makro löste dadurch zusätzlich F12 aus. Der Low-Level-Hook sieht für beide
Quellen denselben VK, Scancode und dieselben Flags; `WM_INPUT` kommt zu spät, um das Ereignis
zurückzuhalten.

**Lösung:** Der Vendor-Report armt zeitlich einen Guard für die passende F-Taste, bevor das
parallele Tastaturereignis eintrifft. Geschluckt werden nur das nicht injizierte Down, Autorepeat
und das zugehörige Up – und nur, wenn im aktiven Profil wirklich ein `KeyActionKind.Macro` auf der
G-Taste liegt. Leere oder anders belegte G-Tasten lassen die F-Taste unverändert; ein Makro kann
weiterhin selbst F-Tasten senden.

**Geprüft:** Gemessener Versatz ~9–16 ms; Hardware-Gegenprobe mit G12-Makro (kein F12), G11 ohne
Makro (F11 wie zuvor) und normalen F-Tasten der Haupttastatur; `g19macro selftest` mit der neuen
G→F-Zuordnung. Details in `docs/TESTING.md` 4.12.

### 2.23 LGS-Kompatibilitätsshim: Fremdprozess und echtes Applet belegt

**Befund:** `G19Control.LgsShim` übersetzt acht im Repo belegte `LogiLcd*`-Exporte über
`ILgsCompatBackend` in die G19-Control-API. `g19macro shimtest` lief am 2026-11-20 gerätefrei mit
84 `[ok]`, 0 Fehlern und Exit 0 (`Shimtest bestanden.`). Zusätzlich ruft ein echter nativer
Fremdprozess alle acht Exporte über `tests/native/lgs-shim-bridge/LogiLcd.dll` und hostfxr auf.
Dabei wurde mit ausdrücklicher Freigabe (`G19_SHIM_REAL=1`, `allowDisplayWrites: true`) ein
320×240-Frame über den libusbK-Knoten der echten G19 geschrieben: `LogiLcdUpdate -> true error=''`,
`Fremdprozess-Test bestanden: 0 Fehler`, Exit 0 (`docs/TESTING.md` 8b).

**Echtes Applet (2026-11-20):** Die originalen LGS-Applets sind keine `LogiLcd*`-Clients, sondern
laden `LgLcdApi.dll`/LCore. Deshalb stellt `tests/native/lgs-applet-bridge/` eine x86- und eine
x64-Brücke bereit, die `GetInterface` und die genutzten Vtable-Slots über eine benannte Pipe an den in
`g19control.exe` gehosteten Shim weiterleitet. Der Runner biegt zunächst nur vorübergehend den
x86-CLSID-`ServerBinary` um und stellt ihn in `finally` wieder her; keine LGS-Datei wird ersetzt.
Das unveränderte `LCDClock.exe` erreichte `UpdateBitmap(format=3, 307200 Byte) ok`; die Uhr wurde
vom Nutzer visuell auf der G19 bestätigt, Exit 0 (`docs/TESTING.md` 8c). Der In-Prozess-Host läuft
für die gesamte App-Lebensdauer; Reconnects binden nur das Gerät neu. Der Release-Build meldete
0 Warnungen/0 Fehler; `ipctest` (46/46), `securitytest` (7/7 aus dem Repo-Verzeichnis),
`shimtest` (111/111), `containertest` und `selftest` (182/182 aus der interaktiven Konsole) sind
grün (`docs/TESTING.md` 9).

**Applet-Vorschau (2026-11-20):** `G19CompatBackend.FrameArrived` liefert ein komponiertes
BGRA32-Frame vor dem Hardware-Schreib; `LgsAppletHost` leitet es an die WPF-Vorschau weiter. Der
Seitenknopf „Applet" erscheint nur, wenn `DeviceUiPolicy.ShowLgsApplet` aus den Capabilities
folgt. Er stoppt Spiegelung/Video und setzt den normalen LCD-Pump aus, damit es keinen zweiten
Writer gibt. Die LCD-Hoheit bleibt beim Host: Ein Applet-Backend schreibt physisch nur, wenn die
Sitzung vom Host als Vordergrund gewählt wurde (`IsForeground`) und `HostAllowsAppletWrites`
gilt. Applet- und Plugin-Layer besitzen kein LCD und erhalten kein Gerätehandle; Frame-Quelle und
Source-Gating laufen über `FrameSource`/`SourcedFrameComposer` beziehungsweise
`BackgroundSourceInfo.ForApplet`. Ohne Frame zeigt die Vorschau einen Platzhalter; nach
Applet-Ende bleibt der letzte Frame sichtbar. Ein Wechsel zu
Auto/Seite/Manuell/Video/Spiegelung beendet den Applet-Modus. Der Applet-Modus selbst wird bewusst
nicht dauerhaft gespeichert. Seit 2026-11-23 merkt sich `profiles.json` dagegen die explizit
gewählte Karten-/Plugin-Seite (`LastPageKey`) und stellt sie beim Start wieder her (`docs/TESTING.md`
30); eine gelöschte oder umbenannte Seite fällt auf Auto zurück. Ein laufendes Applet behält
weiterhin Vorrang und wird nicht automatisch wiederhergestellt.

**Applet-Ende (2026-11-20):** Ein Applet kann ohne `DeInit` enden (hier: `Stop-Process -Force`
durch den Runner), und die Brücke öffnet pro Aufruf eine neue Pipe. Pipe-Ende ist deshalb kein
Lebenszyklus-Signal. `LgsIpcServer` bestimmt die Client-PID über `GetNamedPipeClientProcessId`,
`App/Shell/LgsAppletHost` überwacht den Prozess und ruft bei dessen Ende
`LgLcdApiSession.ClientDisconnected()` auf. Das räumt die Shim-Session auf, ohne Hardware-,
Treiber-, Registry- oder Dateizugriffe hinzuzufügen. Die Bereinigung ist idempotent und im
`ipctest` gerätefrei geprüft; an echter Hardware wurde sie über den Applet-Nachweis beobachtet
(Status `Applet beendet · letztes Frame bleibt in der Vorschau`).

**Mehrere Applets (2026-11-20):** `LgsAppletSessionRouter` hält pro Applet-Prozess eine eigene
IPC-Session, einen eigenen Shim und ein eigenes Backend. Alle laufenden Applets komponieren
Vorschau-Frames; nur der vom Host gewählte Vordergrund schreibt auf das LCD. Der Wechsel erfolgt
in der WPF-Applet-Karte über „Anzeigen", nicht über LCD-Tasten. Das erste registrierte Applet wird
automatisch gewählt; weitere Applets müssen aus der UI aktiviert werden. `Repaint()` überträgt nach
einem Wechsel den letzten Frame des neu gewählten Applets. Gerätefrei geprüft ist das im
`ipctest` (Router pro PID) und `shimtest` (zwei Backends, Vordergrund-Gating, Repaint). Zuerst
wurden mit temporärer Brücke `LCDClock.exe` und `LCDCountdown.exe` registriert; beide beendeten
sich damals selbst. Nach den ABI-Korrekturen (Init-Erfolg `0`, `UpdateBitmap` mit drei Argumenten,
Notification `5 = APPLET_ENABLED`, Slots 3/6/7/9/15/25, Pipe-Retry) hat der Benutzer die
dauerhafte Aktivierung erlaubt: Der CLSID-Wert zeigt jetzt auf die Brücke, das Original liegt als
Backup in `tests\native\lgs-applet-bridge\logs\lgs-applet-bridge-registry-backup.json`. Damit
laufen `LCDClock.exe`, `LCDMedia.exe`, `LCDRSS.exe` und `LCDPictureViewer.exe` gleichzeitig und
waren nach 30 s und 120 s noch alive; alle vier lieferten Vorschau-Frames (`HasFrame = True`), und
„Anzeigen" schaltete `LCDMedia.exe` auf `IsForeground = True`. Der Registry-Redirect bleibt auf
diesem Host absichtlich aktiv. Der LGS-Auto-Stop schont diese PIDs über
`LgsAppletHost.ManagedProcessIds` und `LgsGuard.IsKeepAliveProcess` (im `shimtest` geprüft). Der
Installer mit einmaligem Admin-CLSID-Redirect, Backup/Restore und dem Kopieren von Applets,
DLLs/Ressourcen und Profilen vor einer LGS-Entfernung ist mit `g19install.exe` umgesetzt
(`docs/INSTALLER.md`).

**Grenze:** Der Shim reaktiviert den toten LCore-SDK-Kanal nicht und hat keinen direkten Hardware-,
Treiber-, USB-, HID- oder Dateizugriff. `G19CompatBackend` nutzt nur vom Host übergebene Objekte
und schreibt nur bei explizitem `allowDisplayWrites`. Onboard-Zugriffe brauchen weiterhin eine
eigene Freigabe. C228/C232 und G29 sind nicht am Gerät validiert, und von den neun Applets wurden
bisher vier (`LCDClock`, `LCDMedia`, `LCDRSS`, `LCDPictureViewer`) gegen die Brücke geprüft. Die
Brücke ist eine optional aktivierbare Funktion (Installer-Erstinstallation oder portable
Erststart), keine dauerhaft aktive Standardkonfiguration. Der Fehlerfall `ConnectionLost` ist in `LgsSdkError` definiert
und im `shimtest` über den Fake-Backend geprüft; an echter Hardware fehlt ein Testpfad dafür.

**Abgrenzung:** Der Shim ist **keine** Plugin-API und **keine** Plugin-Sandbox. Für neue Plugins
bleibt `G19Control.LcdSdk` die öffentliche Schnittstelle; Full-Trust-Plugins, fehlende Isolation,
Entladen und Ressourcenlimits sind weiterhin unter 2.6 beziehungsweise in
`docs/KNOWN_ISSUES.md` (P0/P1) dokumentiert. Capability-Profile und `DeviceUiPolicy` ersetzen
keine Geräteerkennung: unbekannte IDs bleiben `Unknown`, G15/G510/G13/G19s sind nur Fremdquellen
beziehungsweise `UnverifiedModels` (`docs/KNOWN_ISSUES.md` 4.3/4.4).

**Umgehung:** Für Prüfungen ohne Gerät `g19macro shimtest` verwenden – nicht mit dem
`g19macro selftest` verwechseln. Letzterer ist headless und lief zuletzt mit 196/196 und Exit 0
(`docs/TESTING.md` 2.4/9).

### 2.24 Applets nach Host-Neustart als „unbekannt" und nicht verfügbar – behoben (2026-11-20)

**Symptom:** Nach einem Neustart von g19control zeigte die WPF-Applet-Karte nur noch
„unbekannt"-Zeilen; die Einträge ließen sich nicht als Anzeigeziel auswählen. Das IPC-Log enthielt
für die betroffenen PIDs nur `UpdateBitmap(...) fehlgeschlagen: Shim nicht initialisiert` und
`Open fehlgeschlagen: Open ohne Init`, aber keine `Init`/`Connect` mehr.

**Ursache:** Die Original-Applets registrieren sich ausschließlich beim eigenen Prozessstart.
Liefen sie älter als der Host, gab es keinen neuen `appFriendlyName`; der Server legte aus den
Frames mit `key=0` beziehungsweise dem Sentinel `-1` uninitialisierte Sessions an. Diese wurden in
`LgsAppletHost.Applets` als vollwertige Applets mit leerer Identität an die UI gegeben. Parallel
eintreffende First-Frames konnten außerdem über den `SessionResolver` zwei Sessions für dieselbe
Route anlegen.

**Fix:** `LgsAppletHost.Applets` filtert `!Shim.IsInitialized` heraus; uninitialisierte Sessions
bleiben reiner interner Routing-Zustand. `LgsIpcServer.ClientLoop` ruft den `SessionResolver`
wieder innerhalb des `_routeGate` auf, damit parallele First-Frames keine Doppel-Sessions erzeugen.
Die Lock-Reihenfolge bleibt dabei erhalten: Der Log-`_gate` wird nicht betreten, und `SessionResolver`
läuft nicht unter dem Host-`_gate` (`docs/KNOWN_ISSUES.md` 4).

**Nachweis:** Nach Neustart aller Applets und von AIDA64 meldet `logs\applet-restart-ipc.log` die
echten Identitäten (`Logitech LCD-Uhr`, `Logitech Leistungsanzeige`, `Logitech Medienanzeige`,
`Logitech LCD-Bildanzeige`, `Logitech LCD-Filmwiedergabe`, `Logitech LCD-RSS-Reader`,
`Logitech LCD-Webcamanzeige`, `Logitech LCD-POP3-Monitor`, `Logitech LCD-Videoplayer …, AIDA64
Extreme`) und fortlaufend `UpdateBitmap(...) ok`. Die UI-Automatisierung zeigt echte Namen,
aktivierte Listeneinträge und einen aktivierten „Anzeigen"-Button; keine „unbekannt"-Zeile mehr.
Abschließend: Release-Build 0/0, `selftest` 182/182, `shimtest` 95/95, `ipctest` 46/46,
`securitytest` 7/7, `containertest` OK (`docs/TESTING.md` 9).

**Bedienung:** Nach einem Host-Neustart müssen die LGS-Applets neu gestartet werden. Ein
Applet-Neustart allein reicht nicht, wenn der Host danach erneut neu gestartet wird. Für AIDA64
gilt zusätzlich: genau eine g19control-Instanz und die freigegebene x64-Brücke (Nr. 38).

### 2.25 Registrierte Applets werden beim g19control-Ende geschlossen – behoben (2026-11-20)

**Symptom:** Wurde g19control beendet – normal, durch Absturz oder mit `taskkill /F` –, blieben die
registrierten LGS-Applets als verwaiste Prozesse laufen. Sie versuchten weiter, die nicht mehr
vorhandene Pipe zu bedienen, und banden Ressourcen, ohne noch ein LCD zu erreichen.

**Ursache:** Der Applet-Host kannte die Prozesse, hatte aber keine Lebensdauer-Bindung. Ein
Prozessende wurde nur für die Session-Bereinigung (`ClientDisconnected`) genutzt; es gab weder
einen geordneten Schließpfad noch eine Kernel-Sicherheit für den Fall, dass g19control selbst hart
endet.

**Fix:** `src/G19Control.Core/Interop/AppletProcessJob.cs` kapselt ein Windows-Job-Object mit
`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. Jeder Applet-PID, der über `ClientProcessObserved` (IPC-Frame),
`OpenApplet` oder `TrackBackgroundApplet` bekannt wird, wird über `TrackForExit()` einmalig
gebunden; `ManagedProcessIds` enthält jetzt auch diese PIDs, damit LGS-Auto-Stop und Beendigung
dieselbe Menge sehen. `LgsAppletHost.CloseManagedApplets()` läuft aus `MainWindow.OnClosed` und
aus `Dispose()` (idempotent): zuerst `WM_CLOSE` an jedes Top-Level-Fenster, eine gemeinsame
1500-ms-Gnade, dann `Kill(entireProcessTree: true)` und zum Schluss `TerminateJobObject`.
`AppletProcessJob.Dispose()` schließt das Job-Handle; danach tötet der Kernel alle verbliebenen
Mitglieder – das ist der Pfad für Crash und `taskkill /F`, bei dem kein C#-Code mehr läuft. Alle
Fehler (Job-Erstellung, Bindung, `WM_CLOSE`, Zwangsbeendigung) landen als Diagnostic im IPC-Log.

**AIDA64-Ausnahme:** `AppletProcessJob.IsSelfContainedName()` erkennt AIDA64 am Prozessnamen und am
`appFriendlyName` (auch mit `.exe` und unterschiedlicher Großschreibung). AIDA64 wird weder
gebunden noch beendet und läuft nach g19control eigenständig weiter. Das entspricht der
ausdrücklichen Festlegung, dass AIDA64 self-contained ist.

**Nachweis:** `g19macro jobtest` 13/13 (Bindung, Idempotenz, `Terminate`, Kill-on-close nach
Handle-Schluss, AIDA64-Erkennung). Live mit acht frisch gestarteten Original-Applets: normales
Schließen → `Applet-Beendigung: 8 geschlossen, 8 davon zwangsweise, 1 eigenständig (AIDA64)
weiterlaufend, 0 nicht ohne Privilegien beendbar` (`logs\g19-close-test2.log`); `taskkill /F`
auf g19control → alle acht Applets weg, nur AIDA64 (PID 2964) noch da
(`logs\g19-taskkill-test.log`). Release-Build 0/0, `selftest` 182/182, `shimtest` 95/95,
`ipctest` 46/46, `securitytest` 7/7, `containertest` OK (`docs/TESTING.md` 10).

**Privilegien-Grenze:** `WM_CLOSE` über `PostMessage` und `Kill` funktionieren nur für Prozesse,
für die der Benutzer Rechte hat. Ein Applet mit höherer Integritätsebene (administrativ gestartet)
kann von der nicht erhöhten g19control nicht geschlossen werden; die Meldung
`… konnte ohne Privilegien nicht beendet werden` erscheint dann im Log. Es gibt bewusst keinen
UAC-Helper und keinen Dienst für diesen Pfad.

### 2.26 Python-`ILcdCanvas`-Parität – headless bestanden, Gerät offen (2026-11-25)

**Symptom:** Python-Seiten konnten vorher nur vollständige BGRA-Frames und hostdecodierte
Video-Overlays liefern. Die Zeichenmethoden, die ein C#-Plugin über `ILcdCanvas` aufruft, fehlten.

**Verhalten:** `g19_lcd.py` stellt jetzt `clear`, `fill_rect`, `stroke_rect`, `line`, `text`,
`text_right`, `bar`, `gradient_bar`, `gradient_rect` und `image` samt PascalCase-Aliasen bereit. Die
Aufrufe werden als additive `canvas`-Nachrichten in eine Warteschlange (maximal 2048) gestellt und
auf dem Render-Thread über `WpfLcdCanvas` ausgeführt. `publish_bgra` bleibt zusätzlich verfügbar;
`context()`, `invalidate_render()`, `audio_playing()` und `pcm_info()` ergänzen Render-Kontext,
Redraw und Introspektion. Der Video-Compositor läuft nun auch im Global-Layer-Pfad.

**Nachweis:** Release-Build 0 Warnungen/0 Fehler, `g19macro pluginapitest` 93/93 im damaligen Lauf
(heute 111/111, Exit 0),
`py_compile` des Hilfsmoduls ohne Fehler; Parser- und Serialisierungsprüfungen für `canvas`,
`context` und die Info-Ablehnung. Es wurden keine simulierten Geräte-Eingaben verwendet.

**Grenze:** Kein LCD, kein Audiogerät und keine visuelle Abnahme. Die Pixelgleichheit folgt aus der
unveränderten `WpfLcdCanvas`-Implementierung, ist aber am physischen Display nicht gemessen. Die
Warteschlange verwirft bei einem verborgenen Plugin die ältesten Einträge; sie ist kein Ersatz für
eine echte Frame-Synchronisation (`docs/TESTING.md` 32).

### 2.27 Video-Decoder-Leak und begrenzter Medien-Cache – behoben, headless geprüft (2026-11-25)

**Symptom:** Ein laufender `g19control.exe` (PID 11828) zeigte rund 2,05–2,37 GB Working Set
beziehungsweise 2,28–2,48 GB Private Bytes, 15 `BelowNormal`-Decoderthreads und 16 gecachte MP4s
aus `%APPDATA%\G19Control\plugins\__pr0gramm_cache`. Der Python-Kindprozess selbst belegte nur etwa
50 MB. Das Problem fiel auf, weil mit `pr0gramm.py` ein echtes Plugin mit wechselnden Videourls
betrieben wurde – nicht durch einen synthetischen Test.

**Ursache:** `PythonPluginAdapter.ApplyVideo()` entfernte bei `video_stop` nur den Eintrag aus
`_videos`; `Shutdown()` löschte ebenfalls nur diese Liste. Der zugehörige
`MediaCache.VideoEntry` mit Decoder-Thread und letztem Bitmap wurde nie disposet. `MediaCache.Clear()`
läuft nur über `WpfLcdCanvas.ClearCaches()`. C#-Plugins mit fest konfigurierten Pfaden waren durch
die Pfad-Schlüssel begrenzt, aber nicht gegen laufend neue Pfade geschützt; dafür gab es keinen
automatisierten Test.

**Verhalten seit dem Fix:** Python-Clips öffnen einen eigenen `MediaCache.VideoHandle` statt eines
gemeinsamen Cacheeintrags. `PythonVideoLifetime<THandle>` gibt ihn bei `video_stop(id)`,
`video_stop()` (ID 0), Quellwechsel, `Clear` und `Dispose` genau einmal frei; eine reine
Geometrieänderung behält denselben Decoder. `VideoEntry.Dispose()` ist idempotent, beendet den Thread
und setzt das letzte Frame auf null. Der Compositor zeichnet die übergebenen Frames statt Pfade erneut
aufzulösen. Zusätzlich nutzt `MediaCache` zwei `BoundedResourceCache<Entry>`-Instanzen (64 Bilder,
8 Videos) mit LRU-Verdrängung; jeder Treffer aktualisiert die Nutzung. Die Richtlinie liegt WPF-frei
im Core. `ILcdPlugin`, `ILcdCanvas` und die API-Version `1.4.0.0` bleiben unverändert. In
`pr0gramm.py` (außerhalb des Repos) sind Video-/Tonstart und -stopp zusätzlich unter `_media_lock`
mit Epochenzähler serialisiert, damit eine ältere Navigation keine veralteten Overlays startet.

**Nachweis:** Release-Build 0 Warnungen/0 Fehler, `g19macro pluginapitest` 111/111 (Exit 0; 11
neue Prüfungen zur Decoder-Lebensdauer und 7 zur Cache-Richtlinie), `py_compile` des Hilfsmoduls und
von `pr0gramm.py` ohne Fehler.

**Grenze:** Es gab keinen neuen Live-Prozess mit anschließender Speichermessung, kein LCD, kein
Audiogerät und keine simulierte Eingabe. `G19Control.MacroProbe` referenziert `G19Control.App`
nicht: geprüft ist die WPF-freie Cache-Richtlinie im Core, nicht `MediaCache` selbst oder
`WpfLcdCanvas`. Die Speicherentlastung im Dauerbetrieb bleibt daher offen (`docs/TESTING.md` 33).

## 3. Nicht getestete Bereiche

Ehrlich benannt, damit niemand sie für geprüft hält:

- Paralleler Betrieb mit G HUB und einer G915 über Stunden (Kurzbetrieb am 2026-11-16 bestanden:
  G915 bleibt nutzbar, G19-Funktionen laufen).
- Automatisches Beenden von LGS in allen Installationsvarianten, insbesondere mit erhöhten Rechten
  gestartetes LGS (am Gerät nur ohne Erhöhung geprüft).
- ~~Stabilität von Standby, Sperrbildschirm und Anmeldung mit aktiver Duplication~~ – am
  2026-11-19 geprüft: P19 und P34 je 3× bestanden, keine Neustarts/Minidumps
  (`docs/TESTING.md` 4.9).
- M4 – Abbruch bei gehaltener Taste: vom Benutzer als Fehler gemeldet, codeinterne Freigabe
  belegt, Hardwareablauf aber nicht reproduziert (siehe 2.21).
- Dauerbetrieb des libusbK-Pfads über Stunden; geprüft sind 16 Frames im erzwungenen Modus,
  9 Frames im Auto-Modus und ein Helligkeits-Transfer (`ok=True`); L1 läuft noch.
- Sichtprüfung der geglätteten CPU-Anzeige in einer neuen Layout-Form; die Anzeige selbst
  funktionierte am 2026-11-19 (P36 bestätigt), das alte Layout 4 gibt es nicht mehr.
- Verhalten bei mehreren gleichzeitig angeschlossenen G19.
- Remote Desktop, virtuelle Monitore und Monitor-Hotplug während laufender Duplication.
- Windows 10 – vom Benutzer 2026-11-19 als funktionierend gemeldet.
- Nicht-deutsche Windows-Anzeigesprachen (die Oberfläche ist fest deutsch).
- Selbstenthaltender Publish (`--self-contained`), Installer, Update.
- Langzeitpersistenz des Onboard-Containers über Stromausfall/Replug; regulärer Sync und
  Moduswechsel am Gerät. Die Erstinbetriebnahme ist am 2026-11-19 bestanden (`docs/TESTING.md` 4.16).
- Betriebssystem, Bootloader und Firmware der Displayeinheit (nicht ausgelesen).
- NAND-Layout, Panel-Timings und Boot-Straps des DM355.
- UART-, JTAG- und NAND-Zugang zur Displayplatine (kein Gerät geöffnet).
- Dauerbetrieb von GIF-/Video-Widgets über Stunden (nur Kurztest mit je einer Datei).
- Optionales Host-Audio (Video-Widget und direkte Dateiwiedergabe), Lautstärke-/Seek-Tasten,
  OSD-Einblendung mit Auto-Hide und frei wählbarer Geometrie, konfigurierbarer Lautstärkequelle und
  Windows-Medientasten am Gerät: Release-Build 0/0 und `g19macro selftest` (182/182) sind grün,
  die Geräteabnahme steht aber noch aus. Ohne Freigabe keine Geräte- oder Onboard-Schreibzugriffe
  (`docs/TESTING.md` 7). Für die Medientasten-Diagnose genügt das Tastenprotokoll im Hauptfenster.
- Lip-Sync zwischen LCD-Bild und Host-Audio über längere Zeit und bei wechselnder Quelle
  (nur best-effort über `LastTimestamp` implementiert, nicht frame-genau geprüft).
- Visuelle Abnahme der Python-`ILcdCanvas`-Parität (Text, Verläufe, Bilder, Global-Layer) und des
  Python-Video-Overlays am angeschlossenen G19; headless bearbeitet, aber nicht am Gerät gesehen
  (`docs/TESTING.md` 31–32). Auch die Speicherentlastung nach dem Decoder-Fix wurde nicht in einem
  neuen Dauerlauf gemessen; die Freigaben sind nur headless über Zählertypen belegt (Nr. 46,
  `docs/TESTING.md` 33).
- Ebenen-Bedingungen mit `process:` in echten Spielen (nur mit Notepad/`charmap` geprüft);
  die UI ist laut Benutzer ohnehin nicht klar genug definiert (P28, `docs/TESTING.md` 4.9).
- Eingebaute LCD-Menünavigation als Ersatz für LCore: Die acht physischen Tasten sind seit
  2026-11-19 direkt aus `MI_00`/`0x81` verfügbar. Eine eigene Menüstruktur auf dem Display gibt es
  weiterhin nicht (`docs/TESTING.md` 4.11, `docs/KNOWN_ISSUES.md` 2.1b).
- ~~Aufruf des LGS-Shims durch die übrigen **originalen** Logitech-Applets~~ – inzwischen geprüft:
  alle vorhandenen unveränderten Original-Applets (10 Identitäten aus 9 Prozessen, inklusive
  `LCDClock.exe` und AIDA64) laufen über die x86-/x64-Brücken am echten G19
  (`docs/TESTING.md` 8c/9). Ein nativer Fremdprozess mit den acht `LogiLcd*`-Exporten ist separat
  belegt (`docs/TESTING.md` 8b), der gerätefreie `shimtest` zuletzt 111/111 grün.
- Schreibende Onboard-Zugriffe über den Shim; der `G19CompatBackend` verlässt sich auf vom Host
  übergebene Objekte. Display-Schreiben ist nur mit expliziter Freigabe belegt.
- Gerätevalidierung der Capability-Profile für C228/C232 und G29; C24F/G29 sind nur
  protokollbelegt, G15/G510/G13/G19s nur Fremdquellen beziehungsweise `UnverifiedModels`.
- Der Fehlerfall `ConnectionLost` des Shims ist im `shimtest` über den Fake-Backend geprüft, nicht
  aber an echter Hardware.
- `g19macro selftest`: 196/196 mit Exit 0, headless und unabhängig vom Vordergrundfenster
  (`docs/TESTING.md` 2.4/9).

## 4. Melden

Befunde können über GitHub Issues gemeldet werden. Bitte Datum, Befehl und Ausgabe angeben und
sie zusätzlich in `docs/TESTING.md` festhalten, damit sie nicht verloren gehen.

Weiter: `docs/TESTING.md`, `docs/KNOWN_ISSUES.md`.
