# Installer 1.0

Stand: 2026-11-29 · Veröffentlichter Stand: Tag `v1.0.1` auf `main` (einzelner Root-Commit)

## 1. Technologie und Begründung

G19Control 1.0 verwendet einen **eigenständigen, elevate-fähigen Windows-Installer**
(`g19install.exe`), der mit dem vorhandenen .NET-10-SDK gebaut wird.

Gründe:

- WiX, Inno Setup und NSIS sind auf der Zielumgebung nicht installiert; das Nachinstallieren
  würde externe Toolchains und neue Abhängigkeiten bedeuten.
- Der Installer muss LGS inventarisieren, Applets sichern, ein Additiv-Register schreiben und
  eine Treiberbindung prüfen. Das lässt sich mit der vorhandenen .NET-Bibliothek ohne neue
  NuGet-Pakete umsetzen.
- `install`, `uninstall`, Treiberaktionen und `bridge --enable/--disable` fordern
  Administratorrechte per `Verb=runas` an; `inventory`, `report`, `scenarios`,
  `driver --status` und `bridge --status` laufen ohne Elevated-Rechte.
- Registry-Änderungen für die LGS-Applet-Bridge macht ausschließlich das eigene Hilfsprogramm
  `g19bridge.exe`. Der Installer und G19Control bleiben ohne dauerhafte Administratorrechte.

Es ist bewusst **kein MSI** und **kein signiertes Setup**. Der Installer schreibt einen
Add/Remove-Eintrag in `HKLM\...\Uninstall\G19Control` und eine Startmenü-Verknüpfung.

## 2. Befehle

```powershell
g19install.exe install   [--payload DIR] [--report PATH] [--no-migrate] [--no-driver]
                         [--bridge enable|disable] [--no-bridge]
                         [--zadig] [--no-zadig] [--zadig-path FILE]
                         [--zadig-timeout SECONDS] [--dry-run] [path overrides]
g19install.exe uninstall [--dry-run] [path overrides]
g19install.exe inventory [--lgs-root DIR] [--lgs-settings FILE] [--program-data DIR]
g19install.exe driver --status | --install [--inf FILE] [--zadig | --no-zadig]
                         [--zadig-path FILE] [--zadig-timeout SECONDS] | --restore | --capture
g19install.exe bridge --status | --enable | --disable [--bridge-dir DIR]
g19install.exe report [--path FILE]
g19install.exe scenarios
g19install.exe version
```

Pfad-Overrides für Tests: `--program-files`, `--program-data`, `--appdata`,
`--localappdata`, `--lgs-root`, `--lgs-settings`.

## 3. Pfade

| Pfad | Inhalt |
|---|---|
| `%ProgramFiles%\G19Control` | Core und UI (`g19control.exe`, `g19bridge.exe`, DLLs, keine PDBs) |
| `%ProgramFiles%\G19Control\Bridge\x86` | `LgLcdApi.dll` (x86) für die optionale Applet-Bridge |
| `%ProgramFiles%\G19Control\Bridge\x64` | `LgLcdApi.dll` (x64) für die optionale Applet-Bridge |
| `%ProgramFiles%\G19Control\Plugins` | schreibgeschützte Masterkopie der drei Beispielplugins |
| `%ProgramFiles%\G19Control\Applets` | vorgesehener Ort für weitere Applets |
| `%ProgramFiles%\G19Control\Tools\Zadig` | geprüftes Zadig 2.9.788 mit `zadig.ini`, Preset und Lizenztexten |
| `%ProgramData%\G19Control` | `MigrationReport.json/.txt`, `InstallState.json`, `Applets\applets.json` |
| `%ProgramData%\G19Control\LgsBackup\<Zeitstempel>` | vollständige LGS-Applet-Sicherung |
| `%ProgramData%\G19Control\DriverBackup` | `driver-state.json` und kopierte INF/CAT/SYS |
| `%ProgramData%\G19Control\BridgeState.json` | Sicherung der Originalwerte und aktueller Bridge-Zustand (nur erhöht geschrieben) |
| `%ProgramData%\G19Control\BridgeResult.json` | Ergebnis des letzten erhöhten Bridge-Aufrufs |
| `%APPDATA%\G19Control\BridgeDecision.json` | dauerhafte Auswahl aus Installer, Portable oder Erkennung |
| `%APPDATA%\G19Control\plugins` | aktiver Plugin-Ordner des bestehenden Loaders |
| `%LOCALAPPDATA%\G19Control` | `installer.log` und lokale Daten |

