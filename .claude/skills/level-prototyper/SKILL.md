---
name: level-prototyper
description: Designs and greyboxes puzzle levels for The Last Acorn in throwaway prototype scenes, so Luke can play new puzzle ideas in Unity within minutes. It invents the puzzles itself (picking mechanic combinations like climbing, moss slides, mushroom bounces, vines, wind gusts, spikes, water, glide, leap), lays them out on a grid, and builds them with the Unity CLI as colored blocks plus the real interactive prefabs. Use this whenever Luke asks for a test level, prototype scene, puzzle room, greybox, level ideas, "build me a cave/overworld level", "give me some puzzles to try", "surprise me with a level", or wants to explore mechanic combinations, even if he doesn't say "prototype" or name this skill. Not for editing the shipped levels (Level1, Level2-Cave, Level3-Cave).
---

# Level Prototyper

Luke wants to *play* puzzle ideas, not read about them. The output of this skill is a
Unity scene he can press Play in, plus a short card per puzzle saying what the idea is.
Everything is greybox: plain colored blocks for terrain, real prefabs only for things
that have behaviour (mushrooms, vines, spikes, wind, water, checkpoints, acorns).
Greybox keeps the focus on whether the puzzle is fun, and it is cheap to throw away.

The design is yours. When Luke gives no constraints, pick the theme (cave or overworld),
the mechanics and the puzzle ideas yourself, and aim for variety across runs: the point
is to show him combinations he hasn't thought of.

## Files in this skill

- `references/mechanics.md` — every mechanic: layer, prefab path, what it does, reach
  numbers. Read it before designing; the reach numbers decide whether a puzzle is solvable.
- `references/puzzle-design.md` — how to turn mechanics into puzzles with an "aha".
  Read it before designing.
- `scripts/BuildLevel.cs` — builds a scene from a layout file. You never hand-place objects.
- `scripts/MakeBase.cs` — one-time creation of the base scene every prototype copies.
- `scripts/Calibrate.layout` — a reach-test room (gap and height ladders).

## Workflow

### 0. Check the editor is free

```bash
unity status                                  # project on port 7800 should be "ready"
unity command scene list_open                 # look at isDirty
unity command console status                  # compilationFailed must be false
```

If any open scene is dirty, stop and ask Luke whether to save it. Building opens a new
scene, and Unity would otherwise discard or block on his unsaved work in a real level.
`BuildLevel.cs` refuses to run in that case too, as a backstop. If Unity is in Play mode,
ask him to stop it first.

If the CLI can't reach Unity, Unity probably hasn't refreshed: ask Luke to click into
the editor. Don't fall back to the unity-mcp tools.

### 1. Make sure the base scene exists

All prototypes copy `Assets/Scenes/Prototypes/_PrototypeBase.unity`, which holds the
current Player prefab, managers, camera and lighting and nothing else. If it is missing:

```bash
unity command script eval --file .claude/skills/level-prototyper/scripts/MakeBase.cs
```

Then ask Luke to open it and press Play once to confirm the squirrel moves and the
camera follows. Don't build levels on an unverified base: a broken base makes every
puzzle look broken. Record what he says in `references/mechanics.md` under "Base scene".

If the "Measured reach" section of `references/mechanics.md` is still empty, offer to
build the calibration room first (`scripts/Calibrate.layout`, step 4). Ten seconds of
Luke jumping across labeled gaps beats any physics estimate.

### 2. Design

Read both reference files, then read `Assets/Scenes/Prototypes/DESIGN_LOG.md` (if it
exists) so you don't repeat an idea he has already seen.

Decide:
- **Theme**: cave (dark, vertical, mushrooms, cave vines, spikes, moss walls) or
  overworld/forest (wide, trees as climb walls, water, lily pads, wind gusts, glide).
- **Rooms**: default 3 rooms per scene, laid left to right, each one self-contained
  puzzle with a checkpoint at its entrance. 3 is enough variety to compare and small
  enough to play in a couple of minutes.
