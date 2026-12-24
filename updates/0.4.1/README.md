# JFD-28 Courier and BG-280 Bastion 0.4.1

Single-player pre-release for Nuclear Option 0.35.4, Steam build 27635720. This build includes two aircraft. Keep a copy of older missions before editing them. If a mission needs another family variant, use the package it was made with.

## JFD-28 Courier

Choose Custom Cargo, then Manage Cargo. Cargo Organizer 2.0 uses the game inventory. Select a unit, add one or fill available space. Drag loads on the deck and choose a parachute or retro kit per vehicle. Numbers indicate release order. Move blocked loads or change the order before applying. The mission stores the list of units. The last layout and delivery settings for each of the 24 most recent distinct ordered lists stay on this PC. Ground Units remains optional. During AI cargo delivery, the Courier limits steep descents and excessive bank while following the native drop route. The Mission Editor now retains the cargo and uses one ramp controller with a separate folding extension.

In flight the Courier moves vehicles along the ramp more quickly. The previous vehicle must still clear the ramp. The original ground speed, door operation and release physics are retained.

## BG-280 Bastion

Choose Manage armament to open Armament Organizer 2.0. Select a weapon to see its profile, enter a quantity and choose Add. Review the release order, mass, estimated cost and volume. The volume indicator uses bounding boxes. Clearance checks determine whether the load fits. Red marks a placement problem and gold marks an obstructed exit. Choose Next conflict to find the affected item.

Save a valid layout in one of three local slots. Saving replaces that slot. Load brings back the positions, heights, orientation and release order for review. Choose Apply to loadout to equip the aircraft.

The Mission Editor keeps unused weapon stations empty when it restores a custom bay. The eight working doors define the release path. The blueprint drops 3,232 obsolete marker objects.

## Shared changes

Both organizers show the nose on the left and group loaded items by type. Click a row to cycle through matching items. The + button adds one even when a larger batch is selected. The minus button removes the last matching item in the release order. Right-click a specific item on the map to remove it. Drag to adjust its position and use Earlier or Later to change the release order. Group mass includes fitted retro kits.

The family selector explains common availability problems, including hangar status and missing components. Select a loaded dorsal fighter for launch feedback and its minimum altitude and speed. The turret check now includes obstacles at the muzzle. Secondary cockpit displays use lighter render targets. Damage rendering reuses component references and avoids repeated allocation during visibility checks.

Both aircraft retain the dorsal fighter selector, the JPTSA_OS cockpit startup and access to the large aircraft hangar. The structural setup avoids triggering a hit on intact aircraft at the start of AI taxi. Damage and ejection remain active. Two lighter mesh sets respond to distance and zoom. Collisions, damage, bay planning and instruments use the original geometry.

## Package

Download [JFD-28-Courier-0.4.1-Balanced-JFD-BG.zip](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/download/v0.4.1/JFD-28-Courier-0.4.1-Balanced-JFD-BG.zip). Close the game, remove the previous Courier package and extract the ZIP into the Nuclear Option folder. Keep a backup of missions that depend on the AAC-29. This release includes the JFD-28 and BG-280 only. Use the stock Large Aircraft Hangar. Ground Units is optional.

Use BepInEx 5 and Blueprinter 2.2.1 or newer. The tested setup uses BepInEx 5.4.23.6 and Blueprinter 2.2.2. Keep only one family plugin and one copy of the included Type12RetroKit 0.5.1. The original .nobp filename is retained for upgrades. Use single-player. Multiplayer is unverified.

## Build

Use the runtime source package and the original Type12RetroKit.dll and both model files from the full package. Adjust the example paths.

~~~powershell
$plugin = 'C:\Games\Nuclear Option\BepInEx\plugins\br.japensou.nuclearoption.superheavygroundtest'
.\Build.ps1 -GamePath 'C:\Games\Nuclear Option' -CompilerPath 'C:\SDK\Roslyn\csc.exe' -OutputDirectory '.\rebuilt' -BundlePath "$plugin\JFD-28 Courier_0.3.0.nobp" -DataDll "$plugin\SuperheavyAirframeData.dll"
~~~

The build verifies the game, model assets and compiled DLLs against VALIDATION.json. Type12RetroKit.dll is pinned to 0.5.1.

To verify all distance models, run `py -3.12 tools/VerifyFamily.py`. To regenerate the model and level-of-detail table from the public 0.3.5.4 asset, run `py -3.12 tools/BakeFamily.py "<original .nobp>" "<separate output directory>"`. The bake uses UnityPy, numpy and meshoptimizer 0.2.30a0. The in-game build only requires the provided table and the 0.4.1 assets.

## Credits

Developed with AI assistance. [Third-party notices](THIRD_PARTY_NOTICES.md)


## Bay operation on 0.35.4

On the Bastion, choose an item to add, press Add or Fill available and then Apply to loadout. The loaded-item list selects a store for editing. The bay targets a 0.40 s interval when ready. Door motion, safety, retraction and target requirements can delay a release. Airborne starts refresh internal contact exclusions before the first physics step.
