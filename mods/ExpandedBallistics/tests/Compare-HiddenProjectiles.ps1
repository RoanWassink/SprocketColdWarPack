#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Rods,
    [Parameter(Mandatory)][string]$Shells,
    [Parameter(Mandatory)][string]$Out
)
$ErrorActionPreference='Stop'
$dest=$Out
if(Test-Path $dest){throw 'Map bestaat al'}
New-Item $dest -ItemType Directory|Out-Null
$cards=@(
 @('apfsds_short','APFSDS · Gen 1','Korte, brede pijl met stabilisatievinnen.'),
 @('apfsds_gen2','APFSDS · Gen 2','Dezelfde vinnenstaart op een slankere pijl.'),
 @('apfsds_long','APFSDS · Gen 3','Een langere staaf met een donkere punt.'),
 @('apfsds_gen4','APFSDS · Gen 4','De langste, dunste pijl van de vier standaardprofielen.'),
 @('apds','APDS','Korte kern met een afgeronde neus, zonder sabot.'),
 @('apds_late','APDS · Laat','Donkere mantel en een langere, spitsere neus.'),
 @('apcr','APCR / HVAP','De ingesnoerde buitenmantel blijft om de kern zitten.'),
 @('apcbc','APCBC','Een slanke ballistische kap over de pantserkap.'),
 @('test_ap','AP','Massieve stalen punt. Tijdelijk profiel voor de spelproef.'),
 @('test_apc','APC','Brede, stompe kap. Tijdelijk profiel voor de spelproef.'),
 @('aphe','APHE','Donker staal met een rode en een gele markering.'),
 @('he','HE','Olijfgroene granaat met een metalen neusontsteker.'),
 @('hesh','HESH','Brede, afgeronde kop zonder uitstekende ontsteker.'),
 @('heat','HEAT-FS','Het bestaande model met een lange, smalle neus.'),
 @('heat_tandem','Tandem-HEAT','Een tweede, kleinere kop vóór de hoofdlading.')
)
$body=foreach($card in $cards){
 $id,$name,$desc=$card
 $station=if($id -eq 'aphe'){145}else{160}
 $folder=if(Test-Path "$Rods/$id-$station-flight.png"){$Rods}else{$Shells}
 $tag="$id-$station"
 if(!(Select-String -Quiet -LiteralPath "$folder/bepinex.log" -Pattern "Flight $tag .* model aligned, native shell hidden")){throw "Geen controle $tag"}
 Copy-Item -LiteralPath "$folder/$tag-flight.png" -Destination "$dest/$id.png"
 "<article><a href='$id.png'><img src='$id.png' alt='$name'></a><h2>$name</h2><p>$desc</p></article>"
}
@"
<!doctype html><html lang="nl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Projectielen in de vlucht · Expanded Ballistics</title>
<style>
*{box-sizing:border-box}body{margin:0 auto;padding:4vw;background:#131510;color:#f5f0df;font:16px/1.5 system-ui;max-width:1800px}
header{color:#eab35c;font-weight:650;letter-spacing:2px;font-size:13px}h1{font-size:clamp(23px,3vw,48px);margin:.24em 0;letter-spacing:-.03em}
main{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,390px),1fr));gap:18px;margin-top:30px}
article{overflow:hidden;background:#21221c;border:1px solid #494736;border-radius:7px}article:hover{border-color:#eab35c}
img{display:block;width:100%;aspect-ratio:16/9}a{cursor:zoom-in}p{color:#c6c1af;margin:0;max-width:85ch}
article p{margin:0 18px 20px;font-size:15px}h2{font-size:19px;margin:14px 18px 3px;color:#edba68}
</style>
<header>EXPANDED BALLISTICS · STRV-122A · 120 MM</header>
<h1>Projectielen in de vlucht</h1>
<p>Vijftien opnamen uit Sandbox Flat. De camera volgt elke granaat van dichtbij. De beelden zijn afzonderlijk gekadreerd en hebben daardoor een verschillende schaal. Klik op een foto voor het origineel.</p>
<main>$($body -join [Environment]::NewLine)</main></html>
"@ | Set-Content "$dest/index.html" -Encoding utf8
py -3 -c "from pathlib import Path; import sys, re; from PIL import Image; p=Path(sys.argv[1]); files=re.findall('src=.(.+?png)',(p/'index.html').read_text(encoding='utf-8')); assert len(files)==len(set(files))==15; [Image.open(p/f).verify() for f in files]; print('15 PNGs verified')" "$dest"
if($LASTEXITCODE){throw 'Onvolledig overzicht van de projectielen.'}
