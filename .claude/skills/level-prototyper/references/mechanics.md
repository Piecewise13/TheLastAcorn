# Mechanics reference

Snapshot taken 2026-12-07 from `Assets/Player/Player.prefab` and the mechanic prefabs.
Tuning changes often. If a number matters for a puzzle, re-read it:

```bash
grep -nE "^  (jumpForce|groundMoveSpeed|airMoveSpeed|leapUpwardForce|leapHorizontalMultiplier|maxClimbTime|fastClimbSpeed|climbRechargeDelay|mossSlipSpeed|defaultGlideSpeed|glideYDecline):" Assets/Player/Player.prefab
```

## Player

- Size: about 1.8 wide x 1 tall (box collider). 1 unit is roughly one squirrel height.
- Physics: Rigidbody2D, mass 1, gravity scale 1, world gravity -9.81.
- Ground = layers Default, Terrain, Platform. Climbable = layers Climbable, Slippery.
- Abilities Glide and Leap are unlocked progressively (`PlayerAbilityManager`). If a room
  needs them, say so on the card; Luke can use the debug unlock buttons on
  PlayerAbilityManager in Play mode.

## Reach (estimates, until measured)

These come from impulse / gravity with no drag or jump-cut, so they are upper bounds.
Design with the margins in SKILL.md.

| Move | Value | Estimate |
|---|---|---|
| Jump | impulse 8 | ~3.2 units high |
| Run | 12 u/s ground, 10 u/s air | flat jump gap ~6 to 8 units |
| Leap (ability) | impulse 8 up, x2 horizontal | long flat gap, ~10+ units |
| Climb | fastClimbSpeed 20, maxClimbTime 1.8 s, recharge after 0.5 s | stamina limits wall height; give tall walls a rest ledge every ~6 units until measured |
| Moss / slippery | slip at 15, accel 15 | can't hold on: you slide to the bottom |
| Glide (ability) | speed 10, sinks slowly (yDecline 0.9) | long horizontal crossings; descends a few units per 10 across |
| Mushroom bounce | BouncyMushroom bounceForce 30, mostly straight up (max 30° tilt), side input locked 0.25 s | very tall; treat as "reaches anything up to ~12 units" until measured |

## Measured reach

Empty until Luke plays the calibration room (`scripts/Calibrate.layout`). When he
reports numbers, write them here and prefer them over the estimates above.

- Max flat jump gap:
- Max jump height (ledge):
- Max climb height without resting:
- Mushroom bounce height:

## Base scene

Status of `Assets/Scenes/Prototypes/_PrototypeBase.unity`: not yet verified by Luke.

## Block kinds (BuildLevel.cs)

| kind | layer | behaviour | color |
|---|---|---|---|
| ground | Terrain | solid, standable | grey |
| climb | Climbable + thin Terrain cap | grab and climb sides, stand on top | brown |
| slippery | Slippery | grabbable but slides down (moss) | green |
| platform | Platform | standable ledge | blue |
| deco | none, no collider | readability only | dark |

## Prefab keys

Use the key in `prefab <key> x y`. A full `Assets/...prefab` path also works for
anything not listed.

| key | asset | what it does | theme |
|---|---|---|---|
| mushroom | Visuals/World/Cave/Mushroom/BouncyMushroom.prefab | bounce trigger, launches straight up | cave |
| lilypad | Visuals/World/Forest/Water/Lily Pad.prefab | bounce pad on water (Mushroom script) | overworld |
| spike | Visuals/World/Cave/Spike/Spike.prefab | hazard | both |
| cavevine | Visuals/World/Cave/Vine/Cave Vine.prefab | hanging vine to grab/swing | cave |
| vine | Visuals/World/Forest/Vine/Vine.prefab | hanging vine | overworld |
| wind | Visuals/World/Forest/Wind Gust/Wind Gust.prefab | gust: pushes, strong while gliding | overworld |
| water | Visuals/World/Forest/Water/Water Kill Trigger.prefab | kills on touch; scale X to widen | overworld |
| checkpoint | Visuals/World/Interactables/Checkpoints/OGCheckpoint/Checkpoint.prefab | respawn point | both |
| gate | Visuals/World/Interactables/Checkpoints/Gate.prefab | gate | both |
| acorn | Visuals/World/Forest/Interactables/Acorns/Acorn.prefab | collectible, use as reward/lure | both |
| goldacorn | Visuals/World/Forest/Interactables/Acorns/Golden Acorn.prefab | rare collectible | both |
| bat | Visuals/Obstacles/Bat NPC.prefab | moving enemy | cave |
| statue | Visuals/World/Interactables/End Level Statue/End Level Statue.prefab | level end | both |

Prefab pivots vary. After a build, check the screenshot that mushrooms sit on the
ground and spikes aren't floating; nudge y in the layout if not, and note the offset here
so the next run gets it right.

### Known offsets

(none recorded yet)
