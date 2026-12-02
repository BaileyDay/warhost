# /data: tunables

Everything the sim can be tuned with lives here. The sim reads these files once at
startup and turns every number into an integer or a `Fix`. Decimals are read as exact
text (no exponents, at most 9 decimal places), never through a float.

- `sim.json`: world, bodies, formations, engagement, facing.
- `units.json`: per-unit stats (see "Unit stats" below).
- `scenarios/*.json`: a map (blocked cells), starting regiments, and optional scripted orders.

## Unit stats

Every unit type has the same five stats, set by the owner after M1:

| Stat | In `units.json` | Meaning |
|---|---|---|
| Health | `health` | Damage a soldier can take. |
| Attack | `attack` | Damage of one blow, before the victim's defense. |
| Defense | `defense` | Taken off every blow received. A blow always does at least 1. |
| Attack speed | `cooldownTicks` | Ticks between swings. Lower is faster. 20 ticks = 1 second. |
| Speed | `speed` | Movement, in units per second. |

Damage per blow = attack - the victim's defense. Defense is flat on purpose: it blunts many
light hits far more than a few heavy ones, so attack and attack speed are a real choice
rather than one damage-per-second number. Against 8 defense, 10 damage every 5 ticks does
2 a blow and 40 damage every 20 ticks does 32, though both do the same to bare flesh.

Numbers are on a scale of about 100 health and about 20 attack, so that single points of
defense are small steps. PLAN.md's table (10 HP, 2 damage) is the old scale: the `human`
unit is that soldier at ten times the size (100 health, 26 attack against its own
6 defense = 20 a blow, five blows to kill, as before).

## Factions

| | Health | Attack | Defense | Swing every | Speed |
|---|---|---|---|---|---|
| Humans (blue) | 100 | 26 | 6 | 10 ticks | 2.0 |
| Orcs (red) | 130 | 36 | 2 | 16 ticks | 1.7 |
| Elves (green) | 80 | 20 | 3 | 5 ticks | 2.4 |

300 against 300, two wide lines head-on, each pairing run both ways round:

| Pairing | Result |
|---|---|
| Humans v orcs | Close. Orcs win with 11 to 16 left. |
| Humans v elves | Humans win with 51 to 75 left. |
| Orcs v elves | Close. Elves win with 4 to 24 left. |

These are head-on fights on open ground, which is where elves are weakest: they give no
credit for the elves' speed. Adjusted once from first guesses (orc swing 15 to 16 ticks,
elf attack 18 to 20) and then left alone.

## Formation style

`formationStyle` is `"fluid"` (the default) or `"slots"`.

| | Slots | Fluid |
|---|---|---|
| Changing from wide to deep, 200 soldiers | up to 600 ticks (30 s) | under 260 ticks (13 s) |
| 10,000-soldier benchmark, average tick | 2.9 ms | 3.2 ms |
| Line vs column, 300 each | line wins, 25 left | line wins, 37 left |
| Chokepoint, 600 attacking 400 | attackers win, 224 left | attackers win, 281 left |

`fluidComfort` (1.05) is how near friends may stand before easing apart, and
`fluidSpread` (0.3) how firmly they do. Both are first guesses.

## M3 results

All three "Done when" checks are covered by tests and were run headless.

- **A match can be won and lost.** With one side left idle and the computer on the other,
  the computer takes the idle side's headquarters in about 6,100 to 6,700 ticks (5 to 6
  minutes; that test uses a headquarters with a fifth of the normal health). Whichever
  side is idle is the one that loses.
- **A full three-way match between computer players reaches a winner.** On the War map
  the first headquarters falls before tick 12,000 and the match is decided by tick
  18,000 (15 minutes), inside the 10 to 20 minute target. The elves won that run.
- **Reinforcements can be cut off.** With an enemy regiment drawn up across the road, 2
  of 60 reinforcements reached their regiment, and the blockers lost 37 of 150.
- **Still deterministic with the economy running.** A 3,000-tick War match with three
  computer players gives identical hashes in three separate runs, and its recording
  replays exactly with no computer players running.

Tick time on the War map (1024 x 1024, optimized build): average 1.0 ms over a 12,000-tick
match, worst 6.4 ms. The worst ticks are the ones that work out a new route across the
larger map.

