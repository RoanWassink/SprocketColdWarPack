param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
$log=Get-Content "$Folder/bepinex.log" -Raw
if($log -match '(?m)^\[(Error|Fatal)|\[EFFECT\] explosion at') {throw 'Onverwacht extra explosie-effect of fout in het spel.'}
foreach($shot in 'aphe-145','aphe-160','hesh-160','hesh-175'){
    $chunk=($log -split "Fire $shot id=")[1] -split "Trace $shot-trace.json" | Select-Object -First 1
    $burst=[int]($shot -ne 'aphe-145')
    $kind=$shot.Split('-')[0]
    if([regex]::Matches($chunk,"(?i)Impact #\d+ kind=$kind .*puffs=[1-9]").Count -ne $burst){
        throw "Ontbrekend of dubbel inslageffect bij $shot"
    }
    foreach($frame in 4,6,8){
        if($chunk -notmatch "$shot dirt frame=$frame local=$burst visible=0\b"){
            throw "Controleer het terreineffect bij $shot in beeld $frame"
        }
        foreach($camera in 'side','sight'){
            if((Get-Item "$Folder/$shot-$camera-$frame.png").Length -lt 10000){throw "Onvolledig beeld bij $shot"}
        }
    }
    "$shot · $burst ontploffing(en), geen zichtbaar terreineffect na 0,33 / 1,2 / 4 seconden."
}
