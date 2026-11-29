[CmdletBinding()]
param(
    [string]$Version = '1.0.1',
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $Root 'artifacts' }

function Assert-ReleaseStage {
    param([Parameter(Mandatory = $true)][string]$Path)

    # Allowlist + provenance: Release only, no debug output, no caches, no cookies, no private data.
    $forbidden = Get-ChildItem -LiteralPath $Path -Recurse -Force |
        Where-Object {
            ($_.FullName -match '__pr0gramm_cache|__pycache__|\.pyc$|\.pdb$|\\Debug\\') -or
            ($_.Name -match '(?i)^(g19macro|g19hid|g19lcd|softbutton-probe)\.exe$|\.session\.json$|secret|password|credential') -or
            ($_.Name -match '(?i)^(installer_(x86|x64|arm64)\.exe|zadig\.log)$')
        }
    if ($forbidden) { throw "Unzulässige Dateien im Paket ($Path): $($forbidden.FullName -join ', ')" }

    # No literal credentials in shipped text files. Code that reads a user cookie is allowed;
    # an actual ppuid value, private key or bearer token is not.
    $textFiles = Get-ChildItem -LiteralPath $Path -Recurse -File |
        Where-Object { $_.Extension -in '.py', '.json', '.md', '.txt', '.cs', '.ps1' }
    $secretPattern = 'ppuid=[A-Za-z0-9]{8,}|BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY|Bearer [A-Za-z0-9._-]{20,}|"session"\s*:\s*"[^"]{8,}"'
    $secretHits = Select-String -LiteralPath $textFiles.FullName -Pattern $secretPattern -ErrorAction SilentlyContinue
    if ($secretHits) { throw "Geheimnis im Paket gefunden ($Path): $($secretHits | Select-Object -First 3 | Out-String)" }
}

