# JFD-28 Courier 0.3.3 [0.34.6]

**Current update** · [0.3.4.1 Balanced](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/tag/v0.3.4.1). See the [0.3.4.1 update notes](updates/0.3.4.1/README.md) for built-in retrojets, optional vehicle delivery and installation.

JFD-28 Courier and BG-280 Bastion for Nuclear Option 0.34.6, in one package.
**Balanced is fixed**; the Performance/Detailed choices are not included. Both
aircraft are picked from the same JFD/BG entry of the aircraft menu.

## Fixes in 0.3.3

- **Bastion bomb release:** the native 420-bomb preset now uses the current
  eight forward-stowing bay panels. It no longer waits for the retired folding
  door geometry. Native ammunition, projectiles and door-clearance checks stay
  in use.
- **Bastion breakup with a full AGM-68 bay:** synchronize the freshly created
  rigid bodies once before the first physics step at the HeavyHangar spawn.
  The reproduced initial pose mismatch no longer tears engines, wings and
  the bay off while stationary. Joint strength, structural damage, store mass
  and subsequent motion are unchanged; no load cap was added.
- **Damage diagram on both aircraft:** the eight engine-fire captions fit
  their warning slots, and empty red placeholder backgrounds no longer merge
  into a rectangle over the aircraft diagram. Native alerts, colors, sounds
  and part damage masks are preserved.
- **Bastion wheels and landing gear:** apply the existing rubber/metal atlas
  to the animated gear. The 28 wheels and their struts retain the correct
  texture through all three native livery UV layouts. Courier gear was
  already textured and follows its existing path.

Includes the 0.3.1 fixes: free armament planning for the current bay doors,
mixed gun/bomb release, hangar-door clearance before departure, assembled
encyclopedia previews, and retrying a refused dorsal-fighter launch.

### Validation

Actual Offline game checks covered 872 AGM-68 with full fuel, a 75.4 m taxi
and braking without lost parts; a native 420 to 419 bomb release with a real
projectile; a mixed gun/bomb loadout with 27 native shots and no own damage;
native damage/repair and engine-fire captions; and all 120 animated gear
renderers, including 28 wheels, through UV0, UV1, UV2 and back to UV0.
Gear closeups were inspected in the game. VALIDATION.json identifies exact
tested binaries and the earlier tests reused for unchanged paths.

No multiplayer test or new complete manual takeoff/landing cycle is claimed.
The 420-bomb preset was checked through one real release, not full depletion.
The model bundle, airframe-data DLL and Cargo Retro Landing Kit 0.4.1 are
unchanged. The model intentionally retains its 0.3.0 filename.

## Fixes in 0.3.1

- **Free armament organizer for the Bastion's current eight bay panels.** In
  single-player, choose Manage armament to position and mix real guns, bombs
  and missiles. The planner measures the actual doors and chamber, checks gun
  deployment and store release paths, and keeps the native weapon rules.
- Batch addition/removal, repeated Fill available, numeric coordinates,
  dragging, rotation and release order work with the current geometry. A
  bounded fill retains only a completely validated plan; repeat it to search
  for more positions. Changing one numeric coordinate preserves the others.
- Mixed gun/bomb release now waits for the gun battery to retract before the
  feeder starts. Native ammunition and projectiles are retained.
- **HeavyHangar departure:** the local player waits for the actual door leaves
  to clear the wings before accelerating out. The reproduced wing breakup
  happened against still-opening hangar leaves, before braking. Joint strength,
  collisions and structural damage are unchanged.
- Aircraft stay assembled in the encyclopedia, including Courier loadouts
  with 19 native slots.
- A refused dorsal-fighter launch no longer advances its weapon cursor. It
  can be tried again after reaching the existing launch envelope (150 m radar
  altitude and 90 m/s, about 324 km/h).

### Validation of this hotfix

