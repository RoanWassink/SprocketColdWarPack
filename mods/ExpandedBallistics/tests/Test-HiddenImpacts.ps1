#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Folder,
    [ValidateSet('all','aphe','hesh','heat','carousel','full','plumes')][string]$Trial = 'all'
)
$ErrorActionPreference = 'Stop'
$log = Get-Content -LiteralPath "$Folder/bepinex.log"
$profiles = switch ($Trial) {
    'full' { 'aphe','hesh','heat','carousel' }
    'all' { 'aphe','hesh','heat' }
    'plumes' { 'aphe','hesh' }
    default { $Trial.ToLowerInvariant() }
}
$rows = foreach ($group in $profiles) {
    $carousel = $group -eq 'carousel'
    $profile = if ($carousel) { 'aphe' } else { $group }
    $distances = if ($carousel) { 100,115,130 } elseif ($profile -eq 'aphe') { 145,160 } else { 160,175 }
    foreach ($distance in $distances) {
        $key = "$profile-$distance"
        $name = if ($carousel) { 'T-72A' } elseif ($distance -eq 175) { 'Challenger 1 Mk3' } else { 'PZ4' }
        $shell = if ($profile -eq 'heat') { 'HEAT / HEAT-FS' } else { $profile.ToUpperInvariant() }
        $shots = Get-Content -LiteralPath "$Folder/$key.json" -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
        $s = $shots[0]
        if ($shots.Count -ne 1 -or $s.Shooter -ne 'STRV-122A' -or $s.Direction -ne 'Outgoing' -or
            $s.Profile -ne $shell -or $s.TargetStationMetres -ne $distance -or $s.Target -ne $name -or
            $s.SpeedMps -le 0 -or $s.OmittedEvents -ne 0 -or
            @($log | Where-Object { $_ -match "Hidden Test\] Fire $key id=" }).Count -ne 1) {
            throw "$key mist een unieke, volledige treffer van het juiste kanon op het juiste doel."
        }
        $parts = @($s.Events | Where-Object Kind -eq 'layerStart' | ForEach-Object { $_.Layer.Parts })
        $first = $parts[0]
        $material = if ($distance -eq 175) { 'ebCassette_burlington' } else { 'sheetMetal' }
        if (!$carousel -and (!$first.Armour -or $first.MaterialId -ne $material -or
            ($distance -eq 145 -and ($first.ThicknessMm -lt 9 -or $first.ThicknessMm -gt 10)) -or
            ($distance -eq 160 -and $first.ThicknessMm -ne 60))) {
            throw "$key raakte een andere plaat dan verwacht. Controleer het richtpunt en de blueprint."
        }
        $burst = @($s.Events | Where-Object { $_.Kind -eq 'materialNote' -and $_.Text -like 'APHE detonation*' })
        $through = @($s.Events | Where-Object { $_.Kind -eq 'plateResidual' -and $_.AfterMm -gt 0 })
        $stopped = 'nativeStop' -in $s.Events.Kind -and @($s.Events | Where-Object {
            $_.Kind -in 'materialReaction','materialStop' -and $_.BeforeMm -gt 0 -and $null -ne $_.AfterMm -and $_.AfterMm -eq 0
        }).Count -gt 0
        $blast = 'blastSummary' -in $s.Events.Kind
        if (($distance -eq 175 -and !$stopped) -or ($distance -ne 175 -and !$through.Count) -or
            ($profile -eq 'aphe' -and $burst.Count -ne [int]($carousel -or $distance -eq 160)) -or
            ($profile -eq 'hesh' -and !$blast) -or
            ($key -eq 'hesh-160' -and 'interaction' -notin $s.Events.Kind) -or
            ($key -eq 'hesh-175' -and !($s.Events.Text -match 'HESH detonated on the surface')) -or
            ($profile -eq 'heat' -and $distance -eq 160 -and 'chemicalGap' -notin $s.Events.Kind)) {
            throw "$key wijkt af van het verwachte effect. Bekijk $key.json."
        }
        foreach ($stage in 'before','impact','burst','after') {
            if ((Get-Item -LiteralPath "$Folder/$key-$stage.png").Length -lt 1000) { throw "Geen bruikbaar beeld voor $key-$stage." }
        }
        $effect = switch ($key) {
            'aphe-145' { 'Door de zijplaat zonder ontploffing' }
            'aphe-160' { 'Ontploft achter de frontplaat' }
            'hesh-160' { 'Explosie en schade achter de plaat' }
            'hesh-175' { 'Explosie op het composiet' }
            'heat-160' { 'Straal door de plaat en verder door de tank' }
            'heat-175' { 'Straal gestopt in het composiet' }
        }
        if ($carousel) {
            $rack = Get-Content "$Folder/$key-rack.json" -Raw | ConvertFrom-Json
            $effect = "Carrousel van $($rack.Before) naar $($rack.After) patronen"
        }
        [pscustomobject]@{
            Shot=$key; Shell=$shell; Target=$name; Station=$distance
            Material=$first.MaterialLabel; ThicknessMm=$first.ThicknessMm
            SpeedMps=[Math]::Round($s.SpeedMps,1); Result=$effect
            CrewAlive=$s.CrewAlive; CrewTotal=$s.CrewTotal
            Damage=@($s.Events | Where-Object Kind -eq 'interaction' | ForEach-Object Text)
        }
    }
}
$rows | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$Folder/summary.json"
$keys = @($rows.Shot)
py -3 -B "$PSScriptRoot/Test-FragmentTrace.py" $Folder @keys
if ($LASTEXITCODE) { throw 'De fragmenten of explosie-effecten wijken af. Controleer de meting hierboven.' }
$traces = Get-Content "$Folder/spall-summary.json" -Raw | ConvertFrom-Json
$errors = @($log | Where-Object { $_ -match '^\[Error|^\[Fatal' } | Group-Object |
    ForEach-Object { "<li>$($_.Count) × $([Net.WebUtility]::HtmlEncode($_.Name))</li>" })
