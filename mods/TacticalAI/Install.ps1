[CmdletBinding()]
param(
    [string]$GameDir = 'E:\SteamLibrary\steamapps\common\Sprocket',
    [string]$BackupRoot = '',
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'

$sprocketProc = Get-Process -Name 'Sprocket' -ErrorAction SilentlyContinue
if ($sprocketProc) {
    throw 'Sprocket draait nog. Sluit de game eerst zelf af voordat je installeert.'
}

$dllSrc = Join-Path $PSScriptRoot 'build\SprocketTacticalAI.dll'
if (!(Test-Path -LiteralPath $dllSrc -PathType Leaf)) {
    throw "Gebouwde DLL niet gevonden: $dllSrc"
}

$srcHash = (Get-FileHash -LiteralPath $dllSrc -Algorithm SHA256).Hash
$targetDir = Join-Path $GameDir 'BepInEx\plugins\SprocketTacticalAI'
$targetDll = Join-Path $targetDir 'SprocketTacticalAI.dll'
$targetCfg = Join-Path $GameDir 'BepInEx\config\sprocket.tacticalai.cfg'

Write-Host "Bron-DLL : $dllSrc"
Write-Host "SHA-256  : $srcHash"
Write-Host "Doelpad  : $targetDll"

if (-not $Apply) {
    Write-Host 'DRY-RUN: geef -Apply mee om daadwerkelijk te installeren.'
    exit 0
}

if ((Test-Path -LiteralPath $targetDir) -or (Test-Path -LiteralPath $targetCfg)) {
    if (-not $BackupRoot) {
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $BackupRoot = Join-Path $PSScriptRoot "backups\backup-$stamp"
    }
    New-Item -ItemType Directory -Path $BackupRoot -Force | Out-Null
    if (Test-Path -LiteralPath $targetDir) {
        Copy-Item -LiteralPath $targetDir -Destination (Join-Path $BackupRoot 'SprocketTacticalAI') -Recurse -Force
    }
    if (Test-Path -LiteralPath $targetCfg) {
        Copy-Item -LiteralPath $targetCfg -Destination (Join-Path $BackupRoot 'sprocket.tacticalai.cfg') -Force
    }
    Write-Host "Back-up gemaakt in: $BackupRoot"
}

New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
Copy-Item -LiteralPath $dllSrc -Destination $targetDll -Force

$installedHash = (Get-FileHash -LiteralPath $targetDll -Algorithm SHA256).Hash
if ($installedHash -ne $srcHash) {
    throw "Hash-controle mislukt! Verwacht: $srcHash, geïnstalleerd: $installedHash"
}

Write-Host "Installatie geslaagd en geverifieerd ($installedHash)."