In the actual game, Offline: +12/+12/-12, placement and drag rejection,
rotation/order, Apply/reopen/Cancel, all ten catalogue entries and repeated
fill; a mixed 30 mm + 12 GBM loadout preserving 13 exact native placements;
27 native gun rounds with no own-airframe damage; one native GBM projectile
and one round consumed; gun retraction before gear extension. Courier with
full fuel and a full-fuel Vortex, and Bastion with full fuel, left the hangar
and stopped with 20% brake without losing a part. Native damage/repair
regression passed. Unchanged-path encyclopedia and fighter-retry evidence is
reused and identified in VALIDATION.json.

These are controlled local game tests, not a new complete manual takeoff and
landing flight or multiplayer validation. The exact aircraft/version/loadout
of the Discord report was not supplied. The model bundle, airframe-data DLL
and Cargo Retro Landing Kit 0.4.1 are unchanged from 0.3.0.

## BG-280 Bastion (new in 0.3.0)

- Heavy bomber built on the Courier's airframe family, back as a variant of
  this package. One aircraft with two loadout families, chosen in the game's
  own loadout menus:
  - Bomber: up to 420 GBM-500LR bombs carried as real bombs in the
    forward-stowing bomb bay, AGM-99 missiles under the wings.
  - Gunship: retractable batteries that rise out of the fuselage, a 30 mm
    rotary cannon, a 57 mm side cannon and a 155 mm side howitzer (guided: it
    fires only at a target). The 155 mm also has a nuclear shell option
    (0.5 kt, 6 rounds); 6 nuclear shells use one warhead from the airbase.
    There is no 203 mm battery.
  - Both carry the Courier's 35 mm and 20 mm CIWS turrets.
- Maximum takeoff weight 510 t: the full bomber with a full tank (about
  501 t) can take off.
- Eight GE-87-3-A engines in paired pods, as on the Courier, with blown flaps.
- Everything the Courier learned in 0.2.x that fits a bomber: flight assist
  limits, climb-out flaps, the AI ground handling (taxi, HeavyHangar exit,
  takeoff run), CIWS coverage, gun interlock and smoke, damage visuals and the
  low-speed contact response.
- The game's AI flies and lands it. A dedicated final approach for the Bastion:
  a wide pattern to a gate 16 km out, a 3 degree glide path, gear down at
  3 km, a flare scaled to the height above the wheels and a go-around when it
  is still in the air far down the runway.
- The Courier's cockpit: the redesigned MFD pages (the cargo page shows the
  bomb bay), the radial menu with the ADAPT camera (TAXI, BOMB BAY, TARGET),
  brightness that follows the daylight, night panel flood and the MASTER WARN /
  MASTER CAUTION lenses. The ceiling camera screens and the overhead panel
  above the pilot's head are removed, as on the Courier.
- Dorsal fighter: one AI FS-20 on its back, chosen in the "Dorsal Fighter"
  panel and launched as on the Courier.
- The nine liveries of the family.

## Courier features


- GE-87 configuration: eight GE-87-3-A engines in paired pods with three levels
  of detail, a refined wing root, the extended unified cargo bay, a compact crew
  access and a new primary structure.
- The game's own AI pilot now handles the 400 t Courier on the ground: a taxi
  speed plan for the corners ahead, braked pivots, the runway centreline on the
  takeoff run, a rate-limited rotation and a direct runway entry instead of the
  fighter turn-around at the runway end.
- Straight exit from the HeavyHangar: the AI rolls out on the spawn heading
  until the wing has passed the doors, then joins the taxi route.
- Flaps retract progressively with speed after takeoff, so the aircraft no
  longer sinks when it cleans up.
- The Cargo Retro Landing Kit comes in the package: every cargo that has a
  Retro Kit version is offered only as the Retro Kit version.
- The four 35 mm JFD-28 CIWS turrets have their own container-style gunhouse
  (390 triangles each): the gun sits low in an open front slot with its breech
  inside the house, fires with muzzle flash and smoke, and the barrel recoils.
  Elevation runs from -5 to 80 degrees. The gunhouse and the gun cradle take
  the aircraft's livery, and the turret no longer changes to another model
  when the Chimera mod is installed.
