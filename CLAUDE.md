# Warhost

Swarm RTS: regiments of hundreds of tiny soldiers that fight by physical contact, with
deterministic lockstep multiplayer. Godot 4.7 (.NET), C#. Drawn in 3D; simulated on a flat map.

**Read [PLAN.md](PLAN.md) before doing anything.** It is the source of truth for the
design, the architecture, the milestones and the starting tunables. This file holds the
rules that apply to every change.

## How to work

- Work **one milestone at a time** (PLAN.md section 4). When a milestone is finished, stop,
  report against its "Done when" list, and wait for approval before starting the next.
- Do not build features from later milestones early.
- No menus, art passes, sound, lobbies or matchmaking before M5 is done, unless asked.
- Do not optimize blindly. Measure with the overlay or the benchmark first and report the numbers.

Milestone status: **M0 to M3 built. Waiting for approval to start M4.** M1's chokepoint
check is not met (see `data/README.md`); the owner knows and chose not to chase it.

More than one agent session may be working in this folder at once (it has happened). Before
committing, look at `git status` and stage only the files you changed: never `git add -A`.

## Owner decisions that differ from PLAN.md

- **The game is drawn in 3D** (asked for after M1). PLAN.md 3.7 says MultiMeshInstance2D;
  the view now uses a 3D camera, `MultiMeshInstance3D` per team, lit ground and walls.
  The sim did not change and stays 2D: sim (x, y) is drawn at world (x, 0, y), Y is up.
  Anything that needs height in the rules (terrain elevation, flying units) would be a
  sim change and needs the owner's say-so.
- **The battlefield is dressed with a nature kit** (asked for after M1): Quaternius
  "Stylized Nature MegaKit", CC0, in `assets/nature` (184 MB). See "Scenery" below.