Bestehende Pfadkonventionen haben Vorrang: Der C#/Python-Loader liest ausschließlich
`%APPDATA%\G19Control\plugins`. Der Installer legt dort die Plugins ab und zusätzlich eine
Masterkopie unter `%ProgramFiles%\G19Control\Plugins`.

## 4. Rechte

- Installer: Administratorrechte nur für `install`, `uninstall`, `driver --install/--restore`
  und `bridge --enable/--disable`.
- G19Control: normaler Benutzer, keine dauerhafte Rechteerhöhung, kein Dienst. Die Einstellungen
  rufen `g19bridge.exe` auf; nur dieser Prozess zeigt bei Bedarf die UAC-Abfrage.
- Plugins: werden nie automatisch erhöht gestartet.
- Treiberinstallation läuft erhöht über `pnputil.exe`; falls der Erfolg nicht bewiesen wird,
  wird das mitgelieferte Zadig ebenfalls erhöht gestartet. Zadig bleibt eine GUI-Anwendung und
  verlangt einen bewussten Klick auf `Install Driver`.

## 5. Treiber

Ziel: `USB\VID_046D&PID_C229&MI_00`.

1. Vor dem Eingriff werden alle `MI_00`- und `MI_01`-Bindungen in
   `DriverBackup\driver-state.json` erfasst.
2. Der mitgelieferte INF wird geprüft: er muss `VID_046D&PID_C229&MI_00` enthalten und darf
   **kein** `MI_01` enthalten.
3. `pnputil /add-driver … /install` ersetzt nur bekannte Fallback-Bindungen (`LGPBTDD`,
   `WinUSB`). Bereits korrekte oder unbekannte Bindungen bleiben unangetastet.
4. Nach der Installation wird geprüft, dass `MI_00` `libusbK` nutzt und `MI_01` bitgleich
   geblieben ist. Bei Abweichung gilt die Installation als fehlgeschlagen.
5. `driver --restore` nutzt die gesicherte INF, falls vorhanden.
6. Kann der stille Pfad den Erfolg nicht beweisen (z. B. fehlende INF, `pnputil`-Fehler,
   abweichender Resultat-Service), sucht der Installer Zadig in dieser Reihenfolge:
   `--zadig-path`, `payload\Tools\Zadig`, installiertes `Tools\Zadig`, `PATH`,
   `%ProgramFiles%\Zadig`, `%ProgramFiles(x86)%\Zadig`, `%LOCALAPPDATA%\Zadig`. Die aus dem
   Paket stammende Kopie muss SHA256
   `4ECAA95DF3DA3621486A043AEF8B3050B8BAFE7C901402871E816229EF82039B` haben.
7. Die gefundene EXE wird nach `%ProgramFiles%\G19Control\Tools\Zadig` kopiert; `zadig.ini`
   und `g19-mi00.cfg` liegen im selben Ordner und werden als Arbeitsverzeichnis verwendet.
   `zadig.ini` aktiviert `list_all`, `default_driver=2` (libusbK) und `exit_on_success`.
   Der Nutzer wählt das Gerät mit `VID 046D / PID C229 / MI 00`, prüft libusbK und klickt
   `Install Driver`. Optional kann das Preset über `Device → Load Preset Device …` geladen
   werden; Zadig lädt Presets nicht automatisch und hat keine unterstützte CLI-Installation.
   Es wird bewusst **kein** Zertifikat still importiert (`disable_cert_install_warning` bleibt
   ungesetzt). `--zadig` erzwingt diesen Pfad, `--no-zadig` deaktiviert ihn,
   `--zadig-timeout SECONDS` begrenzt das Warten auf die GUI.
8. Nach Zadig wird unabhängig vom GUI-Ergebnis erneut geprüft: `MI_00 = libusbK` und `MI_01`
   bitgleich zum Snapshot. Nur dann gilt die Installation als erfolgreich.

Zadig 2.9.788 ist unverändert gebündelt und von `CN=Akeo Consulting` signiert. Es steht unter
GPLv3, die verwendete libwdi-Bibliothek unter LGPLv3; beide Lizenztexte liegen im Paket und
werden mitinstalliert. Quelle: <https://zadig.akeo.ie/> / <https://github.com/pbatard/libwdi>.
Der eigene Code von G19Control steht unter **GPL-3.0-or-later** (`LICENSE` im Repo-Stamm); bei
Weitergabe der ZIPs ist zusätzlich das Quellenangebot nach GPLv3 Abschnitt 6 sicherzustellen.
`libmgba` im Beispielplugin bleibt MPL-2.0 (`libmgba.LICENSE` im Paket).

Das Treiberpaket ist ein libwdi-generierter, **nicht WHQL-signierter** Satz. Die Endabnahme
auf Hardware und die Freigabe einer signierten Treiberdatei stehen noch aus.

