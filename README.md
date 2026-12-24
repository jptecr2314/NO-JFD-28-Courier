# JFD-28 Courier + BG-280 Bastion 0.4.1 | Balanced

This single-player update restores aircraft selection and spawning on Nuclear Option 0.35.4 (Steam build 27635720). It rebuilds the damage and flight plugins and keeps the game version check enabled.

## JFD-28 Courier
Choose **Custom Cargo → Manage Cargo**. Drag vehicles into position, change their release order and choose parachutes or retro kits individually. Cargo Organizer 2.0 shows the deck, payload, cargo balance and blocked exits. Once the ramp opens in flight, vehicles clear it faster. Each one still waits for the previous vehicle to clear the path.

The game saves the list of vehicles. Layouts and delivery settings stay on this PC for the 24 most recent distinct ordered lists. Missions using identical lists share those settings. Ground Units is optional.

## BG-280 Bastion
Choose **Manage armament**. Armament Organizer 2.0 shows the weapon profile, quantity, mass, estimated cost and estimated volume. Check the exit path before applying the loadout. Use **Next conflict** to find a blocked item. Save up to three local plans with exact positions, heights, rotation and release order. Loading a plan gives you a chance to review it before equipping it.

## Both aircraft
Both organizers now show a horizontal map with the nose on the left. The loaded list groups identical items and shows their combined weight. Click a row to cycle through its items. Use + or − to change the count by one. Right-click a specific item on the map to remove it.

- The aircraft selector gives more precise availability messages. The native Large Aircraft Hangar is supported.
- Select the dorsal fighter for speed, altitude and launch status.
- Turret clearance checks now cover the muzzle itself.
- Secondary instrument screens use lighter render targets. Damage rendering reuses components. Frame times can still vary with scene load.

## Installation
Use BepInEx 5 and Blueprinter 2.2.1 or newer. We tested with 2.2.2. Close the game, remove the previous Courier package and extract [JFD-28-Courier-0.4.1-Balanced-JFD-BG.zip](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/download/v0.4.1/JFD-28-Courier-0.4.1-Balanced-JFD-BG.zip) into the Nuclear Option folder. Keep one copy of the bundled Type12RetroKit 0.5.1. Heavy Hangar and a separate Retro Kit installation are unnecessary. The source archive is for developers. Blueprinter may still display the unchanged aircraft model version 0.4.0. Check the package metadata or the Courier / Bastion startup log for 0.4.1.

This build includes the Courier and Bastion only. Back up missions that depend on the AAC-29 before editing. The AAC-29 is being reworked. Multiplayer is unverified.

## Single-player checks
On build 27635720, the Courier dropped seven vehicles, three with retro kits and four with parachutes. The Bastion fired ten AGM-68s and launched a dorsal fighter. Both aircraft could be placed in the Mission Editor. These checks used offline instrumentation without Ground Units. They did not cover cargo touchdown or multiplayer.

## Downloads and source
- [Get the 0.4.1 pre-release](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/tag/v0.4.1)
- [Runtime source and build instructions](updates/0.4.1/README.md)
- [Credits and third-party notices](updates/0.4.1/THIRD_PARTY_NOTICES.md)
- [Earlier releases](https://github.com/jptecr2314/NO-JFD-28-Courier/releases)

Use the versioned sources for Cold Front. The root build scripts are historical.

Installer SHA-256 `AF76851C9E8163A7F4265D75867FB7FA5513EECC02BC41C2CEDF53FA3A7FF351`

Developed with AI assistance.