- The whole interior (flight deck, cargo bay, structure and ramp mechanisms)
  is drawn within 250 m of the camera, from any angle: through the windows,
  an open ramp or bay, and damage openings. Dark grey cabin finish.

## Changes in 0.3.0

- The BG-280 Bastion is back as the second aircraft of the package (see
  above). The family runtime is rebuilt with the Bastion included; with the
  Courier selected it behaves as in 0.2.7.
- The Courier itself is unchanged: same model, liveries and loadouts as 0.2.7.
- Tested in the game on the Bastion: takeoff and landing by the game's AI with
  the full bomber and a full tank (about 500 t at takeoff), the light bomber
  (433 t) and the gunship (246 t), all three landed with no part lost; every
  gunship battery and both CIWS fired; dorsal fighter launched at 2,870 m and
  570 km/h; the AI leaves the HeavyHangar straight out.

## Changes in 0.2.7

- Stronger airframe in low-speed contacts. Each section of the Courier is its
  own physics body held by a joint, and a light touch used to send the whole
  aircraft's momentum through the one joint at the contact: a wingtip brushing
  a hangar wall at walking pace could take the wing apart. Now a contact with
  the ground, a building, a hangar door or another aircraft, closing slower
  than 90 km/h, moves the joined aircraft as one rigid body (as the game does
  for its own aircraft): a wingtip strike turns the Courier, a nose contact
  stops it, and the touched section absorbs the impact as damage. It only comes
  off when the impact is more than it can take.
- Impact damage on a section is now judged against the mass still attached to
  it, not the section alone (a 73 kg tip slat read 201 g from a nudge).
- Tested on the runway: wing against a wall at 5 to 29 km/h, engine nacelle on
  the ground (rolled over, and a banked landing at 216 km/h), wingtip against
  another parked Courier and the nose against a parked Darkreach and a parked
  fighter at 5 to 18 km/h. 0.2.6 lost from 1 to 76 parts in these
  cases; 0.2.7 lost none (at most 37 HP on one section). A parked game
  aircraft that is hit takes its own share of the impact and the game's damage.
- Vehicles, cargo and debris touching the Courier keep the game's contact.

## Changes in 0.2.6

- Fixed: AI Couriers stuck in the HeavyHangar. When the game picked a random
  AI loadout whose cargo did not fit the bay, the runtime stopped the spawn
  halfway: the AI Courier stayed inside with the doors closed and the hangar
  was still marked free, so the next aircraft (often the player) spawned on
  top of it and both exploded. Cargo that does not fit is now left off (last
  slot first) and noted in the log; the AI Courier waits for the doors, taxis
  out and the hangar is freed only after it has left. Loadouts chosen in the
  Cargo Organizer were already checked before the spawn and are unchanged.

## Changes in 0.2.5

- The dorsal fighter on the Courier's back now shows the weapons chosen in the
  "Dorsal Fighter" panel and its pilot in the seat, before it is launched.
- The hydraulic lifts wear the Courier's livery (they wore the fighter's), and
  follow it when the Courier's livery changes.
- The weapon selector shows a side profile of the carried fighter, drawn from
  the model on the back (with its weapons), instead of the CIWS gun icon.
- Lighter separation: the collision exclusions between the fighter and the
  Courier now cover only the parts near the separation path, without
  duplicates, and take 2 to 3 ms. The launch itself still costs one long frame
  (about 0.1 s on the test PC) while the game creates the AI aircraft, the same
  as any AI aircraft the game spawns.
- Not tested yet: the crashes some players reported when the fighter is
  launched were not reproduced; a Player.log from an affected PC would help.

## Changes in 0.2.4

- Flying carrier: the Courier can carry one AI fighter of the FS-20 family on
  its back, between the wings. Any FS-20 installed in the game can be chosen:
  the game's own FS-20 Vortex and, when the FS-20 Vortex Family mod is
  installed, its variants.
- "Dorsal Fighter" button beside "Manage Cargo" in the loadout screen: the
  variant, one selector per hardpoint with that fighter's own weapons, fuel
  and livery. The weapon lists use the same order and the same availability
  rules as the game's own selector for that fighter. The choice is saved and
  applies to your next Courier spawn.
