# 0.3.0 prerelease [0.34.6]

- BG-280 Bastion added back as the second aircraft of the package, picked from
  the same JFD/BG menu entry. Bomber (up to 420 GBM-500LR bombs, AGM-99) and
  gunship (retractable 30 mm, 57 mm and guided 155 mm batteries; the nuclear
  155 mm shells count 6 rounds per warhead; no 203 mm) loadouts, the
  family's CIWS, maximum takeoff weight 510 t, eight GE-87 engines.
- The Bastion inherits the Courier's flight assist, climb-out flaps, AI ground
  handling, CIWS behaviour, damage visuals, low-speed contact response,
  cockpit (MFD pages, radial menu, lighting, master lenses) and the dorsal
  FS-20.
- Own AI final approach and landing for the Bastion: gate, 3 degree glide path,
  gear at 3 km, flare and go-around.
- The Courier is unchanged from 0.2.7.

# 0.2.7 prerelease [0.34.6]

- Stronger airframe in low-speed contacts: a wingtip touching a hangar wall,
  an engine nacelle touching the ground or the aircraft nudging another one no
  longer takes sections off. Contacts with the ground, buildings and other
  aircraft below 90 km/h move the Courier as one rigid body and the touched
  section takes the impact as damage.

# 0.2.6 prerelease [0.34.6]

- Fixed: AI Couriers stuck in the HeavyHangar, with the next aircraft spawning
  on top of them. A random AI cargo loadout that does not fit the bay is now
  trimmed instead of stopping the spawn halfway.

# 0.2.5 prerelease [0.34.6]

- Dorsal fighter shows its chosen weapons and its pilot while carried.
- Hydraulic lifts wear the Courier's livery and follow livery changes.
- Weapon selector: side profile of the carried fighter instead of the CIWS
  gun icon.
- Lighter separation (collision exclusions limited to the separation path,
  2 to 3 ms). Reported launch crashes not reproduced yet.

# 0.2.4 prerelease [0.34.6]

- Flying carrier: one AI FS-20 on the Courier's back, chosen in the new
  "Dorsal Fighter" panel (variant, weapons per hardpoint in the game's own
  order, fuel, livery), on its own weapon station. Fire above 150 m and
  320 km/h: two hydraulic lifts raise it and it launches and joins the fight
  under the game's AI. Reloaded when the Courier re-arms at a friendly base.
- Hydraulic lifts with a lift well, telescopic ram, guide dampers, cross beam
  and pads; painted parts wear the fighter's livery.
- Loadout strip: narrower buttons; dorsal and ventral CIWS pairs each in one
  selector with an F | R split.
- Underwing Strike Pair: 30 weapons instead of 2.

# 0.2.3 prerelease [0.34.6]

- Windscreen opened from the inside up to about 17 degrees above the horizon,
  with a smooth upper edge; cockpit rails, ceiling and hatch outlines no
  longer catch the sky; the two ceiling camera screens removed.
- Redesigned MFD pages (game font and accessibility colours, per-screen
  proportions); display brightness follows the daylight; night panel flood.
- MASTER WARN / MASTER CAUTION lenses light from the aircraft state, with a
  lamp test at power-on. Rear crew screens dark in flight.
- Radial menu on "." (configurable) for the ADAPT camera (AUTO, TAXI, CARGO
  BAY, TARGET) and the NAV range. TARGET uses the game's own target camera.
- ADAPT bezel engraved "TAXI / CARGO / TARGET".

# 0.2.2 prerelease [0.34.6]

- Fixed: water damage before contact. In a fast pass a few metres over the
  sea the vertical fins, nose side panels and cockpit frames broke loose with
  the belly still about 6 m above the water. Parts now count as in the water
  only when their own skin reaches it; the breakup on a real water impact is
  unchanged.

# 0.2.1 prerelease [0.34.6]

- Fixed: high airdrops with the Retro Kit. Over Ignus Archipelago (ground near
  sea level) a release at normal altitude was refused with "no reachable
  terrain for Retro Kit braking" unless flying very low. The bundled Cargo
  Retro Landing Kit 0.4.1 ignites higher on a fast fall, so releases up to
  about 4 km above the ground land; low releases are unchanged.
- Fixed: leaving the Courier at a base (for example in the hangar to change the
  loadout) no longer leaves the cargo vehicles behind as wrecks. Cargo comes
  off only when the aircraft is destroyed.
- Bomb bay doors open in 4 s instead of about 8 s.
- The ceiling camera screens above the windscreen are off. The framed flank
  camera screens beside the centre console switch off with the gear up; the
  cargo camera stays on.
- Fixed: jagged strip along the top of the windscreen in the cockpit.

# 0.2.0 prerelease [0.34.6]

- New cargo: Spearhead MBT (71 t), offered wherever the Type-12 MBT is. With
  the bundled Retro Kit it is offered as the Spearhead MBT [Retro Kit].
- Faster cargo release: loads start sooner and move faster along the bay. In
  the air the first load leaves about 6.5 s after release instead of about
  10 s; on the ground three IFVs are out in 30 s instead of 39 s. Pressing
  release again while a load is still moving now queues the next one in the
  air too, so a full salvo comes out from repeated presses.
- Ground unloading works with heavy loads: with three Spearheads the gear sits
  lower and the runway itself counted as blocking the ramp exit.
- More weapons for the ventral bay: every bay-door air-to-ground missile or
  bomb that fits one of the bay's existing positions is offered as a full rack,
  including weapons added by other mods (PAB-125, PAB-250 and air-to-air
  missiles stay out).
- Damage looks like the game's own aircraft: holes spread with lost health,
  with dark cavities and soot, instead of whole panels stripped by a few
  machine-gun rounds; the skin no longer comes off from small-arms fire.
- Engines: weathered, irregular exhaust heat marks instead of a perfectly even
  band.
- Fixed: two interior ring segments crossed the open bomb bay as bars.
- Sounds: bullet impacts, engine-fire warnings, bomb bay doors (now from the bay,
  not from the inner engines), cargo ramp and speed brakes. The eight engines no
  longer play in phase as one stacked loop, and all of them switch correctly
  between cockpit (2D) and outside (3D) sound.
- Requirements: Nuclear Option 0.34.6, BepInEx 5.4.23, Blueprinter 2.1.1,
  HeavyHangar 0.2.0. Single-player and mission editor only.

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
- BG-280 Bastion: manual piloting was not measured in this release; flight tests used the game's AI.
- BG-280 Bastion damage is procedural (no prepared break-ups). The cost of a nearby detonation on the Bastion was not re-measured in this release.
- BG-280 gunship: the 30 mm battery may not turn onto a very distant target (34 km) in time; the 155 mm fires only at a target; the nuclear 155 mm (6 shells per warhead) was checked in the loadout, spawn and return counts, not fired, and rearming at an airbase was not exercised in game.
- BG-280 cockpit: the ADAPT camera bezel is still engraved TAXI CAM / RADAR + RWR. The Courier's opened windscreen is not applied to the Bastion, whose windscreen is different.

