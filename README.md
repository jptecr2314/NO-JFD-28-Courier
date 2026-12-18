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



### Downloads and source

- [Get the single-player release](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/tag/v0.3.5.3)
- [Runtime source and build instructions](updates/0.3.5.3/README.md)
- [Credits and third-party notices](updates/0.3.5.3/THIRD_PARTY_NOTICES.md)
- [Earlier releases](https://github.com/jptecr2314/NO-JFD-28-Courier/releases)

The root build scripts are historical. Use the versioned sources for Cold Front.

### AI disclosure

Developed with AI assistance.