- The fighter has its own weapon station, so the four CIWS turrets stay free.
  Select it in the weapon selector and fire: above 150 m and faster than
  320 km/h, two hydraulic lifts raise it 2.2 m and it is launched with the
  chosen loadout, fuel and livery. A separation rail keeps it clear of the
  Courier for the first 60 m. After that the game's AI flies it on the
  Courier's side (skill 1, bravery 0.8). A new fighter is loaded when the
  Courier re-arms at a friendly base.
- The two lifts are hydraulic jacks: a lift well on the spine, a telescopic
  ram with a painted sleeve and a chrome inner stage, two guide dampers and a
  cross beam with rubber pads under the belly. The painted parts wear the
  fighter's livery.
- Loadout strip: narrower buttons, and the dorsal and ventral CIWS pairs each
  in one selector ("Dorsal Defense", "Ventral Defense") with an F | R split
  button (front / rear) instead of L | R.
- The Underwing Strike Pair offers 30 weapons instead of 2: anti-ship and
  air-to-ground missiles, anti-radiation missiles, tactical ballistic
  missiles, bombs (guided, glide, penetrator, cluster and nuclear, where the
  mission allows them), rocket pods, air-to-air missiles and ECM/jamming pods.
  Old loadouts keep their choices.
- Not tested yet: the launched fighter's behaviour in a long fight and its
  landing, firing the new underwing weapons from the Courier, a takeoff with
  the heaviest underwing stores, the dorsal fighter in the mission editor.

## Changes in 0.2.3

- Wider view through the windscreen. From the pilot's seat the front glazing
  is now open up to about 17 degrees above the horizon (before, a slit of
  about 8 degrees), with a smooth upper edge that runs down to the side
  windows. Light flaps on the upper rails, streaks on the cabin ceiling and
  the ejection hatch outlines no longer catch the sky. The two small camera
  screens on the cabin ceiling were removed; the framed flank screens beside
  the centre console remain.
- Redesigned MFD pages in the game's own font and accessibility colours, each
  drawn in the proportions of its screen: PRIMARY FLIGHT, NAVIGATION,
  PROPULSION / ELEC, ESM / DEFENSE, CARGO and a flight repeater.
- Display brightness follows the daylight: full by day, 40% at night. At
  night a dim flood light over the panel comes on in the cockpit view.
- The MASTER WARN and MASTER CAUTION lenses on the glareshield light up, with
  a 1.6 s lamp test at power-on. WARN: fire, incoming missile or radar lock.
  CAUTION: fuel below 15%, a damaged or fuel-starved engine, a fuel leak, a
  lost part or a radar ping.
- The rear crew screens (CARGO, AUX and the console repeaters behind the
  pilot) are dark in flight.
