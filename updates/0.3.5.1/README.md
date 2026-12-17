# Courier Family 0.3.5.1 | Cold Front

**Nuclear Option 0.35 · Balanced · Single-player pre-release**

The JFD-28 Courier now loads vehicles and supplies through the same cargo manager as the C-75 Mercator. Pick **Custom Cargo** in **Cargo Bay**, open **Manage Cargo**, and add units to the deck. The list follows local stock and space limits. Clear the bay to start over.

The Courier has a continuous 31.98 × 6.10 m deck with 4.10 m of clearance and a 200 t cargo limit. Fuel and other equipment still count toward aircraft weight. The rear load exits first. **Vehicles / Parachute** switches to **Vehicles [RK]** for retrojet delivery in solo play. The choice applies to the vehicle bay and persists locally. Ground Units is optional and ships separately.

### What changed

- Updated all three airframes for 0.35, including damage, engine audio, cockpit warnings and saved weapon mounts.
- Replaced the Courier's legacy slot organizer with native packing, cargo mass, deployment and HUD tracking. Rebuild old cargo presets in the new panel.
- Updated the shared Type-12 Retro Kit to 0.5.1. It ships inside the package.

### Install

1. Close the game. Use BepInEx 5 and Blueprinter 2.2.0.
2. Install [Heavy Hangar 0.2.0](https://github.com/IornMan1213/NO-HeavyHangar/releases/tag/v0.2.0). Its original DLL fails on 0.35. For that version, use the separate **HeavyHangar-0.2.0-compat-NO035.zip** below. Replace only HeavyHangar.dll in its existing folder and keep the original model. Skip this step if you already have a compatible build.
3. Merge **Balanced-Full.zip** into the game folder, replacing the previous Courier files. Use the full package even if upgrading from 0.3.5. The model bundle has changed.
4. Keep one active copy of Type12RetroKit.dll. Update any other pack sharing it to the same version.

### Test scope

Offline Free Flight on build 27462665. Checked spawn and wing damage on the Courier, Bastion and AAC-29, the native cargo panel, ramp release and retrojet touchdown. The Heavy Hangar compatibility DLL is an unofficial rebuild of IornMan1213's MIT-licensed code. Multiplayer, every loadout and every airfield remain unverified. Large breakups can still cause frame-time spikes.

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

