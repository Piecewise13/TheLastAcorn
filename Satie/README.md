# satie-scene: Satie scene for Unity

29 sounds. Sound by Satie (https://www.satie.world): please keep this line in the game's credits.

## What is in the project

- `Satie/`: the scene as you keep it (`scene.satie`, `samples.json`, `scene.contract.json`). Commit it.
- `Packages/world.satie.unity`: the Satie package (the component, the mixer window, the native libraries). Commit it.
- `Assets/Resources/SatieCore`: the compiled scene the component loads. Commit it, or compile again after a checkout.
- `.satie/`: the take cache and the mixer's log. Not committed.

Nothing is assigned in the editor: press Play and a `Satie` object starts by itself. Satie decides what sounds, when and how loud, rings the rooms and muffles what is behind a wall; Unity's panning, or the spatializer your headset SDK ships (Project Settings, Audio, Spatializer Plugin), gives each sound its direction.

Build targets with a native library: Windows x64, macOS, Linux x64 and Android arm64 (Quest and phones). On any other target (iOS, WebGL, consoles) the scene is silent for now.

## Binding

A sound written `at <host>` follows the object with that name (`GameObject.Find`). When the name differs, bind it yourself: `SatieCore.Bind("door", door.transform)`. A host that is never found plays at the position the manifest gave, and the console says so once. Positions are your own world coordinates, unchanged.

## Telling the sound what happens

Add `using Satie.Core;` to the script that makes these calls.

| What happened | Call |
| --- | --- |
| An event at a place | `SatieCore.Fire("door_open", position)` |
| An event from a host | `SatieCore.HostEvent("crate", "drop")` |
| The ground under a host changed | `SatieCore.SetHostSurface("player", "gravel")` (before the event) |
| A continuous control moved | `SatieCore.Signal("engine_load", 0.7f)` |
| The game changed mode | `SatieCore.State("combat")`, `SatieCore.State(null)` |

Events this scene answers: `step` (surfaces: dirt, wood, stone), `jump` (surfaces: dirt, wood, stone), `land` (surfaces: dirt, wood, stone), `leap`, `climb_attach`, `climb_let_go`, `hurt`, `respawn`, `acorn_collect`, `upgrade_bar_fill`, `upgrade_orb`, `upgrade_chosen`, `ability_unlock`, `sense_close`, `scent_trail`, `branch_break`.
Signals it follows: `player_speed` 0 to 1.2, `fall_speed` 0 to 4, `climb_fatigue` 0 to 1, `height` -3 to 11.5, `acorns` 0 to 5, `sensing` 0 to 1. A sound that follows a signal stays at its resting value until the game publishes it.
States: `grounded`, `climbing`, `falling`, `stunned`, `locked`.

## Physical contacts

Physical contacts: Unity's physics decides, Satie's law sounds it. When the manifest gives bodies and materials (see "Physical contacts" in the events section), the install line also writes `Satie/contacts.json` and puts the body table beside the compiled scene (`Assets/Resources/SatieCore/scene.contacts.json`). On Play a `SatiePhysics` object starts by itself, finds each body's object by name (the host's `object` in hosts.json, else its id), puts a `SatieBody` component on the object that has the Rigidbody (or the collider, when there is none) and reads Unity's collisions: `OnCollisionEnter` gives the closing speed (the relative velocity along the contact normal), `OnCollisionStay` the sliding and rolling speed of the contact point each fixed step. The contact law itself runs inside the native core, with the web runtime's numbers: nothing sounds under 1.8 m/s of closing speed or within 50 ms of the same body's last hit, the level is the square of the closing speed (full at 8.1 m/s), more than 4 impacts in one step merge into one per bank, a slide or a roll is a loop that rises with speed and releases 0.1 s after contact ends, and a material with no bank plays the default one and says so once. Do not fire `impact`, `<id>_slide` or `<id>_roll` by hand, and do not write your own OnCollisionEnter for sound.

What Unity's collisions do not say, the game says: `SatieCore.Footstep("player", "gravel", footPosition, speed)` from the character controller or an animation event (the walker's speed over the ground sets the level), `SatieCore.Land("player", "gravel", position, fallSpeed)` when the scene has a `land` event, and for a vehicle on WheelColliders `SatieCore.Rolling("truck", "asphalt", travelSpeed, wheelSurfaceSpeed, skidSpeed)` each FixedUpdate it is on the ground. A thing the manifest does not list (the ground mesh, a wall) gets a `SatieBody` with only its `material` set, so a hit against it picks the soft or the hard set. A body spawned later: add `SatieBody` with its `bodyId`. `SatiePhysics.Instance.Hit` reports every impact over the gate (body, other, speed) for the game's own consequences. Unity must have "Reuse Collision Callbacks" on (Project Settings, Physics; the default) for a physics step to allocate nothing.

Occlusion from geometry: `SatiePhysics` casts `Physics.Linecast` from the listener to each placed sound (the centre and eight points of its sphere, each sound about five times a second, staggered and eased) and the core muffles and lowers what is behind something, on top of any `occlusion` the script states. `SatiePhysics.occluders` is the layer mask that blocks sound; `occlusion = false` turns it off. A sound whose occlusion follows a signal is left to the signal.

