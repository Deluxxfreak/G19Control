# Zadig für G19Control 1.0

Dieses Verzeichnis enthält eine unveränderte, signierte Zadig-Binärdatei, damit die
Treiberbindung des LCD-Interfaces auch auf frischen Windows-Installationen
durchführbar ist.

- Version: **2.9.788** (`zadig.exe`, 5.334.088 Bytes)
- Signatur: gültig, `CN=Akeo Consulting`, ausgestellt von
  `CN=Sectigo Public Code Signing CA EV R36`
- SHA256: `4ECAA95DF3DA3621486A043AEF8B3050B8BAFE7C901402871E816229EF82039B`
- Herkunft: <https://zadig.akeo.ie/>, Quellen <https://github.com/pbatard/libwdi>
- Lizenz: Zadig GPLv3 (`LICENSE-GPLv3.txt`), libwdi LGPLv3 (`LICENSE-LGPLv3.txt`)

## Wichtig: keine stille Installation

Zadig hat **keine unterstützte Kommandozeilen-Installation** und ist GUI-only.
`installer_x64.exe` / `installer_x86.exe` sind interne Helfer und dürfen nicht
direkt gestartet werden. `zadig.ini` bereitet die Oberfläche nur vor
(`list_all=true`, `default_driver=2` = libusbK, `exit_on_success=true`).

Der Installer startet Zadig erhöht und wartet. Bitte:

1. Das Gerät mit **VID 046D / PID C229 / MI 00** auswählen. Optional:
   `Device → Load Preset Device … → g19-mi00.cfg`.
2. Treiber **libusbK** prüfen.
3. **Install Driver** klicken. Zadig schließt sich nach Erfolg automatisch.

Danach verifiziert der Installer selbst: `MI_00` muss `libusbK` sein, `MI_01`
muss unverändert bleiben. Schlägt das fehl, meldet er den Fehler und den
gesicherten vorherigen Zustand unter `%ProgramData%\G19Control\DriverBackup`.

## Keine Änderung an LGS oder anderen Geräten

Zadig darf nur für das LCD-Interface `MI_00` benutzt werden. Das Macro-Interface
`MI_01` bleibt bei HidUsb. LGS wird nicht deinstalliert oder verschoben.
