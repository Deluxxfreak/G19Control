# G19Control 1.0 – Release Notes

Stand: 2026-11-29 · Veröffentlichter Stand: Tag `v1.0.1` auf `main` (einzelner Root-Commit) · Version `1.0.1`

## Lieferumfang

- G19Control Core und UI aus dem Release-Build (keine Debug-Builds, keine Testwerkzeuge).
- `LICENSE` (GPL-3.0-or-later) und `SOURCE_OFFER.md` (schriftliches Quellenangebot nach GPLv3
  Abschnitt 6) im Stamm **beider** ZIPs.
- Drei Beispielplugins: `pr0gramm.py`, `G19EmuPlugin.dll` (inkl. mgbA-Bibliotheken) und
  `G19Control.SamplePlugin.dll`.
- libusbK-INF/CAT/SYS ausschließlich für `VID_046D&PID_C229&MI_00`.
- Unverändertes, signiertes Zadig 2.9.788 in `payload/Tools/Zadig` inklusive `zadig.ini`,
  Preset, Bedienhinweis und GPLv3-/LGPLv3-Lizenztexten.
- Installer `g19install.exe` mit `install`, `uninstall`, `inventory`, `driver`, `bridge`,
  `report` und `scenarios`.
- Optionales erhöhtes Hilfsprogramm `g19bridge.exe` mit den x86-/x64-Brücken-DLLs in beiden
  Paketen; nur bei ausdrücklicher Aktivierung werden zwei CLSID-`ServerBinary`-Werte gesichert
  und geändert.
- Zweites Artefakt `G19Control-1.0.1-x64-portable.zip`: direkt startbare App, Plugins,
  libusbK, Zadig, Doku, `PORTABLE`-Marker und `ANLEITUNG.md` als Fallback bei
  Installer-Problemen.
- Dokumentation: `docs/INSTALLATION.md`, `docs/INSTALLER.md`, `docs/USAGE.md`,
  `docs/KNOWN_ISSUES.md`, `docs/LGS_MIGRATION.md`, `docs/RELEASE_NOTES_1.0.md`,
  `docs/TESTING.md`, `docs/plugins.md`, `docs/macros.md` und `docs/BUILD.md`.

## Neu in 1.0.1

- **Korrigierte Veröffentlichung:** Dieser Build ersetzt die fehlerhaft erstellte 1.0.0-Ausgabe
  vollständig. Die 1.0.0-Artefakte und der Tag `v1.0.0` bleiben als historischer Stand erhalten,
  sind aber nicht mehr der empfohlene Download.
- **Vollständige Übersetzung:** Die englische Oberfläche zeigt keine deutschen Resttexte mehr.
  `en.txt` wurde von 479 auf 2.302 Einträge erweitert (2.246 exakte Schlüssel, 56 Phrasenregeln)
  und umfasst UI, Statusmeldungen, Dialoge, Diagnose, Core-Ausnahmen, Selbsttests,
  Installer-/Bridge-Konsole und das mitgelieferte Python-Plugin `pr0gramm.py`.
- **Ein gemeinsamer Übersetzungsdienst:** `G19Control.Localization` stellt dieselbe Tabelle für
  App, Core, Installer, Bridge und Python-Kindprozesse bereit. Die Sprache wird über
  `G19CONTROL_LANGUAGE` an Kindprozesse vererbt; die Tabelle wird aus der eingebetteten Ressource
  in `%APPDATA%\G19Control\Localization\en.txt` für das Python-Plugin bereitgestellt.
- **Phrasenregeln ohne Wortbruch:** Frühere Teiletübersetzungen erzeugten Bruchwörter wie
  `activeieren` oder `nicht saved`. Ganze Wörter werden jetzt mit Wortgrenzen ersetzt; neue
  Zeichenketten haben vollständige Extraschlüssel, einschließlich nummerierter Aliase für
  interpolierte Meldungen.
- Keine neuen NuGet-Abhängigkeiten, keine Änderung an Lizenz- oder Treiberhinweisen.

## Neu in 1.0

- Erster Windows-Installer mit Add/Remove-Eintrag, Verzeichnisstruktur und Deinstallation.
- Additive LGS-Erkennung und Applet-Migration mit lückenlosem Sicherungs- und Berichtswesen.
- Bestehende Applet-Ladekette liest zusätzlich das G19Control-Applet-Register; keine zweite
  Ladelogik.
- Treiberbindung wird vor dem Eingriff erfasst, `MI_01` bleibt unverändert bei HidUsb.
- Der Installer findet die mitgelieferte oder bereits installierte Zadig-Anwendung und startet
  sie vorbereitet, wenn der stille `pnputil`-Pfad den Erfolg nicht beweist; danach verifiziert
  er unabhängig von Zadig. GUI-Klick bleibt erforderlich.
- Rechtekonzept: erhöhter Installer und erhöhtes Bridge-Hilfsprogramm, normaler Betrieb ohne
  Administrator. Die Bridge-Frage kommt bei der Installer-Erstinstallation bzw. im portable ZIP
  einmal beim ersten Start in G19Control; Ablehnung lässt die Registry unberührt, die Auswahl
  ist dauerhaft gespeichert und später in den Einstellungen änderbar.

## Bekannte Einschränkungen

- **Hardwareabnahme am 2026-11-26 tatsächlich durchgeführt** (`docs/TESTING.md` 0a): echtes
  LCD-Frame über libusbK (154112 Bytes, 8 ms), RGB-Kanal und M1-LED am Gerät bestätigt, echte
  G1–G12/M1–M3-Ereignisse protokolliert, Onboard-Speicher beschrieben und bytegenau
  wiederhergestellt, nativer LGS-Shim mit `real=1 transport=LibusbK` auf echtem Display sowie
  Audio-/Videowiedergabe und das Python-Plugin `pr0gramm` am Gerät vom User bestätigt.
  Simulierte Eingaben aus Softwaretests gelten nicht als Hardwarenachweis.