**Warum meldet ADIG/Zadig keinen WHQL-Mismatch?** „Nicht WHQL“ heißt nicht „Katalog passt nicht“.
ADIG erzeugt eine gerätespezifische INF, daraus eine `.cat` mit genau dem Hash dieser Datei und
signiert sie mit einem selbst signierten `libwdi autogenerated`-Zertifikat, das es in `Root` und
`TrustedPublisher` des lokalen Rechners ablegt. Die `libusbK.sys` selbst bleibt das unveränderte,
gültig signierte Original (hier: `CN=Travis Lee Robinson`). Windows prüft damit eine stimmige,
lokal vertrauenswürdige Authenticode-Kette – `setupapi.dev.log` zeigt für `oem72.inf` denn auch
`Signer Score - Authenticode (0F000000)`, nicht `WHQL (0D000005)`. Ein Mismatch/Code 52 entsteht
erst, wenn INF oder SYS nach dem Signieren geändert werden; der Installer ändert weder INF noch
SYS, sondern reicht die geprüften Dateien unverändert an `pnputil` weiter. Er installiert auch
nicht automatisch ein fremdes Stammzertifikat; deshalb kann ein frischer Rechner je nach Policy
eine Publisher-Abfrage zeigen, während ADIG auf seinem eigenen Host keine meldet.

## 6. Plugins

Drei feste Bestandteile: `pr0gramm.py`, `G19EmuPlugin.dll` (mit `libmgba.dll`,
`mgba_shim.dll`) und `G19Control.SamplePlugin.dll`. Es gibt keine Installer-Sonderlogik zum
Laden: alle Dateien landen im regulären Plugin-Ordner und werden von `LcdPluginLoader`
erkannt. `.json`-Konfigurationen werden nicht überschrieben. Details: `docs/plugins.md`.

**Freigaberegeln:** Für 1.0 werden ausschließlich Artefakte aus `bin/Release` übernommen.
Debug-Builds, PDBs und Testwerkzeuge (`g19macro`, `g19hid`, `g19lcd`) sind intern und werden vom
Paketierungsskript mit einem harten Fehler abgelehnt. Ebenfalls abgelehnt werden Cache- und
Bytecode-Dateien, `*.session.json`, private Schlüssel sowie literale Cookie-, Token- oder
Passwortwerte. `pr0gramm.py` liest den Sitzungscookie zur Laufzeit aus dem Benutzerprofil;
ein solcher Wert liegt weder im Repository noch im ZIP. Im Branch, Repo und ZIP wurden keine
Geheimnisse gefunden; Benutzerprofile und untracked Audit-/Auftragsdateien bleiben unangetastet.

## 7. LGS-Migration

Der Installer inventarisiert LGS, sichert alle erkannten Applets nach
`%ProgramData%\G19Control\LgsBackup`, registriert kompatible Identitäten additiv in
`%ProgramData%\G19Control\Applets\applets.json` und schreibt einen Bericht. LGS selbst
wird nicht deinstalliert, verschoben, gelöscht oder registrierungsseitig verändert.
Details und Szenarien: `docs/LGS_MIGRATION.md`.

### Optionale LGS-Applet-Bridge

Die Bridge ist ein **bewusst optionaler Schritt**. Bei der Erstinstallation fragt der Installer
einmal: `Möchtest du die Logitech-Gaming-Software-Applets über die G19Control-Bridge ausführen?`
Ein bereits aktiver Zustand wird erkannt und nicht erneut abgefragt; eine Ablehnung lässt die
Registrierung unverändert. Die Auswahl wird dauerhaft in `BridgeDecision.json` gespeichert und
kann später in den Einstellungen geändert werden. Beim Aufruf mit `--bridge enable|disable`
oder `--no-bridge` wird nicht gefragt.

Vor der ersten Änderung sichert `g19bridge.exe` beide vorhandenen `ServerBinary`-Werte in
`BridgeState.json`. Danach schreibt es nur die zwei CLSID-Werte und liest jeden sofort zurück;
nach der Änderung prüft es die echte Registrierung erneut. Bei einem Fehler werden **beide**
Views vollständig auf den Ausgangszustand zurückgesetzt. Fremde oder später geänderte Werte
werden nie überschrieben; eine halbe x86-/x64-Installation bleibt ausgeschlossen. Die
Deinstallation deaktiviert eine vom Installer aktivierte Bridge vor dem Entfernen der Dateien.

