# Courier Family 0.3.5.4 | Large Aircraft Hangar fix

**Nuclear Option 0.35 · Steam build 27525286 · Balanced · Single-player pre-release**

The JFD-28 Courier and BG-280 Bastion are available again at the stock **Large Aircraft Hangar**. The AAC-29 also returns to the JFD/BG selector. **Heavy Hangar is optional.**

The Steam update changed the game assembly. Version 0.3.5.3 stopped during startup before it could register the aircraft with large hangars. That left JFD/BG greyed out even at a free BDF hangar. This update targets the new build and adds clearer diagnostics for future version mismatches.

### Install or update

1. Close the game and check that Steam has updated it to build 27525286. Use BepInEx 5 and Blueprinter 2.2.0.
2. Download **JFD-28-Courier-0.3.5.4-Balanced-Full.zip**. Extract into the game folder and replace the previous Courier files. Keep a single active copy of the family and Type12RetroKit.dll. The runtime source ZIP is for developers.
3. In single-player, choose a friendly base with an available Large Aircraft Hangar. Open JFD/BG and pick your aircraft. Mission restrictions, funds, rank, stock and hangar occupancy still apply.

The airframes, flight model, cargo system, Carrier Wing and included Retro Kit are unchanged from 0.3.5.3. Ground Units remains optional. Multiplayer is unverified.

## Build

Use the runtime source package and the two model files from the full package. Adjust the example paths.

~~~powershell
$plugin = 'C:\Games\Nuclear Option\BepInEx\plugins\br.japensou.nuclearoption.superheavygroundtest'
.\Build.ps1 -GamePath 'C:\Games\Nuclear Option' -CompilerPath 'C:\SDK\Roslyn\csc.exe' -OutputDirectory '.\rebuilt' -BundlePath "$plugin\JFD-28 Courier_0.3.0.nobp" -DataDll "$plugin\SuperheavyAirframeData.dll"
~~~

The build verifies the game, assets and two output DLLs against VALIDATION.json. Type12RetroKit.dll is pinned to 0.5.1. The standalone kit compiler may produce a different module ID.

## Credits

Developed with AI assistance. [Third-party notices](THIRD_PARTY_NOTICES.md)
