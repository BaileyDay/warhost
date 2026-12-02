# Swarm RTS: Build Plan for the Implementing Agent

> Working title: "Swarm RTS" (placeholder). Drop this file in the repo root as `PLAN.md` and point `CLAUDE.md` at it.

## 1. What we're building

A simplified real-time strategy game. It plays like **War of Dots** (few unit types, few orders, quick PvP matches), but every "dot" is a **regiment of hundreds of tiny soldiers** that physically clash, like **Sir, We Have an Orc Problem**. It's half swarm spectacle, half PvP strategy.

**Core design rule: damage comes from contact.** A soldier only fights if it is touching an enemy. That gives you, for free:
- Wide lines beat narrow columns, because more soldiers are in contact.
- Flanking works, because back rows get hit while the front is busy.
- Chokepoints matter: 2,000 soldiers through a 10-wide gap fight 10 at a time.
- Charges shove bodies and break lines.

**Bases and economy (later milestones):**
- Resources come from the map. **Gold** comes from mines and villages. **Food** comes from farms and sets max army size. You capture a point by standing soldiers on it, and more soldiers capture it faster. There are no worker units.
- The HQ has 6 to 8 building slots (no free placement): Barracks (one per unit type), Walls/Gates, Towers, Upgrades.
- **Reinforcements are physical.** Barracks send a steady stream of soldiers that walk to a rally regiment. Streams can be ambushed, and forward outposts shorten the walk.
- Anti-turtle rules: soldiers cost gold upkeep, walls break under big charges or siege, and you can win by destroying the HQ *or* holding most of the map for 60 seconds.
- Target match length: 10 to 20 minutes.

**Multiplayer model:** deterministic lockstep. Only commands go over the network, and every client runs the identical sim.

## 2. Stack

- **Godot 4.x (.NET build), C#**. The sim is plain C# with no Godot types. Godot is only used for rendering and input.
- If the owner later switches to a browser build (TypeScript + WebGL), the sim/view split below should make that a port of the view layer plus a translation of the sim, not a redesign.

## 3. Architecture (non-negotiable)

### 3.1 Sim/view split
```
/sim        Pure C#. No Godot, no floats, no System.Random, no DateTime, no threads.
/view       Godot scenes + C#. Reads sim state, renders, collects input -> Commands.
/net        (M5) Lockstep transport. Moves Commands between clients.
/tests      Headless sim tests (determinism, benchmarks, rules).
/data       Tunables (unit stats, map params) as JSON, loaded once into integer structs.
```
The view **never** writes to the sim directly. All input becomes a `Command` that goes into the command queue.

### 3.2 Determinism rules
- **Fixed-point math only in /sim.** Use a `Fix` struct, Q16.16 stored in `int`, with `long` intermediates for multiply and divide. Write integer sqrt yourself. No trig: use vectors and normalize with integer sqrt.
- World units: 1 unit ≈ 1 meter. Starting map size is 512×512. Soldier radius is 0.4.
- **Seeded RNG**: PCG32 or xorshift, owned by the sim and seeded from the match seed. It is the only source of randomness.
- **Iteration order is always by array index.** Never iterate `Dictionary`/`HashSet` in sim logic. No LINQ in hot or sim paths.
- **Two-phase updates** for anything where order could matter: (1) every soldier computes intent (separation push, damage dealt) into scratch buffers, then (2) apply everything.
- Spawning and despawning use a deterministic free list (stack of dead indices).
- Fixed tick rate of **20 Hz**. Render at 60 fps or more by interpolating between previous and current positions.

### 3.3 Soldier data (struct-of-arrays)
```
int[] posX, posY, prevX, prevY, velX, velY   // Fix raw values
int[] hp, attackCooldown
byte[] team, unitType
short[] regimentId
bool[] alive
```
Capacity is allocated up front (start at 20,000). No per-soldier objects and no per-soldier Godot nodes.

### 3.4 Per-tick pipeline (fixed order)
1. Apply commands scheduled for this tick, sorted by (tick, playerId, sequence).
2. Rebuild the **spatial hash grid** (cell size 2 units) with a counting sort into `cellStart[]`, `cellCount[]` and `sortedIndices[]`.
3. Regiment logic: update each regiment's anchor and target and assign formation slots.
4. Soldier steering: flow field toward the regiment target, steering toward its formation slot, plus a separation push from neighbors (grid lookup). Two-phase.
5. Combat: each soldier finds the nearest enemy within contact range (grid lookup) and, if its cooldown is ready, writes damage into a buffer. Then apply all damage and mark the dead.
6. Integrate positions, clamp to the map, and collide with static terrain (blocked cells).
7. Every 10 ticks, compute a **state hash** (FNV-1a over all live sim arrays and the economy counters).

### 3.5 Pathing
- **Flow fields** on an integer grid (cell 2 units, 256×256 for the starting map). Dijkstra with 8 neighbors and costs of 10 straight and 14 diagonal.
- One field per *destination cell*, cached in a bounded cache with deterministic eviction (oldest-created first).
- Soldiers sample the field at their cell. They never run per-soldier A*.

### 3.6 Regiments and formations
- A regiment has: `id, team, unitType, anchor, target, formation (Wide | Deep | Wedge), mode (Move | AttackMove | Hold)`.
- Formation slots are computed relative to the anchor and facing. Soldiers are assigned to slots by index order inside the regiment.
- Once enemies are within engagement range, soldiers drop their slots and go for contact. After the fight, they regroup.

