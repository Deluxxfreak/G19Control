# Installation

Stand: 2026-11-27. Ab 1.0 gibt es einen Installer (`g19install.exe`); die Installation per
Kopieren des Release-Ordners bleibt für Entwickler möglich. Der Installer richtet Core/UI, die
drei Beispielplugins, Verzeichnisse und die libusbK-Bindung für `MI_00` ein und migriert
vorhandene LGS-Applets additiv. Das Release enthält dafür eine geprüfte Zadig-Kopie, damit die
Treiberbindung auch auf frischen Rechnern vorbereitet werden kann. Details:
`docs/INSTALLER.md`, `docs/LGS_MIGRATION.md`. `MI_00` nutzt derzeit libusbK, `MI_01` läuft über
HidUsb; der WinUSB-Binding ist nicht aktiv.

**Zwei Release-ZIPs:** `G19Control-1.0.0-x64.zip` enthält den Installer.
`G19Control-1.0.0-x64-portable.zip` enthält Core/UI, Beispielplugins, libusbK, Zadig, Doku und
eine `ANLEITUNG.md` für den Fall, dass der Installer nicht funktioniert. Die portable Variante
kommt ohne Administratorrechte aus (außer für die einmalige Zadig-Treiberbindung), erzeugt
keinen Add/Remove-Eintrag und führt keine LGS-Migration durch.

## 1. Voraussetzungen

| Komponente | Anforderung |
|---|---|
| Betriebssystem | Windows 10 oder 11, x64 |
| Laufzeit | .NET 10 Desktop Runtime (oder SDK, siehe `docs/BUILD.md`) |
| Tastatur | Logitech G19 erkannt als VID `046D`, PID `C229` oder `C228`; das mitgelieferte Treiberpaket und die Release-Prüfung beziehen sich ausschließlich auf `C229 MI_00` |
| Treiber | libusbK für `MI_00` ist Standard; `LGPBTDD` nur Fallback; `MI_01` muss bei `HidUsb` bleiben (nicht WinUSB). Zadig 2.9.788 ist im ZIP enthalten (GUI-Klick nötig) |
| Rechte | normale Benutzerrechte; **kein Admin** für den Betrieb (nur für die einmalige Treiberbindung) |
| LGS | darf installiert sein, muss für eigene LCD-Inhalte aber beendet werden |

Der Installer liefert ein libusbK-Paket ausschließlich für `VID_046D&PID_C229&MI_00` mit und
ersetzt nur die bekannten Fallback-Bindings (`LGPBTDD`, `WinUSB`). `MI_01` bleibt bei HidUsb.
Auf dieser Maschine ist `MI_00` über Zadig an **libusbK 3.1.0.0** gebunden (`oem72.inf`),
`MI_01` läuft über den Microsoft-HID-Treiber (`HidUsb`, `input.inf`); der 2026-11-18 installierte
WinUSB-Binding ist derzeit nicht aktiv. Die laufende App installiert keine Treiber und ändert
keine Bindings. Sie wählt den LCD-Pfad automatisch: ein vorhandenes libusbK-`MI_00` ist der
Standard; `LGPBTDD` wird nur verwendet, wenn kein libusbK-Display verfügbar ist.
`--lcd-libusbk` erzwingt den Standardpfad zusätzlich (`docs/TESTING.md` 0a).

**Zadig im Release:** Der stille `pnputil`-Pfad bleibt der erste Versuch. Wenn er den Erfolg
nicht beweist, kopiert der Installer das mitgelieferte Zadig nach
`%ProgramFiles%\G19Control\Tools\Zadig`, schreibt `zadig.ini` und `g19-mi00.cfg` in dieses
Verzeichnis und startet es erhöht. Zadig ist GUI-only: Gerät `VID 046D / PID C229 / MI 00`
auswählen, Treiber `libusbK` prüfen und `Install Driver` klicken (ein Preset kann über
`Device → Load Preset Device …` geladen werden, wird aber nicht automatisch aktiviert).
Nach dem Schließen verifiziert der Installer `MI_00 = libusbK` und `MI_01` unverändert.
`g19install driver --status` zeigt den Ergebniszustand; `--zadig` erzwingt den GUI-Pfad,
`--no-zadig` schaltet ihn ab. Kein stiller Zertifikatsimport, keine Zadig-CLI.

