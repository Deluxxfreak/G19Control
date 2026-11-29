# LGS-Erkennung und Applet-Migration 1.0

Stand: 2026-11-27

## 1. Grundsatz

Die Migration ist **additiv**: LGS bleibt installiert, LGS-Dateien werden weder verschoben,
überschrieben noch gelöscht, und die ursprünglichen LGS-Registrierungen bleiben unverändert.
G19Control beendet `LCore.exe`/`LGS.exe` und die `LCD*`-Applets weiterhin zur Laufzeit wie
bisher (`docs/INSTALLATION.md` Abschnitt 4). Eine Rückkehr zu LGS bleibt möglich. Die
**optionale** Shim-Brücke wird nicht automatisch aktiviert: Der Installer fragt bei der
Erstinstallation, das portable ZIP einmal innerhalb von G19Control beim ersten Start. Ablehnung oder
Nichtauswahl lässt die LGS-Registrierung unverändert. Bei Aktivierung sichert `g19bridge.exe`
beide `ServerBinary`-Werte und stellt sie bei Deaktivierung oder Deinstallation wieder her.
Wo sie aktiv ist, sind x86- und x64-Brücke gleichberechtigt unter demselben CLSID-Relativpfad im
jeweiligen Registry-View registriert und übertragen dieselbe `priority` (`docs/TESTING.md` 50).

## 2. Erkennung

`g19install.exe inventory` bzw. `install` prüft:

- Deinstallationseinträge in `HKLM\...\Uninstall` (64 Bit und WOW6432Node) sowie `HKCU`,
  mit `DisplayName` „Logitech Gaming Software“ bzw. `LGS …`.
- `HKLM/HKCU\SOFTWARE\Logitech\Logitech Gaming Software` (`InstallDir`, `Version`).
- Kandidatenverzeichnisse: `%ProgramFiles%\Logitech Gaming Software`,
  `%ProgramFiles(x86)%\Logitech Gaming Software`, `InstallLocation`, Verzeichnis aus
  `UninstallString`, plus `--lgs-root`.
- Komponenten: `LGS.exe`, `LCore.exe`, `RestartLCore.exe`, `Applets`, `uninstallhlpr.exe`.
- `%LOCALAPPDATA%\Logitech\Logitech Gaming Software\settings.json` (überschreibbar mit
  `--lgs-settings`).

Es wird keinem einzelnen fest codierten Pfad blind vertraut. Der lesende Lauf auf dem
Entwicklungsrechner (2026-11-26) erkannte `Logitech Gaming Software 9.04.49` unter
`C:\Program Files\Logitech Gaming Software`, die Komponenten `LCore.exe`, `RestartLCore.exe`,
`Applets` und `uninstallhlpr.exe` sowie **16 Inventareinträge**: zehn autostartfähige Identitäten
auf neun eindeutigen `LCD*.exe`-Dateien (`LCDClock.exe` tritt mit zwei Namen auf) und sechs nicht
autostartfähige Einträge (`LCore`, `g19hid`, `g19control`), die nicht übernommen werden.

## 3. Inventarisierung

Aus `settings.json` wird pro `appFriendlyName` erfasst:

- Identität (Schlüssel), Anzeigename, EXE-Pfad, `autostartable`, aktivierter Zustand aus
  `lcd.devices."Logitech.Gaming.Keyboard.G19".applets`, `appPath`-Metadaten,
  deklarierte Abhängigkeiten und alle zugehörigen JSON-Eigenschaften als Registrierungsschlüssel.
- Dateiversion und SHA256 der Applet-Datei.
- Zusätzlich aus dem PE-Importtabelleneintrag erkennbare DLL-Abhängigkeiten.
- Nicht in `settings.json` gelistete `*.exe`-Dateien im Applet-Verzeichnis erscheinen als
  eigene Einträge mit Quelle `Applet-Verzeichnis`.

Mehrere Identitäten desselben Programms bleiben getrennt: `LCDClock.exe` kann sowohl
„Logitech Leistungsanzeige“ als auch „Logitech LCD-Uhr“ registrieren. Eine Zusammenführung
findet nicht statt.

Nicht erkannte oder nicht unterstützte Applets erscheinen mit einem Grund im Bericht.

## 4. Sicherung

Vor jeder Registrierung wird ein Zeitstempelordner angelegt:

```
%ProgramData%\G19Control\LgsBackup\<yyyyMMdd-HHmmss>\
  lgs-installation.json          # Version, Pfad, Nachweise, Komponenten, Zeitpunkt
  Metadata\settings.json         # unveränderte Kopie der LGS-Konfiguration
  Applets\<Id>\
    <Applet>.exe                 # Originaldatei, nicht verschoben
    <Abhängigkeiten>.dll         # nur lokal vorhandene, deklarierte/importierte DLLs
    <Stem>.config/.ini/.json     # zugehörige Konfiguration
    manifest.json                # Identität, Version, Hashes, Registry-Keys, LGS-Zuordnung
  migration-report.json/.txt
```

