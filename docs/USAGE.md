# Bedienung

Stand: 2026-11-27. Alle Pfade relativ zu `%APPDATA%\G19Control`, sofern nicht anders angegeben.
Die Oberfläche ist deutsch oder englisch; die Bezeichnungen unten entsprechen den sichtbaren
Knöpfen in der deutschen Ansicht. Der englische Text ist eingebaut und benötigt kein Sprachpaket.

**Hinweis zur 1.0-Quellveröffentlichung:** Verweise auf Entwicklungsdokumente oder Diagnose-CLIs,
die nicht in diesem Baum enthalten sind, bezeichnen historisches Material und sind nicht Teil der
veröffentlichten 1.0-Quellen.

## 1. Starten und beenden

- Start: `g19control.exe` (siehe `docs/BUILD.md` für den Pfad).
- Beim Start verbindet sich die App mit LCD, Beleuchtung und Tasten. Fehlt ein Teil, bleibt der
  Rest nutzbar; die Statuszeile nennt den Zustand.
- **LGS:** Die App schreibt das LCD direkt und beendet LGS samt LCD-Applets **zwingend bei jedem
  Start** und solange sie aktiv ist; es gibt dafür keinen Haken und keinen Einstellungswert mehr.
  Der frühere SDK-Kanal über `LCore.exe` (damals mit sieben LCD-Tasten) ist heute nicht mehr in
  Betrieb; `MI_01` läuft wieder über `HidUsb`, und alle acht Tasten kommen aus `MI_00`/`0x81`.
  Eigene Applets, die über den Shim der App laufen, bleiben verschont. G HUB und eine G915
  bleiben unberührt. Läuft LGS als Administrator, meldet die App ein Scheitern in der Statuszeile.
- **Applet-Auto-Start:** Unmittelbar danach startet `StartAllAvailableApplets()` alle bekannten
  LCD-Applet-EXEs aus dem LGS-Katalog und den Applets-Ordnern. Auch dafür gibt es keinen Haken.
  Jede registrierte Identität `(PID, SessionKey)` erscheint als eigene LCD-Karte; ein Klick darauf
  zeigt genau dieses Applet auf dem LCD. Die Karten bleiben in Registrierungsreihenfolge, auch wenn
  ein Applet aktiv ist. `Externe neu laden` lädt Plugins und Applets gemeinsam neu.
- **Beleuchtung:** RGB-Hintergrundlicht und M-State-LEDs hängen an der HID-Collection
  `C229 MI_01/COL02`. Ist sie durch einen Binding verdeckt, zeigt die Statuszeile
  `Beleuchtung fehlt`; am 2026-11-19 war sie wieder öffenbar (`Beleuchtung ok`,
  `docs/TESTING.md` 4.10). Der Benutzer hat sowohl die M-State-LEDs als auch die RGB-Farb- und
  Helligkeitswerte mit den aktuellen Treibern als voll funktionsfähig und korrekt bestätigt.
- **Schließen des Hauptfensters beendet die App.** Der Infobereich dient nur zum Wiederöffnen,
  zum Makro-Editor und zum Beenden. Dabei werden alle registrierten LCD-Applets zuerst per
  `WM_CLOSE` und nötigenfalls zwangsweise geschlossen; bei Absturz oder `taskkill /F` übernimmt ein
  Job-Object denselben Zweck. **AIDA64 ist ausgenommen** und läuft eigenständig weiter. Ein Applet
  mit höheren Rechten kann ohne Privilegien nicht geschlossen werden – der Grund steht im IPC-Log
  (`docs/KNOWN_ISSUES.md` 2.25).
- „Neu verbinden“ baut alle Handles neu auf, z. B. nachdem LGS beendet wurde.

## 2. Hauptfenster

Links steht die neue Hauptnavigation mit genau drei Punkten: **LCD**, **Steuerung** und
**Einstellungen**. Sie schaltet den Hauptbereich um; Daten, Gerätezugriff und Statuszeile bleiben
gemeinsam. Beim Start ist `LCD` aktiv.

| Bereich | Inhalt |
|---|---|
| `LCD` | Die Vorschau 320 × 240 ist horizontal im **gesamten Hauptbereich** (1000 px nach der Navigation) zentriert und bleibt der visuelle Mittelpunkt. **Direkt darunter** sitzen nur die vier Tabs `Karten` (eingebaute LCD-Karten und Seitenstatus), `Plugins` (geladene Plugin-Seiten), `LGS-Applets` (registrierte Applet-Identitäten) und `LCD-Editor` (Editor, Container, Layer, Regeln und Abläufe). Alle Tab-Inhalte nutzen dasselbe dunkle Theme. Darunter links stehen nur noch LCD-Status und `Verbindung und externe Quellen` mit `Testmuster`, `Schwarz`, `Onboard-Test`, `Neu verbinden` und `Externe neu laden`; rechts steht der gemeinsame Funktionsbereich **`Externe Anzeige`** mit der Quellenwahl `Video auf LCD` / `Bildschirmspiegelung`. Je Quelle werden nur die passenden Einstellungen gezeigt. Im Release ist das OSD fix auf Video (sonst Windows) mit 3 s und ohne Auswahl; im Debug-Build enthält die Bildschirmspiegelung zusätzlich `OSD-Quelle` und `Einblendung`. |
| `Steuerung` | Zweispaltiges Raster: links oben `Profile verwalten` (Hinweis `Neu · Löschen · LED aus`, Profilliste, Steuerleiste `Name · Übernehmen · Profilstatus`) und darunter `G-Tasten belegen` (`G1–G12 · profilabhängig`, Steuerleiste `Aktion zuweisen · Entfernen`). Rechts drei gleich breite kompakte Karten: `M-LEDs` oben (runde Indikatoren `M1`, `M2`, `M3`, `MR`, `Binäre Profilanzeige und Signal`, rechts z. B. `Profil 2 · Ende-Signal (2× lang)`), `Makros` mittig (`Aufzeichnen und bearbeiten`, Hinweis zum eigenen Editor, Knopf `Makro-Editor öffnen`) und `Hintergrundbeleuchtung` unten (`Farbwahl · Helligkeitsregler · Presets`, Farbrad mit Kreisring-Marker, Helligkeitsregler und Farbbalken links, dunkle Pill-Buttons `Original`, `Weiß`, `Rot`, `Grün`, `Blau`, `Cyan`, `Magenta`, `Orange`, `Aus` rechts). `M-LEDs` und `Makros` stehen direkt untereinander ohne Zwischenraum; die frei gewordene Höhe nutzt die Hintergrundbeleuchtung für ein größeres Farbrad. Es gibt keine HEX-Eingabe und keinen `Setzen`-Knopf. Alle Bereiche sind fest eingeblendet; es gibt keine Einklappfunktion. |
| `Einstellungen` | `Geräte- und Treibereinstellungen` (LCD- und Beleuchtungsstatus; der Treiber steht bereits in der LCD-Zeile, die LCD-Schnittstelle bei den kopierbaren Pfaden), `Verbindungsverwaltung` (`Neu verbinden`), `Allgemeine Anwendungseinstellungen` (Sprache, `Mit Windows starten` mit Status, `LCD-Helligkeit` direkt ohne Dialog), `Plugin-Verwaltung und Diagnose` (`Externe neu laden`, `Plugin-Ordner öffnen`, Tasten-Diagnose nur im Debug-Build), `LGS-Applet-Bridge` (`Status: Aktiv / Inaktiv`, `Bridge aktivieren`, `Bridge deaktivieren`, kopierbare registrierte x86-/x64-Pfade und Sicherungsstatus) und `Informationen und Protokolle` (Version, vollständig markierbare Pfade für Daten, Plugins und LCD-Schnittstelle, `Support-Info kopieren`, `Datenordner öffnen`). |

