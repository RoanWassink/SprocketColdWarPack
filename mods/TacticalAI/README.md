# Sprocket Tactical AI

Tactical AI gives AI-controlled tanks role-aware combat behaviour in Sprocket. At spawn, each AI vehicle is analysed and assigned one of six battlefield roles based on its armour, mobility, gun, depression, stabiliser, wheels, missiles, and smoke launchers.

- Version: 0.1.5
- Plugin GUID: `sprocket.tacticalai`
- Needs: no other mod
- Works together with: Expanded Ballistics (ammunition switching), Smoke Launchers (defensive smoke), AI Orders (player commands still take priority), and Sprocket Keybinds (Mod Settings).
- Game version tested: 0.2.56.2

## What it adds

- Automatic role detection across six roles: *Heavy Brawler*, *Hull-Down MBT*, *Light Flanker / Wheeled*, *IFV / Autocannon & ATGM*, *Casemate Sniper*, and *Peek-a-Boom*.
- Role-based combat tactics: AI tanks seek hull-down positions or clear steep crests when gun depression is limited, angle heavy armour during reloads, flank aggressively with light or wheeled vehicles, keep up suppressive fire, and reposition when blocked.
- Flank awareness: AI commanders turn their attention and turret toward exposed threats firing from the flank instead of staying locked onto hidden targets.
- Ammo and autoloader adaptation: AI tanks adapt over-capacity ammo mixes and replace unavailable or date-locked shells so saved design quirks do not leave them unable to shoot.
- Active in Custom Battles and Scenarios.

## How to use it

1. Install the pack and start a Custom Battle or Scenario. Tactical AI runs automatically on spawned AI vehicles.
2. Open **Settings > Mod Settings > Tactical AI** to toggle the mod per game mode or team, enable or disable individual behaviours, or override tank roles.

## Settings

The settings file is `BepInEx\config\sprocket.tacticalai.cfg`. All player-facing options are available in-game under **Settings > Mod Settings > Tactical AI**.

## Building

A .NET 6.0 project in `src\SprocketTacticalAI.csproj`. Build with `dotnet build src\SprocketTacticalAI.csproj -c Release -p:GameDir=<path to Sprocket folder>`.