- **Blood, and the fallen stay** (asked for after M1): a spray of droplets on every landed
  blow, stains on the ground, and bodies that are never removed. Effects come from the
  PolyBlocks "EffectBlocks" pack in `PolyBlocks/` (12 MB; kept at that path because the
  pack's own files refer to it). The archive had no licence file: check its terms before
  distributing the game.
- **Unit stats are health, attack, defense, attack speed, speed** (decided after M1), with
  flat defense and numbers about ten times PLAN.md section 5. See `data/README.md`.
- **Three factions, tied to colour: blue humans, red orcs, green elves.** Each is a unit
  type in `data/units.json` with its own five stats: humans in the middle and best
  armoured; orcs with the most health and attack but slow swings and slow feet; elves
  fast on foot and fast to swing but fragile. A unit also carries its faction's display
  name and a drawn width and height (orcs bulkier, elves slighter). Those are for the
  view only: every soldier has the same body in the sim. Whether factions also differ in
  regiment size is still open.
- **Base building is "choose what, not where"** (decided before M3). A town has a fixed
  layout: headquarters in the middle, six plots around it. You order a building and it
  goes up on the next free plot. Plots block movement from the first tick whether empty,
  built on or in ruins, so the map never changes and no path ever needs recomputing.
  Towers, when they come, are the one thing the player will place, on fixed tower spots.
- **Buildings are gray boxes for now** (the owner asked for placeholders): a gray block
  with a thin cap in the side's colour. Do not model them until asked.
- **Maps can be any size.** A scenario may set `mapWidth` and `mapHeight`; the War map is
  1024 x 1024. Regiments march 1.5 times faster when no enemy is near (`marchBoost`), which
  is what makes a big map playable.
- **Formations are fluid by default** (asked for after M3). `formationStyle` in
  `data/sim.json` is `"fluid"` or `"slots"`; F in the game flips it and restarts the
  scenario so the two can be compared. PLAN.md 3.6 describes slots.
- **Maps are generated for the number of players** (asked for after M3, with full release
  in mind). `sim/MapGenerator.cs` makes a match map from a player count (2 to 8) and a
  seed. See "Generated maps" below. The simulation now holds up to eight sides.
- **Head counts float above regiments** in white MedievalSharp lettering with a thin black
  outline (`assets/fonts`, SIL Open Font License). The owner rejected a heavier comic
  font as "too thick and modern looking".
- **A stone GUI and GUI sounds** (asked for after M3, from packs the owner bought). See
  "GUI" below.
- **The game opens on a main menu** (asked for after M3, despite "no menus before M5"):
  the game's name over a battle the computer plays against itself, and the choices for a
  new world. Settings has a "Main menu" button to come back to it. The test scenarios
  stay on the F keys.
- **A settings menu and fullscreen exist** (asked for after M1), despite "no menus before M5".
- **Do not chase fight balance.** Balance is expected to come from the faction stats, and
  the owner does not want time sunk into tuning fights or adding combat rules to force
  scenario outcomes. Measure, report, move on.

## Layout

```
/sim     Pure C# class library (Warhost.Sim). The whole game simulation.
/view    Godot scenes + C#. Reads sim state, renders, turns input into Commands.
/net     (M5) Lockstep transport. Moves Commands between clients.
/runner  Console program (Warhost.Runner). Runs the sim with no window: hashes, replays, benchmark.
/tests   xUnit project (Warhost.Tests). Headless sim tests. References /sim and /runner, never Godot.
/data    Tunables as JSON, loaded once into integer structs. See data/README.md.
```

Sim files: `Simulation.cs` (state, tick driver, commands, hash) and its partials
`.Grid` (spatial hash), `.Regiments` (anchors, formations), `.Paths` (routes, fitting a
formation to the ground), `.Steering` (soldier intent), `.Combat` (combat, movement, terrain); `MapGrid`, `FlowField`, `Regiment` (+ formation
layout), `Command`, `SimConfig`, `SimRng`, `Fix`, `Data/JsonLoader`.

View files: `Main.cs` (sim loop, input to Commands, HUD), `CameraRig.cs` (strategy camera,
screen-to-ground picking), `SoldierLayer.cs` (MultiMesh per team, the fallen),
`MeshFactory.cs` (placeholder soldier mesh), `WorldLayer.cs` (ground, sun, sky, and the 2D
overlay of banners and selection outlines projected from the ground), `SceneryLayer.cs`
(rocks, trees, ground cover from the nature kit), `BloodLayer.cs` (droplets and ground
stains), `shaders/ground.gdshader`, `FixView.cs`,
`MainMenu.cs` (the opening screen and new-world choices),
`StoneTheme.cs` (the GUI look) and `UiAudio.cs` (GUI sounds),
`GameSettings.cs` + `SettingsMenu.cs` (player preferences, saved to `user://settings.cfg`;
view-only, nothing in them may reach the sim).

`/addons/godot_ai` is the Godot AI editor plugin (v4.4.2), the bridge that lets an MCP
client drive the open editor: run the game, read its logs, inspect scenes. It is tooling,
not game code. It registers the `_mcp_game_helper` autoload in `project.godot`; leave that
entry and the `[editor_plugins]` entry in place. The plugin stays off in `--headless` runs.

`Warhost.csproj` (the Godot project, repo root) references `sim/Warhost.Sim.csproj` and
excludes `sim/**`, `tests/**` and `runner/**` from its own sources. Those three folders
contain a `.gdignore`, so the Godot editor does not scan them.

## Commands

```
dotnet test                                  # build everything, run all sim tests (about 15 s)
dotnet build                                 # build sim, runner, tests and the Godot assembly
dotnet run --project runner -c Release -- run long_war --ticks 5200     # print state hashes
dotnet run --project runner -c Release -- replay some_recording.json     # play a recording, check every hash
dotnet run --project runner -c Release -- bench                          # 10,000-soldier benchmark
dotnet run --project runner -c Release -- run generated:4:1234 --ticks 3000   # a generated map: players, seed
dotnet run --project runner -c Release -- run generated:4:1234:forest --ticks 3000   # the same, deep forest
godot --path .                               # run the game (main scene: view/Main.tscn)
godot --path . --editor                      # open the editor
godot --headless --path . --quit-after 30    # smoke-run the main scene without a window
```

In the game: F1 War (the full match: three towns, you play the humans, the computer plays
the others), F2 battlefield (three armies, no towns), F3 sandbox (humans v orcs), F4 to F7
the M1 test scenarios (humans on both sides, so equal stats; they start paused), F8 the
scripted long war, F12 the 10,000-soldier benchmark. In a match: B builds a barracks,
T trains 25 soldiers, V switches "keep training" on and off, and the panel at the bottom
right has the same plus where new soldiers are sent. F9 saves a replay of the session so far, F10 plays the
last saved replay (the overlay shows whether it matches the recording), Space pause, WASD or the arrow keys move the camera, Ctrl + right-click is attack-move
(it was A + right-click until WASD took the A key),
`[` `]` speed, Tab switch which side you command, Esc settings, F11 fullscreen. Full key
list is on screen. Fullscreen needs the game in its own window: it cannot apply while the
game is embedded in the editor's Game tab.

`godot` is Godot 4.7.2 .NET. Run `dotnet build` before a command-line `godot` run: only
the editor builds the C# assembly by itself.

## Sim/view split (hard rule)

- `/sim` has **no Godot reference** and must never get one. No NuGet packages either.
- The view **never writes to sim state**. Every input becomes a `Command` that goes into
  the sim's command queue.
- The view may read sim state freely, and converts `Fix` to `float` on its own side
  (`view/FixView.cs`). That conversion does not live in `/sim`.
- No Godot node per soldier. Soldiers are rows in struct-of-arrays; rendering uses MultiMesh.
- Read mouse positions from the input event, not from the viewport: injected test input
  (Godot AI) carries its own position and does not move the real cursor.

## Determinism rules for /sim (hard rules)

Every client must compute bit-identical state from the same commands. In `/sim`:

1. **Fixed-point only.** No `float`, `double` or `decimal`. Use `Fix` (Q16.16 in an `int`,
   `long` intermediates). No `Math.*` / `MathF.*`. No trig: use vectors and `Fix.Normalize`.
2. **One source of randomness:** the sim's own seeded RNG, seeded from the match seed.
   Never `System.Random`, never `Guid.NewGuid()`, never hash codes of objects or strings.
3. **No wall-clock time.** No `DateTime`, `Stopwatch` or `Environment.TickCount`. Time is the tick number.
4. **No threads.** No `Task`, `Parallel`, `Thread`. The sim is single-threaded.
5. **Iterate by array index, always.** Never iterate a `Dictionary` or `HashSet` in sim
   logic. No LINQ in sim or hot paths.
6. **Two-phase updates** wherever order could matter: first every soldier computes its
   intent (separation push, damage dealt) into scratch buffers, then everything is applied.
7. **Deterministic spawn/despawn:** a free list (stack of dead indices). No other allocation scheme.
8. **Fixed 20 Hz tick.** Rendering interpolates between previous and current positions. The
   sim never sees frame time.
9. **Per-tick pipeline order is fixed** (PLAN.md 3.4). Commands apply sorted by
   (tick, playerId, sequence).
10. **All tunables are integers or `Fix`.** Decimal values from `/data` JSON enter the sim
    as exact ratios (`Fix.FromRatio(4, 10)`), never through a float parse.
11. No per-soldier objects. Allocate capacity up front; no allocation in the tick loop.

`tests/SimPurityTests.cs` scans the `/sim` source and fails on the obvious violations of
rules 1 to 5 and on any Godot usage. It is a tripwire, not a proof: the rules still apply
where the scanner cannot see.

## Towns, gold and reinforcements (M3)

- State lives in `sim/Simulation.Economy.cs`; the types are in `sim/Economy.cs`. The economy
  step runs once a tick after movement and before the hash. All of it is hashed.
- **Gold** is paid once a second: a fixed amount from a standing headquarters plus a fixed
  amount per mine held. A **mine** is taken by standing soldiers on it. Each soldier (up
  to a cap) adds one a tick toward a threshold; two sides on it at once freeze it; someone
  else's part-finished capture has to be worn down first.
- A **barracks** trains one soldier every few ticks, from a paid queue or, with "keep
  training" on, for as long as there is gold. The soldier appears at the barracks door as
  a **reinforcement** (`EnRoute`): it walks to its regiment, is not part of the formation
  until it arrives, and fights only what touches it. That is what makes a supply line
  something an enemy can cut.
- By default a barracks **musters** a new regiment in front of the town, starts another
  when that one is full (`musterRegimentSize`), and stops feeding one that has marched
  away. The Rally command points it at a regiment in the field instead.
- Soldiers attack an enemy **building** they are touching when there is no enemy soldier to
  fight. Buildings do not fight back yet. A side whose headquarters falls is defeated;
  the last side with one standing wins, and the economy stops.
- The **computer player** (`sim/Ai/SimpleAi.cs`) is not part of the simulation. It reads
  the state and queues commands like a person, so its orders are in the command log and
  a replay runs without it. Whoever hosts the match calls `AiDirector.BeforeTick`.
  It keeps to the sim's rules (integers, no randomness) so the same position always gives
  the same orders.
- A dead regiment's number is reused by the next one created. The view deselects dead
  regiments every frame for that reason.

## Generated maps

- `MapGenerator.Generate(options, config)` returns an ordinary `ScenarioDef`. It must give
  the same map on every machine, because players in a networked game will only exchange
  the seed: whole-number maths and `SimRng` only, and angles come from `AngleTable` (a
  table of unit vectors worked out offline) instead of run-time trigonometry.
- **Fair by construction.** Towns sit evenly round a ring. Mines, rock and woods are laid
  out for one player's share of the circle and repeated for every player, turned to
  their position. Keep new map features inside that scheme.
- **Scales with players.** The ring radius is chosen so neighbouring towns are always
  about 360 m apart, and the map is the ring plus a fixed margin: 960 m across for two
  players, 1024 for three, 1600 for eight.
- Each candidate map is checked with `Simulation.EverythingIsReachable`; a layout that
  walls off a town or a mine is thrown away and the next candidate tried.
- A generated map has no file. Its name is its recipe, `generated:PLAYERS:SEED`, with
  `:forest` (or `:open`) and then the peoples in side order added when they are not the
  defaults (`generated:4:1234:forest:orc+human+elf`). That is what a replay stores and what
  the runner accepts as a scenario. Anything that changes the map or who is on it must be
  in the recipe, or replays of it will not match.
- **Two styles** (`MapStyle`). Open country is scattered rock and woods. **Deep forest**
  (asked for by the owner, after a well-known kind of map in other strategy games: it is
  our own generator and our own name, not a copy of anyone's map) is woods from edge to
  edge: each town in a clearing, a winding road to the middle, a road to each neighbour
  past the mine they will fight over, and tracks to the other mines. The roads are worked
  out once as distances and angles from the middle and repeated for each player. Towns
  sit 70 m further out than in open country so there is road between the clearings.
- The game starts on the main menu (`view/MainMenu.cs`), which is where a new world is
  made: land, players, your people, seed. G starts another with the same choices.

## Determinism in practice (M2)

- The state hash (`Simulation.ComputeHash`) covers everything that carries between ticks
  **except commands still waiting for their tick**. That is deliberate: two machines in
  step can hold different waiting lists at the same tick, and a replay queues everything
  up front. Anything new that carries between ticks must be added to the hash.
- A replay is the scenario name, a fingerprint of the data it was made with, every command
  as queued (`Simulation.CommandLog`), and the hash every 10 ticks. `ReplayRecorder` makes
  one, `ReplayChecker` verifies one. The sim's scripted scenario orders are not logged:
  they are part of the scenario.
- `tests/DeterminismTests.cs` runs a 5,200-tick three-army war here and in two separate
  processes and requires identical hashes. If it fails after a change, the change broke
  determinism: find out why before doing anything else.
- The sim never looks at a clock. To time it, set `Simulation.Observer`; the runner's
  `bench` does this to report where the time in a tick goes.

## Fix (sim/Fix.cs)

- Every operation is **total and saturating**: nothing throws, results clamp to
  `MinValue`/`MaxValue`. Divide by zero saturates by the numerator's sign (`0 / 0 == 0`).
  `Sqrt` of a negative is 0.
- Multiply and divide **truncate toward zero**, so mirrored inputs give mirrored results.
- Range is about ±32768. **Never square a distance into a `Fix`**: 181 × 181 already
  overflows. Use `Fix.Length` / `Fix.Normalize` (64-bit inside), or compare squared
  distances as `long` on the raw values.
- `FixTests.GoldenChecksum_PinsExactArithmetic` pins the exact bits `Fix` produces. If it
  fails, sim behaviour changed and existing replays will desync. Only update the constant
  when that is the intent, and say so.

## How the sim moves and fights (as built in M1)

- A regiment is an anchor point plus a facing, and its formation gives an outline (a
  rectangle, or a triangle for a wedge) sized from the head count.
  - **Fluid style:** a soldier has no place of its own. Inside the outline it moves with
    the regiment and eases away from friends nearer than `fluidComfort`; outside, it is
    pulled back to the nearest point of the outline. Friends never block it. Soldiers
    start scattered off the grid so the mass settles unevenly.
  - **Slots style:** each soldier's slot is derived every tick from its position in the
    regiment's index order (rows fill in a snake). Nothing stores a slot.
  Both share everything else: routing round terrain, engaging, reinforcements.
- **Routes** (`Simulation.Paths.cs`, rebuilt after M3 because the owner found marching
  "terrible"). An order gives the regiment a short list of waypoints. If the straight
  line has room it is the only one. Otherwise the route is read off the flow field for
  the destination and straightened, so each leg is one straight walk at any angle. The
  map never changes, so a route is planned once per order.
  - `MapGrid` holds a **clearance** for every cell (distance to the nearest wall, 10 per
    cell). Flow fields charge extra near walls, so routes keep off rock where there is
    room and still use a narrow gap when it is the only way.
  - **Marching loose** (asked for by the owner: big regiments marched far too slowly).
    A regiment on the move with no enemy within `marchSafeRange` is `Loose`: the outline
    keeps its full width even across rock, the anchor waits for nobody, and a soldier
    about to walk into terrain goes round it alone (`LooseDetour`) and catches up, since
    soldiers are faster than the anchor. It forms up properly on arriving or when an
    enemy comes near, which is when the next two rules apply. `Loose` is worked out
    every tick, so it is not in the hash.
  - A soldier more than 4 m outside a fluid formation heads for a place of its own in it
    (its slot by index order) instead of the nearest edge, so a regiment re-forming after
    a gap fills its whole outline at once.
  - **The formation fits the ground** (`FitToGround`): each tick it measures the open
    ground either side of itself, narrows to what fits (down to three files), shifts
    sideways off an obstacle, and spreads out again gradually. Squeezed into a column,
    it trails behind the anchor instead of straddling it.
  - The anchor waits for a regiment that has fallen behind, but for at most `WaitLimit`
    ticks; after that it goes on at a third of the pace. Nothing may hold it for ever.
  - A soldier that cannot see the head of its regiment across terrain follows the flow
    field on its own (blended between cells, `FlowFieldCache.Sample`) until it can.
    Moving soldiers lean away from walls within two and a half cells.
  - Waypoints, the fitted width and the sideways and trailing offsets all carry between
    ticks and are in the state hash.
- **Attack-move goes after what it can see** (`Pursue`, asked for by the owner). With
  nobody to fight, an attack-moving regiment heads for the nearest enemy regiment within
  `pursueRange` that it has a clear line to, on the way or after arriving, and then
  carries on to where it was sent (`GoalX/Y`). Move and Hold never do this.
- A soldier will not walk into a body ahead of it. It stops, or steps sideways toward its
  goal. This is deliberate: without it a deep crowd pushing one way crushes its own front.
  The one exception is a soldier walking straight to its own slot, which may shoulder
  past friends (`friendPushFactor`).
- Combat is contact only: one swing per cooldown at the nearest enemy within
  `contactRange`, all damage applied together after every soldier has chosen.
- Soldiers have a facing. The knobs that would make it matter (attack arc, flank damage)
  are in `sim.json` and switched off.
- The view reads sim state only through `ReadOnlySpan` properties. Keep it that way.

## Effects (view only)

- The sim reports what happened each tick in output-only lists: `DeathX/Y/Team` and
  `HitX/Y` with `HitFromX/Y` (one entry per landed blow). The sim never reads them back
  and they are not hashed. The view must collect them after **every** `Tick()`, because
  the next tick overwrites them.
- Effects must be batched. Hundreds of blows land per second in a big melee, so one node
  per effect (the way the pack's own splash scene works: a particle system, a light and a
  decal each) is not an option. `BloodLayer` feeds every blow into one shared particle
  system with `EmitParticle`, and draws stains as flat squares in MultiMeshes.
- **The dead fall like ragdolls, without a skeleton** (asked for by the owner, who did not
  want bodies thrown through the air). The soldier models are plain batched meshes, so
  `SoldierLayer` topples each body about its feet (`ActiveFall`: slow to start, faster as
  it goes over, one small thump) and the soldier shader's `ragdoll` branch lets knees,
  hips, waist, neck and weapon arm go slack by amounts picked from a per-body pose number.
  A real per-bone physics ragdoll would need rigged models and a node per body.
- **Blood is a spatter, not a fountain** (owner's words): 3 droplets a blow and 10 a kill,
  with little lift. Do not raise `DropletsPerHit`/`DropletsPerDeath` without being asked.
- Bodies and stains are permanent for the battle. Each is written into its MultiMesh once
  and the buffers double when full. Stains from blows stop at a cap; deaths always stain.

## Scenery (view only)

- The sim's map is the authority. A blocked cell has a `TerrainKind` (rock or forest) that
  changes nothing in the sim: it only tells the view what to draw. Scenario JSON sets it
  with a fifth element on `blockedCells` entries or `"kind"` on `blockedBlobs` (ellipses,
  rasterised with integer maths).
- `SceneryLayer` puts anything that looks solid (boulders, trees, bushes) **only on cells
  the sim blocks**, and only small walk-through things (grass, flowers, pebbles) on open
  ground. Keep that rule: scenery that looks like an obstacle where soldiers can walk, or
  open-looking ground they cannot cross, breaks the game's readability.
- Kit scenes live in `assets/nature/scenes`, with the kit's own wind shaders in
  `assets/nature/materials`. They are drawn through MultiMeshes batched per 96 m chunk.
  Ground cover casts no shadows and is hidden beyond about 230 m.
- Deep inside a wood (`DeepWoods` cells from its edge) trees are fewer and larger, one
  model per stretch, with no undergrowth and no shadows: a forest map has tens of
  thousands of trees and drawing them all with care cost most of the frame rate.
- Decoration uses floats and `System.Random` freely. None of it may be read by the sim.

## GUI (view only)

- The look comes from Layer Lab's "GUI - The Stone" pack (`assets/ui/stone`) through
  `view/StoneTheme.cs`; sounds from Cyberleaf's "Modern UI SFX" (`assets/audio/ui`)
  through `view/UiAudio.cs`. Both packs are paid, licensed assets: their licence files
  are in their folders, and the packs must not be redistributed outside a built game.
- **Never squeeze the pack's art.** Its pieces are drawn large (a button is 159 x 77)
  with nine-slice margins that cover nearly the whole picture, so a piece only looks
  right at its drawn size or a clean fraction of it. `StoneTheme` shows everything at
  `Scale` (0.3 of drawn size in canvas units, which is one art pixel per screen pixel
  at 4K because the canvas is 1152 x 648 stretched) and scales the margins with it.
  The margins themselves are the ones in the pack's own scenes
  (`assets/ui/stone/.../scenes/panels`): look there before adding a new piece. A first
  GUI pass ignored this and every button and panel came out crushed.
- Textures keep full detail and are given a smaller reported size
  (`ImageTexture.SetSizeOverride`), with mipmaps. Do not resize the images.
- Call `StoneTheme.Dress(control)` on each top-level piece of GUI: it sets the theme and
  the mipmap filter. Text is MedievalSharp with a soft shadow, not an outline. The
  developer read-out and the key help stay in the plain default font on purpose.
- Fixed-height pieces (buttons, the title plaque, resource bars, ribbons) stretch
  sideways only. Give them a minimum width at least as wide as their two ends.
- No sound on hover. Sounds are for things the player did.
- HUD buttons are never focusable, so Space stays "pause".
- Print Screen saves a full-size screenshot to `user://` (the path is printed), which is
  the way to inspect the GUI closely: the editor bridge's screenshots are scaled down.

## Code conventions

- `/sim` and `/tests` have implicit usings off. Add `using` lines explicitly.
- `/sim` builds with warnings as errors.
- Tests may use floats, `BigInteger`, LINQ and so on to check the sim. The rules above
  bind `/sim` only.
