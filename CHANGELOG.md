# Sprocket Cold War Pack v1.6.0

For Sprocket 0.2.57.2. Changes since v1.5.2.

## Expanded Ballistics

### FEATURE
- Build your own APFSDS darts in **Detailed** mode: pick the penetrator material, rod length, diameter and sabot weight without affecting your existing shells.
- Open **Test a dart** in the shell editor to compare two rounds head-to-head in the same cannon. Check whether a longer penetrator still fits your autoloader or ammo rack, see how velocity and penetration hold up out to 3,000 m, and shoot both against custom armour layouts at any angle.
- Composite layers inside a **Solid block** can now stack as flat parallel sheets (for angled turret cheeks and add-on wedges) or curve with a cast turret. Pick which face counts as the front and use the amber layer in the cutaway preview to check the stack direction before building.
- Toggle **Recoilless rifle** on a cannon to cut recoil on light vehicles and weapon carriers. With Visual Effects installed, firing also blasts flame and smoke out behind the breech (visual only, so you won't cook your own crew or hull, though you'll want to leave room behind the gun).
- Turn **Sandbox Flat** into a 3,000 m firing range: line up target copies of your tank at a single distance or across all seven range markers from 100 m to 3,000 m, or pick **Ammunition tests** to shoot against steel, composite arrays and three different carousel loadouts using whichever blueprints you choose.

### Improvement
- APFSDS and APDS rounds now shed their sabot petals as they clear the muzzle, and rounds fly with their actual shape in the air, matching the exact length and diameter of your custom darts.
- Track darts downrange with a tracer and spot long-range hits by their impact flash and dust kick-up; both effects can be toggled separately.
- The shell selector now describes what each round does on impact, and the editor illustrates how an APHE fuse, a HEAT jet and a HESH squash head work through armour.
- Combat reports now record range, impact velocity and remaining penetration step by step. Click any numbered layer to see what happened inside, with your latest report saved automatically in the background.
- External ATGM launchers have a more detailed cradle and launch canister, kicking off with an ignition flash and pulsing motor exhaust when fired.

### Balance
- Darts lose speed downrange based on their mass and diameter, using the exact same drag model in flight as in the editor's range preview.
- Penetrators erode as they punch through armour: layer orientation matters, and angled composite arrays can yaw, bend or snap a damaged dart before it reaches the backing plate. Empty air gaps and overlapping freeform geometry no longer add phantom armour thickness.
- APHE bursts now throw both a wide spray of light splinters and heavy casing chunks. Spaced plates strip away more spall from a HEAT jet with each plate crossed, and HESH scabs lethal spall off the inside of the armour into the fighting compartment, limited by how much steel is actually there to break loose.

### BUG FIX
- When a nearly spent dart embeds itself in the steel backing plate behind composite armour, the combat report now finishes cleanly with “Stopped by backing plate” instead of listing phantom internal bounces.
- The ammunition test range now waits for guns to chamber their first round before setting custom carousel ammo counts.

## Plate Destruction

### Improvement
- Thin outer cover plates resting flush against heavy composite armour now dent inward under HE or HESH instead of ripping wide open, though unsupported overhanging edges can still tear away.
- Stopped HEAT jets leave a crater and a cooling scorch mark on the outside of the armour, including on mirrored turret cheeks.
- Heavy blasts and rapid follow-up hits cause fewer hitches, and existing dents and torn edges deform smoothly with the plate as it bends.

### BUG FIX
- Fixed a freeze that could lock up the game when returning to the designer after firing in Sandbox Flat.
- Ricochets no longer punch a false exit crater on the back of a plate, and heat glow, scorch marks and hole walls stay lined up as damaged armour bends further.
- A blast on one side of the hull no longer rips through shielded plates on the far side, and finely sculpted freeform armour is less prone to breaking off too early.
- Cannons stay mounted as long as their mount still holds together; a heavy blast can shear the barrel off at a segment joint while leaving the breech and mantlet in place.
- Hitting a separate add-on plate or side skirt no longer blows the turret off and detonates the carousel underneath.
- Knocking out a fuel tank, engine or ammo rack with APHE or HESH no longer triggers a second artificial explosion on top of the shell burst (normal fires and ammo cook-offs still happen).

## Carousel Autoloader

### Improvement
- Taking a hit to an autoloader can now jam or wreck the mechanism without instantly tossing the turret: a round or heavy fragment actually has to strike a stored shell or propellant charge, and empty slots won't explode.
- A knocked-out loader still holds whatever live rounds were left inside, so follow-up hits can still cook them off, though the same ammo can never detonate twice.
- You can adjust **Minimum fragment weight (g)** under **Audio & Damage** (10 g by default) for carousels, bustle loaders, assisted racks, revolver drums and belt feeds.
- Carousels spawned on the ammunition test range show the actual rounds loaded in each slot without modifying your saved blueprint.

## Thermal Sight

### BUG FIX
- The automatic laser rangefinder now measures, displays and zeroes the gun out to 4,000 m. Touching manual sight elevation switches back to manual zeroing and its vanilla 1,000 m ceiling.
- Restored the missing sight and crew console models, icons and part names in the pack: the commander's panoramic sight, driver and commander consoles, fire-control display and OES-OP sight.

## Gun Sights

### FEATURE
- Pick a default **Starting zoom** level on multi-zoom gunner's sights and save it with your blueprint; the scroll wheel still steps through zoom levels as usual in battle.

### BUG FIX
- Loading older blueprints or component data no longer resets your chosen gunner's sight.
- The sight's range readout now displays laser readings past 1,000 m when used with the updated Thermal Sight mod.

## Floppy Parts

### BUG FIX
- Cloth and rubber parts now tear free when their anchor points are pulled too far apart, so a canvas mantlet cover flies off with a detached turret instead of stretching back to the hull.

## Tactical AI

### BUG FIX
- Hull-down AI gunners keep tracking targets behind a ridge while holding fire until the barrel actually clears the crest, cutting down on shots dumped straight into nearby dunes and slopes.

## Smoke Launchers

### FEATURE
- Right-click a smoke launcher bank to set up anywhere from one to eight tubes across rows, resize them or hide the mounting frame. You can aim the whole bank together or dial in per-tube angles, firing order and launch delays.
- Thick smoke screens now genuinely block line of sight for AI commanders, and AI tanks will fire your custom smoke salvos too.

### Improvement
- Launcher mounts follow sloped armour as you drag them across the hull or turret, and rotate on the plate with Q and E.
- Landed grenades stay on the ground and vent billowing smoke into a low, lingering screen that remains visible in Photo Mode.
- Multiple banks fire together cleanly, with up to 48 grenades queued, airborne or venting smoke at once.

## Visual Effects

### Improvement
- Firing a cannon kicks out a sharp muzzle flash, a fast forward smoke jet, lingering wisps near the barrel and uneven patches of ground dust.
- Recoilless guns blast smoke out behind the breech, while missile launchers kick up ground dust alongside a sharp rear exhaust jet and a smaller flash at the front of the tube.
- Long-range dart hits are easier to spot downrange, while APHE bursts at its detonation point, HEAT throws a splash back along the impact angle and HESH flattens out across the plate.
- Smoke grenades build into a low, soft-edged bank that catches the light naturally as you move the camera.

### BUG FIX
- APHE, HESH and HEAT impacts no longer throw up a duplicate column of black dirt behind the target tank when paired with the updated Expanded Ballistics.
- Fixed muzzle flashes, sparks and dust occasionally cutting out when firing or switching cameras.
