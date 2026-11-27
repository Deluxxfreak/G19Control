# Makros, G-Tasten und Hotkeys

Stand: 2026-11-20. Alle Pfade relativ zu `%APPDATA%\G19Control`.

**Hinweis zur 1.0-Quellveröffentlichung:** Verweise auf Entwicklungsdokumente oder Diagnose-CLIs,
die nicht in diesem Baum enthalten sind, bezeichnen historisches Material und sind nicht Teil der
veröffentlichten 1.0-Quellen.

## Dateien

| Datei | Inhalt |
|---|---|
| `profiles.json` | Profile, Farben, LCD-/Tasten-Helligkeit, M-LED-Zeiten, G-Tasten-Belegung pro Profil (`Actions`) und strukturierte Wiederholoptionen pro Belegung (`MacroBindings`) |
| `macros.json` | Makro-Bibliothek (`Macros`) mit allen Schritten, Verzweigungen, globalen Hotkeys und Wiedergabeoptionen |

Beide Dateien werden beim Speichern vollständig neu geschrieben (temporäre Datei + Austausch), damit
ein Absturz keine halbe Datei hinterlässt. Ist eine Datei kaputt, wird sie nach `<name>.bak`
verschoben und die App startet mit leeren Standardwerten weiter.

## Schritttypen

| Typ | Feld(er) | Bedeutung |
|---|---|---|
| `Key` | `Keys`, `HoldMs` | Tastenkombination als ein Schritt senden (drücken + loslassen), z. B. `Ctrl+Alt+F5`, `A`, `Strg+Umschalt+Pos1` |
| `KeyDown` | `Keys` | Tastenkombination **drücken** und halten; das Loslassen ist ein eigener Schritt |
| `KeyUp` | `Keys` | Tastenkombination **loslassen**; `Keys` enthält die Kombination vom `KeyDown` |
| `MouseMove` | `X`, `Y` | absolute Bildschirmposition (alle Monitore, physische Pixel) |
| `MouseButton` | `Button` | Links/Rechts/Mitte als ein Schritt klicken (drücken + loslassen) |
| `MouseButtonDown` | `Button` | Maustaste **drücken** und halten; das Loslassen ist ein eigener Schritt |
| `MouseButtonUp` | `Button` | Maustaste **loslassen** |
| `MouseWheel` | `WheelDelta` | 120 = eine Raste nach oben, −120 = nach unten |
| `Delay` | `DelayMs` | exakte Pause |
| `Launch` | `Target`, `Arguments` | vorhandene Programmdatei mit vollständigem Pfad starten; Argumente bleiben getrennt |
| `WaitWindow` | `Match`, `TimeoutMs` | warten, bis ein Fenstertitel oder Prozessname existiert |
| `WaitColor` | `Color`, `Tolerance`, `X`, `Y`, `Width`, `Height`, `TimeoutMs`, `Inverted` | warten, bis eine Farbe im Bereich erscheint (`Inverted` = bis sie verschwindet) |
| `IfColor` | wie `WaitColor` + `Then`/`Else` | Verzweigung: Farbe (nicht) vorhanden → `Then`, sonst `Else` |
| `Comment` | `Keys` | Notiz, wird nur angezeigt |

`Target` wird vor dem Start über `LaunchTarget.TryValidate` geprüft: Leerwerte, relative Namen,
Platzhalter/NUL und nicht vorhandene Dateien werden abgelehnt; Shell-Kommandos wie
`cmd /c calc.exe` sind damit nicht mehr als Programmziel möglich. Das Dokumentieren von URLs oder
Dokumenten als Startziel ist nicht mehr zulässig. Der neue, gerätefreie Befehl
`g19macro securitytest` prüft diese Regeln (7/7); Details stehen in `docs/KNOWN_ISSUES.md`.

`Color` ist `RRGGBB` ohne `#`. `Tolerance` ist die erlaubte Abweichung **pro Kanal** (0–255).
`Width`/`Height` = 1 prüft genau einen Pixel, größere Werte mitteln den Bereich (nützlich gegen
Antialiasing und Bildrauschen). `TimeoutMs = 0` heißt unbegrenzt; bei Ablauf bricht das Makro mit
einer Meldung ab, statt still weiterzulaufen.

Verzweigungen sind Listen von Schritten (`Then`/`Else`). Der Editor zeigt sie als eingerückte
Zeilen „Dann“/„Sonst“; ein neuer Schritt landet im ausgewählten Zweig.

### Getrennte Drück- und Loslass-Ereignisse

