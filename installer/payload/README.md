# Installer-Payload (1.0.0)

Dieser Ordner enthält ausschließlich Dateien, die der Installer ausliefert. `Core/` wird von
`scripts/package.ps1` aus dem Release-Build gefüllt und ist deshalb nicht im Git abgelegt.

## Plugins

| Datei | Quelle | Zweck |
|---|---|---|
| `Plugins/pr0gramm.py` | `%APPDATA%\G19Control\plugins\pr0gramm.py` | Python-Beispiel mit pr0gramm-API, Bild- und Videodownload |
| `Plugins/pr0gramm.py.json` | wie zuvor | Titel/Intervall des Python-Plugins |
| `Plugins/G19Emu/G19EmuPlugin.dll` | `%APPDATA%\G19Control\plugins\G19Emu` | C#-Emulationsbeispiel inkl. mgbA-Bindings |
| `Plugins/G19Emu/libmgba.dll`, `mgba_shim.dll`, `libmgba.LICENSE` | aus demselben Ordner | native Abhängigkeiten und Lizenz |
| `Plugins/Sample/G19Control.SamplePlugin.dll` | wie zuvor, entspricht `samples/G19Control.SamplePlugin` | Entwicklungsbeispiel für die Plugin-API |

An `libmgba.LICENSE` wurde ausschließlich abschließender Leerraum einer Zeile entfernt; der
Lizenztext ist inhaltlich unverändert. Die Prüfsumme unten bezieht sich auf diese normalisierte Datei.

Nicht ausgeliefert werden `__pr0gramm_cache`, `__pycache__`, Sitzungs-Cookies, heruntergeladene
Medien und persönliche Konfigurationen. `pr0gramm.py.json` und beide `plugin.json` werden bei einer
Installation nur angelegt, wenn sie noch nicht existieren.

## Treiber

`Drivers/libusbK/` enthält einen libwdi-generierten INF-/CAT-Satz ausschließlich für
`USB\VID_046D&PID_C229&MI_00` sowie `libusbK.sys`. `MI_01` kommt in keiner Hardware-ID vor.
Das Paket stammt aus dem lokalen DriverStore (`g19_gaming_keyboard_(display_interface)_(interface_0).inf`)
und `C:\Windows\System32\drivers\libusbK.sys`. Es ist **nicht WHQL-signiert**; für eine öffentliche
Ausgabe muss ein signiertes Paket des Treiberherstellers verwendet werden.

## Zadig

`Tools/Zadig/` enthält die unveränderte, signierte Zadig 2.9.788 einschließlich `zadig.ini`,
dem optionalen Preset `g19-mi00.cfg`, einer Bedienungsanleitung und den GPLv3-/LGPLv3-Texten.
Zadig ist GUI-only; der Installer startet es nur, wenn der stille `pnputil`-Pfad den Erfolg
nicht beweist. Der Klick auf `Install Driver` bleibt erforderlich. Die Binärdatei ist mit
`CN=Akeo Consulting` signiert und hat die fest verdrahtete Prüfsumme `4ECAA95D…82039B`.

## Prüfsummen (SHA256)

```
741FD42F19DE455F826FB0DB10D384EFEA50F91BF4AD43D1290F15047F14AAF0  pr0gramm.py
0298415C2654AFB3F11202BF9B2710EE7955D4014DD4D249E07CB0931BE0F526  pr0gramm.py.json
593555CEFA6AAE9FB3FDBF1E83C545202D8FBF66D0991582117D0F4FAFD6EA17  G19EmuPlugin.dll
F17DB610D2AFE7E78148924632782A08113D98FB0310A6A9FA7E869F52824439  libmgba.dll
FAC1681ADB7557086B69CE4DFE7E86A3BDCD81EB8FBDAB2BA8C79F00473B255C  mgba_shim.dll
2684DE17300E0A434686F1EC7F8AF6045207A4B457A3FE04B2B9CE655E7C5D50  libmgba.LICENSE
F5875781F74EE8E4060BC2757E3CA9422D9A9F874A737878B9F9DEDB284186C8  G19Emu/plugin.json
5FBB785EC08945875FD71A8604092A46A4248E08B43F1DE8C3E07C28E62EABCB  G19Control.SamplePlugin.dll
8923B0546A61E51D535377A20D32FEA6F7F88B7D6E627B1610DB98CC80F1B4A7  Sample/plugin.json
7C792AD888B989A4BAC756A756C3B79BB7D99723CF0CD34F5234FBEB8625757B  libusbK INF
15AC32529227773871A6C88692252CB8EAF76CA83261464BF812B8794648360F  libusbK CAT
1DF66FF22E2EAEC27180756D90926CA5B07E8BCF6B0E4E3C56471E63A3A05FA6  libusbK.sys
4ECAA95DF3DA3621486A043AEF8B3050B8BAFE7C901402871E816229EF82039B  Tools/Zadig/zadig.exe
36E514DDE12D4CB037D03524A6E029723CF480FC4BF13C993A99DB13C1204B6D  Tools/Zadig/zadig.ini
DBAF0E3A10BD5E7E7450E33F0AFC0DDDAF31D04977CC227ED2312BA116E8CD66  Tools/Zadig/g19-mi00.cfg
F8BDB1BBB1F2CA33C325D2A1DEF8030D93D0452E8E52BAD428A997B1DF188E6D  Tools/Zadig/README.md
3972DC9744F6499F0F9B2DBF76696F2AE7AD8AF9B23DDE66D6AF86C9DFB36986  Tools/Zadig/LICENSE-GPLv3.txt
E3A994D82E644B03A792A930F574002658412F62407F5FEE083F2555C5F23118  Tools/Zadig/LICENSE-LGPLv3.txt
```