- Cockpit radial menu on "." (the game's own radial wheel): hold ".", point
  at a wedge with the mouse and release. ADAPT camera: AUTO (follows the
  gear), TAXI, CARGO BAY or TARGET. NAV range: 10, 25, 50 or 100 km (5, 10,
  25 or 50 nm in imperial units) or the sensor maximum. Moving the gear sets
  the ADAPT camera back to AUTO. The key is `[Cockpit] Radial menu key` in
  the plugin's .cfg; `None` turns the menu off.
- TARGET on the ADAPT screen uses the game's own target camera: the native
  target view when a target is selected, otherwise the same camera looking
  ahead through the nose.
- The ADAPT bezel now reads "TAXI / CARGO / TARGET" (it read "TAXI CAM /
  RADAR + RWR"), engraved with the lettering of the other bezels.

## Changes in 0.2.2

- Fixed: in a fast, low pass over the sea the Courier was damaged by the water
  before touching it. With the radar altitude below about 2.8 m (the belly
  still about 6 m above the sea), the vertical fins, the nose side panels and
  cockpit frames broke loose. The game checks the water at a reference point
  of each part, and on the Courier several of those points sit far below the
  part itself (the fins' points are at the wheel line). Each part now counts
  as in the water only when its own skin reaches the sea. A pass at 805 km/h
  down to 0.5 m radar altitude loses no part; the airframe still breaks up
  as before once the belly hits the water.

## Changes in 0.2.1

- High airdrops with the Retro Kit work again. Over Ignus Archipelago, whose
  ground sits near sea level, a release at a normal flight altitude was more
  than 1.5 km above the ground and the cockpit reported no reachable terrain
  for Retro Kit braking unless the aircraft flew very low. The bundled Cargo
  Retro Landing Kit 0.4.1 now lights its motors higher on a fast fall, so a
  release up to about 4 km above the ground lands (the heaviest tanks run out
  of propellant above that and the release is refused). Low releases are
  unchanged.
- Fixed: leaving the Courier at a base (for example in the hangar, to change
  the loadout) left every cargo vehicle behind as a destroyed wreck. The game
  returns a parked aircraft to the inventory when its crew leaves, and the
  Courier treated that as being destroyed. Cargo now comes off only when the
  aircraft is really destroyed.
- Faster ventral bomb bay: the doors open in 4 seconds instead of about 8, so
  bay weapons leave sooner. Closing is unchanged.
- The two camera screens on the ceiling above the windscreen are switched off.
  The two framed flank camera screens beside the centre console switch off
  when the gear retracts and come back when it is lowered. The
  cargo-compartment camera stays on.
- Fixed: a jagged strip of dark and white slivers along the top of the
  windscreen, seen from the cockpit. The interior lining there had gaps that
  showed the outer skin; a dark backing now closes them. The exterior is
  unchanged.

## Changes in 0.2.0

- New cargo: the Spearhead MBT (71 t, stowed 9.7 x 4.2 x 4.3 m) is offered in
  every cargo position that takes the Type-12 MBT. With the bundled Cargo Retro
  Landing Kit it is offered as the Spearhead MBT [Retro Kit] (kit 9.6 t). Three
  Spearheads bring the Courier to about 324 t.
- Faster cargo release. Each load starts 0.25 s after the press instead of 1 s,
  runs along the bay at 12 m/s in the air (7 m/s on the ground) instead of
  5 m/s, and is pushed off the ramp faster. In the air the first load leaves
  about 6.5 s after release instead of about 10 s, and the next ones follow
  every 4 to 5 s. On the ground three IFVs are out in 30 s instead of 39 s.
- Pressing release while a load is still moving now queues the next load in the
  air as well (before, only on the ground); every press counts, up to the loads
  left on board.
- Ground unloading with heavy loads: with three Spearheads the gear compresses
  further and the ramp exit check reached into the runway, so no vehicle came
  out. The check now keeps clear of the ground under the ramp; walls,
  buildings, ships and vehicles still block the exit.
- Ventral weapons bay: besides the 13 weapons it already offered, every
  air-to-ground missile or bomb that uses bay doors and fits one of the bay's
  existing positions is offered as a full rack, for example ATP-1, Eyeball
  Mk.II and AT-145 x84. The same rule picks up weapons added by other mods.
  PAB-125, PAB-250, air-to-air missiles, guns, cargo and jammers stay out.
- Damage appearance follows the game's own aircraft: as a section loses health
  it shows more holes (up to about 13% open at zero health), clustered, of
  mixed sizes, with a dark cavity and a soot ring. A few machine-gun rounds no
  longer strip whole panels; the skin holds against small-arms fire.
- Engine exhausts carry irregular, weathered heat marks instead of a perfectly
  even band.
- Fixed: two interior ring segments crossed the open bomb bay as bars.
- Sounds: bullet impacts on the airframe, left/right engine-fire warnings, bomb
  bay doors from the bay itself (they came from the inner engines), the cargo
  ramp, and the speed brakes (one source for the eight spoilers, as on the
  game's jets). The eight engines no longer play in phase as one stacked loop
  and are balanced to sound like a four-engine bomber, and all of them switch
  between cockpit (2D) and outside (3D) sound.
## Changes in 0.1.9

- Fixed: with NOVR (or another mod that relocates the game's Assembly-CSharp)
  installed, the Courier could not spawn. The game-version check now falls
  back to the game's own Managed/Assembly-CSharp.dll when the loaded assembly
  has no readable file.
- All eight GE-87 engines now share the same nacelle. The four inner engines
  used a longer, closed study cowl that hid the dark exhaust, so their backs
  looked white next to the burnt-looking outer engines.
- Fixed: the rear of every engine looked partly see-through. Behind the
  painted cowl's chevrons the exhaust duct was only drawn from the inside, so
  you saw through the nacelle; it is now closed from outside as a metal
  sleeve, and the cowl keeps your livery up to the chevrons.
- Low-speed roll: below about 360 km/h the flight assist no longer cancels most
  of the roll input, so the Courier banks again at approach and cargo-drop
  speeds instead of feeling like a stone. High-speed roll and pitch limits are
  unchanged.
- Spoilers and speed brakes: the visible panels now stay locked to their hinge
  and move together on both wings. In flight the speed brake opens to about 40
  degrees (55 on the ground) at a steady hinge rate, and roll spoilers rise up
  to about 35 degrees on the wing going down. Before, the panels lagged, sagged
  and opened unevenly, and the speed brake stood almost upright.
- The Cargo Retro Landing Kit 0.4.1 is bundled in the package (folder
  BepInEx/plugins/Type12RetroKit). It replaces any older copy of the kit.
- Retro Kit supply containers (munitions, fuel and naval supply). After an air
  release the container steers to the nearest friendly unit it can reach from
  its release height, judging horizontal distance and height difference, and
  lands beside it; a unit several kilometres away is never chosen. A naval
  container settles on the water beside a friendly ship. With no friendly unit
  in reach, it lands in the nearest clear spot. The light fuel container cannot
  steer against its drag, so it brakes straight down where it falls when that
  ground is safe. The cockpit notice says where it is going. Remember that the
  container still rolls along the bay for about ten seconds after release.

## Requirements

- Nuclear Option 0.34.6
- BepInEx 5.4.23
- Blueprinter 2.1.1
- HeavyHangar 0.2.0

Dependencies are not bundled. The Cargo Retro Landing Kit is part of this
package.

## Multiplayer

Single-player and the mission editor only. Multiplayer was not tested and is
not supported in this release.

## Install

Close the game, then import the release ZIP through your mod manager, replacing
any older Courier package. Do not keep two copies of the package active
together. For a manual installation, run Install.ps1 with Windows PowerShell 5.1
(or PowerShell 7) and -GamePath pointing to the game's directory. The installer
checks the files, backs up the previous package outside the plugins tree and
preserves configuration files and other mods.

Balanced is built in; there is no quality dropdown. F1 still contains the
remaining mod settings when BepInEx ConfigurationManager is installed
separately.

## Known limitations

- The whole interior is drawn within 250 m of the camera: measured about +0.4 ms GPU and about +1,100 draw calls on the test PC (URP High, SRP Batcher, 60 fps held). Weaker GPUs and several Couriers close together cost more.
- Heartland city airbase: the game's taxi route from the heavy hangar is long; the AI takes about 2.5 minutes to reach the takeoff run there (about 1 to 1.5 minutes at the other tested bases).
- AI ground handling was tested from the HeavyHangar at Heartland (naval, city, Boscali North) and Ignus (SE, NE) only.
- When the game's own AI flies the Courier in pattern turns it can reach about 750 km/h; contacts between fuselage parts were recorded once at that speed.
- First detonation close to the aircraft: one frame of about 27 ms on the test PC (later ones about 17 ms).
- About 813,000 triangles at full detail, interior included.
- The gun interlock holds fire while a barrel points at the Courier itself, so a turret can stay silent against targets hidden behind the tail, wings or engines from where it sits.
- Retro Kit containers pick a friendly unit within a reach that grows with release height (200 to 1,200 m around the point where the container would fall). The container still travels along the bay for a few seconds after release before it leaves the aircraft.
- The 1,500 L fuel container is too light to steer against its drag: it is never guided to a unit; it brakes straight down where it falls when that ground is safe, otherwise the release is refused.
- Not tested in this release: the Naval Supply Container Retro Kit delivery to a friendly ship, the Small Munitions Pallet and Radar Container Retro Kits, and bomb-bay munition landing. Of the containers, only the Munitions Container was airdropped at the new, faster release speed.
- Bay weapons from other mods: the bay accepts them by the same rule as the game's own weapons, but no other weapon mod was installed during testing. The new bay racks were checked by loading and by the ammunition count when fired.
- The Spearhead MBT was tested released in the air at 700 m above ground with the Retro Kit, and unloaded on the ground on a level runway; three Spearheads make the Courier about 324 t.
- Damage appearance was measured with forced health levels; it was not re-checked with live fire in flight in this release.
- The new sounds were checked by their sources, clips and 2D/3D state in the game, not judged by ear.
- BG-280 Bastion landings by the game's AI touch down firmly: 3.7 to 4.6 m/s at 270 to 340 km/h, 0.7 to 1.1 km past the touchdown point. The gear held in every test; landings were tested at one airbase of the test mission.
- BG-280 Bastion: controlled departure, braking and weapon tests were run for 0.3.1; no new full manual takeoff/landing flight was measured. Earlier AI-flight evidence is retained from 0.3.0.
- BG-280 Bastion damage is procedural (no prepared break-ups). The cost of a nearby detonation on the Bastion was not re-measured in this release.
- BG-280 gunship: the 30 mm battery may not turn onto a very distant target (34 km) in time; the 155 mm fires only at a target; the nuclear 155 mm (6 shells per warhead) was checked in the loadout, spawn and return counts, not fired, and rearming at an airbase was not exercised in game.
- BG-280 cockpit: the ADAPT camera bezel is still engraved TAXI CAM / RADAR + RWR. The Courier's opened windscreen is not applied to the Bastion, whose windscreen is different.

## Credits

The eight engines of both aircraft are based on "GE-87-3-A" by MoistSquid,
licensed under Creative Commons Attribution 4.0 International
(https://creativecommons.org/licenses/by/4.0/):
https://sketchfab.com/3d-models/ge-87-3-a-84ebcc9e701249cb9a229a794a962a2c

Changes: repainted materials, mounted in paired B-52-style pods, reduced level
of detail meshes (LOD0/LOD1/LOD2), inlet liner and far-range silhouettes
rebuilt as revolved surfaces. MoistSquid does not endorse this mod.

Nuclear Option and its game resources belong to their respective owners.
BepInEx, Harmony, Blueprinter and HeavyHangar remain separate dependencies
under their own terms.

## AI disclosure

This mod was made with AI assistance: Claude (Anthropic) for earlier work,
and Codex (OpenAI) for this hotfix. Assistance covered runtime code, build and
test tools (including earlier Blender/Unity processing scripts), and
documentation. The author directed the work and selected the features; this
hotfix was exercised through automated tools in actual local game fixtures.

See VALIDATION.json and SHA256SUMS.txt for the tested release inputs.

## Build the runtime source

Use Windows, PowerShell 5.1 or 7, a compatible C# compiler and the managed
assemblies/BepInEx from your own Nuclear Option 0.34.6 installation. Neither
the compiler nor game/Unity assemblies are redistributed in the source ZIP.

```powershell
./Build.ps1 -GamePath 'C:/Games/Nuclear Option' -CompilerPath 'C:/SDK/Roslyn/csc.exe' -ReleaseZip 'C:/Downloads/JFD-28-Courier-0.3.3-Balanced.zip'
```

Alternatively, -BundlePath may point to the unchanged `JFD-28 Courier_0.3.0.nobp`
already extracted from that ZIP; the wrapper verifies its fingerprint and
avoids another copy. Only the release/metadata version is 0.3.3: the immutable
model deliberately retains its 0.3.0 file name. The separate model authoring
project is not included. Build.ps1 rebuilds data, family and damage runtimes
and checks all three against VALIDATION.json.