## 2. Treiber prüfen

1. G19 anstecken. Windows zeigt die Tastatur als Eingabegerät.
2. Geräte-Manager öffnen → „Eingabegeräte“ / „Human Interface Devices“. Es müssen Collections mit
   `VID_046D&PID_C229` vorhanden sein, darunter der LCD-Knoten (Klasse „Logitech LCDs“).
3. Alternativ in PowerShell:

   ```powershell
   Get-PnpDevice | Where-Object { $_.InstanceId -match 'VID_046D&PID_C22[89]' } |
     Select-Object Status, Class, FriendlyName, InstanceId | Format-Table -AutoSize
   ```

4. Wenn die App den LCD-Kanal als verbunden meldet, ist der LCD-Kanal erreichbar.
5. Für die G/M-Tasten prüfen, auf welchem Dienst `USB\VID_046D&PID_C229&MI_01` läuft:

   ```powershell
   Get-PnpDevice -InstanceId 'USB\VID_046D&PID_C229&MI_01*' |
     Select-Object Status, Class, FriendlyName, InstanceId | Format-Table -AutoSize
   ```

   Auf dieser Maschine ist `MI_01` an `HidUsb` gebunden (`input.inf`); die HID-Collection
   `MI_01/COL02` ist öffenbar und liefert Tasten sowie Beleuchtung. Der 2026-11-18 installierte
   WinUSB-Binding ist derzeit nicht aktiv; mit aktivem Binding würde die App den Interrupt-Pfad
   `0x83` nutzen. `MI_00` ist hier an libusbK gebunden, die App wählt den LCD-Pfad automatisch.

Fehlt der LCD-Knoten, zuerst den offiziellen Treiber installieren und neu starten. Das Projekt
enthält bewusst keine Treiberdateien. Ein Bindingwechsel lässt sich nicht durch einen
App-Neustart ersetzen; er ist eine einmalige Installation mit Adminrechten und wurde für diese
Maschine nicht von der App vorgenommen.

## 3. Bauen und ablegen

```powershell
cd G19Control
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release
```

Ausgabe der App:

```text
src\G19Control.App\bin\Release\net10.0-windows\g19control.exe
```

