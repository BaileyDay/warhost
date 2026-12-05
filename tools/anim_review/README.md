# Animation review harness

Tooling, not game code (`tools/` has a `.gdignore`, so the editor and exports skip it).

Soldiers have no skeletons: every idle, run, attack and death pose is made in
`view/shaders/soldier.gdshader` from the packed instance data `view/SoldierLayer.cs`
writes. This harness draws the soldier models the same way, with the state chosen by
hand, and saves contact sheets so each frame can be looked at side by side.

## Running it

One-off (opens a small window for a few seconds):

    godot --path . --fixed-fps 60 --disable-vsync -s tools/anim_review/anim_review.gd -- --out=/tmp/anim

As a server, so many callers share one window (what the review agents use):

    godot --path . --fixed-fps 60 --disable-vsync -s tools/anim_review/anim_review.gd -- --serve=QUEUE_FOLDER      # shoot.sh looks in /tmp/anim_review_queue unless ANIM_QUEUE is set
    ANIM_QUEUE=QUEUE_FOLDER tools/anim_review/shoot.sh --out=/tmp/anim --units=orc --states=atk1
    touch QUEUE_FOLDER/quit        # stops the server

`shoot.sh` takes the same arguments as the harness, prints what was saved, and prints
any shader compile error (with its line number) the job caused.

## Sheets (the default mode)

One PNG per unit and state: `<unit>_<state>[_tag].png`. Each view is a block of rows;
within a view the cells run left to right, wrapped at `--cols`. Every cell is labelled.
The soldier faces +x: to the right in the `side` view.

| Argument | Default | Meaning |
| --- | --- | --- |
| `--out=DIR` | `/tmp/anim_review` | where the pictures go |
| `--shader=PATH` | the game's shader | a copy of the shader to try instead (any path) |
| `--units=a,b` | all eleven | `human orc elf human_archer orc_archer elf_archer human_rider orc_rider elf_rider goblin goblin_shaman`, and by name only `human_far`, `human_archer_far`, `orc_far`, `elf_far`, `elf_archer_far` and `orc_archer_far` (the light copies of the farmer, the archer, the orc brute, the elf dancer, the elf archer and the orc spear-thrower, as drawn far off and fallen) |
| `--states=a,b` | all | `idle run atk1 atk2 hit fall fall_fwd fallen`, and by name only `start` and `runatk` (the changes between clips, for units with real animation: standing to running a step of the blend at a time, and an attack begun at a run) |
| `--views=a,b` | `side,front,game` | `side side2 front back top game game2` |
| `--cell=WxH` | `200x250` | size of one cell |
| `--cols=N` | `8` | cells per row |
| `--samples=N` | 16 | how many cells (8 per pose for `fall`) |
| `--step=N` | idle 18, run 1 | frames at 60 a second between cells of `idle` and `run` (two more are spent taking each picture) |
| `--id=N` | `7` | the soldier's INSTANCE_ID: the shader takes its phase and its idle gestures from this |
| `--zoom=F` | `1` | closer framing |
| `--center=x,y,z` `--radius=R` | whole model | frame a part of it instead (model space, metres) |
| `--dummy=D` | off | stand an enemy D metres in front (contact range is 0.9) to see whether blows reach |
| `--style=N` `--team=N` | the unit's own | draw the model with another idle_style or side colour |
| `--poses=a,b,c` | `11,87,142` | pose numbers for `fall` and `fall_fwd` |
| `--blood=F` | `0` | how bloody, 0 to 1 |
| `--tag=NAME` | none | added to file names |

States: `idle` and `run` are sampled over time. `atk1`/`atk2` step the attack's progress
from 0 to 0.99 (archers, riders and shamans have one attack, so no `atk2`). `hit` is eight stills:
idle, idle + hit flash, run, run + hit flash, mid-attack, mid-attack + hit flash, selected,
half health. `fall` is the shader's limp body going over backwards the way
`SoldierLayer.StepFalls` drives it (`fall_fwd`: forwards); `fallen` is sixteen bodies at rest.
Mounts go down on a flank, as in the game (`fall`: one side, `fall_fwd`: the other): look at them with
`--views=front,top,game`.

## Crowds (`--mode=crowd`)

A block of soldiers seen through the game's camera, one full frame per picture:
`crowd_<unit>_<state>_d<distance>_f<n>.png`.

| Argument | Default | Meaning |
| --- | --- | --- |
| `--states=a,b` | `idle,run,attack` | `attack` swings at the unit's real cadence (its cooldown and attack length) |
| `--dist=D` | `30` | camera distance, 7 to 520 as in the game; the pitch follows as in `CameraRig` |
| `--yaw=DEG` | `0` | 0 sees the block from its right side, 90 from in front |
| `--count=CxR` | `10x6` | soldiers across and deep, one slot spacing apart |
| `--size=WxH` | `1600x900` | picture size |
| `--frames=N` `--step=N` | `4`, `6` | pictures per state and frames between them |

## What it does not show

The real game: transitions between states, facing changes, the physics ragdolls
(`godot --path . -- --world=generated:3:5 --ragdoll-shots=FOLDER` covers those), arrows.
For a real fight use `godot --path . -- --no-splash --battle-shots=FOLDER --scenario=NAME_OR_PATH`.
The unit table at the top of `anim_review.gd` repeats the model paths (and, as `bones`, the clips of the units that have real animation: `SoldierLayer.UnitAnimPaths`), styles, attack
lengths and cooldowns from `SoldierLayer.cs` and `data/units.json`, and the fall boxes
(`CORE_MIN`/`CORE_MAX`) repeat `SoldierLayer.CoreMin`/`CoreMax`: keep them in step.