Economy numbers are first guesses and have not been tuned: headquarters 5 gold a second,
mine 5 a second, soldier 5 gold, barracks 400 gold and 20 seconds, 4 soldiers a second
from each barracks, 300 gold to start.

## M2 results

Measured with the headless runner, optimized build, on the development machine.

Determinism: the scripted `long_war` scenario (three armies, 3,000 soldiers, 5,200 ticks,
2,380 deaths spread across the whole run) gives the same 521 hashes run after run, in
separate processes, and in optimized and unoptimized builds.

Benchmark (`bench`, 10,000 soldiers, 1,500 ticks, target under 15 ms a tick):

| | |
|---|---|
| Average tick | 2.8 ms |
| Median | 2.3 ms |
| 99th percentile | 4.7 ms |
| Worst tick | 6.0 ms |
| Average while fighting | 3.2 ms |

Steering is 93% of the time in a tick (2.6 ms of the 2.8). Grid, regiments, combat,
movement and hashing together are under 0.2 ms. Nothing was optimized for this.

## M1 tuning record

Plan values kept as written: tick rate 20 Hz, soldier radius 0.4, contact range 0.9,
light infantry cooldown 10 ticks and speed 2.0 (health and damage rescaled, see above).

Values the plan did not give, chosen during M1:

| Tunable | Value | Why |
|---|---|---|
| `slotSpacing` | 1.0 | Slightly more than a body width (0.8), so a formed regiment has no overlaps to resolve. |
| `wideRanks` / `deepFiles` | 4 / 8 | Wide = 4 ranks deep. Deep = 8 files wide, which fits through a 10-wide gap. |
| `marchSpeedFactor` | 0.85 | The formation moves a little slower than a soldier can run, so stragglers catch up. |
| `anchorLeadLimit` | 6.0 | How far the formation may get ahead of its soldiers before it waits. Started at 4.0: a 200-soldier line took 96 s to route through the gap and re-form; at 6.0 it takes 83 s. |
| `friendPushFactor` | 0.5 | Soldiers walking to their own slot shoulder past friends at half speed. At 0 a regiment changing from wide to deep jammed (18 of 200 soldiers still out of place after 30 s); at 0.5 all are in place by then. |
| `acceleration` | 0.35 | Fraction of the gap to the wanted velocity closed each tick. |
| `separationStiffness` | 0.5 | Each of two overlapping soldiers moves half the overlap apart per tick. |
| `slideFactor` | 0.6 | Sideways speed when stepping around something in the way. |
| `engageRange` | 8.0 | Attack-moving soldiers break formation for enemies within this distance. |
| `holdEngageRange` / `holdLeash` | 2.5 / 3.0 | Holding soldiers only step out for close enemies and never go far from their slot. |
| `regimentTurnPerTick` / `soldierTurnPerTick` | 0.08 / 0.25 | How fast a formation / a single soldier turns. |

Facing knobs that exist but are switched off (neutral values):
`attackArcCos` -1.0 (a soldier may strike in any direction), `flankDamagePercent` 100
(no bonus for hitting a soldier from outside its front arc), `flankArcCos`, `awarenessRange`.
Combat is the plain contact rule from the plan.

## M1 scenario results at these values

Equal stats on both sides. Run headless; the numbers are deterministic.

| Scenario | Result |
|---|---|
| (a) Line vs column, 300 each | Line wins, 25 left. |
| (b) Head-on control, 300 each | Near-even: 17 against 1 left when the fighting stops. |
| (b) Flank attack, 300 each | Flanking side ahead, 22 against 5 left when the fighting stops. |
| (c) Chokepoint, 600 attacking 400 holding the exit | Attackers win, 224 left. They lose 376 to kill 400. |

(Last measured after M3. In two of these the last few survivors on each side end up apart
and stop fighting: an attack-moving regiment halts at its destination even if enemies
remain elsewhere.)

(Re-measured after the stat change. The numbers moved a little from the first M1
measurement because a cooldown off-by-one was fixed at the same time: a 10-tick cooldown
used to swing every 11 ticks.)

So the direction is right for (a) and (b), but the margins are thin, and (c) does not
hold: with identical soldiers a contact fight trades about one for one, so the gap stops
the big army using its numbers all at once but does not let the smaller one beat it.
Not tuned further on the owner's instruction: faction stats will shape these.
