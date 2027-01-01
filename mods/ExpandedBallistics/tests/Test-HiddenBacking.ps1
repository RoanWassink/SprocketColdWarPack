param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$log=Get-Content "$Folder/bepinex.log" -Raw
if ($log -match '(?m)^\[(Error|Fatal)|\[DENT\] vuid=(7165|35) .*style=ExitBlowout|\[KHOLE\] vuid=35 ') {
    throw 'Onverwachte fout of uitgaande krater bij de achterplaat.'
}
foreach($i in 1,2) {
    $key="shot$i-apfsds_gen4-175"
    $trace=Get-Content "$Folder/$key-trace.json" -Raw | ConvertFrom-Json
    $segments=@($trace.Batches.Segments | Where-Object Original)
    if (!($trace.Batches.Segments | Where-Object { !$_.Original -and $_.SpeedMps -gt 0 })) {
        throw "Geen bewegende pantsersplinters bij $key"
    }
    # Native hitObjects can be empty. Verify the plate against materialStop in --verify-backing too.
    $hit=@($segments | Where-Object { $_.Flags -match 'Embedded' -and ($_.Entities.Count -eq 0 -or $_.Entities -contains 35) })
    $live=@($segments | Where-Object { ($_.Flags -match 'Deflect' -or $_.Index -gt $hit[0].Index) -and ($_.Flags -notmatch 'Killed' -or $_.SpeedMps -gt 0) })
    if ($trace.Errors.Count -or $hit.Count -ne 1 -or $live.Count -ne 0) {throw "Controleer het kerntraject van $key"}
    $report="$Folder/$key.json"
    $s=(Get-Content $report -Raw|ConvertFrom-Json)[0]
    if($s.Shooter -ne 'STRV-122A' -or $s.Target -ne 'Challenger 1 Mk3' -or $s.OmittedEvents -ne 0 -or
       $s.Profile -ne 'APFSDS gen 4' -or $s.TargetStationMetres -ne 175 -or [math]::Abs($s.SpeedMps-1814.38) -gt 1) {throw "Onjuist schot $key"}
    dotnet "$root/tests/bin/Release/net8.0/ExpandedBallistics.Tests.dll" --verify-backing $report
    if($LASTEXITCODE){throw "Controleer de weergave van $key"}
}
if ($log -notmatch 'heat-175 isolate \d+ graph=ShellNonPenetration ' -or
    $log -match 'heat-175 isolate \d+ graph=LargeDirtExplosion .*alive=[1-9]' -or
    [regex]::Matches($log,'Impact #\d+ kind=Heat .*puffs=[1-9]').Count -ne 2) {
    throw 'Controleer de twee HEAT-pluimen en het extra terreineffect boven de toren.'
}
foreach($station in 160,175) {
    foreach($frame in 0..8) {
        if((Get-Item "$Folder/heat-$station-side-$frame.png").Length -lt 10000){throw "Geen zijaanzicht bij $station m"}
    }
}
py -3 -B "$PSScriptRoot/Test-HeatSmoke.py" $Folder
if($LASTEXITCODE){throw 'Controleer de HEAT-rook.'}
