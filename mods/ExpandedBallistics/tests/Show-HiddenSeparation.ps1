#requires -Version 7.0
param([Parameter(Mandatory)][string]$Folder,[Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
if(Test-Path $Out){throw 'Kies een lege map voor het beeldverslag.'}
$log=Get-Content "$Folder/bepinex.log" -Raw
$labels=[ordered]@{
    apfsds_gen4='APFSDS · Gen 4'
    apfsds_short='APFSDS · Gen 1'
    apds='APDS'
    apds_late='APDS · Laat'
}
$series=foreach($key in $labels.Keys){
    $tag="$key-160"
    $matchesAtTime=[regex]::Matches($log,"Sabot test $tag ms=([\d.]+) pieces=(\d+) spread=([\d.]+) lag=([\d.-]+)")
    if($matchesAtTime.Count -ne 6){throw "Onvolledige vluchtbeelden voor $key"}
    $frames=for($j=0;$j -lt 6;$j++){
        $fields=$matchesAtTime[$j].Groups
        @{file="$tag-split-$j.png";time=[double]$fields[1].Value;parts=[int]$fields[2].Value;lag=[double]$fields[4].Value}
    }
    @{title=$labels[$key];frames=$frames}
}
$data=$series|ConvertTo-Json -Depth 6 -Compress
$rear=foreach($kind in 'standard','vented'){
    $tag="$kind-heat-160"
    if($log -notmatch "Recoil $tag impulse=([\d.]+) energy=([\d.]+) speed=([\d.]+)"){throw "Geen terugslagmeting voor $kind"}
    @{kind=$kind;impulse=[double]$Matches[1];speed=[double]$Matches[3];images=@(0..4|ForEach-Object {"$tag-rear-$_.png"})}
}
$pair=$rear|ConvertTo-Json -Compress -Depth 4
New-Item $Out -ItemType Directory|Out-Null
foreach($image in @($series.frames.file)+@($rear.images)){
    if((Get-Item "$Folder/$image").Length -lt 10000){throw "Geen beeld voor $image"}
    Copy-Item -LiteralPath "$Folder/$image" -Destination $Out
}
@"
<!doctype html><html lang="nl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Vluchtcamera · Expanded Ballistics</title>
<style>
*{box-sizing:border-box}body{margin:auto;padding:3vw;background:#131510;color:#f5f0df;font:16px/1.53 system-ui;max-width:1540px}
header,small{color:#eab35c;font-weight:650;letter-spacing:1.6px;font-size:13px}h1{font-size:clamp(22px,3vw,39px);margin:.35em 0;letter-spacing:-.03em}
h2{margin:1.8em 0 .4em;font-size:25px}p{color:#c6c1af;max-width:88ch}
nav{display:flex;flex-wrap:wrap;gap:6px;margin:12px 0}
button{font:inherit;background:#262821;padding:9px 16px;color:inherit;border:1px solid #47483a;border-radius:4px;cursor:pointer}
button[aria-pressed=true]{color:#17160e;background:#edb354;border-color:#edb354}button:hover{border-color:#edb354}
section{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,385px),1fr));gap:12px;margin:16px 0}
figure{margin:0}img{width:100%;display:block;aspect-ratio:16/9;border-radius:4px}a{cursor:zoom-in}
figcaption{font-weight:600;margin-bottom:6px}span{font-variant-numeric:tabular-nums;color:#eab35c}
</style>
<header>STRV-122A · SANDBOX FLAT · 120 MM</header>
<h1>De sabot komt los</h1>
<p>De vluchtcamera volgt het projectiel en zoomt uit om de losse delen in beeld te houden. Kies een granaat en een tijdstip of gebruik de pijltjestoetsen. Klik op een foto voor het origineel.</p>
<nav id="types"></nav><nav id="steps"></nav>
<figure><figcaption id="caption"></figcaption><a id="zoom"><img alt="Sabot en kern in de vlucht"></a></figure>
<h2>Hetzelfde kanon met en zonder terugslagreductie</h2>
<p>Voor deze test is de loop op een kopie van de tank hoger geplaatst om de uitstoot achter de sluiting te kunnen zien. Beide schoten gebruiken dezelfde HEAT-granaat. De percentages vergelijken de terugslagimpuls die het spel aan het kanon doorgeeft.</p>
<nav id="times"></nav>
<section><figure><figcaption>Standaard · <span id="normal"></span></figcaption><a id="standard"><img alt="Gewoon kanon"></a></figure>
<figure><figcaption>Recoilless rifle · <span id="reduced"></span></figcaption><a id="vented"><img alt="Terugstootloos kanon"></a></figure></section>
<script>
const shots=$data, rear=$pair, el=id=>document.getElementById(id);
let type=0, step=3, moment=1;
function group(id,items,index,select){
  const bar=el(id);
  if(!bar.children.length)items.forEach((v,i)=>{const b=document.createElement('button');b.onclick=()=>{select(i);draw()};bar.appendChild(b)});
  Array.from(bar.children).forEach((b,i)=>{b.textContent=items[i];b.setAttribute('aria-pressed',String(i===index))});
}
function photo(id,path){const a=el(id);a.href=path;a.firstElementChild.src=path}
function draw(){
  const shot=shots[type], frame=shot.frames[step];
  group('types',shots.map(x=>x.title),type,i=>type=i);
  group('steps',shot.frames.map(x=>x.time.toLocaleString('nl-NL')+' ms'),step,i=>step=i);
  el('caption').textContent=shot.title+' · '+frame.parts+' delen · '+Math.round(frame.lag*100)+' cm achter de kern';
  photo('zoom',frame.file);
  group('times',['Afvuren','Flits','Uitstoot','Rook','Uitdoven'],moment,i=>moment=i);
  for(const [i,x] of rear.entries()){
    photo(x.kind,x.images[moment]);
    el(i?'reduced':'normal').textContent=Math.round(100*x.impulse/rear[0].impulse)+'% · '+Math.round(x.speed)+' m/s';
  }
}
document.addEventListener('keydown',e=>{if(['ArrowLeft','ArrowRight'].includes(e.key)){step=(step+(e.key==='ArrowLeft'?5:1))%6;draw()}});
draw();
</script></html>
"@|Set-Content "$Out/index.html" -Encoding utf8
