# Builds the local x86/x64 LgLcdApi compatibility DLLs used by the optional bridge.
# It never touches the Logitech installation or the registry.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$scriptDir = $PSScriptRoot
$source = Join-Path $scriptDir 'lgLcdApi.c'
$def86 = Join-Path $scriptDir 'lgLcdApi.def'
$def64 = Join-Path $scriptDir 'lgLcdApi-x64.def'
$dllName = 'LgLcdApi.dll'

function Get-Tool([string]$name) {
    $tool = Get-Command $name -ErrorAction SilentlyContinue
    if ($null -eq $tool) {
        throw "$name wurde nicht gefunden. Bitte LLVM-MinGW installieren."
    }
    return $tool.Source
}

function Assert-Exports([string]$tool, [string]$dll) {
    $exports = & $tool -g --defined-only $dll 2>&1 | Out-String
    foreach ($symbol in 'GetInterface', 'DllRegisterServer', 'DllUnregisterServer') {
        if ($exports -notmatch [regex]::Escape($symbol)) {
            throw "Export fehlt in $dll`: $symbol"
        }
    }
    Write-Host "Exporte geprüft: $dll (GetInterface, DllRegisterServer, DllUnregisterServer)."
}

$gcc86 = Get-Tool 'i686-w64-mingw32-gcc.exe'
$gcc64 = Get-Tool 'x86_64-w64-mingw32-gcc.exe'
$nm86 = Get-Tool 'i686-w64-mingw32-nm.exe'
$nm64 = Get-Tool 'x86_64-w64-mingw32-nm.exe'
foreach ($required in @($source, $def86, $def64)) {
    if (-not (Test-Path -LiteralPath $required)) {
        throw "Datei fehlt: $required"
    }
}

$out86 = Join-Path $scriptDir 'bin\x86'
$out64 = Join-Path $scriptDir 'bin\x64'
New-Item -ItemType Directory -Force -Path $out86, $out64 | Out-Null
$dll86 = Join-Path $out86 $dllName
$dll64 = Join-Path $out64 $dllName

Write-Host "Baue x86-LgLcdApi-Brücke: $dll86"
& $gcc86 -shared -O2 -Wall -Wextra -o $dll86 $source $def86 2>&1 | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) {
    throw "x86-Build fehlgeschlagen (Exit $LASTEXITCODE)."
}
Assert-Exports $nm86 $dll86

Write-Host "Baue x64-LgLcdApi-Brücke: $dll64"
& $gcc64 -shared -O2 -Wall -Wextra -o $dll64 $source $def64 2>&1 | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) {
    throw "x64-Build fehlgeschlagen (Exit $LASTEXITCODE)."
}
Assert-Exports $nm64 $dll64

Write-Host 'x86/x64-Brücken fertig.'