- **Weiterhin offen:** M4 (klebende Taste bei Profilwechsel während gedrückter G-Taste) muss vom
  Testuser explizit geprüft werden; Langzeitpersistenz über Stromausfall/Replug und ein zweites
  G19 bleiben ungeprüft; eigene Latenzmessungen liegen nicht vor.
- Kein MSI, keine Codesignatur, kein WHQL-Treiber: SmartScreen-Warnung ist erwartbar. Das
  Paket ist für einen informierten Testuser gedacht. Die Abwesenheit eines WHQL-Mismatch
  bei ADIG/Zadig widerspricht dem nicht: dort ist die `.cat` lokal selbst signiert und der Hash
  stimmt (`docs/INSTALLER.md` 5); `Signer Score` bleibt Authenticode, nicht WHQL.
- Zadig ist GPLv3 und GUI-only: auch im Release ist ein Klick auf `Install Driver` nötig. Es gibt
  keine stille CLI-Installation und keinen stillen Zertifikatsimport; GPLv3/LGPLv3-Texte liegen
  im Paket. Der SHA256 der gebündelten EXE ist
  `4ECAA95DF3DA3621486A043AEF8B3050B8BAFE7C901402871E816229EF82039B`.
- Portable ist ein Fallback ohne Installer: keine LGS-Migration, kein Treiber-Snapshot, kein
  Add/Remove-Eintrag und keine automatische Verifikation; die `ANLEITUNG.md` beschreibt die
  manuellen Schritte.
- `pr0gramm.py` benötigt CPython 3.14, Pillow und optional Playwright/Chromium und greift auf
  `pr0gramm.com` zu. Der Core selbst hat keinen Netzwerkzugriff.
- C#-Plugins laufen ohne Sandbox in-process.
- Langzeitpersistenz über Stromausfall/Replug und ein zweites Gerät bleiben ungeprüft.

## Prüfungen dieser Runde

- Release-Build der Solution: 0 Warnungen, 0 Fehler.
- Übersetzungsabdeckung: Alias-, `T()`- und XAML-Scans melden jeweils `missing=0`;
  `git diff --check` ist sauber.
- Headless-Selbsttests mit `Translator.Initialize("en")` und `Translator.Initialize("de")`:
  jeweils `SUITE_EXCEPTIONS=0` und keine `FAIL`-Zeilen. Die 1.0-Grundlage bleibt mit 196/196
  geprüft (`docs/TESTING.md`); Shim- und Plugin-API-Prüfung Exit 0.
- `g19install scenarios --language en` und `--language de`: **All 11 scenarios passed.** /
  **Alle 11 Szenarien bestanden.**, Exit 0 (sieben Migrationsszenarien plus vier
  Bridge-Szenarien mit Backup, Restore, Fremdwert-Schutz und Rollback).
- Lesende Prüfung der Brückenregistrierung: x86/x64 unter demselben CLSID-Relativpfad im jeweiligen
  Registry-View, gemeinsame Quelle und gleiches `priority`-Feld, Exit 0 (`docs/TESTING.md` 50).
  Dies ist eine lesende Hostprüfung; die Produkt-Bridge wird nur nach ausdrücklicher Auswahl
  über `g19bridge.exe` gesetzt (`docs/INSTALLER.md` 7).
- Paketierung prüft zusätzlich die feste Zadig-Prüfsumme und die Begleitdateien; interne
  `installer_*.exe` und `Zadig.log` werden hart abgelehnt.
- Pakete: `artifacts/G19Control-1.0.1-x64.zip` (46 Einträge) und
  `artifacts/G19Control-1.0.1-x64-portable.zip` (47 Einträge), erzeugt mit
  `scripts/package.ps1 -Version 1.0.1`. Zwei aufeinanderfolgende Läufe lieferten bytegleiche
  ZIPs (sortierte Einträge, festes Zeitstempel-Datum).

| Artefakt | SHA256 |
|---|---|
| `G19Control-1.0.1-x64.zip` | `DEC7D07952A2D8F239973DB09024FF87D9ED8DD8C535D9F23D6AD645E09555D5` |
| `G19Control-1.0.1-x64-portable.zip` | `9A8D767B13FF34A894D80C3A158136F8D2FC39F2CDA0938E4D10B2051887B92E` |
| `SOURCE_OFFER.md` | `D4230C22C84099996EC093174D99F2407ADE587DB25B111C3E86EFEDF9BB0D04` |

- SHA256 beider Pakete, der Brücken-DLLs sowie von `LICENSE` und `SOURCE_OFFER.md`:
  `artifacts\SHA256SUMS.txt` (liegt neben den ZIPs, nicht darin).
- Paketprüfung: keine PDBs, keine Testwerkzeuge, kein Python-Cache, keine Cookies und keine Logs
  enthalten. Nur `bin/Release` ist freigegeben; Debug-Builds sind intern. Branch, Repo und ZIP
  enthalten keine Geheimnisse.

## Installation

Siehe `docs/INSTALLER.md`. Kurz:

```powershell
G19Control-1.0.1-x64.zip entpacken
g19install.exe install
g19install.exe report
```

Deinstallation: `g19install.exe uninstall`. Benutzerkonfiguration, LGS, Sicherungen und
libusbK bleiben erhalten.
