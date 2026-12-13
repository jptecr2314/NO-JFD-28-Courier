# Courier Family 0.3.5

**Nuclear Option 0.34.6 · Balanced · Single-player pre-release**

The AAC-29 can carry a Darkreach or Alkyon on a dedicated centre cradle, with fighters on the wings and tail when they fit. All three aircraft get new landing gear, and the Heavy Hangar now waits for the tail to clear before closing.

## Choose a download

- **[Full package](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/download/v0.3.5/JFD-28-Courier-0.3.5-Balanced-Full.zip)** for a fresh installation. Includes the model bundle and four plugin DLLs. Close the game and merge the included BepInEx folder into your Nuclear Option directory. No script or earlier release is needed.
- **[Cumulative update](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/download/v0.3.5/JFD-28-Courier-0.3.5-Balanced-Update.zip)** for existing installations from 0.3.3 through 0.3.4.1. Keep your model bundle and airframe data. Close the game, extract the ZIP outside the game directory and run Install.ps1 with the game path for automatic checks and a backup. For manual installation, back up the plugin folder outside BepInEx and merge the supplied BepInEx folder instead.
- **[Runtime source](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/download/v0.3.5/JFD-28-Courier-0.3.5-Balanced-runtime-source.zip)** for developers. Players only need one of the first two downloads.

Requires BepInEx, Blueprinter and HeavyHangar. Tested with Blueprinter 2.1.2 and HeavyHangar 0.2.0. FS-20 Vortex Family and Ground Units Pack are optional. Vanilla retro landing support is included.

## What changed

**AAC-29 · Carrier Wing**  
Select a cradle on the overhead view to change the aircraft, fuel, paint and loadout. The layout checks for overlap with neighbouring aircraft. A blocked position keeps its settings without adding weight. Clear the obstruction to use that position again. Filling empty positions preserves selections from temporarily missing mods.

**JFD-28 Courier · Transport**  
The dorsal selector now includes more fixed-wing aircraft. It excludes helicopters, the Tarantula and other members of the Courier family. A warning flags four stock configurations that exceed the 17 m Heavy Hangar opening. The warning does not change the height of the door. When a cargo provider is missing, Apply for session keeps the original saved plan intact.

**BG-280 Bastion · Bay organizer**  
Reopen a mixed layout and Remove follows the highlighted entry, even if the catalogue shows a different item. Failed layout changes recheck the preserved draft. Zoom reuses the map and its controls, which cuts the cost of working with large layouts.

**Across the family**  
The redesigned nose and main gear include moving links and steering on the rear main axles. Hangar doors account for the tail during departure. Courier and Bastion remember separate dorsal profiles and include the carried aircraft in the hangar weight. Damage effects retain the interior panels and spread the first impact calculations across frames.

## Documentation

- [0.3.5 source, build instructions and test notes](updates/0.3.5/README.md)
- [Credits and third-party notices](updates/0.3.5/THIRD_PARTY_NOTICES.md)
- [Previous releases](https://github.com/jptecr2314/NO-JFD-28-Courier/releases)
- [Original 0.3.3 base and feature history](https://github.com/jptecr2314/NO-JFD-28-Courier/blob/v0.3.3/README.md)

The root build files cover the historical base. For 0.3.5 use the versioned folder above. Large simultaneous breakups can still cause frame-time spikes. Multiplayer has not been validated.

## AI disclosure

Developed with AI assistance for code, modelling tools, documentation and testing.