Zum „Installieren“ genügt es, den Inhalt dieses Ordners an einen festen Ort zu kopieren, z. B.
`C:\Tools\G19Control\`. Die App schreibt keine Dateien neben das Programm; alle Benutzerdaten
liegen unter `%APPDATA%\G19Control`.

### Sprache vorbereiten (für einen künftigen Installer)

Deutsch und Englisch sind fest eingebaut; es gibt kein Sprachpaket und keine Registry-Einstellung.
Ohne gespeicherte Wahl folgt die App der Windows-UI-Sprache (`en` → Englisch, sonst Deutsch).
Ein Installer kann die Sprache auf zwei Arten vorgeben:

1. `%APPDATA%\G19Control\profiles.json` vor dem ersten Start anlegen und dort
   `"Language": "de"` oder `"Language": "en"` setzen. Unbekannte Werte fallen auf `de` zurück.
2. Die App mit `g19control.exe --language en` (oder `--language=en`) starten. Der Override wird
   einmalig in `profiles.json` gespeichert und gilt danach auch ohne Schalter.

Die Wahl ist auch später in der App änderbar: **`Sprache` / `Language`** im Bereich
`Einstellungen` → `Allgemeine Anwendungseinstellungen`. Der Wechsel wirkt sofort auf alle offenen
Fenster, Tray-Menü und LCD-Texte und wird gespeichert. Details: `docs/USAGE.md`.

## 4. LGS beenden

Für eigene LCD-Inhalte dürfen die `LCD*`-Applets das Display nicht besitzen. G19Control schreibt
das LCD standardmäßig direkt über libusbK und liest alle acht Tasten ohne SDK aus
`MI_00`/`0x81` (`docs/TESTING.md` 4.11). Nur wenn kein libusbK-Display verfügbar ist, bleiben der
`LGPBTDD`-Writer bzw. der `LCore.exe`-SDK-Modus (`LogiLcdColorSetBackground`/`LogiLcdUpdate`,
sieben Tasten) als Fallback aktiv.

- **Automatisch:** G19Control beendet `LCore.exe`, `RestartLCore.exe`, `LGS.exe` und die
  `LCD*`-Applets bei jedem Start und während des laufenden Betriebs zwingend. Es gibt keinen
  Haken und keinen Wert in `profiles.json` mehr. Applets des eigenen LGS-Shims bleiben aktiv.
  Früher wurden im SDK-Modus nur die Applets beendet; das ist überholt.
- Läuft LGS als Administrator, kann die App es nicht beenden. Dann LGS über das
  Infobereichssymbol beenden, **nicht** deinstallieren.
- Prüfen:

  ```powershell
  Get-Process LCore, LCDClock, LCDMedia, LCDMovieViewer -ErrorAction SilentlyContinue
  ```

- G HUB bleibt unberührt: Es nutzt `lghub_*.exe` und einen anderen Treiber. Der parallele Betrieb
  mit einer G915 wurde am 2026-11-16 bestätigt.
- Der LGS-Autostart wird nicht verändert. LGS startet bei jeder Anmeldung neu und wird von
  G19Control wieder beendet; ein Schalter zum Deaktivieren gibt es nicht.
- Beim Beenden von g19control schließt `AppletProcessJob` alle registrierten Applets außer AIDA64
  zuerst per `WM_CLOSE`, nötigenfalls zwangsweise und bei Crash/`taskkill /F` kernelseitig über
  `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. AIDA64 läuft eigenständig weiter
  (`docs/USAGE.md`, `docs/KNOWN_ISSUES.md` 2.25).

## 5. Erster Start

1. `g19control.exe` starten.
2. Im Hauptfenster prüfen: Statuszeile meldet z. B.
   `LCD ok · Beleuchtung ok · G-Tasten ok` (2026-11-19). Je nach Bindung der `C229 MI_01/COL02`
   kann dort auch `Beleuchtung fehlt` stehen; die G/M-Tasten laufen dann weiter über `0x83`.
3. Beim ersten Start entstehen:
   - `%APPDATA%\G19Control\profiles.json` mit drei Profilen (Standard, Arbeit, Gaming),
   - `%APPDATA%\G19Control\macros.json` (leer),
   - `%APPDATA%\G19Control\lcd\Standard.json` (Beispiel-Layout).
4. Optional im Fenster „Mit Windows starten“ aktivieren. Das ist ein `HKCU`-Run-Eintrag, kein
   Dienst.

Wenn LGS noch läuft, zeigt die LCD-Zeile „LCD nicht verfügbar (läuft LGS noch?)“. Die App bleibt
bedienbar; der Watchdog versucht es alle drei Sekunden erneut.

## 5.1 Standardpfad mit libusbK (`C229 MI_00`)

Relevant, wenn `MI_00` an libusbK gebunden ist: Die App nutzt diesen Pfad automatisch und lädt
`libusbK.dll` beim normalen Start. `LGPBTDD` bleibt nur Fallback. Der Schalter erzwingt den
Standardpfad zusätzlich und schließt den SDK-/LGPBTDD-Fallback aus:

```powershell
.\src\G19Control.App\bin\Release\net10.0-windows\g19control.exe
.\src\G19Control.App\bin\Release\net10.0-windows\g19control.exe --lcd-libusbk   # nur erzwingen
```

