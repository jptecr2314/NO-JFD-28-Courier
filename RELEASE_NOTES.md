# JFD-28 Courier 0.3.3 — Balanced (prerelease)

## Fixes in 0.3.3

- **Bastion bomb release:** the native 420-bomb preset now uses the current
  eight forward-stowing bay panels. It no longer waits for the retired folding
  door geometry. Native ammunition, projectiles and door-clearance checks stay
  in use.
- **Bastion breakup with a full AGM-68 bay:** synchronize the freshly created
  rigid bodies once before the first physics step at the HeavyHangar spawn.
  The reproduced initial pose mismatch no longer tears engines, wings and
  the bay off while stationary. Joint strength, structural damage, store mass
  and subsequent motion are unchanged; no load cap was added.
- **Damage diagram on both aircraft:** the eight engine-fire captions fit
  their warning slots, and empty red placeholder backgrounds no longer merge
  into a rectangle over the aircraft diagram. Native alerts, colors, sounds
  and part damage masks are preserved.
- **Bastion wheels and landing gear:** apply the existing rubber/metal atlas
  to the animated gear. The 28 wheels and their struts retain the correct
  texture through all three native livery UV layouts. Courier gear was
  already textured and follows its existing path.

Includes the 0.3.1 fixes: free armament planning for the current bay doors,
mixed gun/bomb release, hangar-door clearance before departure, assembled
encyclopedia previews, and retrying a refused dorsal-fighter launch.

### Validation

Actual Offline game checks covered 872 AGM-68 with full fuel, a 75.4 m taxi
and braking without lost parts; a native 420 to 419 bomb release with a real
projectile; a mixed gun/bomb loadout with 27 native shots and no own damage;
native damage/repair and engine-fire captions; and all 120 animated gear
renderers, including 28 wheels, through UV0, UV1, UV2 and back to UV0.
Gear closeups were inspected in the game. VALIDATION.json identifies exact
tested binaries and the earlier tests reused for unchanged paths.

No multiplayer test or new complete manual takeoff/landing cycle is claimed.
The 420-bomb preset was checked through one real release, not full depletion.
The model bundle, airframe-data DLL and Cargo Retro Landing Kit 0.4.1 are
unchanged. The model intentionally retains its 0.3.0 filename.

## Requirements and installation

Nuclear Option 0.34.6, BepInEx 5.4.23, Blueprinter 2.1.1 and HeavyHangar 0.2.0.
Cargo Retro Landing Kit 0.4.1 is bundled. Close the game and replace the older
Courier package through the mod manager, or use Install.ps1 from the ZIP.
Keep one Courier/Bastion package active. Single-player and mission editor;
the free armament organizer is SinglePlayer only. Multiplayer is unsupported.

## Credits

GE-87-3-A engines by MoistSquid, modified, CC BY 4.0:
https://creativecommons.org/licenses/by/4.0/
https://sketchfab.com/3d-models/ge-87-3-a-84ebcc9e701249cb9a229a794a962a2c
MoistSquid does not endorse this mod. Earlier AI assistance: Claude (Anthropic);
these fixes: Codex (OpenAI), for code, build/test tools and documentation.
See the README for the complete feature history and known limitations.
