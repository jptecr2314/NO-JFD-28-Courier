# JFD-28 Courier family 0.3.3.8 Balanced (prerelease)

- Fixed oversized dark geometry around tears in detached wreckage. Damage geometry is calculated in metres before being converted to each mesh's local units.
- Recalibrated the AAC-29 flight assist and fly-by-wire for its two 750 kN engines. The Courier, Bastion and AAC-29 now counter asymmetric thrust after an engine failure and moderate pitch or roll when damaged surfaces lose effectiveness.
- Added an AAC-29 mission-editor thumbnail captured directly from above in the game, with the eight cradles empty. The damage display follows the same outline, with 17 linked regions and separate port and starboard engine fire warnings.
- Faster Bastion bomb bay operation. In the mixed-loadout test, the first store left a closed bay in 4.04 s, down from 9.05 s. With the bay fully open, a held trigger launched six AShM-300s one at a time, with intervals of 0.417–0.433 s against a configured minimum of 0.40 s.

## Installation

Requires Nuclear Option 0.34.6, BepInEx, Blueprinter, HeavyHangar and a Courier family 0.3.3, 0.3.3.5, 0.3.3.6 or 0.3.3.7 base with the original model bundle and airframe data. Start with the [0.3.3 base](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/tag/v0.3.3) if needed. Close the game, extract the update to its own folder and run Install.ps1 with the GamePath parameter. The installer backs up the previous plugin files. Multiplayer is unsupported.

See VALIDATION.json for the game trials and the tested runtime hashes. Credits are in THIRD_PARTY_NOTICES.md. This update received AI assistance.

## Reproduce the runtime DLLs

Run Build.ps1 with GamePath, OutputDirectory, CompilerPath (the Roslyn net472 csc.exe), BundlePath (the original JFD-28 Courier_0.3.0.nobp), and DataDll (the original SuperheavyAirframeData.dll). The build verifies the base inputs and checks both compiled DLLs against VALIDATION.json. The game references target Nuclear Option 0.34.6.
