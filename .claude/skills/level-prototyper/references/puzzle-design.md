# Designing puzzle rooms

A room is good when the player stops, looks, and then gets it. Movement skill alone
("make a hard jump") is not a puzzle. Each room needs one realization.

## Building a room

1. **Pick the aha first, then the geometry.** Write the sentence the player would say
   when they solve it: "oh, I bounce *off the mushroom onto the moss* and slide down into
   the gap I couldn't reach." Then build the smallest space that forces that sentence.
2. **Make the goal visible.** The exit ledge or acorn should be on screen from the
   entrance, so the question is "how", not "where".
3. **Block the obvious route.** The naive approach (just jump, just climb) should visibly
   almost work and then fail: wall one unit too tall, gap one unit too wide, moss where
   you wanted to climb.
4. **One new idea per room.** Combine at most one unfamiliar use with familiar moves.
5. **Cheap failure.** Checkpoint at the room entrance; falls return you to the start of
   the room, not the level.

## Ways to generate ideas

Use these to get variety across runs. Roll different ones each time and check
DESIGN_LOG.md for what was already used.

- **Mechanic in a new role.** Moss as an elevator *down* (fast safe descent past spikes).
  Mushroom as a ceiling-height tester. Climb wall as a bridge you jump off sideways.
- **Two-mechanic chain.** A then B with timing: bounce into a vine; glide into a wind
  gust; slide down moss and jump at the bottom with the momentum.
- **Order matters.** Two routes, only one order works (climb left wall first to reach
  the mushroom that reaches the right wall).
- **Resource limit.** Climb stamina (1.8 s) as the clock: a wall that is too tall unless
  you find the rest ledge, or a moss patch that eats your grip.
- **Inversion.** Take a mechanic's usual meaning and flip it: the hazard is the route
  (bounce over spikes), the dead end is the shortcut.
- **Reading the space.** Hidden-in-plain-sight route: a deco shape that's actually
  standable, a ledge only visible from below.

## Theme flavour

- **Cave**: vertical shafts, tight rooms, mushrooms, cave vines, spikes, moss walls,
  bats. Puzzles tend to be about going up.
- **Overworld / forest**: wide spaces, trees as tall climb walls, water you can't touch,
  lily pads, wind gusts, glide. Puzzles tend to be about crossing.

## Difficulty curve inside one scene

Room 1 introduces the idea safely. Room 2 tests it with a consequence. Room 3 twists it
(combine with a second mechanic or flip it). This gives Luke a read on whether the idea
has legs beyond a single use.

## Card template (used in the report and DESIGN_LOG.md)

```
### <Room name>  (<theme>, room N of <scene>)
- Mechanics: ...
- Aha: ...
- Solution: 1. ... 2. ... 3. ...
- Fail state: ...
- Needs: <ability unlocks or missing mechanic, or "nothing">
- Verdict: (Luke fills in)
```