Die Diagnose-Karten in `Einstellungen` starten weiterhin eingeklappt; die allgemeinen
Anwendungseinstellungen stehen direkt und dauerhaft sichtbar auf der Seite. In `Steuerung` sind alle Module
fest eingeblendet und haben keine Aufklapp-Knöpfe. `Externe Anzeige` ist eine
gemeinsame, fest eingeblendete Karte ohne Aufklapp-Knopf: Die Quellenwahl entscheidet, ob die
Video-Einstellungen (Datei, Start, Wiederholen, Bilder/s, Ton auf Host, Lautstärke) oder die
Spiegelungs-Einstellungen (Ziel/Fenster, Liste, Start, Bilder/s, Aufnahmeverfahren,
`Ziel-Fenster parken`) sichtbar sind. Es gibt keine zweite Bedienoberfläche und keinen
Spiegelungs-Tab. Vorschau und Tabs bilden eine kopfzeilenartige Zeile über beiden Spalten;
darunter bleibt die linke Spalte ohne Scrollbalken, die rechte mit dauerhaft sichtbarem vertikalen
Scrollbalken. In `Steuerung` und `Einstellungen` ist die Vorschau-Zeile ausgeblendet und der
Hauptbereich nutzt die volle Breite. Der aktuelle Zustand von `Video auf LCD` (z. B. `aus`) steht in
derselben Zeile wie `Lautstärke`, direkt hinter dem Prozentwert; längerer Text wird abgekürzt und
als Tooltip angezeigt. Die **`Einstellungen`**-Seite enthält die allgemeinen Anwendungseinstellungen
jetzt direkt: `Sprache` (Deutsch/English), `Mit Windows starten` mit Statuszeile und
`LCD-Helligkeit` mit Regler und Prozentanzeige. Es gibt keinen extra Dialog, keinen Knopf
`Einstellungen …` und kein gesondertes `Übernehmen`/`Schließen` mehr. Sprache und Autostart werden
sofort angewandt und gespeichert; die LCD-Helligkeit ist 250 ms entprellt und lässt sich zusätzlich
per Makro setzen. Nur die Tasten-Helligkeit (RGB) bleibt ein Debug-only-Regler; im Release behält
der Profilwert (Default 100 %) Gültigkeit.

Die Karte **`LGS-Applet-Bridge`** zeigt den echten Registrierungszustand. `Bridge aktivieren`
und `Bridge deaktivieren` rufen das mitgelieferte `g19bridge.exe` auf; nur dieser Helper fordert
bei diesen Aktionen per UAC Administratorrechte an. G19Control selbst startet nie erhöht. Vor der
ersten Aktivierung werden die bisherigen x86-/x64-Werte gesichert; die Deaktivierung stellt sie
wieder her. Die installierte Edition fragt nur während der Erstinstallation. Die portable Edition
fragt beim ersten Start nur, wenn der Helper vorhanden ist, noch keine Entscheidung gespeichert
ist und die Bridge nicht bereits aktiv ist; dann erscheint ein nicht blockierendes Fenster mit
`Ja, Bridge aktivieren` / `Nein, ohne Bridge`. `Ja` löst die UAC-Abfrage des Helpers aus; ein
Abbruch der UAC lässt die gespeicherte Entscheidung unverändert, und Schließen per Titelleisten-X
gilt als `Nein`. Eine bereits aktive Bridge wird ohne Prompt erkannt. Die Antwort wird dauerhaft
gespeichert und kann jederzeit hier geändert werden.

Die Geräteanzeige nennt den Treiber nur in der LCD-Zeile (z. B. `libusbK (Standard)`); eine
zusätzliche Zeile `Treiber: …` entfällt, weil sie keine weitere Information enthielt. Die eindeutige
`LCD-Schnittstelle` steht zusammen mit den vollständigen Pfaden für Daten und Plugins in einem
schreibgeschützten, aber markierbaren Textfeld. **`Support-Info kopieren`** legt Version,
Geräteanzeige und alle Pfade als einen Block in die Zwischenablage – praktisch für Fehlerberichte.

`Testmuster`, `Schwarz`, `Container`, `Onboard-Test`, die Tasten-Diagnose und das
`Speichertest`-Plugin sind Diagnose-Hilfsmittel und erscheinen nur im Debug-Build; eine
Release-Installation zeigt sie nicht. Ebenfalls nur im Debug-Build bleiben die M-LED-Zeilen
`Kurz` / `Lang` / `Ziffer` samt `Übernehmen` sowie die Probe `Zahl → LEDs`. Sprache,
`Mit Windows starten`, Autostart-Status und LCD-Helligkeit stehen dagegen direkt auf der
`Einstellungen`-Seite in beiden Builds (`Allgemeine Anwendungseinstellungen`); nur die
Tasten-Helligkeit (RGB) ist ein Debug-only-Regler. Der Haken `Applets beim Start registrieren`
bleibt bewusst entfernt.

Die untere Statuszeile zeigt dauerhaft `LCD ok/fehlt · Beleuchtung ok/fehlt · G-Tasten ok/gesperrt`;
zwischen dem LCD-Abzeichen und dem Rest steht ein Trennpunkt mit Abstand. Der Treiber steht als
Hover über `LCD ok`; die Hardware-Identität und der Gerätepfad erscheinen
nur im Debug-Build. Unter der LCD-Vorschau steht bei größerer Störung nur noch die Fehlermeldung.
Fehlermeldungen (Profil speichern, Hotkey, Aktion) erscheinen in den Statuszeilen der jeweiligen
Bereiche.

### Sprache

Die Auswahl **`Sprache` / `Language`** mit `Deutsch` und `English` steht direkt auf der
`Einstellungen`-Seite in der Karte `Allgemeine Anwendungseinstellungen`. Die Umschaltung gilt
sofort für Hauptfenster, Dialoge, Infobereich und LCD-Karten und wird in `profiles.json` als
`"Language": "de"` bzw. `"en"` gespeichert. Ohne gespeicherte Wahl richtet sich die App nach der
Windows-UI-Sprache; unbekannte Werte fallen auf Deutsch zurück. Beim Start ist alternativ
`g19control.exe --language en` (oder `--language=en`) möglich; dieser Override wird einmalig
gespeichert. Der Installer kann die Sprache auf dieselbe Weise vorbereiten
(`docs/INSTALLATION.md`). Die englischen Texte sind eingebaut, es wird kein Sprachpaket
nachgeladen.

### Globale Layer – der Bildschirm ist die Leinwand

Der Knopf **Layer** öffnet den Layer-Dialog. Dort legt der Benutzer selbst fest, **was wann** auf
dem LCD erscheint – unabhängig von der aktiven Karte und ohne festes Applet-Ziel wie bei LGS.
In der linken Liste lassen sich beliebig viele Einträge anlegen; ein Klick auf `Layer 2`, `Layer 3`
usw. lädt genau diesen Eintrag in die rechte Bearbeitungsmaske. Jeder Eintrag hat einen Namen, eine
Quelle und eine Optionsmaske:

| Quelle | Bedeutung |
|---|---|
| `Text` | Einfacher, hostgezeichneter Text (z. B. Hinweis, Uhrzeit, Status). |
| `Card` | Eine vorhandene LCD-Karte inklusive ihrer Ebenen; der Host rendert sie offscreen. |
| `Plugin` | Ein registriertes Plugin als Angebot oder eine geladene Plugin-Seite; erst die gespeicherte Definition macht sie sichtbar. |
| `Applet` | Ein altes, laufendes LGS-Applet; der Host übernimmt dessen komplettes Frame (Hintergrund, Titel, Text) ohne Host-Overlay. |

Bei `Plugin` erscheinen zwei Arten von Quellen. Ein vom Plugin-Installator vorregistrierter
`ILcdGlobalLayer` ist statisch und wird vom Plugin selbst gezeichnet. Jede geladene Plugin-Seite
steht zusätzlich als `Titel (Plugin-Seite)` zur Verfügung: Das ist eine dynamische Benutzerquelle,
die der Host wie eine Karte oder ein Applet offscreen rendert und in die eingestellte Fläche skaliert.
Ausschnitt, Deckkraft, Z-Reihenfolge und Bedingung funktionieren dafür genauso wie bei Applets.
`ILcdAnimatedPlugin` bestimmt über `PreferredFrameInterval`, wie oft das Bild nachgezeichnet wird.
Für die sichtbare Plugin-Seite begrenzt der Animation-Timer den Wert auf 50–200 ms (5–20 Hz). Wird
dieselbe Seite als `Titel (Plugin-Seite)`-Layerquelle verwendet, begrenzt der Layer-Manager den
Wert auf 33–500 ms; ohne Angabe gilt 100 ms. Die Plugin-Seite übernimmt dadurch nie die LCD-Hoheit. Der Suffix
`(Plugin-Seite)` bleibt in `globallayers.json` erhalten, damit eine Seite nicht mit einem
registrierten Layer gleichen Namens verwechselt wird.

Bevor das erste Applet- oder Plugin-Seiten-Frame vorliegt, zeigt der Layer die animierte Meldung
`Laden . . .`; danach wird sie durch das echte Bild ersetzt.

