# Build

Stand: 2026-11-27. Verifiziert mit .NET SDK **10.0.404** unter Windows 11 x64 (Clean- und
Release-Build: 0 Warnungen, 0 Fehler).

## 1. Voraussetzungen

- Windows 10/11 x64
- .NET SDK 10.0.x LTS (nicht nur die Runtime); `global.json` verlangt mindestens **10.0.404**
  (Patch-Updates innerhalb der 10.0.4xx-Schiene sind erlaubt)
- optional Visual Studio 2022 (17.x) oder JetBrains Rider
- für die optionalen Brücken-DLLs: LLVM-MinGW (`i686-w64-mingw32-gcc.exe`,
  `x86_64-w64-mingw32-gcc.exe` und die passenden `nm.exe`)
- keine NuGet-Pakete, kein Internetzugang für die Wiederherstellung nötig

Auf der Referenzmaschine liegt das SDK unter `%LOCALAPPDATA%\Microsoft\dotnet` und ist **nicht**
das `dotnet.exe` aus `C:\Program Files\dotnet` (dort ist nur ein Host ohne SDK installiert).
Deshalb verwenden die Befehle explizit:

```powershell
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
& $dotnet --version
```

Wer ein SDK im `PATH` hat, kann `dotnet` direkt verwenden.

## 2. Bauen

```powershell
cd G19Control
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build G19Control.sln -c Release
```

Der Release-Build beendet eine laufende `g19control.exe` automatisch und ohne Rückfrage, weil die
App `G19Control.Core.dll` offen hält. Erwartetes Ergebnis: **0 Warnungen, 0 Fehler**.

Die Solution enthält neun Projekte:

| Projekt | Ausgabe |
|---|---|
| `G19Control.Core` | `G19Control.Core.dll` – Bibliothek ohne UI |
| `G19Control.LcdSdk` | `G19Control.LcdSdk.dll` – Plugin-API `1.4.0.0` mit XML-Doku |
| `G19Control.App` | `g19control.exe` – WPF-Anwendung |
| `G19Control.LgsShim` | `G19Control.LgsShim.dll` – Kompatibilitätsschicht für alte Applets |
| `G19Control.LgsIpc` | `G19Control.LgsIpc.dll` – benannte Pipe für Applets |
| `G19Control.LgsNativeHost` | `g19lgsnativehost.exe` – verwalteter hostfxr-Host |
| `G19Control.Installer` | `g19install.exe` – Installer und Treiberprüfung |
| `G19Control.Bridge` | `g19bridge.exe` – optionales erhöhtes Hilfsprogramm |
| `G19Control.SamplePlugin` | `G19Control.SamplePlugin.dll` – Beispiel-Plugin |

Alle Projekte zielen auf `net10.0-windows`. `global.json` pinnt das SDK auf `10.0.404`
(`rollForward: latestPatch`). `Directory.Build.props` setzt `LangVersion=latest`,
`Nullable=enable`, `ImplicitUsings=enable`, `Deterministic=true` und `DebugType=embedded`; es
entstehen keine separaten `.pdb`-Dateien. `G19Control.Core` erlaubt `unsafe` für Win32-/COM-Interop.

Einzelne Projekte:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release src\G19Control.Core
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release src\G19Control.App
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release samples\G19Control.SamplePlugin
```

Das Beispiel-Plugin referenziert die SDK-Assembly mit `Private=false`; es kopiert sie nicht in
seinen Ausgabeordner.

## 3. Gerätefreie Prüfungen

```powershell
$app = "src\G19Control.App\bin\Release\net10.0-windows\g19control.exe"

& $app --render "$env:APPDATA\G19Control\lcd\Standard.json"
& $app --render "$env:APPDATA\G19Control\lcd\Standard.json" "$env:TEMP\layout.png"
& $app --plugins "$env:TEMP\g19plugins"
```

Exitcode 0 bedeutet Erfolg. `--render` liefert 1, wenn das Layout unlesbar ist oder nur eine Farbe
enthält; `--plugins` liefert 1, wenn kein Plugin geladen wurde oder eine Seite fehlschlägt.
Weitere belegte Prüfungen und Ergebnisse stehen in `docs/TESTING.md`.

## 4. Pakete erzeugen

```powershell
& .\scripts\package.ps1 -Version 1.0.0
```

Das Skript baut die Solution neu, prüft feste Prüfsummen der Payload, legt die beiden Staging-
Ordner an und erzeugt unter `artifacts/`:

- `G19Control-1.0.0-x64.zip` mit `g19install.exe`
- `G19Control-1.0.0-x64-portable.zip` mit direkt startbarer App und `PORTABLE`-Marker
- `SHA256SUMS.txt` mit den Hashes beider ZIPs, der Brücken-DLLs, von `LICENSE` und
  `SOURCE_OFFER.md`

Beide ZIPs sind deterministisch (sortierte Einträge, festes Zeitstempel-Datum) und enthalten
`LICENSE` sowie `SOURCE_OFFER.md` im Stamm. `Assert-ReleaseStage` lehnt Debug-Ausgaben,
PDBs, Testwerkzeuge, Caches, Python-Bytecode, Logs und Geheimnisse ab. Fehlende Brücken-DLLs
baut das Skript über `tests\native\lgs-applet-bridge\build-applet-bridge.ps1` nach.

## 5. Publish

Ein selbstenthaltender Publish ist nicht Teil des verifizierten Ablaufs. Framework-dependent:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" publish -c Release `
  src\G19Control.App -o .\dist\app
```

Das Zielsystem braucht dann die .NET 10 Desktop Runtime. Es gibt kein automatisches Updatepaket.

## 6. Häufige Buildprobleme

| Meldung | Ursache / Lösung |
|---|---|
| `MSB3021`/`MSB3027` beim Kopieren von `G19Control.Core.dll` | App läuft noch; Release-Build schließt sie automatisch, bei Debug-Builds `Stop-Process -Name g19control` |
| `NETSDK1045` / „net10.0-windows wird nicht unterstützt“ | zu altes SDK; .NET 10 SDK (mindestens 10.0.404) installieren, `global.json` prüfen |
| `Die Anwendung '--version' existiert nicht` | falsches `dotnet.exe` (nur Host, kein SDK); Pfad siehe oben |
| XAML-Fehler nach dem Bearbeiten | `obj`/`bin` löschen und neu bauen |
| Plugin lädt nicht | Ziel-Framework prüfen, DLL in `%APPDATA%\G19Control\plugins`, SDK nicht mitkopieren |
| Brücken-DLL fehlt | LLVM-MinGW installieren und `build-applet-bridge.ps1` ausführen |

Sauberer Neubau:

```powershell
Get-ChildItem -Recurse -Directory -Include bin,obj | Remove-Item -Recurse -Force
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build -c Release
```

`Deterministic=true` ist gesetzt, es gibt keine `PackageReference`-Einträge, und `bin`, `obj`
sowie lokale Testartefakte sind in `.gitignore` ausgeschlossen.