function Assert-PayloadHashes {
    param(
        [Parameter(Mandatory = $true)][string]$Base,
        [Parameter(Mandatory = $true)][hashtable]$Expected
    )

    foreach ($entry in $Expected.GetEnumerator()) {
        $file = Join-Path $Base ($entry.Key -replace '/', '\')
        if (-not (Test-Path -LiteralPath $file)) { throw "Fehlende Datei: $file" }
        $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        if ($actual -ne $entry.Value) { throw "Prüfsumme abweichend: $($entry.Key) → $actual" }
    }
}

function Copy-LicenseNotices {
    param([Parameter(Mandatory = $true)][string]$Destination)

    # Our own GPL notice and the written source offer travel with every binary, not only in Docs.
    foreach ($name in @('LICENSE', 'SOURCE_OFFER.md')) {
        $source = Join-Path $Root $name
        if (-not (Test-Path -LiteralPath $source)) { throw "Lizenzdatei fehlt: $source" }
        $target = Join-Path $Destination $name
        Copy-Item -LiteralPath $source -Destination $target -Force
        if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne
            (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash) {
            throw "Lizenzdatei wurde beim Kopieren verändert: $name"
        }
    }
}

function New-DeterministicZip {
    param(
        [Parameter(Mandatory = $true)][string]$Stage,
        [Parameter(Mandatory = $true)][string]$Zip,
        [Parameter(Mandatory = $true)][DateTimeOffset]$FixedTime
    )

    if (Test-Path -LiteralPath $Zip) { Remove-Item -LiteralPath $Zip -Force }

    # Deterministic ZIP: sorted entries and a fixed timestamp. Compress-Archive would store the
    # current time for each entry, so two identical builds produced different SHA256 values.
    Add-Type -AssemblyName System.IO.Compression
    $entries = @(Get-ChildItem -LiteralPath $Stage -Recurse -File | ForEach-Object {
        [pscustomobject]@{
            Full = $_.FullName
            Name = $_.FullName.Substring($Stage.Length).TrimStart('\').Replace('\', '/')
        }
    } | Sort-Object -Property Name)
    if ($entries.Count -eq 0) { throw "Leeres Paket: $Stage" }

    $stream = [System.IO.File]::Create($Zip)
    try {
        $archive = [System.IO.Compression.ZipArchive]::new(
            $stream, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in $entries) {
                $zipEntry = $archive.CreateEntry($entry.Name, [System.IO.Compression.CompressionLevel]::Optimal)
                $zipEntry.LastWriteTime = $FixedTime
                $source = [System.IO.File]::OpenRead($entry.Full)
                try {
                    $target = $zipEntry.Open()
                    try { $source.CopyTo($target) } finally { $target.Dispose() }
                } finally { $source.Dispose() }
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }

    return (Get-FileHash -LiteralPath $Zip -Algorithm SHA256).Hash
}

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }

Write-Host "== Build $Version =="
& $dotnet build (Join-Path $Root 'G19Control.sln') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Build fehlgeschlagen: $LASTEXITCODE" }

$installerExe = Join-Path $Root 'installer\G19Control.Installer\bin\Release\net10.0-windows\g19install.exe'
if (-not (Test-Path -LiteralPath $installerExe) -or $installerExe -notmatch '\\Release\\') {
    throw "Nur der Release-Installer ist freigegeben: $installerExe"
}

$coreSource = Join-Path $Root 'src\G19Control.App\bin\Release\net10.0-windows'
if ((-not (Test-Path -LiteralPath (Join-Path $coreSource 'g19control.exe'))) -or ($coreSource -notmatch '\\Release\\')) {
    throw "Nur der Release-Build ist für 1.0 freigegeben: $coreSource"
}

$docs = @(
    'docs/INSTALLER.md',
    'docs/INSTALLATION.md',
    'docs/plugins.md',
    'docs/LGS_MIGRATION.md',
    'docs/USAGE.md',
    'docs/KNOWN_ISSUES.md',
    'docs/TESTING.md',
    'docs/RELEASE_NOTES_1.0.md',
    'installer/payload/README.md'
)

$expected = @{
    'Plugins/pr0gramm.py'                          = '247A96013479AE073DA08545B5F67445CE70BB25AA427C4161B9EC19585762CC'
    'Plugins/pr0gramm.py.json'                     = '0298415C2654AFB3F11202BF9B2710EE7955D4014DD4D249E07CB0931BE0F526'
    'Plugins/G19Emu/G19EmuPlugin.dll'              = '593555CEFA6AAE9FB3FDBF1E83C545202D8FBF66D0991582117D0F4FAFD6EA17'
    'Plugins/G19Emu/libmgba.dll'                   = 'F17DB610D2AFE7E78148924632782A08113D98FB0310A6A9FA7E869F52824439'
    'Plugins/G19Emu/mgba_shim.dll'                 = 'FAC1681ADB7557086B69CE4DFE7E86A3BDCD81EB8FBDAB2BA8C79F00473B255C'
    'Plugins/G19Emu/plugin.json'                   = 'F5875781F74EE8E4060BC2757E3CA9422D9A9F874A737878B9F9DEDB284186C8'
    'Plugins/Sample/G19Control.SamplePlugin.dll'   = '28852462D8F908ABA7779C0BE52B1657A52951B30B3460AE7533DA93788E5C91'
    'Plugins/Sample/plugin.json'                   = '8923B0546A61E51D535377A20D32FEA6F7F88B7D6E627B1610DB98CC80F1B4A7'
    'Drivers/libusbK/g19_gaming_keyboard_(display_interface)_(interface_0).inf' = '7C792AD888B989A4BAC756A756C3B79BB7D99723CF0CD34F5234FBEB8625757B'
    'Drivers/libusbK/G19_Gaming_Keyboard_(Display_interface)_(Interface_0).cat' = '15AC32529227773871A6C88692252CB8EAF76CA83261464BF812B8794648360F'
    'Drivers/libusbK/libusbK.sys'                  = '1DF66FF22E2EAEC27180756D90926CA5B07E8BCF6B0E4E3C56471E63A3A05FA6'
    # Unveränderte, signierte Zadig 2.9.788 (Akeo Consulting) inkl. GPLv3/LGPLv3.
    'Tools/Zadig/zadig.exe'                        = '4ECAA95DF3DA3621486A043AEF8B3050B8BAFE7C901402871E816229EF82039B'
    'Tools/Zadig/zadig.ini'                        = '36E514DDE12D4CB037D03524A6E029723CF480FC4BF13C993A99DB13C1204B6D'
    'Tools/Zadig/g19-mi00.cfg'                     = 'DBAF0E3A10BD5E7E7450E33F0AFC0DDDAF31D04977CC227ED2312BA116E8CD66'
    'Tools/Zadig/README.md'                        = 'F8BDB1BBB1F2CA33C325D2A1DEF8030D93D0452E8E52BAD428A997B1DF188E6D'
    'Tools/Zadig/LICENSE-GPLv3.txt'                = '3972DC9744F6499F0F9B2DBF76696F2AE7AD8AF9B23DDE66D6AF86C9DFB36986'
    'Tools/Zadig/LICENSE-LGPLv3.txt'               = 'E3A994D82E644B03A792A930F574002658412F62407F5FEE083F2555C5F23118'
}

$fixedTime = [DateTimeOffset]::new(2026, 11, 26, 0, 0, 0, [TimeSpan]::Zero)

# ---------------------------------------------------------------- Bridge-Payload
# The bridge is optional. Both ZIPs carry the same helper and the same two locally built DLLs;
# only g19bridge.exe may change the registry, and only when enable/disable is called explicitly.
$bridgeSource = Join-Path $Root 'tests\native\lgs-applet-bridge\bin'
$bridgeBuildScript = Join-Path $Root 'tests\native\lgs-applet-bridge\build-applet-bridge.ps1'
$bridgeDlls = @('x86\LgLcdApi.dll', 'x64\LgLcdApi.dll')

function Assert-BridgeBinaries {
    foreach ($relative in $bridgeDlls) {
        $file = Join-Path $bridgeSource $relative
        if ((-not (Test-Path -LiteralPath $file)) -or ((Get-Item -LiteralPath $file).Length -eq 0)) {
            throw "Brücken-DLL fehlt: $file (bitte build-applet-bridge.ps1 ausführen)"
        }
    }
}

if (($bridgeDlls | Where-Object { -not (Test-Path -LiteralPath (Join-Path $bridgeSource $_)) }).Count -gt 0) {
    Write-Host '== Baue LGS-Applet-Bridge-DLLs =='
    & $bridgeBuildScript
    if ($LASTEXITCODE -ne 0) { throw "Bridge-Build fehlgeschlagen: $LASTEXITCODE" }
}
Assert-BridgeBinaries

$bridgeBin = Join-Path $Root 'installer\G19Control.Bridge\bin\Release\net10.0-windows'
$bridgeRuntime = @(
    'g19bridge.exe', 'g19bridge.dll', 'g19bridge.deps.json', 'g19bridge.runtimeconfig.json')
foreach ($name in $bridgeRuntime) {
    if (-not (Test-Path -LiteralPath (Join-Path $bridgeBin $name))) {
        throw "Bridge-Hilfsprogramm fehlt im Release-Build: $name"
    }
}

function Copy-BridgePayload {
    param([Parameter(Mandatory = $true)][string]$Destination)

    foreach ($name in $bridgeRuntime) {
        Copy-Item -LiteralPath (Join-Path $bridgeBin $name) -Destination $Destination -Force
    }
    foreach ($relative in $bridgeDlls) {
        $targetDir = Join-Path $Destination ('Bridge\' + [System.IO.Path]::GetDirectoryName($relative))
        New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
        Copy-Item -LiteralPath (Join-Path $bridgeSource $relative) `
            -Destination (Join-Path $targetDir 'LgLcdApi.dll') -Force
    }
}

# ---------------------------------------------------------------- Installer-Paket
$stage = Join-Path $OutDir "stage-$Version"
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'payload\Core') | Out-Null

Copy-Item -LiteralPath $installerExe -Destination (Join-Path $stage 'g19install.exe')
Get-ChildItem -LiteralPath $coreSource -File | Where-Object { $_.Extension -ne '.pdb' } |
    Copy-Item -Destination (Join-Path $stage 'payload\Core') -Force
Copy-BridgePayload -Destination (Join-Path $stage 'payload\Core')

foreach ($folder in @('Plugins', 'Drivers', 'Tools')) {
    Copy-Item -LiteralPath (Join-Path $Root "installer\payload\$folder") `
        -Destination (Join-Path $stage "payload\$folder") -Recurse -Force
}

$docsDestination = Join-Path $stage 'payload\Docs'
New-Item -ItemType Directory -Force -Path $docsDestination | Out-Null
foreach ($relative in $docs) {
    Copy-Item -LiteralPath (Join-Path $Root ($relative -replace '/', '\')) `
        -Destination $docsDestination -Force
}
Copy-LicenseNotices -Destination $stage

if (Test-Path -LiteralPath (Join-Path $stage 'PORTABLE')) {
    throw 'Der Installer-ZIP darf keinen PORTABLE-Marker enthalten.'
}
Assert-ReleaseStage -Path $stage
Assert-PayloadHashes -Base (Join-Path $stage 'payload') -Expected $expected
Write-Host "== Release- und Geheimnis-Prüfung bestanden (Installer) =="

$installerZip = Join-Path $OutDir "G19Control-$Version-x64.zip"
$installerHash = New-DeterministicZip -Stage $stage -Zip $installerZip -FixedTime $fixedTime

# ---------------------------------------------------------------- Portable-Paket
$portableStage = Join-Path $OutDir "stage-portable-$Version"
if (Test-Path -LiteralPath $portableStage) { Remove-Item -LiteralPath $portableStage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $portableStage | Out-Null

Get-ChildItem -LiteralPath $coreSource -File | Where-Object { $_.Extension -ne '.pdb' } |
    Copy-Item -Destination $portableStage -Force
Copy-BridgePayload -Destination $portableStage

# The marker is the only difference in the first-run experience: this ZIP asks once inside
# G19Control instead of during an installation.
Set-Content -LiteralPath (Join-Path $portableStage 'PORTABLE') `
    -Value 'G19Control portable edition - bridge choice asked on first start.' `
    -Encoding ascii -NoNewline

foreach ($folder in @('Plugins', 'Drivers')) {
    Copy-Item -LiteralPath (Join-Path $Root "installer\payload\$folder") `
        -Destination (Join-Path $portableStage $folder) -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $Root 'installer\payload\Tools\Zadig') `
    -Destination (Join-Path $portableStage 'Tools\Zadig') -Recurse -Force

$portableDocs = Join-Path $portableStage 'Docs'
New-Item -ItemType Directory -Force -Path $portableDocs | Out-Null
foreach ($relative in $docs) {
    Copy-Item -LiteralPath (Join-Path $Root ($relative -replace '/', '\')) `
        -Destination $portableDocs -Force
}
Copy-LicenseNotices -Destination $portableStage
Copy-Item -LiteralPath (Join-Path $Root 'installer\portable\ANLEITUNG.md') `
    -Destination (Join-Path $portableStage 'ANLEITUNG.md') -Force

if (Test-Path -LiteralPath (Join-Path $portableStage 'g19install.exe')) {
    throw 'Die portable ZIP darf keinen Installer enthalten.'
}
Assert-ReleaseStage -Path $portableStage
Assert-PayloadHashes -Base $portableStage -Expected $expected
Write-Host "== Release- und Geheimnis-Prüfung bestanden (Portable) =="

$portableZip = Join-Path $OutDir "G19Control-$Version-x64-portable.zip"
$portableHash = New-DeterministicZip -Stage $portableStage -Zip $portableZip -FixedTime $fixedTime

# ---------------------------------------------------------------- Prüfsummen
$checksums = Join-Path $OutDir 'SHA256SUMS.txt'
$bridgeHash86 = (Get-FileHash -LiteralPath (Join-Path $bridgeSource $bridgeDlls[0]) -Algorithm SHA256).Hash
$bridgeHash64 = (Get-FileHash -LiteralPath (Join-Path $bridgeSource $bridgeDlls[1]) -Algorithm SHA256).Hash
$licenseHash = (Get-FileHash -LiteralPath (Join-Path $Root 'LICENSE') -Algorithm SHA256).Hash
$offerHash = (Get-FileHash -LiteralPath (Join-Path $Root 'SOURCE_OFFER.md') -Algorithm SHA256).Hash
@(
    "$installerHash  $([System.IO.Path]::GetFileName($installerZip))",
    "$portableHash  $([System.IO.Path]::GetFileName($portableZip))",
    "$bridgeHash86  Bridge/x86/LgLcdApi.dll",
    "$bridgeHash64  Bridge/x64/LgLcdApi.dll",
    "$licenseHash  LICENSE",
    "$offerHash  SOURCE_OFFER.md"
) | Set-Content -LiteralPath $checksums -Encoding utf8

Write-Host "== Pakete =="
Write-Host $installerZip
Write-Host "SHA256=$installerHash"
Write-Host $portableZip
Write-Host "SHA256=$portableHash"
Write-Host $checksums