Ein Applet-Frame wird immer in die eingestellte Layer-Fläche `X/Y/Breite/Höhe` skaliert. Für
Applet-, Karten- und Plugin-Seitenquellen gibt es zusätzlich den **Bildausschnitt in der Quelle**
(`X/Y/Breite/Höhe` im 320×240-Quellbild). Damit kann zum Beispiel nur ein Teil eines Applet-Frames
als kleine Anzeige verwendet werden. Registrierte `ILcdGlobalLayer` werden dagegen vom Plugin selbst
gezeichnet und haben keinen Bildausschnitt. `0/0/0/0` beziehungsweise Breite/Höhe `0` bedeutet das ganze Bild. Wählt der
Ausschnitt nur eine einfarbige Fläche, während das Quellbild Inhalt hat, zeigt der Layer automatisch
das vollständige Bild statt eines schwarzen Kastens. Karten- und Appletnamen dürfen Klammern
enthalten; der `(...)`-Suffix wird nur beim Plugin-Alias entfernt. Ein Applet als
Layer übernimmt nie die LCD-Hoheit; vollflächig wird es nur, wenn die zugehörige **Applet-Seite**
gewählt wird. Es gibt keine Applet-Verwaltungskarte mehr: Vorschau, Konfigurieren und Beenden
sind keine G19Control-Funktionen; Konfiguration bleibt Sache des jeweiligen Applets. Der Dropdown
**Quellname / Plugin-ID** ist hoch genug für die vollständige Liste; lange Namen stehen in
mindestens 24 px hohen Zeilen und werden nicht abgeschnitten.

**Background-Layer und Erkennung:** Mit `Background-Layer` wird der Layer hinter dem aktiven Bild
gezeichnet statt darüber. Die sichtbaren Layer werden dabei in zwei getrennte Gruppen zerlegt; die
Z-Reihenfolge gilt innerhalb jeder Gruppe. Der erste sichtbare Background-Layer mit aktivem
Erkennungsmodus – sortiert nach `ZOrder`, dann Name – liefert die Maske für das aktive Frame;
provider-gezeichnete registrierte Layer sind dabei eingeschlossen. Im Dialog stehen dafür `Off`,
`Automatic`, `ColorKey` (Key-Farbe und Toleranz) und `ManualMask` (transparente und geschützte
Rechtecke in 320×240-Quellkoordinaten) zur Verfügung. `Automatic` wählt die größte randverbundene
Farbkomponente ab `Mindestfläche %` und übernimmt eine neue Farbe erst nach drei bestätigten Frames.
Ein kurzzeitig unsicherer Key wird höchstens sechs Fehlschläge und höchstens
`max(1,2 s, min(5 s, gelerntes Frameintervall × 3))` gehalten; danach wird wieder deckend
dargestellt. Bei `ColorKey` werden nur randverbundene farbähnliche Bereiche transparent;
eingeschlossene Bereiche bleiben deckend, solange `Eingeschlossene schützen` aktiv ist. Manuelle
Schutzbereiche gewinnen bei Überlappung. Die Erkennung arbeitet ausschließlich auf einer
Compositing-Kopie; das Originalframe bleibt unverändert.
Die Freigabe pro Quelle (`RemoveBg`) wird zentral ausgewertet: Ohne Wert gilt sie als erlaubt, `0`
sperrt die Quelle trotz aktivem Layer, `1` erlaubt sie ausdrücklich. Karten, Widget-Karten und
Plugin-Seiten bleiben `BackgroundSourceCategory.Internal`; Applets – auch Webcam-, Film-, YouTube-
und Bildapplets – bleiben `BackgroundSourceCategory.Applet`. Beide Kategorien sind nicht hart
ausgeschlossen und werden nur durch `RemoveBg = 0` gesperrt. Screen-Mirror, Programmaufnahme und
die direkte Video-Wiedergabe sind hart ausgeschlossen und werden unverändert übernommen; eine
Debug-Überschreibung kann diesen Ausschluss nicht aufheben. Im Debug-Build enthält der Layer-Dialog
zusätzlich die nicht persistente Auswahl „Debug: RemoveBg pro Quelle“ mit `Default`, `Aus (0)` und
`An (1)`.

**Applet-Karten und die beiden LCDClock-Identitäten:** `LCDClock.exe` registriert unter einer PID
zwei getrennte LGS-Identitäten. Jede bekommt eine eigene Karte im Kartenmenü; ein Klick
aktiviert genau dieses `(PID, SessionKey)` – nicht die erste Registrierung der PID und nicht das
erste eintreffende Frame. Die echte Ausgabe der gewählten Identität erscheint auf dem gesamten LCD;
eine hostgezeichnete Uhr gibt es dafür nicht. Globale Layer werden weiterhin darüber gelegt.
`Auto` und jedes normale Layout verlassen den Applet-Modus. Der LCD-Menütaste-Wechsel und die
Rückkehr zu **G19Control · System** folgen derselben Identität. Registrierung oder Ende eines
Applets aktualisiert die Kartenliste sofort.

Wichtig: Alle Quellen sind zunächst nur **Kandidaten**. Plugins melden sich beim Host, damit sie
im Dialog auswählbar sind; sie entscheiden nicht, ob sie angezeigt werden. Ohne aktivierte
Benutzerdefinition wird kein Plugin-Layer gezeichnet. Das Plugin registriert und konfiguriert sich
bei seiner **eigenen Installation**: Sein Installer legt
`%APPDATA%\G19Control\plugins\<id>.layer.json` mit `pluginId`, `layerName`, `enabled` und optionaler
Geometrie ab. G19Control startet diese Installation nicht und bietet keinen Setup-Hinweis an. Die
Datei wird einmalig übernommen, sofern das Plugin einen passenden Layer anbietet; danach speichert
`globallayers.json` die Entscheidung. Der Benutzer kann die Definition im Dialog ändern oder
löschen; eine gelöschte Quelle bleibt abgelehnt. Plugin-Quellen können auch manuell angelegt und
jederzeit widerrufen werden. Plugins können den Prozess automatisieren (z. B. Ereignisse auslösen),
aber die Anzeigeentscheidung bleibt beim Benutzer.

`Darf angezeigt werden, wenn` nimmt dieselbe Bedingungssprache wie Kartenebenen auf, z. B.
`time:09:00-17:00 && process:game.exe` oder `lcd && profile:Spiel`. Leer bedeutet „immer“. Die
Bedingung gilt zusätzlich zu Ereignisregeln aus `layerevents.json`. Die Definitionen werden in
`globallayers.json` gespeichert; Karte und Applet behalten ihren Zustand über Seitenwechsel hinweg.

### Zentrale State Engine – Regeln

Der Knopf **Regeln** neben **Layer** öffnet den visuellen Editor für die gemeinsame State Engine.
Er ersetzt weder den Makro- noch den LCD- oder Layer-Editor; er stellt nur registrierte Bausteine
zu einer Regel zusammen. Jede Regel hat Trigger (Name oder `quelle:name`), Bedingungen, Aktionen
und optional Zustandsübergänge. Die Parameterfelder entstehen aus den registrierten Fähigkeiten,
und ungültige Regeln werden vor dem Speichern markiert.

Typischer Ablauf:

1. **+ Regel**, Name und Priorität vergeben, Aufrufenden Scope wählen.
2. Unter **Bedingungen** z. B. `Zustand ist`, `Host-Fakt ist` oder `Uhrzeit im Bereich` hinzufügen.
3. Unter **Aktionen** z. B. `Makro starten`, `Globalen Layer einblenden` oder `Plugin-Anfrage`
   wählen. Für `Plugin-Anfrage` kann „auf Antwort warten“ aktiviert werden.
4. Unter **Übergänge** bei Bedarf Zustandswechsel mit eigenen Bedingungen und Aktionen definieren.
5. Im Reiter **Simulation** ein Ereignis eingeben. Die Simulation zeigt im Protokoll, was passieren
   würde, ohne Aktionen auszuführen oder Zustände zu ändern.
6. **Aktivieren**, **Pausieren** oder **Stoppen** steuert die einzelne Regel; **Speichern** schreibt
   `%APPDATA%\G19Control\state-engine.json`. **Neu laden** verwirft nicht gespeicherte Änderungen.

Der Scope einer Regel ist keine reine Editor-Einstellung: Die Engine prüft ihn bei jeder Ausführung
erneut. Rechte, die ein Plugin oder eine Karte nicht besitzt, lassen sich im Editor nicht erteilen.
Weitere Details stehen in `docs/KNOWN_ISSUES.md`.

## 3. Profile und M-Tasten

Die Profilliste ist geordnet; die Position ist die Nummer, die man anspringen kann. Jedes Profil
speichert Backlight-Farbe, LCD-Helligkeit, Tasten-Helligkeit und die G-Tasten-Belegung.

| Bedienung | Wirkung |
|---|---|
| Profil in der Liste anklicken | Profil aktivieren |
| `Neu` | Profil anhängen (`P4`, `P5`, …) |
| `Löschen` | aktives Profil entfernen; mindestens eines bleibt |
| `Name` + `Übernehmen` | Profil umbenennen (max. 40 Zeichen) |
| `LED aus` | M-LED-Animation stoppen, LEDs dunkel; Profil bleibt gespeichert |

