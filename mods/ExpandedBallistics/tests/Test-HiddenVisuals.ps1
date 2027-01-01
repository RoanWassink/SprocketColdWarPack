#requires -Version 7.0
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
$log=Get-Content "$Folder/bepinex.log" -Raw
if ($log -match '(?m)^\[(?:Error|Fatal)|Optional impact overlay skipped|Renderer=Volumetric not drawn') {throw 'Fout bij de visuele schietproef.'}
if ([regex]::Matches($log,'Shot #\d+ Renderer=Volumetric calibre=120mm').Count -ne 4 -or
    [regex]::Matches($log,'Volume slot \d+ ended: age=0[.,][56]\d s reason=lifetime').Count -ne 4 -or
    [regex]::Matches($log,'Impact #\d+ kind=(?:Non)?Penetration cal=24mm').Count -ne 2 -or
    [regex]::Matches($log,'Impact #\d+ kind=Heat ').Count -ne 2) {
    throw 'Controleer de levensduur van de mondingsvlam en de geregistreerde inslagen.'
}
foreach ($key in 'apfsds_gen4-160','apfsds_gen4-175','heat-160','heat-175') {
    if ($key -like 'heat-*' -and ($log -notmatch "Flight $key HEAT model aligned, native shell hidden" -or
        (Get-Item "$Folder/$key-flight.png").Length -lt 10000)) {throw "Controleer het projectielmodel voor $key."}
    $shots=Get-Content "$Folder/$key.json" -Raw|ConvertFrom-Json -AsHashtable -NoEnumerate
    $trace=Get-Content "$Folder/$key-trace.json" -Raw|ConvertFrom-Json -AsHashtable
    if ($shots.Count -ne 1 -or $shots[0].TargetStationMetres -ne [int]($key.Split('-')[1]) -or $trace.Errors.Count -or
        $log -notmatch "Hidden Test\] $key impacts=1 expected hit=True") {throw "Controleer de treffer $key"}
    $times=foreach ($i in 0..8) {
        if ((Get-Item "$Folder/$key-vfx-$i.png").Length -lt 10000 -or $log -notmatch "Exposure $key $i (\d+) ms") {throw "Ontbrekend beeld $key $i"}
        [int]$Matches[1]
    }
    if ($times[0] -gt 25 -or $times[2] -gt 95 -or $times[8] -lt 4000) {throw "Ontbrekende fasen voor $key"}
    "$key · $($times -join ', ') ms"
}
py -3 -B "$PSScriptRoot/Test-HeatSmoke.py" $Folder
if($LASTEXITCODE){throw 'Controleer de HEAT-rook op de beelden en de installatie van Pillow.'}
