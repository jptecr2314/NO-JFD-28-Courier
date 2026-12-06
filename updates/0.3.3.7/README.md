# JFD-28 Courier family 0.3.3.7 Balanced (prerelease)

## AAC-29 engines

- Refitted nacelle-to-pylon joints and removed leftover donor supports. The two engines are rated at 750 kN each.
- Added textured internal frames and longerons, native damage progression, exposed structure after detachment, and native repair. The starboard tears have smoother edges, localized soot and reduced relief around the openings.
- The core exhaust has an open, recessed annular passage around a closed cone. The fan has a separate external annular duct with an open passage and a metal liner. The nozzle and cone have their own heat-stained metal finish.
- Native heat distortion now originates at the core exhaust annulus and travels aft on both engines. The isolated game test commanded full throttle and observed around 680 kN and 89% RPM per engine at capture.

This cumulative runtime update also includes the earlier 0.3.3.6 Bastion bay catalog expansion, individual mounting and legacy rack migration.

## Installation

Requires Nuclear Option 0.34.6, BepInEx, Blueprinter, HeavyHangar and an existing Courier family 0.3.3, 0.3.3.5 or 0.3.3.6 installation with its original model bundle and airframe data. Install the [0.3.3 base](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/tag/v0.3.3) first if needed. Close the game, extract the update to its own folder and run `Install.ps1 -GamePath '<Nuclear Option installation>'`. The installer checks the base files and makes a rollback backup.

The powered heat check was run offline. The preceding duct revision was also tested for damage, detachment and repair. See VALIDATION.json for the tested builds. Multiplayer is unsupported.

Third-party credits are included in the package. AAC-29 engine geometry adaptation from the 777x-9 model by ahmdmhdymhmdshwat5, CC BY 4.0. Earlier AI assistance by Claude (Anthropic). This revision was developed and tested with Codex (OpenAI).

## Build the changed runtime

Run `Build-CurrentAirframeDamage.ps1` with your game path, Roslyn net472 csc.exe, output directory, the base package's SuperheavyAirframeData.dll and this update's SuperheavyGroundPhysics.dll. The script verifies those two inputs and builds CurrentAirframeDamage.dll. This snapshot targets the existing 0.34.6 game references.