This needs the package's native library at ABI 7. On 2026-11-18 only the macOS library is (built on a developer machine); the Windows, Linux and Android libraries are still ABI 4, where the scene plays as before, events play at full level, contacts make no sound and nothing is occluded by geometry, and the Console says so once. Not heard by anyone yet in Unity: tell the developer to listen, and report what is off with satie_feedback.

## Mixing, and changing the sound

Window > Satie > Mixer lists every sound while the game plays: its level, volume, mute and solo, the signals and the states. Save writes your decisions to `.satie/authoring/edits.jsonl`. Then run the install line again without `--from` (or keep it running with `--watch`): the decisions go into `Satie/scene.satie`, the scene is compiled again and a playing editor reloads it. To change what the scene is, compose again in Satie and export again.

## Synthesizer voices

This scene has no synth loop.

## What Unity does not get

- `count`: a voice written as several copies is exported once.
- Per-voice DSP (reverb, delay, filter, distortion, EQ): add the engine's own effects where they matter.
- Event voices overlap: a new fire does not cut the previous one.
- Not executed, dropped: `quiet` gates (a voice that fades while a signal is high).
- Build targets other than Windows x64, macOS, Linux x64 and Android arm64 (Quest and phones): the package has no native library for them yet, so the scene is silent there.

## Credits for the recordings

- light-intermittent-rustling: Satie library
- light-intermittent-rustling-3: Satie library
- windtrees: Satie library
- bird-10: Satie library
- wind32: Satie library
- tiny-squirrel-paw-patter-dirt: Satie library
- tiny-squirrel-paw-patter-dirt: Satie library
- tiny-squirrel-paw-patter-dirt: Satie library
- tiny-squirrel-paw-patter-dirt: Satie library
- tiny-squirrel-paw-patter-dirt: Satie library
- tiny-squirrel-paw-patter-dirt: Satie library
- tiny-squirrel-paw-patter-wood: Satie library
- tiny-squirrel-paw-patter-wood: Satie library
- tiny-squirrel-paw-patter-wood: Satie library
- tiny-squirrel-paw-patter-wood: Satie library
- tiny-squirrel-paw-patter-wood: Satie library
- tiny-squirrel-paw-patter-wood: Satie library
- tiny-squirrel-paw-patter-stone: Satie library
- tiny-squirrel-paw-patter-stone: Satie library
- tiny-squirrel-paw-patter-stone: Satie library
- tiny-squirrel-paw-patter-stone: Satie library
- tiny-squirrel-paw-patter-stone: Satie library
- tiny-squirrel-paw-patter-stone: Satie library
- squirrel-scrambling-rapidly-up: Satie library
- small-squirrel-push-off-dirt: Satie library
- small-squirrel-push-off-dirt: Satie library
- small-squirrel-push-off-wood: Satie library
- small-squirrel-push-off-wood: Satie library
- small-squirrel-push-off-wood: Satie library
- small-squirrel-push-off-stone: Satie library
- small-squirrel-push-off-stone: Satie library
- small-squirrel-push-off-stone: Satie library
- small-squirrel-landing-on-dirt: Satie library
- small-squirrel-landing-on-dirt: Satie library
- small-squirrel-landing-on-dirt: Satie library
- small-squirrel-landing-on-dirt: Satie library
- small-squirrel-landing-on-wood: Satie library
- small-squirrel-landing-on-wood: Satie library
- small-squirrel-landing-on-wood: Satie library
- small-squirrel-landing-on-wood: Satie library
- small-squirrel-landing-stone: Satie library
- small-squirrel-landing-stone: Satie library
- small-squirrel-landing-stone: Satie library
- small-squirrel-landing-stone: Satie library
- squirrel-scrambling-rapidly-up: Satie library
- squirrel-scrambling-rapidly-up: Satie library
- squirrel-scrambling-rapidly-2: Satie library
- squirrel-scrambling-rapidly-up: Satie library
- continuous-turbulent-airflow: Satie library
- small-squirrel-squeak-soft: Satie library
- soft-warm-wooden-chime-rustle: Satie library
- soft-warm-wooden-chime-rustle: Satie library
- kalimba-g4: Satie library
- small-acorn-picked-up: Satie library
- small-acorn-picked-up: Satie library
- wood-knocks-three-sharp: Satie library
- gentle-rising-kalimba: Satie library
- gentle-rising-kalimba: Satie library
- warm-wooden-marimba-note-pair: Satie library
- warm-wooden-marimba-note-pair: Satie library
- warm-wooden-marimba-note-pair: Satie library
- tender-kalimba-phrase-three: Satie library
- tender-kalimba-phrase-three: Satie library
- soft-breath-out-light-leaf: Satie library
- glass-furin-wind-chime-6: Satie library
- glass-furin-wind-chime-3: Satie library
- tree-branch-breaking-1: Satie library
- ambient-drone: Satie library
- sparse-tender-kalimba-phrase: Satie library
- kalimba-g3: Satie library
- sparse-soft-cello-pizzicato: Satie library
- sparse-soft-music-box-melody: Satie library
- sparse-soft-music-box-melody: Satie library
