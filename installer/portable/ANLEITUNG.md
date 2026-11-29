# G19Control 1.0 – portable Installation (Fallback)

Diese Anleitung gilt, wenn `g19install.exe` nicht startet, keine Administratorrechte gewährt
oder `%ProgramFiles%` nicht beschrieben werden kann. Die portable Variante braucht **keinen
Installer** und keinen Add/Remove-Eintrag. Administratorrechte sind nur für die einmalige
Treiberbindung über Zadig und für die **optional** LGS-Applet-Bridge nötig. Ohne ausdrückliche
Zustimmung werden keine Registry-Werte geändert.

## 1. Entpacken

1. `G19Control-1.0.1-x64-portable.zip` nach `C:\Tools\G19Control\` entpacken.
2. Nicht nach `C:\Program Files\` entpacken, damit keine Adminrechte nötig sind.
3. Nach dem Entpacken liegen dort:

| Eintrag | Inhalt |
|---|---|
| `g19control.exe` plus DLLs | Core und UI, direkt startbar |
| `g19bridge.exe` | Hilfsprogramm für Status und optionale Bridge-Umschaltung |
| `Bridge\x86\LgLcdApi.dll`, `Bridge\x64\LgLcdApi.dll` | Brücken-DLLs für originale LGS-Applets |
| `PORTABLE` | Marker für die einmalige Bridge-Frage beim ersten Start |
| `Plugins\` | Quellkopie der drei Beispielplugins |
| `Drivers\libusbK\` | INF/CAT/SYS ausschließlich für `VID_046D&PID_C229&MI_00` |
| `Tools\Zadig\` | Zadig 2.9.788, `zadig.ini`, Preset und Lizenztexte |
| `Docs\` | Doku |
| `ANLEITUNG.md` | diese Datei |

## 2. Plugins in den regulären Loader-Ordner kopieren

Der bestehende Loader liest ausschließlich `%APPDATA%\G19Control\plugins`. In PowerShell:

```powershell
$src = 'C:\Tools\G19Control\Plugins'
$dst = Join-Path $env:APPDATA 'G19Control\plugins'
New-Item -ItemType Directory -Force -Path $dst | Out-Null

Copy-Item -LiteralPath (Join-Path $src 'pr0gramm.py') `
    -Destination (Join-Path $dst 'pr0gramm.py') -Force

foreach ($name in @('pr0gramm.py.json')) {
    $target = Join-Path $dst $name
    if (-not (Test-Path -LiteralPath $target)) {
        Copy-Item -LiteralPath (Join-Path $src $name) -Destination $target
    }
}

foreach ($folder in @('G19Emu', 'Sample')) {
    $targetDir = Join-Path $dst $folder
    New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $src $folder) -File | ForEach-Object {
        $target = Join-Path $targetDir $_.Name
        if ($_.Extension -eq '.json' -and (Test-Path -LiteralPath $target)) { return }
        Copy-Item -LiteralPath $_.FullName -Destination $target -Force
    }
}
```

Vorhandene `*.json`-Dateien bleiben erhalten; Binärdateien werden aktualisiert. Es gibt keine
Installer-Sonderlogik: die Plugins liegen danach im selben Ordner wie bei einer normalen
Installation und werden vom regulären Loader erkannt.

`pr0gramm.py` benötigt CPython 3.14, `g19_lcd`, Pillow/`PIL` und optional Playwright/Chromium
und greift auf `https://pr0gramm.com` zu. Der Core selbst hat keinen Netzwerkzugriff.

## 3. Starten und prüfen

```powershell
& 'C:\Tools\G19Control\g19control.exe' --plugins
& 'C:\Tools\G19Control\g19control.exe'
```

Ohne LCD kann ein Layout headless gerendert werden:

```powershell
& 'C:\Tools\G19Control\g19control.exe' --render (Join-Path $env:APPDATA 'G19Control\lcd\Standard.json')
```

Beim **ersten Start** erscheint – nur in der portable Variante – die einmalige Frage
`LGS-Applet-Kompatibilität`. Das Fenster blockiert die App nicht: `Ja, Bridge aktivieren` holt
die UAC-Abfrage über `g19bridge.exe` ein, `Nein, ohne Bridge` startet ohne Registry-Änderung.
Ist eine Bridge bereits aktiv, wird nicht gefragt. Die Antwort wird dauerhaft in
`%APPDATA%\G19Control\BridgeDecision.json` gespeichert und kann später in `Einstellungen` →
`LGS-Applet-Bridge` geändert werden. Vor der ersten Aktivierung sichert der Helper beide
CLSID-Werte; `Bridge deaktivieren` stellt sie wieder her.

## 4. Treiber – nur `MI_00`

Prüfen, ob der LCD-Knoten schon libusbK nutzt:

```powershell
Get-PnpDevice | Where-Object { $_.InstanceId -match 'VID_046D&PID_C229' } |
    Select-Object Status, Class, FriendlyName, InstanceId | Format-Table -AutoSize
```

Ist `MI_00` bereits an `libusbK` gebunden, nichts tun. Andernfalls Zadig erhöht starten. Damit
`zadig.ini` gefunden wird, muss das Arbeitsverzeichnis `Tools\Zadig` sein:

```powershell
Start-Process -FilePath 'C:\Tools\G19Control\Tools\Zadig\zadig.exe' `
    -WorkingDirectory 'C:\Tools\G19Control\Tools\Zadig' -Verb RunAs
```

In Zadig:

1. `Options → List All Devices` ist durch `zadig.ini` bereits aktiviert.
2. Gerät mit **VID 046D / PID C229 / MI 00** auswählen. Optional:
   `Device → Load Preset Device … → g19-mi00.cfg`.
3. Treiber **libusbK** prüfen und **Install Driver** klicken. Zadig schließt nach Erfolg.
4. `MI_01` nicht anfassen; es bleibt bei HidUsb. Keine fremden Geräte verändern.

Zadig ist GUI-only und GPLv3; es gibt keine stille CLI-Installation und keinen stillen
Zertifikatsimport. Die integrierte libwdi-Bibliothek steht unter LGPLv3; beide Lizenztexte
liegen unter `Tools\Zadig\`.

## 5. LGS

LGS/LCore sollte für eigene LCD-Inhalte beendet sein. Im portablen Modus findet **keine**
LGS-Applet-Migration statt: es gibt keine Sicherung unter `%ProgramData%\G19Control\LgsBackup`,
kein `Applets\applets.json` und keinen Migrationsbericht. Wenn das gewünscht ist, später das
Installer-ZIP verwenden. LGS selbst wird weder deinstalliert noch verändert.

## 6. Aufräumen

1. App beenden.
2. Ordner `C:\Tools\G19Control\` löschen.
3. Optional `%APPDATA%\G19Control` löschen (Profile, Makros, Plugins, Plugin-Daten).
4. Der libusbK-Treiber bleibt installiert. Ein vorheriger Zustand wurde im portablen Modus
   nicht gesichert; `g19install.exe driver --restore` aus dem Installer-ZIP hilft nur, wenn
   vorher mit dem Installer installiert wurde.

## 7. Bekannte Grenzen der portablen Variante

- Kein Add/Remove-Eintrag, keine Startmenü-Verknüpfung, keine automatische Verzeichnisstruktur.
- Keine LGS-Migration, kein Treiber-Snapshot und keine automatische Treiberprüfung.
- Keine Hardwareabnahme; M4 bleibt offen, das Paket ist kein öffentliches Release.