Der Pfad öffnet `MI_00` über `UsbK_Init` plus `UsbK_ClaimInterface(0)`. Die Pixelphase entspricht
dem bekannten Bulk-Endpunkt `0x02` (`UsbK_WritePipe` mit 154.112 Byte) und wurde am 2026-11-19
mit 16 gesendeten Frames bestätigt. Die Helligkeit verwendet den rekonstruierten Vendor-Request
`0x41/0x0A`; die Helligkeit wird über den Regler in der App gesetzt und wurde am 2026-11-19 am
Gerät bestätigt. Ohne libusbK- und ohne LGPBTDD-Knoten bleibt die Meldung „LCD nicht verfügbar“.

## 6. Beispiel-Plugin (optional)

```powershell
$plugin = "$env:APPDATA\G19Control\plugins\Sample"
New-Item -ItemType Directory -Path $plugin -Force | Out-Null
Copy-Item .\samples\G19Control.SamplePlugin\bin\Release\net10.0-windows\G19Control.SamplePlugin.dll `
          $plugin -Force
@'
{ "assembly": "G19Control.SamplePlugin.dll", "title": "Beispiel" }
'@ | Set-Content -LiteralPath "$plugin\plugin.json" -Encoding utf8
```

Danach die App neu starten oder `Externe neu laden` verwenden; die Karte „Beispiel“ erscheint.
`plugin.json` benennt die Einstiegs-DLL im selben Ordner. `G19Control.*`-Assemblies werden mit dem
Host geteilt; native Abhängigkeiten gehören in denselben Ordner und werden nie als Plugins geladen.

Python-Seiten brauchen weder DLL noch SDK-Referenz. Das ausgelieferte Beispiel liegt in den
Release-Paketen unter `Plugins/`:

```powershell
Copy-Item .\installer\payload\Plugins\pr0gramm.py, .\installer\payload\Plugins\pr0gramm.py.json `
          "$env:APPDATA\G19Control\plugins" -Force
```

Die Seite erscheint nach dem Neustart. Ein Python-Interpreter muss über das Manifest,
`G19_PYTHON` oder `PATH` erreichbar sein; das Hilfsmodul `g19_lcd.py` erzeugt die App selbst.

**Hinweis:** Nur eigene oder geprüfte Plugins einsetzen. C#-Plugins laufen mit vollen Host-Rechten
im App-Prozess; der eigene `AssemblyLoadContext` trennt Ladekontexte, ist aber keine Sandbox.
Im veröffentlichten Build laufen Python-Seiten als **gewöhnlicher Kindprozess mit normalen
Benutzerrechten**. Das ist Prozessisolation, aber **keine OS-Sandbox**: Der Kindprozess kann auf
Benutzerressourcen zugreifen. Die API (`1.4.0.0`) ist unverändert und bietet keine Sandbox.
Python-Seiten können hostverwaltete eigene Daten unter `%APPDATA%\G19Control\plugin-data`
ablegen; `plugin-data` ist nur der Zustandsordner, nicht der Installationsordner. Die
AppContainer-Sandbox ist implementiert, aber auf Windows `10.0.26300` (`26H2`) mit `Win32=575`
blockiert und im Release-Build nicht aktiv; es gibt keinen automatischen Full-Trust-Fallback
in den Host-Prozess. Bekannte Einschränkungen stehen in `docs/KNOWN_ISSUES.md`, die vollständige
API und der Ladevertrag in `docs/plugins.md`.

Hintergrund-Layer werden hostseitig in `globallayers.json` konfiguriert (`IsBackground`,
`Detection` mit `Off`/`ColorKey`/`ManualMask`/`Automatic`); sie benötigen keine neue
Plugin-API und keine Sandbox. Das optionale `ILcdGlobalLayer` bleibt unverändert.

## 7. Aktualisieren und Deinstallation

**Aktualisieren:** App schließen, neuen Build über den alten Programmordner kopieren, starten.
Benutzerdaten bleiben unverändert. Fehlende oder unvollständige Felder werden beim Laden durch
`ProfileSettings.Normalize()` und `MacroLibrary.Normalize()` mit Standardwerten ergänzt.

**Deinstallieren:**

