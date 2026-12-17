# Courier Family 0.3.5.2 | Large Aircraft Hangar & cockpit startup

**Nuclear Option 0.35 · Balanced · Single-player pre-release**

The JFD-28 Courier, BG-280 Bastion and AAC-29 can now deploy from the stock **Large Aircraft Hangar**. Heavy Hangar is optional. Open the Courier family menu at a compatible base, choose your aircraft and wait for the doors to clear the wings before taxiing straight out. Mission restrictions, ownership and stock still apply.

### What's new

- **AAC-29 carrier operations.** The standard hangar cleared both a full wing of eight stock FS-20s and a single Darkreach on the central cradle. The departure logic checks the moving doors and allows room for the tail before closing.
- **Courier and Bastion cockpit startup.** In the cockpit on the ground, advance the throttle or use Toggle Engine to start the native checks. The primary display shows your variant, fuel and electrical charge. The game controls the physical HUD/HMD sequence and the transition to operating instruments. Air starts skip the sequence.
- **Airframe stability.** Corrected the physical joints between aircraft sections for the 0.35 physics update.

### Installation

1. Close the game. Use BepInEx 5 and Blueprinter 2.2.0 with Nuclear Option 0.35.
2. Extract **JFD-28-Courier-0.3.5.2-Balanced-Full.zip** into the game folder, replacing the previous Courier files. The runtime source archive is for developers.
3. Keep one copy of the included Type12RetroKit.dll 0.5.1. Ground Units is optional. You do not need to install Heavy Hangar.

### Cargo

Choose **Custom Cargo** in Cargo Bay, then **Manage Cargo**. The native panel respects available stock and space. The Courier carries up to 200 t on a 31.98 × 6.10 m deck with 4.10 m of clearance. The rear load exits first. Switch **Vehicles / Parachute** to **Vehicles [RK]** for retrojet delivery.

### Tested in Free Flight

On build 27462665, all four configurations spawned and taxied out of the stock large hangar without losing parts or mounted aircraft. The family menu opened the correct preview for each owned aircraft. Courier and Bastion startup checks covered both inputs, camera changes, interrupted starts, respawns, air starts and legacy HUD mode. Physical HUD playback was verified through game telemetry.

Multiplayer, every loadout and every airfield remain unverified. Large breakups can still cause frame-time spikes.

Developed with AI assistance. See the README for credits.

## Build

Use the runtime source package and the two model files from the full package. Adjust the example paths.

~~~powershell
$plugin = 'C:\Games\Nuclear Option\BepInEx\plugins\br.japensou.nuclearoption.superheavygroundtest'
.\Build.ps1 -GamePath 'C:\Games\Nuclear Option' -CompilerPath 'C:\SDK\Roslyn\csc.exe' -OutputDirectory '.\rebuilt' -BundlePath "$plugin\JFD-28 Courier_0.3.0.nobp" -DataDll "$plugin\SuperheavyAirframeData.dll"
~~~

The build verifies the game, assets and two output DLLs against VALIDATION.json. Type12RetroKit.dll is pinned to 0.5.1. The standalone kit compiler may produce a different module ID.

## Credits

Developed with AI assistance for code, modelling tools, documentation and testing. [Third-party notices](THIRD_PARTY_NOTICES.md)

