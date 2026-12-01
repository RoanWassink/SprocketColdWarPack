# Sprocket Tactical AI

Tactical AI gives AI-controlled tanks smarter, role-aware combat behavior in Sprocket. At spawn, each AI vehicle is analyzed and assigned a battlefield role based on its armour, mobility, gun, depression, stabilizer, wheels, missiles, and smoke launchers.

- Version: 0.1.5
- Plugin GUID: `sprocket.tacticalai`
- Needs: no other mod
- Works together with: Expanded Ballistics (ammunition switching), Smoke Launchers (defensive smoke), AI Orders (player commands still take priority), and Sprocket Keybinds (Mod Settings).
- Game version tested: 0.2.56.2

## What it adds

- **Automatic role detection (6 roles):** *Heavy Brawler*, *Hull-Down MBT*, *Light Flanker / Wheeled*, *IFV / Autocannon & ATGM*, *Casemate Sniper*, and *Peek-a-Boom*.
- **Tactical combat behavior:** AI tanks seek hull-down positions or clear steep crests when gun depression is limited, angle heavy armour during reloads, flank aggressively with light or wheeled vehicles, keep up suppressive fire, and reposition when blocked.
- **Alert flank awareness:** AI commanders turn their attention and turret toward exposed threats firing from the flank instead of staying tunnel-visioned on hidden targets.
- **Forgiving ammo & autoloader handling:** AI tanks automatically adapt over-capacity ammo mixes and replace unavailable or date-locked shells so saved design quirks never leave AI unable to shoot.
- **Game mode aware:** active in Custom Battles, Scenarios, and Expedition while leaving Sandbox target tanks stationary.

## How to use it

1. Install the pack and start a Custom Battle or Scenario. Tactical AI runs automatically on spawned AI vehicles.
2. Open **Settings → Mod Settings → Tactical AI** to toggle the mod per game mode or team, enable/disable individual behaviors, or override tank roles.

## Settings

The settings file is `BepInEx\config\sprocket.tacticalai.cfg`. All player-facing options are available in-game under **Settings → Mod Settings → Tactical AI**.

## Building

A .NET 6.0 project in `src\SprocketTacticalAI.csproj`. Build with `dotnet build src\SprocketTacticalAI.csproj -c Release -p:GameDir=<path to Sprocket folder>`.