1. App beenden (Fenster schließen oder Tray → Beenden).
2. Autostart entfernen: im Fenster „Mit Windows starten“ deaktivieren **oder**
   `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, Wert `G19Control`, löschen.
3. Programmordner löschen.
4. Optional Benutzerdaten löschen: `%APPDATA%\G19Control` (Profile, Makros, Layouts, Plugins,
   Plugin-Daten unter `plugin-data`, Aufnahme-Protokoll).
5. Optional Beispiel-Plugin aus `%APPDATA%\G19Control\plugins\Sample` entfernen.

`g19install.exe uninstall` entfernt zusätzlich den Add/Remove-Eintrag, die Verknüpfung und das
installer-eigene `Tools\Zadig`-Verzeichnis; Benutzerdaten, LGS-Sicherungen und libusbK bleiben.
Es bleiben keine Dienste, geplanten Aufgaben oder App-Dateien zurück. Der Logitech-Treiber wird
nicht angetastet. `MI_01` läuft derzeit über HidUsb und liefert G/M-Tasten sowie Beleuchtung; ein
WinUSB-Binding ist dafür nicht nötig und derzeit nicht aktiv. Wird er gesetzt, kann er die
HID-Vendor-Collection verdecken.

## 8. Problembehebung

| Symptom | Ursache / Lösung |
|---|---|
| „LCD nicht verfügbar · LGS läuft noch“ | `LCore.exe`/LCD-Applets beenden (die App versucht es automatisch); Watchdog abwarten oder „Neu verbinden“ |
| „G-Tasten gesperrt“ | HID-Collection `MI_01/COL02` nicht verfügbar oder `0x83` belegt; LGS beenden, Treiberstatus prüfen und App neu starten. Derzeit HidUsb, keine WinUSB-Abhängigkeit |
| Keine Beleuchtung | Die HID-Vendor-Collection `MI_01/COL02` ist bei aktivem WinUSB-Binding verdeckt (Status `Beleuchtung fehlt`, `docs/TESTING.md` 4.7.2); am 2026-11-19 war sie wieder öffenbar (`Beleuchtung ok`) |
| LCD bleibt schwarz, App läuft | Helligkeit in der App prüfen, LGS beenden |
| LCD-Knoten fehlt | Treiber fehlt/falsch gebunden; Geräte-Manager prüfen |
| Makro-Aufnahme bleibt leer | anderes Programm blockiert den Low-Level-Hook; Statuszeile der App prüfen |
| Hotkey wird nicht registriert | Kombination von anderem Programm belegt; Statuszeile nennt den Grund |
| Nach Standby kein Bild | Reconnect dauert 2,5 s plus 3-s-Watchdog; andernfalls „Neu verbinden“ |
| Rechner startet nach Standby/Sperren neu | Duplication vorher stoppen oder `GDI` wählen; P19/P34 sind am 2026-11-19 je 3× bestanden. Bei einem erneuten Neustart Windows-Dump in `C:\Windows\Minidump` sichern |
| SmartScreen-Warnung | Die EXE ist nicht signiert; bei selbst gebauten Binaries erwartbar |

## 9. Sicherheit und Rechte

- Die App öffnet nur Geräte-Handles und schreibt Benutzerdateien. Sie installiert nichts.
- Es gibt keinen Dienst, keinen Kernel-Treiber und keine geplante Aufgabe.
- Der Tastatur-Hook der App ist dauerhaft installiert (Profilnummern und F-Tasten-Guard); der
  Makro-Recorder setzt seine eigenen Tastatur-/Maus-Hooks nur während einer Aufnahme.
- Onboard-Speicher wird nur gelesen. Die ausgelieferte 1.0 enthält keinen Schreibpfad für den
  Onboard-Container: Erase, Commit und das Schreiben des eigenen Formats sind nicht Teil der
  ausgelieferten Anwendung. Der WPF-Dialog „Container“ ist rein lesend.
- Für die Ausführung sind keine Administratorrechte nötig.

Weiter: `docs/BUILD.md`, `docs/USAGE.md`, `docs/KNOWN_ISSUES.md`.