Ziele sind `HKLM\SOFTWARE\WOW6432Node\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary`
(x86) und `HKLM\SOFTWARE\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary`
(x64). Beide DLLs stammen aus derselben Quelle und übertragen `priority` im selben Header-Feld.
Die lesende Hostprüfung ist `g19bridge.exe status` (`docs/TESTING.md` 50). Das portable ZIP stellt
dieselbe Frage einmal **innerhalb von
G19Control**; es blockiert die normale Nutzung nicht und benutzt denselben Helper.

## 8. Deinstallation

`g19install.exe uninstall` deaktiviert eine vom Installer aktivierte Bridge (Originalwerte
aus `BridgeState.json`) und entfernt dann Programmdateien, Master-Plugins, Add/Remove-Eintrag
und Verknüpfung. Erhalten bleiben `%APPDATA%\G19Control` samt `BridgeDecision.json`, LGS und
dessen Applets, alle LGS-Sicherungen, das Applet-Register, libusbK und lokale Logs.
Mitgelieferte Plugins im
Benutzerordner werden nur entfernt, wenn ihre Prüfsumme noch der ausgelieferten entspricht;
geänderte Dateien bleiben mit Warnung erhalten.

## 9. Bekannte Einschränkungen

- Kein MSI, keine Signatur, keine WHQL-Treiberfreigabe → SmartScreen-Warnung erwartbar.
- Zadig ist GUI-only: Der Klick auf `Install Driver` ist auch im Release **nicht** automatisierbar.
  Kein stiller Zertifikatsimport, keine Nutzung der internen `installer_*.exe`.
- Keine Hardware-, LCD- oder echten Eingabetests; M4 bleibt offen.
- Kein automatisches Rollback aller Teile bei einem Treiberfehler; der vorherige
  Treiberzustand ist dokumentiert und mit `driver --restore` wiederherstellbar.
- Die tatsächliche Applet-Ausführbarkeit kann erst der laufende LGS-Shim mit Hardware zeigen.
- Nur `VID_046D&PID_C229` wird betrachtet; andere Logitech-Geräte werden nicht verändert.
- UAC-Ablehnung bei der Bridge lässt die Registry unverändert; die gespeicherte Auswahl bleibt
  „aktiv". Die Bridge kann dann in den Einstellungen erneut aktiviert werden.
- Die Bridge-DLLs werden lokal aus `tests/native/lgs-applet-bridge/lgLcdApi.c` gebaut; eine
  fremde `LgLcdApi.dll` an denselben CLSID-Pfaden wird als fremd erkannt und nie überschrieben.

## 10. Reproduzierbarer Build

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build G19Control.sln -c Release --nologo
.\scripts\package.ps1 -Version 1.0.1
Get-Content .\artifacts\SHA256SUMS.txt
```

`package.ps1` baut erneut, prüft die festen Plugin-, Treiber- und Zadig-Prüfsummen, legt
`Core/` aus dem Release-Ausgabeverzeichnis an und ergänzt in beiden Paketen `g19bridge.exe`
sowie `Bridge\x86\LgLcdApi.dll` und `Bridge\x64\LgLcdApi.dll`. Fehlende Bridge-DLLs baut das
Skript `tests\native\lgs-applet-bridge\build-applet-bridge.ps1`. Testprobes werden ausdrücklich
ausgeschlossen. Es erzeugt zwei sortierte ZIPs mit festem Eintragsdatum:
`G19Control-1.0.1-x64.zip` (Installer + Payload + Doku, ohne `PORTABLE`) und
`G19Control-1.0.1-x64-portable.zip` (Core, Plugins, Treiber, Zadig, Doku, `ANLEITUNG.md`
und `PORTABLE`, ohne `g19install.exe`). Beide Stage-Bäume durchlaufen dieselbe
Release-/Geheimnis-Prüfung. Zwei aufeinanderfolgende Läufe ergaben bytegleiche Pakete; die
aktuellen Hashes stehen in `artifacts/SHA256SUMS.txt`
und im Abschlussbericht (`docs/RELEASE_NOTES_1.0.md` verweist bewusst nur auf die externe Datei,
damit ein Paket nicht seine eigene Prüfsumme enthalten muss).

Die portable Variante ist kein zweiter Installer: Sie wird entpackt, die Plugins werden nach
`%APPDATA%\G19Control\plugins` kopiert und `g19control.exe` direkt gestartet. Die Treiberbindung
erfolgt bei Bedarf über das mitgelieferte Zadig gemäß `ANLEITUNG.md`. Portable bietet daher
weder Add/Remove-Eintrag noch LGS-Migration, Treiber-Snapshot oder automatische Prüfung.
Die Bridge-Abfrage erscheint beim ersten Start einmal in der App selbst; danach bleibt die
Entscheidung in `BridgeDecision.json` gespeichert.