Die Knöpfe `◀ M1`, `M2 Nr.` und `M3 ▶` gibt es in der Profilkarte nicht mehr. Die M-Tasten selbst
wechseln weiterhin die Profile: M1 zurück, M3 vor, M2 startet den Sprungmodus.

**Warum diese Belegung?** Die G19 meldet hardwarebedingt immer nur **eine** M-Taste
gleichzeitig. Kombinationen wie M1+M3 sind nicht darstellbar. Deshalb: M1 zurück, M3 vor,
M2 springt zu einer Nummer.

**Sprungmodus:** Während er aktiv ist, fängt ein globaler Tastatur-Hook Ziffern (oben und
Ziffernblock), Backspace, Enter und Esc ab. Das LCD zeigt die eingegebene Zahl als Vollbild.
Nach 5 Sekunden ohne Eingabe bricht der Modus ab; jede andere Taste beendet ihn und wird normal
weitergereicht. Der Hook bleibt während der gesamten App-Laufzeit installiert; er dient auch der
F-Tasten-Unterdrückung bei belegten G-Tasten.

**M-LEDs:** Die vier LEDs zeigen die Profilnummer ziffernweise in Binär (M1 = 1, M2 = 2,
M3 = 4, MR = 8), dazwischen eine Pause. Ziffer 0 = alle vier LEDs, weil „alle aus“ die Pause
ist. Die Sequenz beginnt mit zwei kurzen und endet mit zwei langen Pulsen und wiederholt sich.
Die Zeiten `Kurz`, `Lang`, `Ziffer` (ms) sind nur im Debug-Build einstellbar und gelten global;
im Release werden die Defaults 120 / 600 / 1000 ms verwendet. Die Probe `Zahl → LEDs` ist
ebenfalls Debug-only.

## 4. Hintergrundbeleuchtung und LCD-Helligkeit

Die `Hintergrundbeleuchtung` liegt seit der UI-Umstellung als kompakte Karte rechts unten unter
**Steuerung**, nicht mehr unter `LCD` – sie betrifft die RGB-LEDs des Geräts, nicht den LCD-Inhalt.
Nach dem Entfernen des Zwischenraums zwischen `M-LEDs` und `Makros` nutzt die Karte die frei
gewordene Höhe: Farbrad, Helligkeitsregler und Farbbalken werden in voller Größe gezeigt.

- Farbe: Im Farbrad bestimmt der Winkel den Farbton, der Abstand vom Mittelpunkt die Sättigung und
  der Regler darunter die Helligkeit. Die Auswahl wird nach dem Loslassen übernommen. Eine
  HEX-Eingabe mit `Setzen` gibt es nicht mehr; die Palette bietet Original, Weiß, Rot, Grün, Blau,
  Cyan, Magenta, Orange und Aus. Der Status zeigt z. B. `gesetzt: #FF00FF · 100 %`.
- Die Farbe wird beim Abschluss der Auswahl auf RGB565 quantisiert, sofort an die HID-Collection
  geschrieben und im aktiven Profil gespeichert.
- Die LCD-Helligkeit (0–100 %) wird direkt auf der `Einstellungen`-Seite oder per Makro gesetzt;
  der Regler ist dort in beiden Builds sichtbar. Änderungen werden 250 ms entprellt, gespeichert
  und gesendet.
- Die Tasten-Helligkeit (RGB, 0–100 %) skaliert die Profilfarbe, ohne sie zu verlieren; 0 %
  schaltet die Tasten praktisch aus. Der Regler ist Debug-only; der Release behält den Profilwert
  (Default 100 %) bei. Auch er wird entprellt gespeichert und gesendet.
- Wird die Beleuchtung nicht gesetzt, meldet die Statuszeile „keine HID-Verbindung“ oder
  „Schreibfehler“. Dann prüfen, ob ein anderes Programm die Collection hält.

## 5. LCD-Karten

Im LCD-Bereich liegen die drei Quellen in getrennten Tabs direkt unter der Vorschau; im Tab
`Karten` stehen die eingebauten Seiten, in `Plugins` die Plugin-Seiten und in `LGS-Applets` die
Applets. Video und Bildschirmspiegelung sind dagegen keine LCD-Karten und liegen gemeinsam unter
`Externe Anzeige` in der rechten Spalte:

1. **Eingebaut:** `Auto` (rotiert alle 8 Sekunden), `Uhr`, `System`, `Gerät` und jede JSON-Datei
   aus `%APPDATA%\G19Control\lcd` (alphabetisch).
2. **Plugin:** jede Plugin-DLL und jedes Python-Skript aus `%APPDATA%\G19Control\plugins`
   (alphabetisch nach Datei).
3. **Applet:** eine Karte pro registrierter LGS-Identität `(PID, SessionKey)` in
   Registrierungsreihenfolge. Aktivieren verschiebt die Karte nicht.

Ein Klick auf einen Kartenknopf stoppt eine laufende Spiegelung/ein Video und zeigt die Karte.
Die Fußzeile nennt z. B. `6 Karten · 1 Layout(s) · 1 Plugin(s)`.

Seit API `1.4.0.0` können Plugin-Karten auch reine Python-Skripte sein: `*.py` plus optional
`*.py.json` im Plugin-Ordner erscheinen als eigene Karte; das Hilfsmodul `g19_lcd.py` erzeugt die
App selbst. Python-Karten können über `play_audio()` Ton auf dem PC ausgeben und über
`suppressBackground` im Manifest die automatische Hintergrund-Entfernung für ihre eigene Karte
abschalten; C#-Plugins nutzen dafür `ILcdAudioHost` beziehungsweise
`ILcdSuppressBackgroundRemoval`. Details in `docs/plugins.md`.

Weitere Knöpfe:

- **LCD-Editor** – grafischer Layout-Editor (Abschnitt 6).
- **Container** – gerätefreier Dialog für Diagnosehistorie, Container-Datei, Import-Prüfung und Export (Abschnitt 6a).
- **Testmuster** – Farbquadranten und Marker; nützlich für Orientierung und Panel-Test.
- **Schwarz** – schwarzes Bild, z. B. um das LCD zu schonen.
- **Onboard-Test** – kontrollierter Muster-Test auf der Scratch-Seite 254 (Sektor 3). Er schreibt
  nacheinander `00`, `FF`, `01`, `55`, `AA` und `INC`, löscht vor jedem Muster den Sektor und liest
  nach Commit 256 Bytes zurück. Die Plugin-Karte `Speichertest (Plugin)` bzw. die eingebaute Karte
  `Speichertest` zeigt Phase, Heartbeat und `PASS`/`FAIL` live. Es werden keine Profildaten
  geschrieben; der Read-back ist die Sicherheitsprüfung. Der Test braucht die HID-Collection
  `C229 MI_01/COL02` und meldet sonst in der unteren Statuszeile, dass der Kanal fehlt.
- **Neu verbinden** – Gerätehandles neu öffnen.

Spiegelung und Video sind exklusiv: Es kann immer nur einer von beiden das LCD besitzen.

## 6. LCD-Editor

Der Editor arbeitet auf einer 2× vergrößerten Bühne (320 × 240 LCD-Pixel). Jede Datei ist eine
Karte.

| Element | Funktion |
|---|---|
| Layout-Auswahl | vorhandenes Layout öffnen |
| `Neu` | neues Layout anlegen (Name im Feld daneben) |
| `Speichern` | schreibt `%APPDATA%\G19Control\lcd\<Name>.json` |
| `Löschen` | entfernt die Datei |
| `Karte anzeigen` | speichert und springt sofort auf die Karte im Hauptfenster |
| `+ Widget` | Widget des gewählten Typs einfügen |
| `Entfernen` / `Duplizieren` | Widget löschen / kopieren |
| ▲ / ▼ | Zeichenreihenfolge ändern (spätere Widgets liegen oben) |
| Bühne | Widget anklicken und mit der Maus ziehen (Raster 1 px) |
| Eigenschaften rechts | X, Y, Breite, Höhe, Schriftgröße, Farbe, Verlauf, Text/Präfix, Quelle, Format, Fett, rechtsbündig, zentriert, Umbruch, Laufschrift, Blinken, Bildpfad, Video-Bilder/s, Ton auf Host, Lautstärke, Ebene |
| Ebenenliste | Ebenen anlegen/löschen, Reihenfolge = unten nach oben |
| Ebenen-Eigenschaften | Name, sichtbar, Hintergrundfarbe/-bild/-video, Video-Bilder/s, Bedingung |
| Vorschau | dasselbe Rendering wie auf dem Gerät, animierte Karten mit ihrer eigenen Bildrate (max. 30 fps) |
| `Plugin-Ordner öffnen` | öffnet `%APPDATA%\G19Control\plugins` |

