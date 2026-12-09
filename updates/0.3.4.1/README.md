# JFD-28 Courier family 0.3.4.1 Balanced

The Courier now carries its own retrojet kits for base-game cargo. Send a vehicle down the rear ramp and let the kit bring it to the ground. This update runs without a separate Retro Kit install.

- **Pick the landing method.** The optional Ground Units Pack 0.1.1 defines two mounts per vehicle. **[RK]** brakes with retrojets and **[Parachute]** uses the game's native parachutes. The Courier offers both options for the 10 pack vehicles that fit its ramp.
- **Flight tested.** With the Courier alone, the Type-12 [RK] landed operational. With the optional pack loaded, the RGM-98 cleared the ramp intact and landed with each method. The parachute variant opened six chutes.

## Install

This cumulative single-player update supports versions 0.3.3, 0.3.3.5, 0.3.3.6, 0.3.3.7, 0.3.3.8 and 0.3.4 on Nuclear Option 0.34.6 with BepInEx, Blueprinter and HeavyHangar. For a fresh installation, start with the [0.3.3 base package](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/tag/v0.3.3).

Close the game and extract the update ZIP. The installer checks the base files and backs up the files it replaces.

    .\Install.ps1 -GamePath "C:\Path\To\Nuclear Option"

Pack vehicles are supplied separately by the [Ground Units Pack project](https://github.com/jptecr2314/Ground-Units-Pack/releases). The two pack delivery options require version 0.1.1. The Courier can carry its base-game cargo on its own.

See VALIDATION.json for hashes and flight checks. Credits are in THIRD_PARTY_NOTICES.md. This update received AI assistance.

## Build the airframe DLLs

Run Build.ps1 with GamePath, OutputDirectory, CompilerPath (Roslyn net472 csc.exe), BundlePath (JFD-28 Courier_0.3.0.nobp), and DataDll (SuperheavyAirframeData.dll). The build verifies both airframe DLLs byte for byte against VALIDATION.json. The RetroKit folder contains the retrojet runtime sources and its build script.
