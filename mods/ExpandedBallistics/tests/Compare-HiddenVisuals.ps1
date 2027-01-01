#requires -Version 7.0
param([Parameter(Mandatory)][string]$Before,[Parameter(Mandatory)][string]$After,[Parameter(Mandatory)][string]$Out,
    [string]$FlightBefore)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/Test-HiddenVisuals.ps1" -Folder $After
$names='apfsds_gen4-160','apfsds_gen4-175','heat-160','heat-175'
if(Test-Path $Out){throw 'Kies een nieuwe map voor het verslag.'}
$times=@{}
foreach($pair in @(@('before',$Before),@('after',$After))){
    $side,$dir=$pair
    $log=Get-Content "$dir/bepinex.log" -Raw
    New-Item -ItemType Directory -Path "$Out/$side" -Force|Out-Null
    $times[$side]=@{}
    foreach($name in $names){
        $times[$side][$name]=@(foreach($i in 0..8){
            if($log -notmatch "Exposure $name $i (\d+) ms"){throw "Geen tijdstip voor $name $i"}
            Copy-Item -LiteralPath "$dir/$name-vfx-$i.png" -Destination "$Out/$side"
            [int]$Matches[1]
        })
    }
}
$times|ConvertTo-Json -Depth 4 -Compress|ForEach-Object {$data=$_}
$firstView=0
$flights=''
if($FlightBefore){
    $firstView=3
    Copy-Item -LiteralPath "$FlightBefore/heat-160-flight.png" -Destination "$Out/before"
    Copy-Item -LiteralPath "$After/heat-160-flight.png" -Destination "$Out/after"
    $flights=@'
<h2>HEAT tijdens de vlucht</h2>
<main><figure><figcaption>Voor</figcaption><a href="before/heat-160-flight.png"><img alt="Oude granaat" src="before/heat-160-flight.png"></a></figure>
<figure><figcaption>Na</figcaption><a href="after/heat-160-flight.png"><img alt="HEAT met vinnen en neus" src="after/heat-160-flight.png"></a></figure></main>
'@
}
@"
<!doctype html>
<html lang="nl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Sandbox Flat · schoteffecten</title>
<style>
*{box-sizing:border-box}body{background:#121410;color:#ece9d9;font:16px/1.5 system-ui;margin:0 auto;padding:3vw;max-width:1800px}
header{color:#eab35c;font-weight:650;letter-spacing:2px;font-size:13px}h1{font-size:clamp(22px,3vw,42px);margin:.3em 0}
nav,section{display:flex;flex-wrap:wrap;gap:8px;align-items:center;margin:15px 0}
button{color:inherit;background:#262821;padding:10px 15px;border:1px solid #47483a;border-radius:4px;font:inherit;cursor:pointer}
button[aria-pressed=true]{color:#17160e;background:#edb354;border-color:#edb354}button:hover{border-color:#edb354}
main{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:16px}
figure{margin:0}img{width:100%;aspect-ratio:16/9;display:block;background:#21241d}
figcaption{font-weight:bold;display:flex;justify-content:space-between;margin-bottom:8px}
span{color:#eab35c;font-variant-numeric:tabular-nums}p{color:#c6c1af;max-width:90ch}
@media(max-width:850px){main{grid-template-columns:1fr}}
</style>
<header>STRV-122A · SANDBOX FLAT</header>
<h1>Schoteffecten vergelijken</h1>
<nav id="views"></nav>
<main><figure><figcaption>Voor<span id="tbefore"></span></figcaption><a id="before"><img alt="Oude effecten"></a></figure>
<figure><figcaption>Na<span id="tafter"></span></figcaption><a id="after"><img alt="Nieuwe effecten"></a></figure></main>
<section id="frames"></section>
<p id="note"></p>
<p>Gebruik de pijltjestoetsen om door de reeks te lopen. Klik op een beeld voor de originele opname. Elk paar komt uit twee afzonderlijke speltests. Rook, deeltjes en schade kunnen per schot verschillen.</p>
$flights
<script>
const times=$data, keys=['apfsds_gen4-160','apfsds_gen4-175','heat-160','heat-175'];
const el=id=>document.getElementById(id);
let view=$firstView,frame=1;
function group(id,labels,choose){
  labels.forEach((v,i)=>{const b=document.createElement('button');b.textContent=v;b.onclick=()=>{choose(i);show()};el(id).appendChild(b)});
}
group('views',['APFSDS · monding','APFSDS · Challenger','HEAT · PZ4','HEAT · Challenger'],i=>view=i);
group('frames',['17 ms','50 ms','83 ms','167 ms','333 ms','0,65 s','1,2 s','2,4 s','4 s'],i=>frame=i);
function show(){
  const key=keys[view];
  for(const [id,n] of [['views',view],['frames',frame]])Array.from(el(id).children).forEach((b,i)=>b.setAttribute('aria-pressed',String(i===n)));
  for(const side of ['before','after']){
    const a=el(side),url=side+'/'+key+'-vfx-'+frame+'.png';
    a.href=url;a.firstElementChild.src=url;el('t'+side).textContent=times[side][key][frame]+' ms';
  }
  el('note').textContent=view===0?'Tijd vanaf het afvuren van het 120 mm kanon. De test stuurt het projectiel bij vertrek naar het doel.':'Tijd vanaf de eerste gemeten treffer op '+(view===2?'de PZ4 op 160 meter.':'de Challenger op 175 meter.');
}
document.addEventListener('keydown',e=>{if(['ArrowLeft','ArrowRight'].includes(e.key)){frame=(frame+(e.key==='ArrowLeft'?8:1))%9;show()}});
show();
</script></html>
"@ | Set-Content "$Out/index.html" -Encoding utf8