Widget-Typen: `Text`, `Clock`, `Date`, `Value`, `Bar`, `Rect`, `Line`, `Image`, `Gif`, `Video`.
Quellen für `Value`/`Bar`: `cpu`, `ram`, `freeram`, `uptime`, `profile`, `lastkey`, `lcd`, `page`.
Formatstrings sind .NET-Formate, z. B. `{0:0} %`, `{0:0.0} GB`, `HH:mm:ss`, `ddd dd.MM.yyyy`.
`Text` versteht Platzhalter wie `{time:HH:mm}`, `{cpu}` oder `{profile}`, Zeilenumbrüche und
Laufschrift (`Scroll` + `ScrollSpeed`).

Für `Video`-Widgets gibt es zusätzlich den Haken **Ton auf Host wiedergeben** (Standard aus) und
die **Lautstärke** (0–100 %, 0 = stumm, Standard 70). Ohne Haken bleibt das Video – wie bisher –
stumm. Mit Haken spielt nur das gerade aktive Steuerziel Ton über den Windows-Standardausgang;
weitere Video-Widgets mit demselben Haken bleiben still. Das Layout-Feld **Seek-Schritt der
LCD-Tasten** (1–60 s, Standard 10) bestimmt die Sprungweite im Seek-Modus (Abschnitt 11).

Eine **Ebene** ist eine benannte Gruppe mit eigenem Hintergrund und einer Bedingung (`ShowWhen`),
z. B. `process:game.exe && !time:09:00-17:00`. Widgets ohne Ebene liegen darunter. Eine G-Taste
kann Ebenen zur Laufzeit zeigen, verstecken oder umschalten (Aktion `Ebene`).

**GIFs** werden vollständig komponiert: Transparenz, Frame-Versatz, Disposal-Methoden und
Interlacing werden angewendet, bevor das Bild auf dem LCD landet. Dadurch entstehen keine
schwarzen Löcher mehr, und der Kartenhintergrund scheint durch transparente Bereiche. Die
Bildrate der Karte folgt dem kürzesten GIF-Delay (max. 30 fps); Standbilder kosten keinen
zusätzlichen Takt.

Änderungen an Name und Feldern werden erst mit **Speichern** dauerhaft. Die vollständige
Feldreferenz und das JSON-Format stehen in `docs/plugins.md`.

## 6a. Profile-Container (gerätefrei)

Der Button **Container** öffnet einen Dialog mit drei Bereichen. Er arbeitet ausschließlich mit
Dateien und den bereits geladenen Host-Modellen; es gibt keinen Sync-Button, keinen Gerätezugriff
und keinen Schreibpfad auf den Onboard-Speicher.

- **Diagnose** zeigt die hostseitige Historie aus `%APPDATA%\G19Control\diagnostics.json`, die
  3/10-Warnschwelle und die letzten Ereignisse. Relokalisierungen sind nur Hinweise; sie ändern
  weder Validierung noch Slot-Auswahl.
- **Datei / Import** öffnet ein 64-KiB-Abbild, zeigt Modus, Generation, Slots, Profile und
  Ressourcen und prüft den Import in ein temporäres Verzeichnis. `profiles.json`, `macros.json`
  und Layout-Dateien werden nicht berührt. „Medien übernehmen“ kopiert nur extrahierte Dateien
  nach `%APPDATA%\G19Control\resources` und lässt vorhandene Dateien stehen.
- **Export** baut aus den aktuellen Profilen, Makros und allen geladenen Layouts ein neues Abbild.
  PNGs werden auf 320 × 240 abgeleitet und eingebettet, GIFs als Animation übernommen, Videos
  bleiben standardmäßig extern. Der Dialog zeigt Modus, Größe, Ressourcen und Warnungen.
  Quelldateien und Layouts bleiben unverändert.

Das temporäre Prüfverzeichnis wird beim Schließen des Dialogs gelöscht. Der Dialog hat bewusst
keinen Sync-Button; der Onboard-Schreibpfad ist nur über die CLI und nur nach ausdrücklicher
Freigabe erreichbar (siehe 13, `containerprovision`).

## 7. Makros

Makro-Editor über den Knopf im Hauptfenster oder Tray → Makro-Editor.

### 7.1 Makro verwalten

- `Neu`, `Duplizieren`, `Löschen`, `Umbenennen` beziehen sich auf das links gewählte Makro.
- Jedes Makro hat eine Id (`K1`, `K2`, …), einen Namen, optional einen globalen Hotkey und die
  unten beschriebenen Wiedergabeoptionen.
- Änderungen werden über den Editor gespeichert; die Statuszeile meldet Fehler.

### 7.2 Schritte

`+ Schritt` fügt den im Dropdown gewählten Typ ein. Die Reihenfolge lässt sich mit ▲/▼ ändern;
`Duplizieren` und `Löschen` wirken auf den ausgewählten Schritt.

| Typ | Felder | Hinweis |
|---|---|---|
| Taste | Kombination, Haltezeit | Drücken + Loslassen in einem Schritt, z. B. `Ctrl+Alt+F5`, `A` |
| Taste drücken | Kombination | nur `KeyDown`; Loslassen und Haltezeit kommen in eigenen Schritten |
| Taste loslassen | Kombination | nur `KeyUp`; enthält die Kombination vom passenden `KeyDown` |
| Maus bewegen | X, Y | absolute Bildschirmkoordinaten (alle Monitore, physische Pixel) |
| Maustaste | Links/Rechts/Mitte | Klick (drücken + loslassen) an der aktuellen Position |
| Maustaste drücken | Links/Rechts/Mitte | nur `MouseButtonDown`, halten bis zum Loslassen |
| Maustaste loslassen | Links/Rechts/Mitte | nur `MouseButtonUp` |
| Mausrad | Delta | 120 = eine Raste hoch, −120 = runter |
| Pause | Millisekunden | exakte Wartezeit |
| Programm starten | Ziel, Argumente | nur vorhandene Programmdatei; keine Shell-Kommandos, Dokumente oder URLs |
| Auf Fenster warten | Titel/Prozess, Timeout | wartet, bis es existiert |
| Auf Farbe warten | Farbe, Toleranz, X/Y/Breite/Höhe, Timeout, „bis weg“ | Bereichsmittel gegen Rauschen |
| Wenn-Farbe | wie Farbe + Dann/Sonst | echte Verzweigung |
| Notiz | Text | wird nur angezeigt |

`Programm starten` akzeptiert seit dem Security-Audit nur ein konkretes, vorhandenes Programm mit
vollständigem Pfad; Argumente bleiben ein eigenes Feld. Platzhalter, `cmd /c …`, Dokumente und URLs
werden abgelehnt (`docs/macros.md`, `docs/KNOWN_ISSUES.md`). Der gerätefreie Befehl
`g19macro securitytest` prüft diese Regel.

`Wenn-Farbe` hat zwei Zweige. Der Editor zeigt sie eingerückt als „Dann“/„Sonst“; ein neuer
Schritt landet im ausgewählten Zweig. Timeout 0 = unbegrenzt; bei Ablauf bricht das Makro mit
einer Meldung ab.

Bei den getrennten Drück-/Loslass-Schritten ist die Haltezeit eine gewöhnliche `Pause` dazwischen
(z. B. `Taste drücken A` → `Pause 80 ms` → `Taste loslassen A`). Alle Schrittarten lassen sich
dabei frei mischen; Drücken und Loslassen werden nicht automatisch zugeordnet.

Für Mausposition und Farbe gibt es „3 s … aufnehmen“: Nach dem Klick hat man drei Sekunden, um
die Maus an die Zielstelle zu bringen; der Editor übernimmt Position bzw. Farbe unter dem Cursor.

### 7.3 Aufnehmen

1. Makro wählen oder `Neu` anlegen.
2. `● Aufnehmen`.
3. Tastatur/Maus benutzen.
4. **F9** oder `■ Aufnahme stoppen (F9)` beendet die Aufnahme.

Aufgezeichnet werden Tasten und Tastenkombinationen, Links/Rechts/Mitte-Klicks, Mausrad und
Bewegungen (absolute Koordinaten, auf ca. 60 Hz ausgedünnt). Aus jedem Drücken und Loslassen wird
ein eigener Schritt; die gemessene Haltezeit steht als `Pause` dazwischen. Pausen zwischen
Ereignissen bleiben erhalten. Klicks im Editor selbst werden ignoriert. Ist das Makro leer, wird
es gefüllt; sonst entsteht „Aufnahme HH:mm:ss“. Während der Aufnahme zeigt die Statuszeile die
Zahl der Eingaben und die letzte. Bei 0 Eingaben blockiert ein anderes Programm den Hook; Details
stehen im Rohprotokoll `recording.log`.