if ($errors.Count) { Write-Warning 'De treffers zijn bevestigd. Bekijk ook de meldingen onderaan het verslag.' }
$cards = foreach ($row in $rows) {
    $key=$row.Shot
    $images = foreach ($pair in @(@('before','Voor het schot'),@('impact','Inslag'),@('burst','Kort na inslag'),@('after','Na het schot'))) {
        $src = "$key-$($pair[0]).png"
        "<figure><a href='$src'><img src='$src' alt='$($pair[1])'></a><figcaption>$($pair[1])</figcaption></figure>"
    }
    $mm=if ($row.ThicknessMm) { "$($row.ThicknessMm.ToString('0.##',[cultureinfo]'nl-NL')) mm " } else { '' }
    $mat=[Net.WebUtility]::HtmlEncode($row.Material)
    $speed=$row.SpeedMps.ToString('0.0',[cultureinfo]'nl-NL')
    $trace = $traces | Where-Object Shot -eq $key
    if ($null -ne $trace.Basket) {
        $row.Result += " · $($trace.BasketContacts) contacten met de korf · $($trace.EligibleContacts) zware treffers op opgeslagen munitie"
    }
    "<section><h2>$($row.Shell) · $($row.Target) · $($row.Station) m</h2><p>$mm$mat · $speed m/s · $($row.Result)</p><div>$images</div><p><a href='$key-spall.html'>Bekijk de fragmentbanen</a> · $($trace.Fragments) gevormd · $($trace.Contacts) contacten · $($trace.Damaging) fragmenten met schade</p><p>Bemanning in leven $($row.CrewAlive)/$($row.CrewTotal) · <a href='$key.json'>Gevechtsverslag</a></p></section>"
}
@"
<!doctype html><html lang="nl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Sandbox Flat · schietproef</title>
<style>body{background:#161510;color:#eee8d7;font:16px/1.5 system-ui;margin:4vw}section{border-top:1px solid #625841;margin-top:2rem}h2,a{color:#f4bd60}div{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,290px),1fr));gap:12px}figure{margin:0}img{width:100%}figcaption{color:#c3b79d}</style>
<h1>Strv-122A · Sandbox Flat</h1>
<p>De test richt het projectiel bij vertrek. Het spel berekent de vlucht en de schade. De afstanden zijn de posities op de baan. Klik op een beeld om het te vergroten.</p>
$cards
<section><h2>Logboek</h2><ul>$errors</ul><a href="bepinex.log">Volledig logboek</a> · <a href="spall-summary.json">Meetgegevens</a></section>
</html>
"@ | Set-Content -LiteralPath "$Folder/index.html"
$rows | Format-Table Shot,Target,Material,SpeedMps,Result