### 3.7 Rendering
- One `MultiMeshInstance2D` per team (or per team × unit type), with transforms updated each frame from interpolated positions.
- Simple shapes for now: small circles or tri-sprites in team colors. Dead soldiers can leave a fading decal (view-only, not in the sim).
- Debug overlay: sim tick time (ms), soldier counts per team, current tick, last state hash, FPS.

## 4. Milestones

**Work one milestone at a time. Stop after each one, report results against its "Done when" list, and wait for approval before starting the next.** Do not add features from later milestones early.

### M0: Project setup
- Godot 4 .NET project, folder structure from 3.1, and a `.gitignore` for Godot and .NET.
- `/sim` as its own C# project (class library) that the Godot project references, plus a separate `/tests` project (xUnit or NUnit) that runs headless.
- A `Fix` type with unit tests (add, subtract, multiply, divide, sqrt, normalize, edge cases near overflow).
- A `CLAUDE.md` with the rules from section 3.2 written as hard conventions.

**Done when:** the project opens in Godot, `dotnet test` passes, and the empty scene runs.

### M1: Sandbox combat (no networking, no economy)
- Flat map with a few blocked terrain cells, including one narrow gap to test chokepoints.
- Two teams with 2 to 4 regiments each and about 1,000 soldiers per team (one unit type: light infantry).
- Input: box-select regiments, right-click to move, A + right-click for attack-move, keys 1/2/3 for Wide/Deep/Wedge formation.
- The full tick pipeline from 3.4, contact combat, and separation.
- Camera pan and zoom.

**Done when:**
- 2,000 soldiers run at a sim tick time under 5 ms and render at 60 fps on a mid-range PC (show it in the overlay).
- Manual test scenarios all behave as the design says: (a) wide line vs. column of equal size: the wide line wins clearly; (b) a flank attack beats an equal head-on fight; (c) a big army through a narrow gap loses to a smaller army holding the exit.
- A short note on which tunables were adjusted to get there.

### M2: Determinism
- A headless runner: load a map, seed and scripted command list, run N ticks, and output the hash sequence.
- Tests: the same input run twice gives identical hashes. The same input in two separate processes gives identical hashes.
- Replay: record commands during a sandbox session, play them back in the view, and get the same outcome.
- Benchmark: 10,000 soldiers headless, average and worst tick time.

**Done when:** determinism tests pass across 5,000+ ticks with active combat, and the 10k benchmark is under 15 ms per tick (if not, report where the time goes before optimizing).

### M3: Base and economy, part 1
- HQ entity (has HP and slots) and a **Barracks** that streams soldiers out to a chosen rally regiment.
- **Gold mines** as capture points: capture speed scales with friendly soldiers present and is contested if enemies are present. They produce gold per tick.
- Spending: queue soldiers at the barracks for gold.
- Win condition: HQ destroyed.
- A dumb AI opponent: captures nearest mines, masses an army, attack-moves to the player's HQ.

**Done when:** a full match against the AI can be won and lost, reinforcement streams can be intercepted, and determinism tests still pass with the economy running.

### M4: Base and economy, part 2
- **Food** from farm capture points, setting max army size.
- **Upkeep**: each soldier costs gold over time.
- Unit types: **Light, Heavy, Ranged, Cavalry** (one barracks each). Stats live in `/data/units.json`. Cavalry charge shoves and knocks back soldiers. Ranged units deal damage at range (still deterministic: target the nearest enemy in range).
- **Walls/Gates** in HQ slots (they create chokepoints and can be breached), **Towers**, and 2 to 3 **Upgrades** (armor, damage, charge).
- **Forward outpost**: a buildable rally and spawn point away from the HQ.
- Second win condition: hold most of the capture points for 60 seconds.

**Done when:** a 10 to 20 minute match against the AI plays start to finish, and the owner signs off on feel.

### M5: 1v1 lockstep online
- Transport via Godot ENet. Host/join by IP to start (no lobby or matchmaking).
- Commands carry the tick they execute on, with an input delay of 3 ticks (150 ms). Each tick waits until it has the commands from both players. Send an empty "no-op" command when idle.
- State hashes are exchanged every 10 ticks. On a mismatch, freeze the game and dump both states to disk for diffing.
- The view shows ping and a "waiting for opponent" indicator.

**Done when:** two machines play a full match with no desync, and a deliberately injected desync is caught and dumped.

## 5. Starting tunables (all in /data, all integers or Fix)

| Thing | Start value |
|---|---|
| Tick rate | 20 Hz |
| Soldier radius | 0.4 |
| Contact range | 0.9 |
| Light: HP / damage / cooldown (ticks) / speed | 10 / 2 / 10 / 2.0 |
| Heavy | 20 / 3 / 12 / 1.4 |
| Ranged (range 8) | 8 / 2 / 20 / 1.8 |
| Cavalry (charge knockback 1.5) | 14 / 3 / 10 / 3.5 |
| Regiment size at spawn | 200 |
| Barracks stream rate | 4 soldiers/sec |

These are starting guesses. Tune them in M1 and M4 and record what changed.

## 6. Don'ts
- Don't create a Godot node per soldier.
- Don't use `float`/`double`, `Math.*`, `System.Random`, wall-clock time or threads inside /sim.
- Don't let the view mutate sim state.
- Don't add menus, art passes, sound, lobbies or matchmaking before M5 is done unless asked.
- Don't optimize blindly. Measure with the overlay or benchmark first and report the numbers.