### 7.4 Abspielen

`▶ Abspielen`, eine G-Taste mit Makro-Aktion oder ein globaler Hotkey starten. „■ Stop“ beendet
jeden Lauf und lässt gedrückte Tasten/Maustasten los. Injizierte Eingaben werden während einer
Aufnahme ignoriert, damit sich ein Makro nicht selbst aufzeichnet.

Ob ein erneuter Auslöser stoppt oder neu startet, hängt von **Toggle** ab (siehe 7.5), nicht mehr
allein davon, ob gerade etwas läuft.

### 7.5 Wiedergabe einstellen

Im linken Bereich des Editors nach dem Hotkey:

- **Toggle** aktiviert (Standard): ein zweiter Auslöser stoppt das Makro.
- **Toggle** deaktiviert: ein zweiter Auslöser startet es von vorn. Ein anderes Makro ersetzt
  immer den laufenden Lauf.
- **Wiederholung**: `einmalig`, `x-mal` (Zahl daneben, 1–1000) oder `unbegrenzt` bis zum Stopp.
- **Folgemakro**: `(kein)` oder ein anderes Makro, das nach allen Wiederholungen startet. Das
  Folgemakro benutzt seine eigenen Einstellungen und kann selbst ein Folgemakro haben.
- **Kreiswarnung ignorieren**: nur nötig, wenn eine Kette zu einem schon gelaufenen Makro
  zurückkehrt. Beim Auswählen eines solchen Folgemakros fragt der Editor nach; ohne Bestätigung
  bleibt die alte Auswahl. Mit Ignorierung läuft die Kette, endet aber nach 128 Gliedern mit einer
  Meldung.

Danach `Wiedergabe übernehmen` klicken. Die Makro-Liste zeigt Toggle/Neustart, Wiederholung und
Folgemakro als Kurztext.

Grenzen: `SendInput` erreicht keine Spiele mit Raw Input/Kernel-Treibern und keine UAC-Dialoge.
Die Farberkennung liest per GDI; exklusives DirectX-Vollbild und DRM-Inhalte liefern dort Schwarz.

## 8. G-Tasten belegen

1. Im Bereich „G-Tasten“ eine Taste `G1`…`G12` wählen.
2. Aktion wählen: `Nichts`, `Makro`, `Tasten senden`, `Profil`, `Programm`, `Ebene`, `Karte`.
3. Ziel angeben (Makro aus der Liste, Tastenkombination, `Profil vor/zurück/<Nummer>`,
   Programmdatei + Argumente, Ebenenname + zeigen/verstecken/umschalten, Kartenziel).
4. Bei einer **Makro**-Aktion zusätzlich die Wiederholung wählen: `wie Makro` (Standard),
   `einmalig`, `x-mal` mit Zahl oder `unbegrenzt`. Sie überschreibt die Makro-Einstellung nur für
   diese G-Taste und nur für das erste Makro einer Kette.
5. `Zuweisen`. `Entfernen` macht die Taste frei und löscht auch ihre Wiederholoption.

Die G19 sendet ohne LGS zu G1–G12 parallel F1–F12. Bei einer **Makro**-Belegung wird genau diese
F-Taste unterdrückt, damit nicht Makro und F-Taste gleichzeitig auslösen. Ist die Taste leer oder
mit einer anderen Aktion belegt, bleibt die F-Taste erhalten (`docs/TESTING.md` 4.12).

Die Belegung gehört zum **aktiven Profil**. Die Statuszeile bestätigt die gespeicherte Aktion
und zeigt bei Bedarf `1×`, `3×` oder `∞`. Beim Drücken einer G-Taste wird sie sofort ausgeführt;
bei `Toggle` stoppt ein erneuter Druck, bei ausgeschaltetem Toggle startet er neu. `Ebene` wirkt
auf die gerade sichtbare Layout-Karte; `Karte` beendet eine laufende Spiegelung bzw. ein Video und
springt auf die Zielkarte.

Die acht LCD-Tasten des G19 (`OK`, `Menü`, `Zurück`, Einstellungen, vier Pfeile) melden sich
**nicht** als normale Tastatur-Usages, über Raw Input oder den Vendor-Report `0x02`. Seit
2026-11-19 liest G19Control sie direkt aus Interrupt-IN `0x81` des libusbK-gebundenen `MI_00`;
alle acht Tasten inklusive `Einstellungen` und Loslassen sind am Gerät gemessen
(`docs/TESTING.md` 4.11). Ein LCore-SDK-Kanal wird heute nicht mehr verwendet; die alten
SDK-Masken stammen aus der abgeschlossenen Erkennungsphase (`docs/TESTING.md` 4.2/4.6).

Diese Tasten steuern seit dieser Erweiterung auch die Video-Widgets der aktiven Karte (Abschnitt
11). Eine eigene LCD-Menünavigation im Sinne eines App-Menüs gibt es weiterhin nicht – die
Kartennavigation läuft über G-Tasten (`Karte`, `Ebene`) oder die Knöpfe im Hauptfenster
(`docs/KNOWN_ISSUES.md` 2.1b).

## 9. Globale Hotkeys

Im Makro-Editor: Hotkey-Feld, `Setzen`, `Hotkey entfernen`.

- Mindestens `Ctrl`, `Alt`, `Shift` oder `Win` ist Pflicht.
- Jede Kombination darf nur einmal vergeben sein.
- Ist sie von einem anderen Programm belegt, meldet die Statuszeile den Grund; das Makro bleibt
  gespeichert.
- F9 ist während einer Aufnahme reserviert.

## 10. Bildschirm oder Fenster auf dem LCD

1. Ziel wählen: einen **beliebigen angeschlossenen Monitor** (auch sekundär) oder ein Fenster aus
   der Liste (`Liste` aktualisiert).
2. Bilder/s: 5, 10, 15, 20, 24, 25, 30, 50 oder 60 (Standard 10).
3. Verfahren: `Automatisch`, `GDI`, `Desktop Duplication`.
4. Für Fenster optional `Ziel-Fenster neben den Bildschirm parken`.
5. `Start`, zum Beenden `Stop`.

Bedeutung der Verfahren:

| Verfahren | Geeignet für |
|---|---|
| Automatisch | Alltag: GDI für normale Fenster, DXGI automatisch bei schwarzem/leerem Bild |
| GDI | normale Fenster und einzelne Monitore; minimiert nur, wenn das Programm sich selbst neu zeichnet |
| Desktop Duplication | GPU-/DirectX-Fenster, exklusives Vollbild, jeder Monitor; nicht für minimierte Fenster |

Statuszeile: `läuft · GDI · 123 Bilder · Quelle 1920×1080` oder mit Fehlergrund. Ein minimiertes
Fenster, das nicht neu zeichnet, behält das letzte Bild; die App fällt nicht auf die Uhr zurück.
Ein ganzer Bildschirm gibt nach anhaltendem Fehlschlag auf, ein Fenster läuft weiter.

**Minimierte Fenster** sind die einzige echte Lücke: Windows stellt einem normalen Prozess keinen
Inhalt mehr bereit, wenn ein Fenster minimiert ist und das Programm kein `PrintWindow` unterstützt.
Der Haken `Ziel-Fenster neben den Bildschirm parken` verschiebt das Fenster stattdessen knapp
außerhalb des Desktops – es malt weiter, ist aber nicht mehr sichtbar. Beim `Stop` (und beim
Schließen) springt es an seine alte Position zurück. Sauber wäre ein virtueller Monitor (IddCx);
der ist bewusst nicht Teil dieses Projekts, weil er einen Kernel-Treiber und Signierung bräuchte.

**Änderungen am Desktop und Energiezustand:** Auflösungs-/Monitorwechsel bauen die Aufnahme
sofort neu auf (`Bildschirm geändert · Aufnahme wird neu aufgebaut`); Sperrbildschirm,
Benutzerwechsel und Standby stoßen keinen sofortigen Neuaufbau an. Beim Sperren/Schlafen
wird die Aufnahme pausiert und das DXGI-Objekt freigegeben; vor dem Schlafen schließt die App
zusätzlich LCD-Pumpe und Gerätehandles. Nach dem Aufwachen wartet sie 2,5 s (nach dem Entsperren
3 s) und baut die Duplication genau einmal neu auf. Das entschärft den am 2026-11-16
beobachteten Rechner-Neustart; am 2026-11-19 mit P19/P34 je 3× bestanden (`docs/TESTING.md`
4.9). Nach Standby/Replug startet
dieselbe Spiegelung neu, sofern das Fenster noch offen ist. Ist es geschlossen, bleibt das letzte
LCD-Bild stehen und die Aufnahme endet.

