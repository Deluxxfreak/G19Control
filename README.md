# G19Control 1.0

Eigenständige Windows-Anwendung für die **Logitech G19**: LCD-Ausgabe, G-/M-Tasten, Beleuchtung,
Profile, Makros, LCD-Seiten und Plugins. Im Betrieb wird LGS nicht benötigt; normale
Benutzerrechte genügen. Adminrechte sind nur für Installation, Deinstallation, Treiberbindung und
das optionale Aktivieren/Deaktivieren der LGS-Applet-Brücke nötig.

Stand: **1.0.1** · Quellcode: <https://github.com/Deluxxfreak/G19Control> · Lizenz:
**GPL-3.0-or-later** (`LICENSE`)

## Funktionsumfang

| Bereich | Was 1.0 bietet |
|---|---|
| LCD | 320 × 240, RGB565, volle Frames mit ~30 fps über `LGPBTDD` oder libusbK; Helligkeit 0–100 % |
| Tasten | G1–G12 und M1–M3 aus HID-Report `0x02`, acht LCD-Tasten direkt aus Interrupt-IN `0x81` |
| Beleuchtung | RGB-Hintergrundlicht und M-State-LEDs über HID-Feature-Reports |
| Profile und Makros | profilbezogene G-Tasten-Belegung, Makro-Editor mit Recorder, Hotkeys, Wiederholung und Ketten |
| LCD-Seiten | JSON-Layouts mit Widgets, Ebenen und Bedingungen, GIF-/Video-Widgets, Hintergrund-Erkennung, globale Layer und Regel-Editor |
| Plugins | C#-Plugin-API `1.4.0.0` und Python-Seiten als eigener Prozess; drei Beispiele im Paket (`pr0gramm.py`, `G19EmuPlugin.dll`, `G19Control.SamplePlugin.dll`) |
| Bildschirm und Video | Fenster- oder Monitorausgabe auf dem LCD, Videowiedergabe mit optionalem Host-Ton und OSD |
| Onboard-Speicher | eigenes versioniertes Containerformat v1 mit A/B, Backup und vollständigem Read-back; kein LGS-Format |
| LGS-Applets | optionale x86-/x64-Brücke, aktivierbar über `g19bridge.exe`; Applets laufen über den vorhandenen Shim, ohne eigenen Gerätezugriff |
| Installation | `g19install.exe` mit `install`, `uninstall`, `inventory`, `driver`, `bridge`, `report` und `scenarios`; portable ZIP als Fallback |
| Sprache | Deutsch und Englisch, umschaltbar in den Einstellungen oder mit `--language en` |

Es gibt keine NuGet-Abhängigkeiten zur Laufzeit. Alle Benutzerdaten liegen unter
`%APPDATA%\G19Control`.

## Voraussetzungen

- Windows 10 oder 11, x64
- .NET 10 Desktop Runtime (zum Bauen: SDK 10.0.404 oder neuer Patch derselben Schiene)
- Logitech G19 (`VID_046D`, `PID_C229`/`C228`) per USB
- libusbK für `MI_00` als bevorzugter LCD-Pfad; `LGPBTDD` als Fallback, `MI_01` über HidUsb
- für die Treiberbindung einmalig Administratorrechte; Zadig 2.9.788 liegt im Paket und benötigt
  einen GUI-Klick auf `Install Driver`

Details: `docs/INSTALLATION.md` und `docs/INSTALLER.md`.

## Installation

ZIP entpacken und den Installer ausführen:

```powershell
g19install.exe install
g19install.exe report
```

Deinstallation mit `g19install.exe uninstall`. Die portable Variante
`G19Control-1.0.1-x64-portable.zip` enthält `g19control.exe`, Plugins, Treiberdateien, Zadig und
`ANLEITUNG.md`; sie erzeugt keinen Add/Remove-Eintrag und führt keine LGS-Migration durch.
Beide ZIPs enthalten `LICENSE` und `SOURCE_OFFER.md` im Stamm; die Prüfsummen stehen in
`artifacts/SHA256SUMS.txt` neben den Paketen.

