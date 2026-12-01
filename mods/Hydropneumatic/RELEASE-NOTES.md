<!-- sp-compat {"hamish.sprocket": "0.2.56.3", "bepinex.bepinex": "6.0.0-be.788"} -->

**Required dependency: Sprocket Keybinds API (>=0.1.10 <0.2.0). Hydropneumatic will not load without it. The full pack includes it: keep its DLL installed.**

Raise, lower, pitch and roll (side-lean) your tank while driving, with optional independent front/rear control.

## 0.5.2 - automatic pitch leveling for nose-heavy / tail-heavy vehicles

- **Auto-level pitch:** added a smooth, over-damped pitch-trim controller (enabled by default, toggleable per vehicle in the **Hydropneumatic** designer panel and saved in the blueprint) that balances front and rear wheel deflection on nose-heavy or tail-heavy tanks. Because it measures suspension sag relative to the commanded stance rather than world horizon, it keeps vehicles level without fighting slopes or overriding manual pitch controls, and freezes cleanly while airborne.

## 0.5.1 - physics stability, true neutral reset & compact inspector

- **True neutral reset (`Home`):** fixed a preload-sag bug where dynamic compression progression reduced static wheel preload on heavier front wheels (leaving the tank leaning forward after reset). `Home` now also returns front, rear and roll proportionally together (at ≥ 80 mm/s) and wakes a sleeping rigidbody so the tank settles level.
- **Reduced wheel sliding during tilt/roll:** scaled native `suspensionMaxDisplacement` with positive lift so raising or tilting no longer slams the bump-stop constraint prematurely; halved per-end tilt/roll rate so total differential speed matches `Speed` (instead of 2×); tuned default side lean to 60 mm per side (still configurable up to 500 mm).
- **Compact native inspector layout:** moved HPS settings into one collapsible `Hydropneumatic` dropdown using standard native slider labels and single-line hint text, eliminating oversized headers and excessive blank lines.

## 0.5.0 - side lean, responsiveness, performance and designer fixes

- **Side lean (roll):** added **HPS / Lean left** and **HPS / Lean right** keybinds (defaults Left/Right arrows) and a **Maximum side lean (mm)** slider, with symmetric headroom clamping so leaning never shifts mean ride height or pitch. **HPS / Neutral** smoothly returns height, pitch and roll together.
- **High-FPS Neutral fix:** latched Neutral key presses across render frames so fast monitors no longer drop presses between physics ticks.
- **Zero-allocation physics loop:** replaced per-tick JSON copy and LINQ allocations in `FixedUpdate` with direct field copy and reusable buffers; cached era-date checks per spawned track and cached reflection lookups in layout memory.
- **Designer improvements:** fixed the outdated 1945 date message to **1 January 1967**, made **Reset HPS settings** and the **Independent controls** toggle redraw the panel immediately (without affecting sliders), and added an **Estimated arm travel** readout based on the current arm geometry.
- **Cleaner blueprints & memory:** stopped writing `sprocketHydropneumaticV1` into vanilla tanks without HPS and stopped retaining unloaded vanilla `TrackBlueprint` instances.
- **Framework integration:** switched diagnostics to the standard `[Diagnostics] DetailedLogging` key and registered global settings in the in-game **Mod Settings** menu (Sprocket Keybinds >=0.1.10).
- **Verified for Sprocket 0.2.56.3:** all 18 Harmony targets audited (0 ICF collisions, 0 new hooks added).

## 0.4.4 - date balance

- The Hydropneumatic part and `HydroEraPolicy` use 1967.01.01 instead of 1945.09.03.
- The exact final-era sentinel 9999.12.31 makes the part available instead of being compared with the last finite era start.
- A too-early imported part keeps its identity, keeps the native suspension and logs one warning.

## Requirements and update

Sprocket 0.2.56.3, Windows x64 and an already-working Sprocket Mod Loader / BepInEx 6 IL2CPP setup. **Loader not included. Quality of Life not required.**
- Sprocket Keybinds (>=0.1.10 <0.2.0), installed separately once. This is required: without a compatible API, BepInEx skips this mod. The full pack includes it.

Close the game, back up matching files and saves, then merge the mod's folders into the game directory. Keep one DLL per plugin and preserve customized configs. See the README for exact use, controls, limitations and uninstall instructions.

[Support my ChatGPT budget and help me reverse engineer Sprocket to make more mods](https://www.paypal.com/donate/?hosted_button_id=7PE3SDBETXFQ6).

[Separate loader installation](https://github.com/Hans21223/Sprocket-Mod-Loader).

