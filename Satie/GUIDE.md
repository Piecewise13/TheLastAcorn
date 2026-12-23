# Sound in The Last Acorn: a beginner's guide to Satie

Written 2026-12-21. Every sound in the game plays through Satie. Unity's own
AudioSources are not used. This guide shows how that works and how to add or change a
sound yourself.

`README.md` in this folder is Satie's generic export note. Its list of events and
signals is from the very first export and no longer matches the game. Trust this guide
and `scene.satie` instead.

## 1. The idea in one minute

- **Satie** is a sound engine with its own small script language. The whole sound of
  the game is one text file: `Satie/scene.satie`.
- We do not write that file by hand. `Satie/tools/make_scene.py` writes it from two
  lists, then compiles it into one bundle that Unity loads on Play.
- The game talks to Satie through one small script, `Assets/Scripts/SatieAudio.cs`:

```csharp
SatieAudio.PlayOnce("boing_1", 1f);        // play a sound once (name, volume 0 to 1)
SatieAudio.SetLoop("sense", 0.5f, 1f);     // set a loop's volume and pitch (0 volume = silent)
```

That is the whole interface. A sound has a name, and the game says the name.

## 2. Where things live

| What | Where |
| --- | --- |
| The game's own recordings | `Assets/Sounds/SFX`, `Assets/Sounds/Background` |
| Sounds made with Satie (list) | `Satie/music/takes.tsv` |
| The notes of the synth sounds | `Satie/music/patches.json` |
| The generator | `Satie/tools/make_scene.py` |
| Level corrections (measured) | `Satie/tools/calibration.json` |
| The scene Satie plays (generated) | `Satie/scene.satie` |
| The compiled bundle Unity loads | `Assets/Resources/SatieCore/` (Git LFS) |
| The door between game and Satie | `Assets/Scripts/SatieAudio.cs` |
| Component for the Inspector | `Assets/Scripts/SatiePlayer.cs` (pick a clip, call `Play()`) |
| Footsteps, landings, bumps, climbing | `Assets/Scripts/SatieSquirrelMovement.cs` |
| Drone, layers, acorn melodies | `Assets/Scripts/SatieLevelMusic.cs` |

## 3. What you need installed

To **play** the game: only `git lfs install` once, then pull.

To **rebuild** the sound after a change:

- Node (for `npx`), Python 3 with `numpy`, and `ffmpeg`.
- Then, from the project root:

```
python3 Satie/tools/make_scene.py
```

It downloads the takes, writes `scene.satie`, compiles the bundle and prints the number
of sounds. Click on Unity afterwards so it reloads the bundle, then press Play.

To **make new sounds** with Satie you also need the Satie tools in your coding agent:

- Claude Code: `claude mcp add --transport http satie https://www.satie.world/mcp`
- Cursor: add a server named `satie` with that URL in the MCP settings.
- It asks you to sign in to a Satie account. Ask Mateo for access.

## 4. Recipe: add a recording you already have

1. Put the file (`.wav`, `.mp3` or `.ogg`) in `Assets/Sounds/SFX` or a folder under it.
2. Run `python3 Satie/tools/make_scene.py`.
3. Play it. The name is the file name in lower case, with everything that is not a
   letter or a digit turned into `_`. So `Big Splash.wav` is `big_splash`:

```csharp
SatieAudio.PlayOnce("big_splash", 1f);
```

Or put a `SatiePlayer` component on an object, drag the clip in, and call `Play()`
from your script or a Unity event. It finds the name from the clip by itself.

If the name is wrong, the Console says once: `SatieAudio: 'x' is not in the Satie scene`.

## 5. Recipe: make a new sound with Satie

Satie can give you a sound in two ways. Both return a **take**: a link to an audio file.

**A recorded sound** (footstep, splash, creak). Ask your agent in plain words:

> Use satie_library to find a soft wooden knock, then give me the take URLs.

or, for a new one:

> Use satie_take to make a 2 second sound: a small wet splash, close, dry.

**A synth sound** (music, chimes, pads, anything with notes). Ask:

> Use satie_take with synth: true to make a 4 second sound: three soft dark piano
> notes rising, C major. Follow the taste rules in Satie/GUIDE.md.

The agent writes a **patch**: a small description of instruments and notes. Here is
the simplest useful one, a three note piano phrase:

```json
{
  "root": 48,
  "layers": [{
    "instrument": { "id": "drc-additive", "version": 1,
                    "params": { "stretch": 1.002, "tilt": 2.6, "damp": 1.3, "even": 1 } },
    "level": -3, "attack": 0.012, "decay": 2.4, "sustain": 0, "release": 2.5,
    "cutoff": 2800,
    "play": { "kind": "sequence", "steps": [24, 28, 31, null, null, null], "step": 0.38, "length": 0.9 }
  }],
  "reverb": { "seconds": 3.5, "mix": 0.35, "tone": 0.35 }
}
```

How to read it:

- `root: 48` is the C below middle C. Notes are semitones above it: `24, 28, 31` is
  C, E, G two octaves up. `null` is a rest.
- `step` is the seconds between notes. `cutoff` removes highs: lower is darker.
- `attack, decay, sustain, release` shape each note: a piano is a fast attack and no
  sustain, a pad is a slow attack and full sustain.
- Ways to play: `sequence` (notes in a row), `hold` (notes held for the whole take),
  `chords`, `loops` (each note repeats on its own clock, good for drones).
- Instruments we have used: `drc-additive` (the soft piano), `satie-drift` and
  `drc-chorus` (warm pads), `satie-wind` (air). `drc-fm2` and `satie-pluck` are the
  bright bell and pluck sounds we decided against.

