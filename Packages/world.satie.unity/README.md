# Satie for Unity

Plays a Satie scene in Unity through Satie's portable core. The core decides what
sounds, when and how loud, rings the rooms and muffles what is behind a wall; Unity's
panning, or the spatializer plugin the project has selected, gives each sound its
direction.

This folder is written by the `satie-unity` command (the line `satie_export` returns).
Do not edit it: the command replaces it when a newer version exists.

## What is here

- `Runtime/`: `SatieCoreBehaviour` (the component), `SatieCore` (the calls a game makes) and
  `SatiePhysics` with `SatieBody` (Unity's physics behind the sound).
- `Editor/`: the mixer, under Window > Satie > Mixer.
- `Plugins/`: the native library for Windows x64, macOS, Linux x64 and Android arm64, and
  `Plugins/WebGL` (the core's source and a small audio bridge, compiled into a WebGL player).
  Other build targets (iOS, consoles) have no library yet and stay silent.

In a WebGL build the sound starts at the player's first click or key (a browser rule), and the
core's stereo mix goes to the page's audio, not through Unity's AudioSources.

## How it starts

Nothing is assigned in the editor. When `Assets/Resources/SatieCore` holds a compiled
scene, a `Satie` object with the component starts after the first scene loads and
stays across scene changes. Add `SatieCoreBehaviour` to an object of your own only to
change its settings (the listener, the master gain, who gives direction).

## Telling the sound what happens

```csharp
using Satie.Core;

SatieCore.Fire("door_open", door.position);       // an event at a place
SatieCore.HostEvent("crate", "drop");             // an event from a bound object
SatieCore.SetHostSurface("player", "gravel");     // before the step that reads it
SatieCore.Signal("engine_load", 0.7f);            // a continuous control
SatieCore.State("combat");                        // the game changed mode
SatieCore.Bind("door", door.transform);           // when the object's name differs
```

A sound written `at <id>` follows the object with that name. An object nobody finds
plays at the position the scene gave, and the console says so once.

## Physical contacts

When the scene came with a contact table, a `SatiePhysics` object starts by itself: Unity's
collisions drive impacts, slides and rolls at the level the physics gives them, and
`Physics.Linecast` muffles what is behind something. The game adds what collisions do not
say:

```csharp
SatieCore.Footstep("player", "gravel", foot.position, speed);            // m/s over the ground
SatieCore.Land("player", "gravel", transform.position, fallSpeed);       // needs a land event
SatieCore.Rolling("truck", "asphalt", travelSpeed, wheelSpeed, skidSpeed); // each FixedUpdate on the ground
```

Give the ground or a wall a `SatieBody` with its `material`. `Satie/README.md` has the rest.
This needs the native library at ABI 7 (macOS today; on other platforms contacts are silent
and the Console says so once).

## Changing the sound

Mix in Window > Satie > Mixer while the game plays, press Save, then run the
`satie-unity` command again (or keep it running with `--watch`): the saved changes go
into `Satie/scene.satie`, the scene is compiled again and a playing editor reloads it.

Sound by Satie (https://www.satie.world): please keep this line in the game's credits.