- **Per room, a puzzle card**:
  - Name (short, memorable: "Moss Elevator", "Bounce Relay")
  - Mechanics used (1 to 3; one new idea per room, not a pile)
  - The aha: the one thing the player has to realize
  - Intended solution, as moves
  - What happens on failure (fall to the start, die on spikes, respawn at checkpoint)

Check every jump and climb against the reach numbers, with margin: gaps at most 70% of
max reach, ledges at most 80% of max jump height. A puzzle that is impossible teaches
Luke nothing about the idea.

### 3. Write the layout file

Save it as `Assets/Scenes/Prototypes/<YYYY-MM-DD>-<slug>.layout` (next to the scene, so
Luke can tweak numbers and ask you to rebuild). Format, one command per line, `#` comments:

```
scene  Assets/Scenes/Prototypes/2026-12-07-bounce-relay.unity
theme  cave                       # cave | overworld  (sets block colors only)
spawn  0 1                        # where the Player starts

# block <kind> <x> <y> <width> <height> [name]
#   x,y = bottom-left corner in world units. kinds:
#   ground   solid, standable (Terrain layer)
#   climb    climbable wall with a standable cap (Climbable layer)
#   slippery moss: you slide down it (Slippery layer)
#   platform one-way-ish ledge (Platform layer)
#   deco     no collider, background shape for readability
block ground   -5 -1 30 1  floor
block climb    10  0  2 8  tall-wall

# prefab <key-or-asset-path> <x> <y> [rotationZ] [scaleX] [scaleY]
#   keys are listed in references/mechanics.md (mushroom, spike, cavevine, ...)
prefab mushroom   6 0
prefab spike     14 0 0 3 1

# room <x> <y> <name>       marks a room start: checkpoint at (x+1, y) + a title label
room 0 0 Bounce Relay

# label <x> <y> <text>      floating dev note in the scene
label 6 3 bounce here
```

Use whole or half units so pieces line up. Leave 4+ units of flat ground between rooms.

### 4. Build

```bash
mkdir -p Temp/LevelPrototyper
cp Assets/Scenes/Prototypes/<file>.layout Temp/LevelPrototyper/current.layout
unity command script eval --file .claude/skills/level-prototyper/scripts/BuildLevel.cs --timeout 120
```

The script copies the base scene to the layout's `scene` path (or reuses it on rebuild,
replacing only the generated `LEVEL (generated)` root), builds everything, saves, and
returns a summary. If the result starts with `ERROR`, read it: `DIRTY` means an open
scene has unsaved changes (go back to step 0), `NO_BASE` means step 1. Unknown prefab
keys and bad lines are listed as warnings; fix the layout and rerun.

Then check:

```bash
unity command console get --level error --tail 20
unity command capture scene_view --output-path Temp/LevelPrototyper/<slug>.png --width 1600 --height 700
```

Look at the screenshot. If blocks overlap wrongly or a room looks unreadable, fix the
layout and rebuild before showing Luke. Frame the scene view on the level first if the
capture shows nothing useful (`unity command gameobject set_selection` on the
`LEVEL (generated)` root, then `invoke_menu --path "Edit/Frame Selected"`).

### 5. Log and report

Append the cards to `Assets/Scenes/Prototypes/DESIGN_LOG.md` (date, scene name, one
block per room). This is the memory that keeps future runs from repeating ideas, and a
place for Luke to mark which ones he liked.

Report to Luke: the scene path, the screenshot, then one card per room (name, aha,
solution). End with the single next action: open the scene and press Play.

When he gives feedback ("room 2 too easy", "more vertical"), edit the layout and
rebuild the same scene rather than starting over, and note his verdict in the log.

## Ground rules

- Only write under `Assets/Scenes/Prototypes/` and `Temp/LevelPrototyper/`. Never edit
  Level1, Level2-Cave, Level3-Cave, the Player prefab or any shipped prefab: prototypes
  should be deletable without consequence.
- Don't commit. Luke decides what gets kept; if he asks, follow the repo's commit rules.
- Don't write gameplay C#. If a puzzle idea needs a mechanic that doesn't exist, put it
  on the card as "needs: <mechanic>" and build the closest stand-in, so the idea survives
  for Luke to build himself.