## 11. Video auf dem LCD

1. `Datei` wählen (`.mp4`, `.mkv`, `.avi`, `.wmv`, `.mov`, `.m4v`, alle Dateien).
2. `Bilder/s`: 5, 10, 15, 20, 24, 25, 30, 50 oder 60 (Standard 30).
3. `Wiederholen` optional.
4. `Start`, zum Beenden `Stop`.

Media Foundation dekodiert die Videospur und skaliert auf 320 × 240. **Der dedizierte Videomodius
ist nicht stumm**: Mit `Ton auf Host` läuft die Tonspur über das Windows-Standardausgabegerät,
und `Lautstärke` steuert diese Ausgabe; Video-Widgets haben zusätzlich ihren eigenen Tonpfad. Die
Wiedergabe folgt den Zeitstempeln der Datei: Die gewählte Bildrate ist eine
Obergrenze, eine 24-fps-Datei bleibt 24 fps, eine 60-fps-Datei wird bei Ziel 30 ausgedünnt, und
die Laufzeit bleibt in Echtzeit. Die Statuszeile zeigt Zielrate, gemessene Rate und Bildzahl.
Getestet sind H.264/MP4 und Xvid/AVI; andere Formate hängen von den installierten
Windows-Decodern ab. Am Dateiende ohne Wiederholen bleibt das letzte Bild stehen. Video und
Spiegelung schließen sich aus. Nach einem Reconnect wird dasselbe Video erneut gestartet, wenn
die Datei noch existiert.

Video-Widgets und Video-Ebenenhintergründe haben dieselbe Bildrate als eigenes Feld im
LCD-Editor. Die Karte läuft dann mit der höchsten benötigten Rate (max. 30 fps); Karten ohne
Animation bleiben beim Sekundentakt und kosten keine Rechenzeit.

### 11.1 Video-Widgets mit LCD-Tasten und Host-Audio

Auf der gerade angezeigten Karte steuern die LCD-Tasten das **erste sichtbare Video-Widget mit
gültigem Pfad** in Layout-Reihenfolge. Gibt es kein solches Widget, tun die Tasten nichts.

| LCD-Taste | Aktion | im Seek-Modus |
|---|---|---|
| `OK` | Play/Pause | Play/Pause |
| `Zurück` | Stopp, Seek-Modus und Anzeige zurücksetzen | Stopp |
| `◀` / `▶` | vorheriges / nächstes Video | Sprung um den Seek-Schritt zurück/vor |
| `▲` / `▼` | Lautstärke +5 % / −5 % | gleich |
| `Menü` | Seek-Modus an/aus | Seek-Modus an/aus |
| `Einstellungen` | aktuelle OSD-Ansicht einblenden (Release Video/3 s, Debug Auswahl) | aktuelle OSD-Ansicht einblenden |

**Gehaltene Tasten wiederholen:** Das G19 meldet nur den ersten Tastendruck und während des
Haltens keine weiteren Reports. `▲`/`▼` ändern die Lautstärke deshalb lokal weiter – erste
Wiederholung nach ~0,4 s, danach alle ~0,12 s. `◀`/`▶` wiederholen den Sprung nur, wenn sie
gerade tatsächlich seek: bei der direkten Datei immer, im Layout nur im Seek-Modus. `OK`,
`Zurück`, `Menü` und `Einstellungen` bleiben Einmalaktionen. Das Loslassen der Taste beendet
die Wiederholung sofort.

**Dauerseek:** Während einer gehaltenen Vorwärtstaste verwirft der Decoder Rohsamples, statt bei
jedem Puls neu zu flushen; die Sprünge laufen deshalb auch über Stellen hinweg, an denen der
Seek-Index einer Datei nicht mehr greift. Nach einem harten Sprung werden dunkle Bilder kurz
zurückgehalten; die Widget-Session veröffentlicht Bilder aus einem Ringpuffer, damit beim Kopieren
kein halb überschriebenes Bild auf dem LCD erscheint. Der Ton folgt dem Bild (bei gehaltenen
Sprüngen einmal nach dem Landen). Hält man `▼` lange, sinkt die Lautstärke bis 0; beim Loslassen
wird ein kurz durchprellendes `LcdOk` nicht als Play/Pause gewertet.

**Das OSD erscheint bei Aktionen**, auch ohne geöffneten LCD-Editor und über der direkten Video-
oder Bildschirmspiegel-Wiedergabe, und **verschwindet nach 3 s wieder vollständig**. Auf einer
reinen Plugin-Karte wird es nicht gezeichnet; dort ist das LCD erst wieder frei, wenn eine
Layout-Karte oder ein laufendes Video/Spiegelbild aktiv ist.

Im Release ist die Quelle fest auf **Video (sonst Windows)**: bei einem aktiven Video-Widget oder
einer laufenden direkten Datei erscheint deren Lautstärke, ansonsten die Windows-Lautstärke. Es gibt
dort weder eine Quellenauswahl noch einen Dauerregler; ältere Profile und Debug-Overrides werden
beim Laden auf Video/3 s migriert. Im Debug-Build bleiben `OSD-Quelle` und `Einblendung` in der Karte
`Anzeige` änderbar und werden in `profiles.json` gespeichert; ungültige Quellen werden verworfen und
die Dauer auf 0,6–10 s begrenzt. Die LCD-Taste **Einstellungen** wechselt nicht die Quelle, sondern
blendet die aktuelle Ansicht ein: im Release Video/3 s, im Debug die gewählte Quelle und Dauer.
Eine LCD-Aktion zeigt Symbol (▶/⏸/⏹, Lautsprecher, Pfeile, Zielname, Seek-Zustand) und Tastenlabel;
danach ist das LCD wieder frei. Ein erneuter Tastendruck ersetzt die Aktion, statt sie zu stapeln.

Im LCD-Editor lassen sich **Overlay-X/Y/Breite/Höhe** (320×240-Pixel) festlegen: alle vier Werte
`-1` = automatisch (globaler unterer Streifen). Ist eine Geometrie gesetzt, hat sie **Vorrang** und
die Einblendung erscheint an der festgelegten Stelle in der festgelegten Größe. Unvollständige
oder ungültige Werte werden auf ein gültiges Rechteck innerhalb des Displays ergänzt/geklemmt.
Es gibt keinen roten Rahmen und keine „LCD"-Beschriftung mehr.

**Windows-Medientasten** (Lautstärke hoch/runter, Mute, Play/Pause, Stopp, Vor/Zurück) aktivieren
dasselbe OSD. Sie werden an Windows durchgereicht, behalten also ihre eigentliche Funktion, und
steuern zusätzlich die Wiedergabe: läuft die direkt gewählte Datei, wirken Pause/Weiter und ein
10-s-Sprung auf sie, sonst auf das aktive Video-Widget. Falls eine Tastatur die Tasten nur als
`WM_APPCOMMAND` meldet, werden auch diese Nachrichten ausgewertet. Im Tastenprotokoll des
Hauptfensters erscheinen zur Diagnose `HOOK VK=0x… scan=0x…` bzw. `APPCOMMAND cmd=…`.

Der Haken **Ton auf Host wiedergeben** im Video-Widget-Editor schaltet Audio für genau dieses
Widget ein (Standard aus). Auch wenn mehrere Widgets ihn gesetzt haben, gibt immer nur das aktive
Steuerziel Ton aus; beim Wechsel wird der vorherige Ausgang zuerst beendet. `Lautstärke` (0–100 %,
0 = stumm) und der `Seek-Schritt` (1–60 s, Standard 10) liegen im Layout bzw. Widget und werden
gespeichert. Die Lautstärke wird sofort im Widget und im sichtbaren Editor-Slider aktualisiert und
erst nach dem letzten Tastendruck (~0,7 s) auf die Platte geschrieben. Der Ton läuft über die
Standard-Audioausgabe von Windows; die Systemlautstärke selbst wird nicht verändert.

Die direkte Dateiwiedergabe aus Abschnitt 11 kann über **Ton auf Host** ebenfalls auf dem PC ausgegeben
werden; Haken und Regler wirken auch während der laufenden Wiedergabe sofort. Die Ausgabe ist
exklusiv zur Widget-Audioausgabe, damit nie zwei Tonspuren gleichzeitig laufen. Die stummen
Video-Hintergründe von Ebenen bleiben unverändert.

## 12. Infobereich und Autostart

- Das Symbol im Infobereich bietet: Fenster öffnen, Makro-Editor, „Mit Windows starten“,
  Beenden.
