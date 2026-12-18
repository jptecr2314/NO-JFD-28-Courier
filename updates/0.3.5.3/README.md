# Courier Family 0.3.5.3 | JPTSA_OS

**Nuclear Option 0.35 · Steam build 27504219 · Balanced · Single-player pre-release**

This build updates the spawn compatibility check for the current Steam hotfix. Update the game before installing. The JFD-28 Courier and BG-280 Bastion now show their own aircraft during startup. Each animation uses 80 views of the corresponding in-game model. The primary display shows the full aircraft name, the JPTSA_OS profile and the live system checks.

- **Courier** loads `JFD_28_COURIER.jprfl`.
- **Bastion** loads `BG_280_BASTION.jprfl`.
- Shorter separators and a resized title keep the checks and filename readable.
- In the cockpit on the ground, advance the throttle or use **Toggle Engine**. The game still controls ignition, audio and HUD/HMD timing.

### Installation and updates

1. Close the game. Use BepInEx 5 and Blueprinter 2.2.0 with Nuclear Option 0.35.
2. Extract **JFD-28-Courier-0.3.5.3-Balanced-Full.zip** into the game folder, replacing the previous Courier files. The runtime source ZIP is for developers.
3. Keep one copy of the included Type12RetroKit.dll 0.5.1. Ground Units and Heavy Hangar remain optional.

The stock Large Aircraft Hangar still supports all three aircraft. The AAC-29 Carrier Wing and Courier's native **Custom Cargo → Manage Cargo** workflow are unchanged.

### Test scope

Tested offline on build 27462665 with throttle startup on the Courier and Toggle Engine on the Bastion. Checked the animated aircraft, profile titles, physical HUD startup events and return to normal instruments. The AAC-29 spawned and taxied out of a stock Large Aircraft Hangar carrying a Darkreach. Cargo workflows were unchanged and were not retested for this revision. Multiplayer remains unverified.



## Build

Use the runtime source package and the two model files from the full package. Adjust the example paths.

~~~powershell
$plugin = 'C:\Games\Nuclear Option\BepInEx\plugins\br.japensou.nuclearoption.superheavygroundtest'
.\Build.ps1 -GamePath 'C:\Games\Nuclear Option' -CompilerPath 'C:\SDK\Roslyn\csc.exe' -OutputDirectory '.\rebuilt' -BundlePath "$plugin\JFD-28 Courier_0.3.0.nobp" -DataDll "$plugin\SuperheavyAirframeData.dll"
~~~

The build verifies the game, assets and two output DLLs against VALIDATION.json. Type12RetroKit.dll is pinned to 0.5.1. The standalone kit compiler may produce a different module ID.

## Credits

Developed with AI assistance. [Third-party notices](THIRD_PARTY_NOTICES.md)