The patches in `Satie/music/patches.json` are working examples to copy from.

**Then put the take in the game:**

1. Add one line to `Satie/music/takes.tsv` (columns are separated by a tab):

```
my_sound	<take URL>	peak:-10
```

   Use the full URL the take returned. (A bare id only works for takes from Mateo's
   account, which is why most lines show just an id.)
2. Run `python3 Satie/tools/make_scene.py`.
3. Call `SatieAudio.PlayOnce("my_sound", 1f);` where it should play.

Each take costs between 1 and 15 cents of Satie credit, by length. The agent should
tell you the cost and ask before spending.

## 6. The columns of takes.tsv

| Column | Meaning |
| --- | --- |
| 1 | The sound's name, the one the game says. |
| 2 | The take id or URL. |
| 3 | How loud. `peak:-10` aims the loudest moment at -10 dB (good for short sounds). `mean:-29` aims the average (good for loops and pads). A plain number is dB added to the file. |
| 4 | Pitch, optional. `1` is unchanged, `2` an octave up, `0.5` an octave down. |
| 5 | Optional shaping before Satie gets the file: an ffmpeg filter (for example a fade out), or `loop:20` to cut a long loop down to a seamless 20 seconds. |

Two tricks:

- **Variants.** List the same name on several lines with different takes. Satie picks
  one at random each time. The grass footsteps are eight takes each.
- **One take, many notes.** The eight gate charges are one piano note at eight pitches.

## 7. Loops

A loop always runs inside Satie at zero volume. The game only turns it up and down.

1. Add the take to `takes.tsv` as above.
2. Add its name to `LOOPS` near the top of `make_scene.py`.
3. Run the generator, then drive it from code:

```csharp
SatieAudio.SetLoop("my_loop", 0.8f, 1f);   // on
SatieAudio.SetLoop("my_loop", 0f, 1f);     // off
```

Fades are yours to do: move the volume a little every frame. `PlayerSenses.cs` (the
sense sound) is the shortest example, `SatieLevelMusic.cs` the fullest.

## 8. The cave

Any scene with "Cave" in its name is the cave. You do nothing for it:

- Every sound gets a twin, `cave_<name>`, that rings in a stone room with 3.4 seconds
  of echo. `SatieAudio` plays the twin by itself while a cave scene is open.
- The synth sounds with notes (`acorn_melody_`, `upgrade_`, `ability_`, `skill_`)
  already have their own reverb. In the cave they play a fourth lower instead, which
  moves them into the cave's key (A aeolian).
- To change the echo, edit `ROOMS` in `make_scene.py` (`rt60` is the echo in seconds).

## 9. The music

- The forest drone is four loops in C. The bass always plays. `drone_warm` comes in
  when the squirrel moves, `drone_air` in the air or on a climb, `drone_bloom` as
  acorns are collected. The cave has its own darker four.
- Each acorn plays the next of nine piano phrases, one chord each:
  C, Gm, F, then C, Gm, F, Fm, then Gm, C. The groups follow the upgrade bar.

Taste rules we settled on by ear (please keep them, or change them on purpose):

- One chord per phrase. Never more than three notes in an arpeggio.
- No bright bells, glassy tones or plucks: they sound 8-bit. Dark soft piano and warm
  pads instead.
- The drone stays bassy and subtle. Lydian and mixolydian were tried and dropped.
- Recorded sounds like footsteps are best left almost untouched. Filtering made them
  worse.

## 10. Limits and gotchas

- **Size.** The bundle cannot pass 134.2 MB and is at 133.7 MB now. Long stereo loops
  are what fill it (about 0.4 MB per second). Before adding a long loop, shorten
  another one with `loop:<seconds>`. The generator prints an error when it is over.
- **Git.** The bundle is in Git LFS. Each new version uses about 134 MB of the repo's
  1 GB free LFS space, so rebuild and commit when a change is ready, not for every try.
  Commit the bundle together with the `Satie/` files that produced it.
- **Filters.** Satie's Unity export ignores filter, fade and duration lines in the
  scene. Shape the file instead, with column 5 of `takes.tsv`.
- **Reverb outdoors.** Satie sends any placed sound with no room to the first room in
  the scene. That is why every outdoor sound carries a "no reverb" line. If you add a
  second room, keep this in mind.
- **Platforms.** Satie's Unity package plays on macOS, Windows x64, Linux x64,
  Android arm64 and WebGL (browsers, since package 0.1.2). On iOS the game is silent
  for now.
- **WebGL.** In a browser the sound starts at the player's first click or key (a
  browser rule). The sound bundle is about 130 MB, so the page takes a while to load
  and uses about 400 MB of memory; fine on a computer, heavy for a phone. A long
  freeze (a level loading) can be heard as a short gap.
- **Silent game after a pull?** Run `git lfs pull`.

## 11. Looking and listening while the game runs

Window > Satie > Mixer lists every sound while the game plays, with its level, mute
and solo. It is a good way to find out which sound you are hearing. Do not use its
Save button here: our scene is written by `make_scene.py`, which would overwrite it.

## 12. Good first experiments

1. Change the cave echo: set `rt60` to 6 in `ROOMS`, rebuild, walk in the cave.
2. Make the piano brighter or darker: ask your agent to re-render `acorn_melody_1`
   from `patches.json` with `cutoff` 4000, put the new take in `takes.tsv`, rebuild.
3. Add a second boing variant style: find three library takes, list them under one
   new name, and play that name from `Mushroom.cs`.
4. Write your own phrase: change the three numbers in `steps` and listen.
