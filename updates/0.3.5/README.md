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

## Test notes

At Maris the AAC-29 cleared the hangar with a large aircraft and three fighters. After separate runway alignment at 28% fuel, it reached 2 m above its starting height in 1,004 m with Alkyon and 1,363 m with Darkreach. These distances apply to the tested configurations. With Ground Units Pack 0.1.3, the Courier menu offered ten compatible vehicles with two delivery options each.

Large simultaneous breakups can still cause frame-time spikes. Multiplayer has not been validated. The in-game tests used the preceding candidate. Version 0.3.5 changed version labels and packaging, with no gameplay changes.

## Installation and builds

The update installer accepts 0.3.3, 0.3.3.5, 0.3.3.6, 0.3.3.7, 0.3.3.8, 0.3.4, 0.3.4.1, the local polish preview and 0.3.5. It verifies the base files before replacing anything. Keep a single copy of the Courier plugin.

~~~powershell
.\Install.ps1 -GamePath "C:\Games\Nuclear Option"
~~~

To rebuild both family DLLs, use the source ZIP, your own game installation, the model and data from the full package, and Roslyn csc.exe. Set the paths below to match your machine.

~~~powershell
$plugin = 'C:\Games\Nuclear Option\BepInEx\plugins\br.japensou.nuclearoption.superheavygroundtest'
.\Build.ps1 -GamePath 'C:\Games\Nuclear Option' -CompilerPath 'C:\SDK\Roslyn\csc.exe' -OutputDirectory '.\rebuilt' -BundlePath "$plugin\JFD-28 Courier_0.3.0.nobp" -DataDll "$plugin\SuperheavyAirframeData.dll"
~~~

The build verifies the game, assets and two output DLLs against VALIDATION.json. Type12RetroKit.dll is pinned to 0.5.0. The standalone kit compiler may produce a different module ID.

## Credits

Developed with AI assistance for code, modelling tools, documentation and testing. [Third-party notices](THIRD_PARTY_NOTICES.md)