- `Mit Windows starten` setzt/entfernt `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`,
  Wert `G19Control`. Kein Dienst, keine Adminrechte.
- Das Schließen des Fensters beendet die App; das Tray-Symbol verschwindet.

## 13. Diagnosewerkzeuge

Alle Tools liegen in den jeweiligen `bin\Release\net10.0-windows`-Ordnern. Ausgaben der
WPF-App (`g19control.exe`) erscheinen bei `--render`/`--plugins` nur, wenn sie umgeleitet werden
(z. B. `| Out-String`).

### g19hid – nur noch Diagnose

```powershell
g19hid list                          # HID-Collections (C228/C229), read-only
g19hid features [--all-ids]          # Feature-Reports lesen, read-only
g19hid keys                          # G-/M-Tasten live (Vendor-Report 0x02)
g19hid vk                            # normale Tastaturtasten (Low-Level-Hook)
g19hid rawin --seconds 60            # Raw Input aller HID-Tastaturen
g19hid watch --seconds 15            # Änderungen der M-LED-Maske
```

`setfeature 07 00FF00 --pid C229` und `setfeature 05 20 --pid C229` schreiben direkt Hardware
(Backlight bzw. M3-LED) und sind nur mit ausdrücklicher Freigabe sinnvoll; die Bedeutung der
Reports steht in `docs/TESTING.md`. `vk` installiert einen Low-Level-Hook, zeigt
Virtual-Key und Scan-Code und beendet sich mit `--seconds` von selbst. Die LCD-Tasten melden sich
nicht über `vk`, sondern direkt aus Interrupt-IN `0x81` von `C229 MI_00`.

**Historisch (abgeschlossene Erkennungsphase, heute kein Schritt der Inbetriebnahme):**
`g19hid lcdkeys --seconds 60` (SDK-Kanal über LCore), `g19hid winusb`/`winusbopen` (alter
`0x83`-Tastenpfad bei aktivem WinUSB-Binding) und `g19hid pages --count 300 --pid C229`
(Onboard-Seiten lesen; `--start` setzte nur den Lesezeiger über Feature `0x04 02 <page> 00`).
Heute liest die App die Tasten ohne LCore, `MI_01` läuft über `HidUsb`, und für den Onboard-Speicher
wird `g19macro containerread` bevorzugt.

### g19lcd – aktuell

```powershell
g19lcd info                          # Geräteidentität des LCD-Knotens
g19lcd libusbk list                  # libusbK-Geräte, read-only
g19lcd libusbk info                  # G19-LCD öffnen/claimen, kein Transfer
g19lcd libusbk descriptors           # USB-Deskriptoren von MI_00, read-only
g19lcd libusbk lcdkeys --verify      # gemessene 0x81-Pakete durch den Dekoder schicken
g19lcd libusbk lcdkeys --out FILE    # rohe 0x81-Navigationstasten protokollieren
```

**Historisch:** `g19lcd push`, `write`, `stream` und `brightness` schreiben direkt Hardware und
wurden für die Protokollanalyse genutzt. Teilframes setzen das Display zurück; für diese Befehle
muss die App das Interface freigegeben haben (sonst Win32 183). Ohne ausdrückliche Freigabe nicht
verwenden.

### g19macro

```powershell
g19macro selftest                    # kompletter Engine-Selbsttest
g19macro recordtest                  # Recorder mit synthetischen Eingaben
g19macro diag                        # DPI/GDI/Bildschirmdiagnose
g19macro sample 100 100 40 40        # Durchschnittsfarbe eines Bereichs
g19macro keys Ctrl+Alt+F5            # Kombination senden
g19macro list                        # Makros aus macros.json
g19macro play K1                     # Makro abspielen
g19macro grab bild.png               # Hauptbildschirm wie auf dem LCD
g19macro grab fenster.png "Notepad"  # einzelnes Fenster
g19macro dup                         # Desktop Duplication prüfen
g19macro video film.mp4              # erstes Videobild dekodieren
g19macro video film.mp4 --play 10    # 10 s Medienzeit in Echtzeit messen (Bildrate)
g19macro video film.mp4 --play 10 --fps 15   # andere Zielrate prüfen
g19macro seektest DATEI --seconds 10  # Dauer und Zielposition eines Sprungs messen
g19macro seektest DATEI --hold 6      # sechs schnelle Sprünge wie eine gehaltene Taste
                                      # meldet Position, neue Bilder und dunkle Proben je Puls
g19macro seekprobe DATEI --seconds 2.5 --hold 8
                                      # Rohsprünge ohne Session/LCD: Ziel, echte Landung,
                                      # dunkle Folgebilder (Seek-Index-Diagnose)
g19macro sessiontest DATEI --seconds 2 # Bildwechsel im gesteuerten Widget-Pfad zählen
g19macro audiocheck DATEI             # Audio-Spur und waveOut-Ausgabe prüfen
g19macro containertest               # Profile-Container v1 headless prüfen
g19macro containerread [ziel.bin]    # 64 KiB Onboard-Speicher nur lesen und sichern
g19macro containerexport [ziel.bin]  # Host-Modelle als Container-Abbild schreiben
g19macro containerprovision abbild.bin [--apply] [--recovery pfad.bin]
                                     # Erstinbetriebnahme; Standard ist Trockenlauf
```

`containerexport` und `containerread` ändern weder `profiles.json`, `macros.json` noch Layouts.
`containerprovision` schreibt nur, wenn noch kein gültiger Container existiert, und legt vor dem
ersten Schreibzugriff eine bytegenaue 64-KiB-Sicherung an. Ohne `--apply` läuft die vollständige
Zustandsmaschine gegen den zuvor gelesenen Geräteinhalt, ohne zu schreiben. `--recovery` legt den
Pfad der Sicherung fest. Ein bestehender gültiger Container wird nie überschrieben.

`selftest` und `recordtest` senden echte Eingaben und dürfen nicht parallel zu einer Aufnahme
laufen.

### g19control headless

```powershell
g19control.exe --render layout.json [out.png]
g19control.exe --plugins [ausgabeordner]
```

`--render` gibt eine Pixelstatistik aus und liefert Exitcode 1 bei unlesbarem oder einfarbigem
Layout. `--plugins` listet Plugins, rendert optional jede Karte als PNG und liefert Exitcode 1
bei Ladefehlern.

## 14. Dateien und Backup

| Datei | Sichern? | Inhalt |
|---|---|---|
| `profiles.json` | ja | Profile, Farben, LCD-/Tasten-Helligkeit, G-Tasten, Wiederholung pro Belegung, LED-Zeiten |
| `macros.json` | ja | Makros, Schritte, Hotkeys, Toggle/Wiederholung/Folgemakro |
| `lcd\*.json` | ja | Layouts |
| `lcd\images\*` | ja | Bilder für Layouts |
| `plugins\<Name>\plugin.json`, `plugins\<Name>\*.dll` | ja | eigene C#-Plugins samt nativer Abhängigkeiten |
| `plugins\*.py`, `plugins\*.py.json` | ja | eigene Python-Plugins im Stamm |
| `plugin-data\*` | ja | Zustandsdaten der Plugins, nicht deren Installationsordner |
| `recording.log` | nein | Diagnose der letzten Aufnahme |

Backup: App schließen, den Ordner `%APPDATA%\G19Control` kopieren. Wiederherstellung: Ordner
zurückkopieren, App starten. Kaputte Profil-/Makrodateien werden beim Start nach `.bak`
verschoben; dann greifen Standardwerte.

## 15. Verhalten bei Verbindungsverlust

Die App erkennt Standby (`PowerModeChanged`), gezogenes Kabel, HID-Fehler und einen
verschwundenen LCD-Knoten. Vor dem Schlafen schließt sie Gerät, LCD-Pumpe und Aufnahme und wird
vollständig passiv; nach dem Aufwachen verbindet sie sich nach 2,5 s selbst neu (Watchdog alle
3 s), stellt Farbe, LCD-Helligkeit und M-LEDs wieder her und setzt Spiegelung/Video fort. `MI_01`
bleibt dabei auf `HidUsb`; ein WinUSB-Binding ist nicht nötig. Dauert es länger, hilft
`Neu verbinden`. Startet
LGS erneut, wird es ohne Haken vollständig beendet; der SDK-Modus mit nur beendeten Applets
gehört der Vergangenheit an. G HUB bleibt unberührt;
`RestartLCore` und `LCore` werden dagegen mit beendet. Ist das Beenden nicht möglich,
meldet die Statuszeile den Grund.

Weiter: `docs/plugins.md` (Layouts/Plugins), `docs/macros.md` (Makroformat im Detail),
`docs/KNOWN_ISSUES.md`.
