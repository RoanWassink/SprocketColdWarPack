# Sprocket Tactical AI (`sprocket.tacticalai`)

`Sprocket Tactical AI` geeft AI-tanks (zowel vijanden als computergestuurde bondgenoten) een gevechtsstrategie die past bij het daadwerkelijke ontwerp van hun voertuig. Bij het verschijnen op het slagveld scant de mod het voertuig één keer en kiest automatisch een passend rolprofiel.

## Zes tankrollen

1. **Doorbraak / Zware tank (`BreakthroughHeavy`)** — dik voorpantser en hoge massa.rukt langzaam en schuin vooruit (angling), houdt de neus richting de grootste dreiging en trekt pas bij een echte penetratie tijdelijk terug achter dekking.
2. **Scherpschutter / Tankjager (`SniperTankDestroyer`)** — zwaar kanon met hoge penetratie of kazemat-opbouw zonder draaikoepel. Zoekt heuvelruggen op (hull-down zodat de onderromp gedekt blijft), bewaart afstand en verplaatst zich naar een nevenpositie als een vijand te dichtbij komt.
3. **Flankeerder / Lichte & Wieltank (`FlankerLightWheeled`)** — hoge snelheid, pk/ton of wielonderstel. Vermijdt frontale duels tegen zware tanks, rijdt via wijde flankroutes om de vijand heen en blijft in beweging.
4. **Slagveldtank / Medium & MBT (`BrawlerMediumMbt`)** — uitgebalanceerd pantser, kanon en mobiliteit. Wisselt tussen hull-down vuurposities en gecoördineerde flankbewegingen; met een gestabiliseerd kanon vuurt hij ook rijdend op korte tot middellange afstand.
5. **Kazemat-stormkanon (`AssaultGunCasemate`)** — zwaar frontpantser zonder draaikoepel en kortere gevechtsafstand. Houdt de romp strak op het doel gericht, sluit gecontroleerd op en voorkomt omtrekking.
6. **Ondersteuning / Autocannon & Raketvoertuig (`SupportAutocannonAtgm`)** — snelvuurkanon of geleide antitankraketten. Houdt veilige afstand, richt op lichte voertuigen of kwetsbare zijdes en staat stil zolang een geleide raket onderweg is.

## Vuurdiscipline en onderdrukkend vuur

- Zolang er vrij zicht en schootsveld is, **blijft de AI schieten** — ook als het voorpantser van het doelwit dik is. Onderdrukkend vuur en het beschadigen van rupsbanden, wielen, loopwerk, reactief pantser en lopen blijven daardoor volop werken.
- Zijn er tegelijk meerdere doelen zichtbaar, dan krijgt een doelwit dat wél te penetreren is of zijn flank toont voorrang.
- Ketsen schoten herhaaldelijk zonder effect af op een zwaar voorpantser, dan blijft de tank niet eindeloos op dezelfde plek stilstaan maar zet hij actief een flankeer- of terreinverplaatsing in om een betere hoek te zoeken.
- Vuur inhouden gebeurt uitsluitend wanneer een heuvel of obstakel de schietlijn fysiek blokkeert (bijvoorbeeld diep achter een heuvelrug tijdens herladen).

## Samenwerking met andere mods

Alle koppelingen zijn optioneel (zachte afhankelijkheden):
- **AI Orders (`sprocket.aiorders`):** directe spelersbevelen aan eigen eenheden hebben altijd voorrang boven de automatische AI-strategie.
- **Expedition (`sprocket.expedition`):** werkt in Custom Battles, Scenario's én Expedition-gevechten, met behoud van verhoogd zicht en de eigen gevechtsstijl van eindbazen.
- **Expanded Ballistics (`sprocket.expandedballistics`):** kiest bij gemengde munitie de beste granaat voor het doelwit en houdt raketvoertuigen stil zolang een ATGM naar het doel vliegt.
- **Smoke Launchers (`sprocket.smokelaunchers`):** schiet automatisch rookgranaten af bij penetratie of zware schade tijdens het terugtrekken naar dekking.
- **Wheeled Vehicles, Stabilization & Hydropneumatic:** herkent wieltanks en kanonstabilisatie automatisch bij het bepalen van de gevechtsrol.
- **Mod Settings (`sprocket.keybinds`):** alle belangrijke spelersinstellingen zijn direct in het Mod Settings-menu aan te passen.