`KeyDown`/`KeyUp` und `MouseButtonDown`/`MouseButtonUp` sind eigenständige Schritte. Die
Haltezeit ist kein Feld am Drück-Schritt, sondern eine **Pause** dazwischen:

```text
Taste ↓: A
Pause 72 ms
Taste ↑: A
```

Die Aufnahme schreibt beim Loslassen die exakt gemessene Zeit als `Delay`-Schritt (1 ms Auflösung,
höchstens 60 000 ms). Der Wert ist danach ganz normal editierbar. `KeyDown` sendet die Modifikatoren
und die Taste, `KeyUp` löst sie in umgekehrter Reihenfolge wieder; `Keys` ist dabei der
**Schnappschuss der Kombination vom Drücken** (z. B. `Ctrl+Shift+F5`). Spätere Änderungen der
tatsächlichen Tastatur beeinflussen das Loslassen nicht.

Die neuen Schritte sind frei mit allen anderen kombinierbar: Zwischen Drücken und Loslassen können
Mausbewegungen, Pausen, Fenster-/Farbwarten und Verzweigungen stehen; die Reihenfolge in der Liste
ist die Ausführungsreihenfolge. Es gibt keine automatische Paarung – wer `KeyDown` alleine
einfügt, muss auch ein passendes `KeyUp` einfügen. Beim Abbrechen oder normalen Ende gibt der
Player gedrückte Tasten und Maustasten frei, damit nichts hängen bleibt.

Die Schritte `Key` und `MouseButton` bleiben als kombinierte Drück+Loslass-Schritte erhalten
(Haltezeit dort weiterhin `HoldMs`). Neue Typen werden **angehängt**, weil `macros.json` Enums als
Zahlen speichert und bestehende Werte dadurch stabil bleiben.

## Aufnehmen

1. Makro-Editor öffnen, links ein leeres Makro anlegen oder ein bestehendes wählen.
2. „● Aufnehmen“ – ab jetzt werden Tastatur und Maus systemweit mitgeschnitten.
3. Mit **F9** oder dem Knopf beenden. F9 selbst wird verschluckt und landet nicht im Makro.

Aufgezeichnet werden Tastendrücke und -loslassen (inkl. Modifikatoren), Links/Rechts/Mitte-Klicks
und -Loslassen, das Mausrad und Mausbewegungen in absoluten Bildschirmkoordinaten. Aus jedem
Drücken wird ein `KeyDown`/`MouseButtonDown`, aus jedem Loslassen ein `KeyUp`/`MouseButtonUp`;
dazwischen steht die gemessene Haltezeit als `Delay`-Schritt. Bewegungen werden auf ~60 Hz
ausgedünnt, damit keine zehntausenden Zwischenschritte entstehen; die Pausen zwischen den
Ereignissen bleiben erhalten. Tastatur-Auto-Repeat erzeugt nur einen Drück-Schritt pro physischem
Druck. Mausereignisse im Makro-Editor selbst (Knopf „Stop“, Liste, Felder) werden ignoriert, damit
das Beenden der Aufnahme nicht als Klick im Makro landet.

Ist das aktuelle Makro leer, füllt die Aufnahme es. Andernfalls entsteht ein neues Makro
„Aufnahme HH:mm:ss“, damit nichts überschrieben wird.

Während der Aufnahme zeigt der Editor live, wie viele Eingaben ankommen und welche zuletzt
(`Aufnahme läuft · 14 Eingaben (zuletzt: A ↓) · F9 beendet sie.`). Bleibt der Zähler auf 0, kommt
am Hook nichts an – dann blockiert ein anderes Programm die Tastatur. Zusätzlich schreibt jede
Aufnahme ein Rohprotokoll nach `%APPDATA%\G19Control\recording.log` (jede Taste mit
`injected=ja/nein`), damit sich so etwas hinterher nachweisen lässt.

Modifikatortasten allein (Strg, Shift, Alt) ergeben keinen Schritt – sie zählen nur als Teil der
nächsten Kombination, z. B. `Ctrl+Shift+F5`. Die Windowstaste allein wird als eigenes
`KeyDown`/`KeyUp`-Paar aufgenommen; wird sie für eine andere Taste gehalten (`Win+E`), steckt sie
nur in deren Kombination und erzeugt keinen zweiten Win-Schritt.