Die Applet-Brücke ist optional. `g19bridge.exe status` liest den Zustand ohne Admin;
`enable` und `disable` fragen per `Verb=runas` Administratorrechte an und sichern vor jeder
Änderung die beiden betroffenen Registry-Werte. Ohne ausdrückliche Aktivierung bleibt die
Registry unberührt.

## Bauen

```powershell
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
& $dotnet build G19Control.sln -c Release
& .\scripts\package.ps1 -Version 1.0.1
```

`scripts/package.ps1` erzeugt beide deterministischen ZIPs unter `artifacts/` und prüft dabei
Payload-Prüfsummen, Debug-Ausgaben, Testwerkzeuge und Geheimnisse. Die Release-Ausgaben liegen
unter `bin/Release/net10.0-windows`. Vollständige Anleitung: `docs/BUILD.md`.

## Dokumentation

| Dokument | Inhalt |
|---|---|
| `docs/INSTALLATION.md` | Voraussetzungen, Treiberprüfung, erster Start, Deinstallation, Problembehebung |
| `docs/INSTALLER.md` | Installer, Pfade, Rechte, Treiberbindung, Zadig, Paketierung |
| `docs/USAGE.md` | Bedienung von Oberfläche, Profilen, Makros, LCD-Seiten, Plugins und Spiegelung |
| `docs/KNOWN_ISSUES.md` | Bekannte Fehler, harte Grenzen und Umgehungen |
| `docs/LGS_MIGRATION.md` | LGS-Erkennung, Sicherung, Applet-Migration und Szenarien |
| `docs/RELEASE_NOTES_1.0.md` | Lieferumfang, Neuigkeiten und Einschränkungen der 1.0 |
| `docs/TESTING.md` | Prüfstufen, konkrete Befehle und belegte Ergebnisse |
| `docs/plugins.md` | Layout-JSON, Ebenen und Plugin-API `1.4.0.0` mit Beispielen |
| `docs/macros.md` | Makroformat, Recorder, G-Tasten und Hotkeys |
| `docs/BUILD.md` | SDK, Release-Build, Ausgaben und Paketierung |

`docs/TESTING.md` und `docs/KNOWN_ISSUES.md` sind Prüfprotokolle mit historischen Datumsangaben.
Verweise auf nicht mehr enthaltene Entwicklungsdateien bezeichnen Material, das nicht Teil der
1.0-Quellveröffentlichung ist.

## Bekannte Grenzen

- Keine Codesignatur, kein WHQL-Treiber und kein MSI: eine SmartScreen-Warnung ist erwartbar.
- Zadig ist GUI-only; die Treiberbindung erfordert einen Klick auf `Install Driver`.
- C#-Plugins laufen ohne Sandbox im Host-Prozess. Python-Plugins starten auf Windows-Versionen mit
  blockiertem AppContainer nicht (`Win32=575`); es gibt keinen ungeschützten Fallback.
- Langzeitpersistenz des Onboard-Containers über Stromausfall/Replug und ein zweites G19 sind
  ungeprüft; direkter SoC-Zugang zur Displayeinheit ist nicht implementiert.
- Bildschirmspiegelung und Video hängen von den Windows-Funktionen `PrintWindow`/DXGI und Media
  Foundation ab; minimierte Fenster liefern keinen neuen Inhalt.

Die vollständige Liste steht in `docs/KNOWN_ISSUES.md`.

## Lizenz und Quellen

G19Control steht unter **GPL-3.0-or-later**; der unveränderte GPLv3-Volltext liegt in `LICENSE`.
Die Bedingungen für die Weitergabe von Binaries, insbesondere das schriftliche Quellenangebot nach
GPLv3 Abschnitt 6, stehen in `SOURCE_OFFER.md`. Der vollständige Quellcode ist öffentlich unter
<https://github.com/Deluxxfreak/G19Control> verfügbar.

Gebündelte Fremdsoftware behält ihre eigenen Lizenzen: Zadig GPLv3, libwdi LGPLv3 und `libmgba`
MPL-2.0. Die Lizenztexte liegen in den Release-Paketen.
