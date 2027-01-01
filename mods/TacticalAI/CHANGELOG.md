# Changelog — Sprocket Tactical AI

## Cold War Pack v1.6.0

### BUG FIX
- Hull-down AI gunners keep tracking targets behind a ridge while holding fire until the barrel actually clears the crest, cutting down on shots dumped straight into nearby dunes and slopes.

## 0.1.5 — 2026-11-30
- Opgelost: AI-tanks die niet konden laden of schieten door een fout in de munitiemix of autolader van hun blueprint (zoals *Leopard 2a6-AMAP* met `40` patronen in een rek voor `33`, of *STRV-122A* met `36` patronen in een rek voor `33`, waardoor de autolader geblokkeerd bleef). Te grote munitiemixen bij AI-voertuigen worden nu in het gevecht automatisch in verhouding teruggebracht naar wat fysiek in de rekken/autolader past met behoud van alle granaattypes, niet-beschikbare of datum-geblokkeerde granaattypes worden automatisch vervangen door een passend type of standaardmunitie, en als een mix om een andere reden ongeldig is schakelt de AI direct over op zijn gewone rekken/autolader.
- Verbeterd: ook een te vroege voertuigdatum op een AI-autolader of AI-raketwerper en een kapotte nulcapaciteit-toewijzing op een AI-autolader worden in het gevecht automatisch vrijgegeven, zonder opgeslagen blueprints op schijf te wijzigen (instelbaar onder *Mod Settings → Tactical AI → Advanced*).

## 0.1.4 — 2026-11-29
- Opgelost: vijandelijke (en rijdende/gestabiliseerde) tanks die niet of nauwelijks schoten. In Sprocket deelden aanvalsopdrachten en rij-opdrachten met *CancelOnNextOrder* onder water hetzelfde annuleringskanaal (`oneOffMoveOrderCts`), waardoor elke rij- of remactie het lopende richt- en vuurproces van de schutter afbrak en diens reactieteller telkens weer op nul zette. Aanvalsopdrachten draaien nu op een losstaand kanaal (`Explicit`) en alle bewegingen lopen rechtstreeks via de bestuurder zonder het richten/vuren ooit te onderbreken.
- Opgelost: tanks met een nog ongeladen kanon bij de start van een gevecht (zoals tanks met een magazijn- of carrousel-autolader) reden meteen achteruit de dekking in alsof ze net geschoten hadden en bleven door *Hold Fire* achter een heuvel ongeladen. Ongeladen kanonnen blijven nu altijd op *Fire at Will* met actieve laadaansturing tot de granaat daadwerkelijk geladen is, en trekken zich alleen na een echt gelost schot terug om te herladen.
- Verbeterd: korte zichtonderbrekingen (stof, rook of net over een heuvelrand, tot `2,5` seconden) breken een lopende richtopdracht niet meer af, en zodra het kanon het gekozen doel heeft overgenomen schakelt het kijkveld van de commandant naadloos terug naar vloeiend volgen.

## 0.1.3 — 2026-11-29
- Opgelost: vijanden en bondgenoten die op heuvelachtig terrein (zoals *Dunes*) naar een vijand achter een heuvel bleven staren, zelfs wanneer ze vanaf de zijkant vrij beschoten werden. Het kijkveld en de doelkeuze van de commandant worden nu actief meegestuurd naar de gekozen schutter met vrij schootsveld, en als een dichterbij staande tank achter een heuvelrug de richtkeuze blokkeert, focust de commandant zijn blikveld gericht op de open vijand.
- Opgelost: tanks met weinig kanondepressie (zoals `-3,8°`) die boven op of achter een duin op `0` meter van hun eigen positie bleven steken tussen naar voren kruipen en stoppen. Terrein- en schietposities liggen nu altijd minimaal `14+` meter verderop (inclusief voorwaartse stappen over de duinkam) en een ingezette verplaatsing wordt niet meer na een kwart seconde afgebroken.
- Opgelost: lichte flankeerders zonder stabilisator die elke kwart seconde wisselden tussen flankeren en stilstaan zonder weg te rijden of te vuren, plus een automatische doorbraak-verplaatsing als een stilstaande tank met geladen kanon langer dan `4,5` seconden geen schot kan lossen.
- Verbeterd: middelzware rupsvoertuigen boven `28` ton met dunner pantser (zoals de `36,7` ton *M.48 Spatha*) worden niet meer als lichte verkenner ingedeeld, en de verhoogde Expedition-kijkhoogte verlaagt het zicht van een commandant nooit meer onder zijn eigen koepeldak wanneer de speler in het vizier inzoomt.