> Hinweis: `LLKHF_INJECTED` ist bei der Tastatur `0x10`, bei der Maus `0x01`. Mit dem falschen
> Wert (`0x01`) galten alle *erweiterten* Tasten – Win, Pfeile, Ziffernblock, Medien – als
> injiziert und wurden während der Aufnahme verworfen.

Der komplette Hook-Pfad ist unter Windows automatisiert geprüft: `g19macro recordtest` schickt
synthetische Tastatur- und Mausereignisse durch dieselben Low-Level-Hooks und vergleicht sie mit
dem erwarteten Makro (aktuell 16/16 Prüfungen: Buchstabe, Modifikator-Kombination, Klick,
Win-Sonderfall, gemessene Haltezeiten, keine alten kombinierten Schritte). Damit lässt sich ein
Defekt unterscheiden: schlägt `recordtest` fehl, liegt es am Hook; läuft es grün und die echte
Aufnahme bleibt leer, blockiert ein anderes Programm die Eingabe (dann steht das im Rohprotokoll).

## Abspielen

- „▶ Abspielen“ im Editor, G-Taste mit Aktion `Makro …`, globaler Hotkey oder `g19macro play K1`.
- Ohne LGS sendet die G19 zu G1–G12 parallel F1–F12. Liegt auf der G-Taste ein Makro, wird genau
  diese F-Taste unterdrückt, damit nicht beides gleichzeitig auslöst. Bei leerer Belegung bleibt die
  F-Taste aktiv; ein Makro kann F-Tasten weiterhin selbst senden (`docs/TESTING.md` 4.12).
- „■ Stop“ bricht einen Lauf jederzeit ab. Der Player gibt die von diesem Lauf gehaltenen Tasten
  und Maustasten im `finally` frei – auch bei Wiederholung, Kette und Abbruch mitten in einer
  Pause. Das ist codeintern und per Selbsttest belegt; die Geräteprüfung M4 ist nicht bestanden
  und bleibt offen (`docs/KNOWN_ISSUES.md` 2.21).
- Während der Aufnahme werden injizierte Eingaben ignoriert (`LLKHF_INJECTED`), ein Makro kann sich
  also nicht selbst aufnehmen.

### Wiedergabeoptionen pro Makro

Im Makro-Editor links unter **Wiedergabe** werden die Einstellungen mit „Wiedergabe übernehmen“
gespeichert. Sie liegen direkt am Makro in `macros.json`:

| Feld | Werte | Bedeutung |
|---|---|---|
| `Toggle` | `true` / `false` | `true` (Standard): zweiter Auslöser stoppt den Lauf. `false`: zweiter Auslöser beendet den alten Lauf und startet von vorn. |
| `RepeatMode` | `0` = `Once`, `1` = `Times`, `2` = `Unlimited` | Wie oft die Schritte laufen, bevor ein Folgemakro startet. |
| `RepeatCount` | 1–1000 | Anzahl nur bei `Times`; andere Modi ignorieren den Wert. |
| `NextMacroId` | Id oder `null` | Makro, das nach Abschluss (inklusive Wiederholungen) startet. Es nutzt seine **eigenen** Wiedergabeoptionen. |
| `IgnoreCycleWarning` | `true` / `false` | Erlaubt eine Kette, die zu einem bereits gelaufenen Makro zurückkehrt. |

Wird ein Folgemakro gewählt, prüft der Editor die Kette. Bei einem Kreis (z. B. `A → B → A`)
erscheint eine Warnung. Nur nach ausdrücklicher Bestätigung wird `IgnoreCycleWarning` gesetzt;
andernfalls bleibt die alte Auswahl erhalten. Startet die Kette dennoch mit einem unignorierten
Kreis (etwa durch Handbearbeitung der JSON), lehnt der Player den Start mit einer Meldung ab.
Ignorierte Kreise laufen, werden aber nach **128 Kettengliedern** mit einer Fehlermeldung
gestoppt. Im Codepfad bleibt die Wiedergabe damit über „Stop“ bzw. den Toggle-Auslöser beendbar;
die Geräteabnahme M4 bleibt offen.

Alte Makrodateien ohne diese Felder laden unverändert: `Toggle = true`, `RepeatMode = Once`,
`RepeatCount = 1`, kein Folgemakro, keine Ignorierung.

## G-Tasten

Pro Profil frei belegbar, gespeichert als Text in `profiles.json`:

