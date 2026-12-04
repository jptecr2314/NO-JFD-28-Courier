# JFD-28 Courier 0.3.1 — Balanced (prerelease)

## Fixes in 0.3.1

- **Free armament organizer for the Bastion's current eight bay panels.** In
  single-player, choose Manage armament to position and mix real guns, bombs
  and missiles. The planner measures the actual doors and chamber, checks gun
  deployment and store release paths, and keeps the native weapon rules.
- Batch addition/removal, repeated Fill available, numeric coordinates,
  dragging, rotation and release order work with the current geometry. A
  bounded fill retains only a completely validated plan; repeat it to search
  for more positions. Changing one numeric coordinate preserves the others.
- Mixed gun/bomb release now waits for the gun battery to retract before the
  feeder starts. Native ammunition and projectiles are retained.
- **HeavyHangar departure:** the local player waits for the actual door leaves
  to clear the wings before accelerating out. The reproduced wing breakup
  happened against still-opening hangar leaves, before braking. Joint strength,
  collisions and structural damage are unchanged.
- Aircraft stay assembled in the encyclopedia, including Courier loadouts
  with 19 native slots.
- A refused dorsal-fighter launch no longer advances its weapon cursor. It
  can be tried again after reaching the existing launch envelope (150 m radar
  altitude and 90 m/s, about 324 km/h).

### Validation of this hotfix

In the actual game, Offline: +12/+12/-12, placement and drag rejection,
rotation/order, Apply/reopen/Cancel, all ten catalogue entries and repeated
fill; a mixed 30 mm + 12 GBM loadout preserving 13 exact native placements;
27 native gun rounds with no own-airframe damage; one native GBM projectile
and one round consumed; gun retraction before gear extension. Courier with
full fuel and a full-fuel Vortex, and Bastion with full fuel, left the hangar
and stopped with 20% brake without losing a part. Native damage/repair
regression passed. Unchanged-path encyclopedia and fighter-retry evidence is
reused and identified in VALIDATION.json.

These are controlled local game tests, not a new complete manual takeoff and
landing flight or multiplayer validation. The exact aircraft/version/loadout
of the Discord report was not supplied. The model bundle, airframe-data DLL
and Cargo Retro Landing Kit 0.4.1 are unchanged from 0.3.0.

## Requirements and installation

Nuclear Option 0.34.6, BepInEx 5.4.23, Blueprinter 2.1.1 and HeavyHangar 0.2.0.
Cargo Retro Landing Kit 0.4.1 is bundled. Close the game and replace the older
Courier package through the mod manager, or use Install.ps1 from the ZIP.
Single-player and mission editor; the free armament organizer is SinglePlayer
only. Multiplayer remains unsupported.

## Credits

GE-87-3-A engines by MoistSquid, modified, CC BY 4.0:
https://creativecommons.org/licenses/by/4.0/
https://sketchfab.com/3d-models/ge-87-3-a-84ebcc9e701249cb9a229a794a962a2c
MoistSquid does not endorse this mod. Earlier AI assistance: Claude (Anthropic);
this hotfix: Codex (OpenAI), for code, tools, tests and documentation.

See the README for the full feature history and known limitations.
