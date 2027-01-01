#requires -Version 7.0
param(
    [string]$Vehicles = "$HOME/Documents/My Games/Sprocket/Factions/Nederland/Blueprints/Vehicles",
    [string]$Log = "E:/SteamLibrary/steamapps/common/Sprocket/BepInEx/LogOutput.log",
    [switch]$VerifyPlay,
    [switch]$ModelsOnly
)
$ErrorActionPreference = 'Stop'
$eb = Split-Path $PSScriptRoot
$carousel = Join-Path (Split-Path $eb) 'CarouselAutoloader'
function Invoke-RangeChecks([string]$Folder,[string[]]$Build,[string[]]$Run) {
    Push-Location $Folder
    try {
        dotnet build @Build -c Release -p:NuGetAudit=false --verbosity quiet
        if ($LASTEXITCODE) { throw "Build mislukt in $Folder" }
        dotnet @Run
        if ($LASTEXITCODE) { throw "Test mislukt in $Folder" }
    } finally { Pop-Location }
}
Invoke-RangeChecks $eb @('tests/ExpandedBallistics.Tests.csproj',"-p:CustomAfterMicrosoftCommonTargets=$PSScriptRoot/RangeTests.targets") @(
    'tests/bin/Release/net8.0/ExpandedBallistics.Tests.dll','--classes',
    'SandboxRangeTests,PayloadTests,Feat022104ApheDetonationTests,Feat02278HeshTests,TandemTests,Feat02299HeatAndAmmoTests,LayeredContinuationTests,ProjectileCompositeTests'
)
Invoke-RangeChecks $carousel @('tests/Carousel.Tests.csproj') @('tests/bin/Release/net8.0/Carousel.Tests.dll','--contact')
Invoke-RangeChecks (Join-Path (Split-Path $eb) 'VisualEffects/checks/EffectMathChecks') @('EffectMathChecks.csproj') @('bin/Release/net8.0/EffectMathChecks.dll')
if (!$ModelsOnly) {
    function Read-RangeTank([string]$Name) {
        Get-Content -LiteralPath (Join-Path $Vehicles "$Name.blueprint") -Raw | ConvertFrom-Json -AsHashtable
    }
    $tank = Read-RangeTank 'T-72A'
    $basket = @($tank.objects | Where-Object sprocketCarouselEnabledV1 -eq $true)
    $mount = @($tank.objects | Where-Object cannon -eq $basket[0].sprocketCarouselCannonV1)
    $gun = $tank.blueprints | Where-Object id -eq $mount[0].cannonBlueprintVuid
    if ($basket.Count -ne 1 -or $mount.Count -ne 1 -or $gun.type -ne 'cannon' -or
        $gun.blueprint.sprocketAmmoLoadoutV1 -or ($tank.blueprints | Where-Object type -eq 'ammoRack')) {
        throw 'Controleer de carrousel en reservevoorraad van de T-72A.'
    }
    $steel = Read-RangeTank 'PZ4'
    $hull = ($steel.blueprints | Where-Object type -eq 'structure')[0].blueprint
    $mesh = ($steel.meshes | Where-Object vuid -eq $hull.bodyMeshVuid).meshData.mesh
    $side = $false
    $front = $false
    foreach ($face in $mesh.faces) {
        $x = $face.v | ForEach-Object { $mesh.vertices[3*$_] } | Measure-Object -Minimum -Maximum
        $z = $face.v | ForEach-Object { $mesh.vertices[3*$_+2] } | Measure-Object -Minimum -Maximum
        $mm = $face.t | Measure-Object -Minimum -Maximum
        if ($x.Minimum -gt 1 -and $z.Maximum-$z.Minimum -gt 1 -and $mm.Minimum -ge 9 -and $mm.Maximum -le 10) { $side=$true }
        if ($z.Minimum -gt 2 -and $x.Maximum-$x.Minimum -gt 1 -and $mm.Minimum -ge 50 -and $mm.Maximum -le 60) { $front=$true }
    }
    if ($hull.armourTechID -ne 'rha' -or !$side -or !$front) { throw 'De PZ4 mist de verwachte stalen platen.' }
    $composite = Read-RangeTank 'Challenger 1 Mk3'
    $materials = $composite.blueprints.blueprint.armourTechID
    if ('ebCassette_burlington' -notin $materials -or 'ebCassette_challenger1_hull' -notin $materials) {
        throw 'Controleer het composiet van de Challenger.'
    }
    'Drie lokale ontwerpen gecontroleerd. T-72A met alleen een carrousel, PZ4 met dun en dik staal, Challenger met composiet.'
}
if ($VerifyPlay) {
    $lines = @(Get-Content -LiteralPath $Log | Where-Object { $_ -match '\[Flat range\]' })
    $start = [Array]::FindLastIndex([string[]]$lines,[Predicate[string]]{param($line) $line.Contains('Starting ammunition tests')})
    if ($start -lt 0) { throw 'Geen proefopstelling in dit log gevonden.' }
    $last = $lines[$start..($lines.Count-1)]
    foreach ($station in 100,115,130,145,160,175) {
        $name = if ($station -le 130) { 'T-72A' } elseif ($station -le 160) { 'PZ4' } else { 'Challenger 1 Mk3' }
        $row = @($last | Where-Object { $_ -match "Ready $station m, $name," })
        if ($row.Count -ne 1) { throw "Geen unieke bevestiging voor $station m." }
        if ($station -le 130) {
            if ($row[0] -notmatch 'carousel (\d+)/(\d+)' -or [int]$Matches[2] -lt 2) { throw 'Carrousel ontbreekt.' }
            $expected = [math]::Floor([int]$Matches[2]*($station-100)/30)
            if ($station -eq 130 -and $row[0].Contains(', 1 chambered.')) { $expected-- }
            if ([int]$Matches[1] -ne $expected) { throw "Onjuiste voorraad op $station m." }
        }
        $row[0]
    }
} else { 'Offline tests geslaagd. Gebruik -VerifyPlay na een testronde om het spellog te controleren.' }