| Text | Wirkung |
|---|---|
| `macro:K1` | Makro `K1` abspielen |
| `key:Ctrl+Alt+F5` | Tastenkombination senden |
| `profile:next` / `profile:prev` | Profil wechseln |
| `profile:3` | Profil Nummer 3 aktivieren |
| `app:"C:\Pfad\Tool.exe" --arg` | vorhandene Programmdatei starten (Anführungszeichen bei Leerzeichen, keine Shell-Kommandos/Platzhalter) |
| `layer:toggle:Details` / `layer:show:Details` / `layer:hide:Details` | Ebene der sichtbaren Layout-Seite umschalten/zeigen/verstecken |
| `page:next` / `page:prev` / `page:3` | LCD-Seite wechseln (beendet Spiegelung/Video) |
| *leer* | Taste tut nichts |

Zusätzlich zur Aktion speichert `profiles.json` pro G-Taste ein eigenes Feld. Der Text in
`Actions` bleibt unverändert lesbar; die Wiederholung steht strukturiert in `MacroBindings`:

```json
"Actions": { "G1": "macro:K1" },
"MacroBindings": {
  "G1": { "RepeatMode": 2, "RepeatCount": 3 }
}
```

`RepeatMode` dort: `0` = Einstellung des Makros verwenden, `1` = einmalig, `2` = x-mal,
`3` = unbegrenzt. `RepeatCount` gilt nur für `2`. Der Wert der G-Taste hat Vorrang vor der
Makro-Einstellung, aber nur für das zuerst ausgelöste Makro; Folgemakros nutzen ihre eigenen
Einstellungen. Hotkeys und der Editor-Button verwenden immer die Makro-Einstellung. Wird eine
Belegung entfernt oder eine andere Aktion gewählt, verschwindet auch der zugehörige
`MacroBindings`-Eintrag. Alte Profile ohne `MacroBindings` laufen mit `RepeatMode = 0`.

Die Belegung gehört zum Profil: M1 kann G1 mit einem Makro belegen, M3 dieselbe Taste mit etwas
anderem. Die G-Tasten-Events kommen aus Report `0x02`; nach dem WinUSB-Binding auf `MI_01`
über Interrupt-IN `0x83`, davor über die HID-Vendor-Collection (siehe `protocol-notes.md`,
`docs/TESTING.md` 4.7.2).

## Globale Hotkeys

Jedes Makro kann einen Hotkey haben (`Ctrl+Alt+1`, `Strg+Umschalt+F12`, …). Bedingungen:

- mindestens `Ctrl`, `Alt`, `Shift` oder `Win`,
- jede Kombination nur einmal,
- Registrierung über `RegisterHotKey` auf einem Message-Only-Fenster; scheitert sie (z. B. von
  einem anderen Programm belegt), steht der Grund in der Statuszeile des Hauptfensters.

F9 ist während der Aufnahme reserviert.

## Koordinaten und DPI

Die App ist **Per-Monitor-V2-DPI-bewusst** (`DpiAwareness.Enable()`, vor dem ersten Fenster). Damit
gelten für Aufnahme, Farberkennung und `SendInput` dieselben physischen Pixel – auch bei mehreren
Monitoren mit unterschiedlicher Skalierung. Wird die DPI-Awareness entfernt, verschieben sich
Makros auf skalierten Monitoren und die Farberkennung liest die falsche Stelle.

## Grenzen

- Nur was `SendInput` kann: keine Spiele mit Raw Input/Kernel-Treibern, keine UAC-Dialoge.
- Die Farberkennung in Makros liest den Desktop per GDI. Exklusives DirectX-Vollbild und
  geschützte Inhalte (DRM) liefern dort Schwarz; für die LCD-Spiegelung gibt es inzwischen den
  Desktop-Duplication-Fallback, die Makro-Farberkennung nutzt ihn noch nicht.
- Aufgenommene Makros enthalten keine Fensterbezüge; für „warte auf Fenster“ gibt es den
  eigenen Schritttyp.
- `KeyUp` verwendet die Kombination vom zugehörigen `KeyDown`. Werden zwischen Drücken und
  Loslassen Modifikatoren für andere Schritte geändert, löst das `KeyUp` die Modifikatoren des
  gespeicherten Chords – nicht den aktuellen Tastaturzustand.

## Selbsttest

```powershell
g19macro selftest      # 196 Prüfungen: Tasten, Aktionen, Speicher, Wiedergabe/Ketten, Layouts, Video, OSD, Farbrad-BGRA (headless)
g19macro recordtest    # 16 Prüfungen: Hook-Pfad und gemessene Haltezeiten
g19macro diag          # DPI-, GDI- und Bildschirmdiagnose
g19macro sample 100 100 40 40
```