## 0.1.2 — 2026-11-29
- Opgelost: AI-tanks richtten en schoten niet op vijanden of op de speler. De zichtlijn-straal raakte de losse koepel-/kanononderdelen (`VehicleCompartment.Root`) van het vurende voertuig of doelwit zelf en verbruikte één gedeeld raycast-budget voor alle tanks tegelijk, waardoor bijna alle eenheden ten onrechte op *Hold Fire* sprongen zonder aanvalsopdracht.
- Opgelost: kanonnen richten hun koepel nu al actief naar een gespotte vijand terwijl ze achter een heuvelrug naar een schootsveld rijden, en stappen direct over op volwaardig richten en vuren zodra de loop vrij zicht heeft.
- Opgelost: ongestabiliseerde tanks remmen met een geladen schot kort af om gericht te vuren voordat ze tijdens het herladen verder manoeuvreren; gestabiliseerde tanks nemen bij hobbelig terrein een korte schietpauze als een geladen schot te lang niet gelost kon worden; wielvoertuigen met een 360°-koepel remmen rechtuit af in plaats van eerst hun hele romp te willen keren.
- Verbeterd: lichte ATGM-raketvoertuigen met groot kaliber lanceren nu netjes vanuit stilstand op afstand, en zware 140mm+ wieltanks met ~12–13,5s herlaadtijd volgen de *Peek-a-Boom*-tactiek.

## 0.1.1 — 2026-11-29
- Opgelost: harde crash na circa 5 seconden in een Expedition-gevecht bij het eerste vijandcontact. De crash kwam door een kapotte IL2CPP-wrapper rond `LongtermTargetBuffer.TryGet` (stack-overschrijving bij een `out`-struct); vervangen door veilige directe aflezing van geblokkeerde/doordringende treffers, plus een automatische testcontrole die dit type wrapper voortaan blokkeert.
- Opgelost: doelwittanks op de Sandbox-oefenbaan (zowel gewone als platte Sandbox) blijven weer gewoon stilstaan; `SprocketTacticalAI` wordt in Sandbox en in de voertuigeditor nu volledig uitgeschakeld.
- Verbeterd: nauwkeurigere penetratieschatting voor klein- en middelkaliber kanonnen (zoals 30mm snelvuurkanonnen) en nette weergave van herlaadtijden in het logboek.

## 0.1.0 — 2026-11-28
- Eerste uitgave van `SprocketTacticalAI` (`sprocket.tacticalai`).
- Automatische voertuigscan bij het verschijnen op het slagveld (pantseropbouw, kanonpenetratie, draaikoepel vs. kazemat, snelheid/pk-per-ton, wielen, stabilisatie, autocannon en raketten).
- Zes gevechtsrollen: Doorbraak/Zwaar, Scherpschutter/Tankjager, Flankeerder/Wieltank, Medium/MBT, Kazemat-stormkanon en Ondersteuning (Autocannon/ATGM).
- Terreinzoeker voor hull-down heuvelruggen, terugtrekdekking tijdens herladen en wijde flankeerposities.
- Natuurlijk schietgedrag: vrij schootsveld betekent blijven vuren voor onderdrukkend vuur en onderdeelschade; herhaalde afketsers prikkelen actief flankeren in plaats van stilstand.
- Optionele koppelingen met `AI Orders`, `Expedition`, `Expanded Ballistics`, `Smoke Launchers`, `Wheeled Vehicles`, `Stabilization`, `Hydropneumatic` en `Mod Settings`.