Jede kopierte Datei wird per SHA256 verifiziert. Fehlt eine deklarierte Abhängigkeit oder
schlägt das Kopieren fehl, gilt die Sicherung für dieses Applet als **nicht erfolgreich**; eine
Registrierung findet dann nicht statt. Ein fehlgeschlagener Sicherungsvorgang wird nie als
erfolgreiche Migration ausgegeben.

## 5. Registrierung

Erst nach erfolgreicher Sicherung wird
`%ProgramData%\G19Control\Applets\applets.json` beschrieben. Die Datei hat dieselbe Form, die
der bestehende Applet-Loader in `MainWindow.xaml.cs` bereits versteht:

```json
{
  "version": 1,
  "source": "LGS-Migration",
  "backup": "<Zeitstempelordner>",
  "applets": [
    { "id": "...", "name": "...", "lgsId": "...", "friendlyName": "...", "appPath": "..." }
  ]
}
```

`appPath` zeigt auf die **gesicherte** EXE, nicht auf das LGS-Original. Bestehende
Registrierungen bleiben erhalten; neue Identitäten werden hinzugefügt, nicht zusammengeführt.
Es wird **keine zweite Ladelogik** eingeführt – `DiscoverAppletExecutables()` liest LGS-Katalog
und G19Control-Register gemeinsam.

Sicherung, Registrierung und tatsächliche Ausführbarkeit sind getrennte Schritte. Der Installer
führt einen statischen PE-/Abhängigkeitscheck durch. Die echte Anmeldung am LGS-Shim und damit
die Ausführbarkeit kann erst mit laufender App und angeschlossener Hardware festgestellt werden;
der Bericht behauptet das nicht.

## 6. Migrationsbericht

`%ProgramData%\G19Control\MigrationReport.json` und `.txt` enthalten mindestens:

- LGS installiert: ja/nein
- erkannte Version und Installationspfad
- Anzahl gefundener, erfolgreich gesicherter, registrierter und nicht übernommener Applets
- pro Applet: Identität, Pfad, gesichert/registriert/statisch geprüft, Probleme
- Fehler und Ort der Sicherung

Anzeige mit `g19install.exe report`.

## 7. Szenarien und Ergebnisse

`g19install.exe scenarios` erzeugt temporäre Fixture-Bäume ohne Registry-Schreibzugriff, ohne
LGS-Änderung und ohne Hardware. Ergebnis vom 2026-11-27: **Alle 11 Szenarien bestanden**, Exit 0.
Szenario 7 sichert zusätzlich den JSON-Vertrag zum bestehenden Loader (camelCase-Schlüssel
`applets`, `appPath`, `friendlyName`); die Szenarien 8–11 prüfen Bridge-Backup/Aktivierung,
Restore, Fremdwerte und Rollback bei simulierten Schreibfehlern.

| Nr. | Szenario | Erwartung | Ergebnis |
|---|---|---|---|
| 1 | LGS nicht installiert | 0 Applets, Bericht vorhanden | bestanden |
| 2 | LGS installiert, keine Applets | LGS/Komponenten erkannt, 0 Registrierungen | bestanden |
| 3 | Mehrere Applets | 3 gefunden/gesichert/registriert, Originale erhalten | bestanden |
| 4 | Mehrere Identitäten eines Programms | 2 getrennte Identitäten registriert | bestanden |
| 5 | Nicht unterstützte Abhängigkeit | 2 gesichert, 1 registriert, Grund im Bericht | bestanden |
| 6 | Fehlgeschlagene Sicherung (exklusive Dateisperre) | 1 gesichert/registriert, Fehler dokumentiert | bestanden |
| 7 | Vorhandene G19Control-Registrierung | alter Eintrag erhalten, neuer ergänzt; camelCase-Lader-Vertrag geprüft | bestanden |
| 8 | Bridge-Backup und Aktivierung | Originalwerte gesichert, beide Registry-Views aktiv, Ergebnisdatei geschrieben | bestanden |
| 9 | Bridge-Restore | gesicherte Werte wiederhergestellt, kein aktiver Zustand | bestanden |
| 10 | Fremder `ServerBinary`-Wert | fremder Wert abgelehnt, beide Werte unverändert | bestanden |
| 11 | Simulierte Schreibfehler | x86 und x64 auf Ausgangszustand zurückgesetzt, kein aktiver Zustand | bestanden |

Nicht in den Szenarien enthalten: echte LGS-Registry-Zustände fremder Installationen,
Hardwarefreigabe und dynamische Shim-Anmeldung. Die reale LGS-Installation auf dem
Entwicklungsrechner wurde nur **lesend** inventarisiert.
