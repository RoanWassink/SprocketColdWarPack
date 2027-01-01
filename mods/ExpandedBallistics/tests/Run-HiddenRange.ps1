#requires -Version 7.0
# Run only in the isolated sandbox. Reuse the measured launcher and GHPC queue.
param(
    [string]$Harness = "$HOME/Documents/Codex/2026-12-31/sprocket-hidden-test",
    [string]$Game = "E:/SteamLibrary/steamapps/common/Sprocket",
    [switch]$BuiltBallistics,
    [switch]$BuiltCarousel,
    [switch]$BuiltEffects,
    [switch]$WithPlates,
    [switch]$BuiltPlates,
    [ValidateSet('range','all','aphe','heat','hesh','carousel','full','visuals','turret','backing','plumes','shells','rods','separation')][string]$Trial = 'range'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$lab = Join-Path $root 'obj/hidden'
$run = 'range-' + (Get-Date -Format yyyyMMdd-HHmmss)
$bed = "$lab/bed"
$vehicleDir = 'Factions/Nederland/Blueprints/Vehicles'
$localTanks = "$bed/save/$vehicleDir"
$b = "$Game/BepInEx"
$runner = "$Harness/tools/Run-HiddenSprocket.ps1"
if ((Get-FileHash $runner).Hash -ne '55632C9A50EB1A09D6D19D14BF18CF0C13EC88F598126746FC70B119A963FB1D') {
    throw 'Het startscript is veranderd. Controleer de isolatie voordat je deze test opnieuw gebruikt.'
}
if ((Test-Path "$lab/runs/$run") -or ((Test-Path $lab) -and
    (((Get-Item $lab).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
      (Get-ChildItem $lab -Recurse -Attributes ReparsePoint)))) { throw 'Onverwachte map voor de test.' }
$lock = [Threading.Mutex]::new($false,'ExpandedBallisticsRangeTest')
try { $mine = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $mine = $true }
if (!$mine) { throw 'Er loopt al een proef met de schietbaan.' }
$previous = $env:SPROCKET_TEST_RANGE
$previousTrial = $env:SPROCKET_TEST_TRIAL
try {
    New-Item -ItemType Directory -Force "$lab/tools","$lab/src","$bed/BepInEx/config",$localTanks | Out-Null
    $code = Get-Content -LiteralPath $runner -Raw
    # Windows can keep the exited test process listed while its handle is open.
    # Keep protecting any other game instance and a test that failed to exit.
    $code.Replace('if ($regOk -and -not (Get-Process Sprocket -ErrorAction SilentlyContinue))',
        'if ($regOk -and $p.HasExited -and -not (Get-Process Sprocket -ErrorAction SilentlyContinue | Where-Object Id -ne $p.Id))') |
        Set-Content "$lab/tools/Run-HiddenSprocket.ps1"
    Copy-Item "$Harness/src/SprocketHiddenTest.csproj","$root/tools/HiddenRange/*.cs" "$lab/src" -Force
    dotnet build "$lab/src/SprocketHiddenTest.csproj" -c Release -p:Bed="$b" -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw 'Testmod kon niet worden gebouwd.' }
    Get-ChildItem "$b/config" -File | Where-Object {
        $_.Name -match '^sprocket\.(expandedballistics|carousel|uikit|jsoneditor|keybinds)\.' -and $_.Extension -in '.cfg','.json'
    } | Copy-Item -Destination "$bed/BepInEx/config" -Force
    $cfg = "$bed/BepInEx/config/sprocket.expandedballistics.cfg"
    $settings = (Get-Content $cfg -Raw) -replace '(?m)^Flat range = [^\r\n]*','Flat range = Ammunition tests'
    if ($settings -notmatch '(?m)^Flat range = Ammunition tests') { throw 'De schietbaan is niet beschikbaar.' }
    $settings | Set-Content $cfg
    if ($Trial -eq 'shells') {
        # Two kinetic kinds are available in the editor without a default profile.
        $catalogue="$bed/BepInEx/config/sprocket.expandedballistics.shells.json"
        $doc=Get-Content $catalogue -Raw|ConvertFrom-Json -AsHashtable
        foreach($kind in 'ap','apc'){
            $copy=($doc.profiles | Where-Object id -eq 'apcbc' | ConvertTo-Json -Depth 20 | ConvertFrom-Json -AsHashtable)
            $copy.id="test_$kind"
            $copy.label=$kind.ToUpperInvariant()+" test"
            $copy.kineticKind=$kind
            $doc.profiles+=@($copy)
        }
        $doc|ConvertTo-Json -Depth 24|Set-Content $catalogue
    }
    foreach ($tank in 'T-72A','Challenger 1 Mk3','PZ4','STRV-122A') {
        Copy-Item -LiteralPath "$HOME/Documents/My Games/Sprocket/$vehicleDir/$tank.blueprint" -Destination $localTanks -Force
    }
    # The T-72A fixture references one imported colour map. Keep its file
    # local to the test bed and never follow arbitrary URLs from blueprints.
    $paint = 'ChatGPT Image Sep 19, 2026, 12_30_26 PM.png'
    if ([IO.File]::ReadAllText("$localTanks/T-72A.blueprint").Contains("Sprocket/Paint/$paint")) {
        New-Item -ItemType Directory -Force "$bed/Sprocket/Paint" | Out-Null
        Copy-Item -LiteralPath "$HOME/Documents/My Games/Sprocket/Paint/$paint" -Destination "$bed/Sprocket/Paint" -Force
    }
    $mods = @('SprocketUiKit','SprocketJsonEditor','SprocketKeybinds','SprocketExpandedBallistics','SprocketCarouselAutoloader') |
        ForEach-Object { "$b/plugins/$_" }
    if ($BuiltBallistics) {
        $staged = "$lab/candidate/SprocketExpandedBallistics"
        New-Item -ItemType Directory -Force $staged | Out-Null
        Copy-Item "$b/plugins/SprocketExpandedBallistics/*" $staged -Recurse -Force
        Copy-Item "$root/bin/Release/net6.0/SprocketExpandedBallistics.dll" $staged -Force
        $mods[3] = $staged
    }
    if ($BuiltCarousel) {
        $staged = "$lab/candidate/SprocketCarouselAutoloader"
        New-Item -ItemType Directory -Force $staged | Out-Null
        Copy-Item "$b/plugins/SprocketCarouselAutoloader/*" $staged -Recurse -Force
        Copy-Item "$root/../CarouselAutoloader/bin/Release/net6.0/SprocketCarouselAutoloader.dll" $staged -Force
        $mods[4] = $staged
    }
    if ($Trial -ne 'range') {
        $effects = "$b/plugins/SprocketVisualEffects"
        if ($BuiltEffects) {
            $effects = "$lab/candidate/SprocketVisualEffects"
            New-Item -ItemType Directory -Force $effects | Out-Null
            Copy-Item "$b/plugins/SprocketVisualEffects/*" $effects -Recurse -Force
            Copy-Item "$root/../VisualEffects/bin/Release/net6.0/SprocketVisualEffects.dll" $effects -Force
        }
        $mods += $effects
        Copy-Item "$b/config/sprocket.visualeffects.cfg" "$bed/BepInEx/config" -Force
        if ($Trial -in 'visuals','turret','backing','plumes','separation') {
            $vcfg = "$bed/BepInEx/config/sprocket.visualeffects.cfg"
            (Get-Content $vcfg -Raw) -replace 'DetailedLogging = false','DetailedLogging = true' | Set-Content $vcfg
        }
    }
    if ($WithPlates -or $BuiltPlates -or $Trial -in 'turret','backing','plumes') {
        $plates = "$b/plugins/SprocketPlateDestructionP0"
        if ($BuiltPlates) {
            $plates = "$lab/candidate/SprocketPlateDestructionP0"
            New-Item -ItemType Directory -Force $plates | Out-Null
            Copy-Item "$root/../PlateDestruction/bin/Release/net6.0/SprocketPlateDestructionP0.dll" $plates -Force
        }
        $mods += $plates
        Copy-Item "$b/config/sprocket.platedestruction.p0.cfg" "$bed/BepInEx/config" -Force
    }
    $env:SPROCKET_TEST_RANGE = '1'
    $env:SPROCKET_TEST_TRIAL = $Trial.ToLowerInvariant()
    # Building the fixture can overlap the start of another hidden GHPC run.
    # Wait here, before taking the shared launcher's mutex and process checks.
    $deadline=(Get-Date).AddSeconds(150)
    while ((Get-Process GHPC -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        if(Get-Process Sprocket -ErrorAction SilentlyContinue){throw 'Sprocket draait al.'}
        Start-Sleep -Milliseconds 250
    }
    & "$lab/tools/Run-HiddenSprocket.ps1" -Scenario vehicle -Name $run -Mods $mods -GameDir $Game -Blueprint "$localTanks/STRV-122A.blueprint" -TimeoutSec 240
    $folder = "$lab/runs/$run"
    if ($LASTEXITCODE -or !(Test-Path "$folder/range.png")) { throw "Controleer $folder" }
    if ($Trial -eq 'visuals') { & "$PSScriptRoot/Test-HiddenVisuals.ps1" -Folder $folder }
    elseif ($Trial -eq 'plumes') {
        & "$PSScriptRoot/Test-HiddenImpacts.ps1" -Folder $folder -Trial plumes
        & "$PSScriptRoot/Test-ArmourPlumes.ps1" -Folder $folder
        "Resultaten in $folder"
        return
    }
    elseif ($Trial -eq 'backing') {
        & "$PSScriptRoot/Test-HiddenImpacts.ps1" -Folder $folder -Trial heat
    }
    elseif ($Trial -eq 'turret') {
        $log=Get-Content "$folder/bepinex.log" -Raw
        if ($log -match '(?m)^\[(Error|Fatal)|\[KHOLE\] vuid=7165' -or
            [regex]::Matches($log,'Impact #\d+ kind=Heat ').Count -ne 2) {throw 'Controleer de HEAT-inslagen op de toren.'}
        foreach ($side in 'mirror','original') {
            $key="$side-heat-175"
            $trace=Get-Content "$folder/$key-trace.json" -Raw | ConvertFrom-Json
            $entry=$trace.Batches[0].Segments[0]
            # Embedded rounds may lack a native entity list. Require a confirmed
            # interval and a depleted jet on the actual Burlington block.
            $events=(Get-Content "$folder/$key.json" -Raw | ConvertFrom-Json)[0].Events
            $stop=@($events | Where-Object { $_.Kind -eq 'materialReaction' -and $_.PaidIntervals.Entity -contains 7165 -and $_.AfterMm -eq 0 })
            if ($trace.Errors.Count -or $stop.Count -ne 1 -or $entry.Flags -notmatch 'Embedded' -or
                $log -notmatch "$key contact marks=1 " -or $log -notmatch "\[DENT\] vuid=7165 side=$side " -or
                (Get-Item "$folder/$key-face.png").Length -lt 10000) {throw "Controleer $key"}
        }
        py -3 -B "$PSScriptRoot/Test-HeatSmoke.py" $folder --turret
        if ($LASTEXITCODE) {throw 'Controleer de markeringen op beide torenhelften.'}
    }
    elseif ($Trial -in 'shells','rods','separation') {
        $expected=if($Trial -eq 'shells'){8}else{7}
        $flights=Get-ChildItem "$folder/*-flight.png"
        $log=Get-Content "$folder/bepinex.log" -Raw
        if($Trial -eq 'separation' -and [regex]::Matches($log,'Rear vent at ').Count -ne 1){
            throw 'Controleer de achterwaartse uitstoot.'
        }
        if($Trial -eq 'separation'){
            py -3 -B "$PSScriptRoot/Test-FlightImages.py" $folder
            if($LASTEXITCODE){throw 'Controleer de vluchtcamera en de achterwaartse flits.'}
        }
        if($flights.Count -ne $expected -or ($flights|Where-Object Length -lt 10000) -or
            [regex]::Matches($log,'model aligned, native shell hidden').Count -ne $expected -or
            $log -match '(?m)^\[(Error|Fatal)|\[(Shell model|Sabot|Recoilless)\]'){
            throw "Controleer de projectielen in $folder"
        }
    }
    elseif ($Trial -ne 'range') { & "$PSScriptRoot/Test-HiddenImpacts.ps1" -Folder $folder -Trial $Trial }
    & "$PSScriptRoot/Test-FlatRange.ps1" -VerifyPlay -Vehicles $localTanks -Log "$folder/bepinex.log"
    if ($Trial -eq 'backing') { & "$PSScriptRoot/Test-HiddenBacking.ps1" -Folder $folder }
    # Verify the live storage after the tanks have settled, independently of
    # the mod's initial Ready messages. This fixture has 19 slots per tank.
    $live = @(Get-Content "$folder/bepinex.log" | Where-Object { $_ -match 'Hidden Test\] Live ' })
    $passes = if ($Trial -in 'shells','rods','separation') { $expected } elseif ($Trial -eq 'full') { 4 } elseif ($Trial -eq 'all') { 3 } elseif ($Trial -in 'visuals','backing') { 2 } else { 1 }
    if ($live.Count -ne 3*$passes) { throw 'Onvolledige meting van de carrousels.' }
    for ($i=0; $i -lt $passes; $i++) {
        $set = $live[($i*3)..($i*3+2)]
        foreach ($count in 0,9,18) {
            if (@($set | Where-Object { $_ -match " stock $count/19 state=Loaded " }).Count -ne 1) {
                throw "De werkelijke voorraad van $count/19 kon niet worden bevestigd in ronde $($i+1)."
            }
        }
    }
    "Resultaten in $folder"
} finally {
    $env:SPROCKET_TEST_RANGE = $previous
    $env:SPROCKET_TEST_TRIAL = $previousTrial
    $lock.ReleaseMutex()
    $lock.Dispose()
}
