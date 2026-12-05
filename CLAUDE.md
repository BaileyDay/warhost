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

Milestone status: **M0 to M3 built. M4 is being built a piece at a time, as the owner asks
for each: food and farms are in (3 December 2026); ranged units and riders were already
there. Nothing else of M4 has been approved** (upkeep, a heavy unit, the cavalry charge,
walls and gates, towers, upgrades, the forward outpost, the second win condition): ask
before starting any of them. M1's chokepoint check is not met (see `data/README.md`); the
owner knows and chose not to chase it.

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
- **The nine units were balanced as a set** (a stats-only pass the owner asked for on
  3 December 2026: no new combat rules). The record, the reasons and the measurements
  are in `data/README.md` under "Balance". What it found, and what any later change to a
  stat has to respect:
  - **Speed decides matches**, because the faster side reaches the mines first and kills
    trade about one for one. So the faster a people is, the worse it is in a stand-up
    fight: orcs beat humans beat elves head-on, by about what their speed costs or gains.
  - **A fight is counted in whole blows.** A point of attack or health changes nothing,
    or changes how many blows a kill takes and swings the matchup. Look at
    `balance show` before and after.
  - **Archers all shoot at once**, so they grow stronger with the size of the battle, and
    small archer changes move mixed-army results a long way.
  - Foot is the line, archers are support behind it, riders are fast and kill archers but
    lose narrowly to foot for the same gold. Keep a new unit inside that scheme.
  - Whole-match results depend on how the computer player plays. After changing it or
    any speed, run `balance matches` again and update the table in `data/README.md`.
- **Base building is "choose what, not where"** (decided before M3). A town is a
  headquarters with six plots round it in a rough ring. Each town throws its own ring
  (`PlacePlots`: every plot nudged a few degrees round and a few metres in or out, from
  the match seed and the town's side, redone if two would stand too close to walk
  between), so no two bases look alike but the same seed always gives the same towns.
  The widest gap is at the front, where regiments form up; barracks doors face outward. You order a building and it
  goes up on the next free plot. Plots block movement from the first tick whether empty,
  built on or in ruins, so the map never changes and no path ever needs recomputing.
  Towers, when they come, are the one thing the player will place, on fixed tower spots.
- **Buildings are gray boxes for now** (the owner asked for placeholders): a gray block
  with a thin cap in the side's colour. Do not model them until asked.
- **Food comes from farms you build in your town, not from farms you capture** (the
  owner's decision on 3 December 2026, replacing PLAN.md's "food from farm capture
  points"; a version with farms as capture points on the map was built first and thrown
  away the same day). See "Food and farms" below.
- **Maps can be any size.** A scenario may set `mapWidth` and `mapHeight`; the War map is
  1024 x 1024. Regiments march 1.5 times faster when no enemy is near (`marchBoost`), which
  is what makes a big map playable.
- **No rank and file: you command soldiers, not regiments** (decided by the owner after
  M3, replacing PLAN.md's fixed regiments for the player). The player picks any soldiers
  with the mouse and orders them; the sim gathers whoever was picked into one group
  (`Simulation.Regroup`) that stands as a loose crowd (`Formation.Mob`) and marches loose.
  Number keys are control groups (Ctrl + number sets, number recalls), which live only in
  the view. Groups are still regiments underneath, so head counts, reinforcements, the
  computer player and replays work as before. See "Groups" below. The line, column and
  wedge formations remain in the sim for the F-key test scenarios and their tests.
- **Formations are fluid by default** (asked for after M3). `formationStyle` in
  `data/sim.json` is `"fluid"` or `"slots"`; F in the game flips it and restarts the
  scenario so the two can be compared. PLAN.md 3.6 describes slots.
- **Maps are generated for the number of players** (asked for after M3, with full release
  in mind). `sim/MapGenerator.cs` makes a match map from a player count (2 to 8) and a
  seed. See "Generated maps" below. The simulation now holds up to eight sides.
- **The game's lettering is Uncial Antiqua** (`assets/fonts`, SIL Open Font License),
  picked by the owner from nine heavier candidates because MedievalSharp was "thin". An
  earlier, heavier comic font was rejected as "too thick and modern looking". Head counts
  float above regiments in the same face, white with a thin black outline.
- **A stone GUI and GUI sounds** (asked for after M3, from packs the owner bought). See
  "GUI" below.
- **The studio card comes first** (asked for by the owner: the same Regular Human Co.
  card as on the studio's other games, copied from `rob-a-dragon`). `view/Splash.tscn` is
  the project's main scene: the logo (`assets/ui/rhc_logo.svg`) fades in and out on black,
  any key or click skips it, then `view/Main.tscn` fades up out of black. Headless runs
  and `-- --no-splash` pass straight through. Keep the timings the same as the other
  games' if it is ever touched.
  **The game loads while the card is up** (the owner did not want a wait after it). The
  card reads the nature kit on the loader's threads (`SceneryLayer.Preload`: it was 3.3 s
  of a 3.6 s load), builds `Main` underneath itself while the logo stands still, lets it
  run three frames so its camera is placed, then stops it (`ProcessMode` disabled: no
  battle, no music) until the card is on black. So the card sits on its own canvas layer
  above everything, swallows all input, and hands over without a scene change. Anything
  slow added to `Main`'s start-up should be loaded ahead the same way.
- **The game opens on a main menu** (asked for after M3, despite "no menus before M5"):
  the game's name over a battle the computer plays against itself, and the choices for a
  new world. Settings has a "Main menu" button to come back to it. The test scenarios
  stay on the F keys.
- **A settings menu and fullscreen exist** (asked for after M1), despite "no menus before M5".
- **The game wears the High Summer look** (chosen by the owner on 3 December 2026 from
  six samples made in a deep pass on shading that day). The other five stay in Settings
  under "Look": classic (the game as it was before looks), Golden Hour, Storybook, Iron
  Sky and Nightfall. See "Looks" below. **Everything that drifts over the ground drifts slowly**:
  cloud shadows at about half a metre a second and the wind bands on the grass at under
  one. The owner called 7 "way too fast", and then 1.2 (with the wind bands at 3 to 5)
  "still way too fast"; the bright wind bands read as clouds too, so slow both together.
- **Do not chase fight balance.** Balance is expected to come from the faction stats, and
  the owner does not want time sunk into tuning fights or adding combat rules to force
  scenario outcomes. Measure, report, move on.
- **Online play goes through a dedicated server, and was built before M4 was finished**
  (asked for by the owner on 3 December 2026: "the game is ready for first players").
  This replaces PLAN.md's M5 (two players, one hosting, joined by IP over ENet, a
  three-tick input delay). Players meet in a room on a server by typing the same room
  word; 2 to 8 sides, the computer playing any side no person takes. The room screen is
  the lobby that "no lobbies before M5" ruled out: it was asked for. There is no
  matchmaking, no list of rooms and no accounts, and those still need asking for. See
  "Online play" below.

## Layout

```
/sim     Pure C# class library (Warhost.Sim). The whole game simulation.
/view    Godot scenes + C#. Reads sim state, renders, turns input into Commands.
/net     Class library (Warhost.Net). Online play: the wire format, the relay server's rooms and
         turn clock, the game's side of a connection. References /sim, never Godot.
/server  Console program (Warhost.Server). The dedicated server. References /net. See server/README.md.
/runner  Console program (Warhost.Runner). Runs the sim with no window: hashes, replays, benchmark.
/tests   xUnit project (Warhost.Tests). Headless sim and net tests. References /sim, /net and /runner, never Godot.
/data    Tunables as JSON, loaded once into integer structs. See data/README.md.
```

Sim files: `Simulation.cs` (state, tick driver, commands, hash) and its partials
`.Grid` (spatial hash), `.Regiments` (anchors, formations), `.Paths` (routes, fitting a
formation to the ground), `.Steering` (soldier intent), `.Combat` (combat, movement, terrain); `MapGrid`, `FlowField`, `Regiment` (+ formation
layout), `Command`, `SimConfig`, `SimRng`, `Fix`, `Data/JsonLoader`.

View files: `Main.cs` (sim loop, input to Commands, HUD), `CameraRig.cs` (strategy camera,
screen-to-ground picking), `SoldierLayer.cs` (MultiMesh per team, the fallen),
`RagdollLayer.cs` + `RagdollRig.cs` + `RagdollParts.cs` (physics ragdolls made of the soldier models),
`MeshFactory.cs` (placeholder soldier mesh), `ArrowLayer.cs` (arrows, thrown spears and the
shaman's magic in flight, with `shaders/magic.gdshader`), `WorldLayer.cs` (ground, sun, sky, and the 2D
overlay of banners and selection outlines projected from the ground), `SceneryLayer.cs`
(rocks, trees, ground cover from the nature kit), `BloodLayer.cs` (droplets and ground
stains), `Looks.cs` (the looks, as numbers) and `LookLayer.cs` (puts one on the game, and owns the
two passes over the finished picture), `shaders/ground.gdshader`,
`shaders/look_light.gdshaderinc` (how soldiers and buildings take the light),
`shaders/world_pass.gdshader` (cloud shadows, ink lines), `shaders/screen_pass.gdshader`
(the lens), `FixView.cs`,
`Splash.cs` (the studio card), `MainMenu.cs` (the opening screen and new-world choices),
`StoneTheme.cs` (the GUI look), `ActionButton.cs` (a town button: what, cost, key), `UnitCard.cs` (the card for the picked soldiers), `KeyHints.cs` (the controls reminder) and `UiAudio.cs` (GUI sounds),
`GameSettings.cs` + `SettingsMenu.cs` (player preferences, saved to `user://settings.cfg`;
view-only, nothing in them may reach the sim), `Main.Online.cs` (the part of Main that talks
to the server) and `OnlineMenu.cs` (the connect and room screens).

`/addons/godot_ai` is the Godot AI editor plugin (v4.4.2), the bridge that lets an MCP
client drive the open editor: run the game, read its logs, inspect scenes. It is tooling,
not game code. It registers the `_mcp_game_helper` autoload in `project.godot`; leave that
entry and the `[editor_plugins]` entry in place. The plugin stays off in `--headless` runs.

`Warhost.csproj` (the Godot project, repo root) references `sim/Warhost.Sim.csproj` and
`net/Warhost.Net.csproj`, and excludes `sim/**`, `net/**`, `server/**`, `tests/**` and
`runner/**` from its own sources. Those five folders contain a `.gdignore`, so the Godot
editor does not scan them.

## Commands

```
dotnet test                                  # build everything, run all sim tests (about 15 s)
dotnet build                                 # build sim, runner, tests and the Godot assembly
dotnet run --project runner -c Release -- run long_war --ticks 5200     # print state hashes
dotnet run --project runner -c Release -- replay some_recording.json     # play a recording, check every hash
dotnet run --project runner -c Release -- bench                          # 10,000-soldier benchmark
dotnet run --project runner -c Release -- balance show                   # the unit table, and how many blows each foot soldier needs to kill each unit
dotnet run --project runner -c Release -- balance card                   # every standard fight between units and mixed armies (a few seconds)
dotnet run --project runner -c Release -- balance duel human:210,human_archer:90 orc:300   # one fight, both ways round
dotnet run --project runner -c Release -- balance matches --seeds 10     # 60 computer matches, every pairing of peoples (about 7 minutes; --level hard, --players 3)
dotnet run --project runner -c Release -- run generated:4:1234 --ticks 3000   # a generated map: players, seed
dotnet run --project runner -c Release -- run generated:4:1234:forest --ticks 3000   # the same, deep forest
dotnet run --project runner -c Release -- run generated:4:1234:grove --ticks 3000    # the same, the grove
dotnet run --project runner -c Release -- run generated:3:5 --ticks 30000 --ai hard   # computer players at easy, medium (default) or hard
godot --path .                               # run the game (opens on view/Splash.tscn, then view/Main.tscn)
godot --path . -- --no-splash                # the same, without the studio card
godot --path . -- --splash-shot=/tmp/s.png   # save a picture of the studio card and quit
godot --path . -- --world=generated:3:5:forest                      # straight into that map, no card or menu
godot --path . -- --world=generated:3:5 --ai=hard                   # the same, against hard computer players
godot --path . -- --world=generated:3:5 --town-shots=/tmp/towns     # a picture of every side's town, then the same with a farm built in each and one close picture of yours, then quit
godot --path . -- --world=generated:3:5 --card-shot=/tmp/card.png   # the HUD with all your soldiers picked, then quit
godot --path . -- --world=generated:3:5 --ragdoll-shots=/tmp/dolls  # ragdolls of each model knocked over: a row whole, a row cut apart, a row whole again; pictures, then quit
godot --path . -- --no-splash --battle-shots=/tmp/b --scenario=archers_demo   # a real fight: close and wide pictures from the first blow, then quit (a scenario name or any scenario file's path)
godot --path . -- --world=generated:3:5 --look=golden                 # wearing a look (a name from view/Looks.cs), for this run only
godot --path . -- --no-splash --look-shots=/tmp/looks --scenario=archers_demo   # the same paused fight under every look: single pictures, a sheet of all of them per view, and the graphics card's time for each (--looks=summer,golden for some only; --shot-size=1280x720, or --shot-size=full to fill the screen; the default is a 1920x1080 window; --drift=10 takes the middle view again ten seconds later, to see how far the cloud shadows and the wind on the grass went)
godot --path . -- --world=generated:3:5:forest --look-shots=/tmp/looks          # the same for a town and the country round it
godot --path . --fixed-fps 60 --disable-vsync -s tools/anim_review/anim_review.gd -- --out=/tmp/anim --units=orc --states=atk1   # contact sheets of any unit in any animation state: see tools/anim_review/README.md
tools/unit_convert/build.sh                  # rebuild the human farmer's, the human archer's and the orc brute's models and pictures from the downloads and their animation (needs Blender; `build.sh archer` for one, or `farmer`, `brute`, `elf`, `elf_archer`, `thrower`)
godot --path . --editor                      # open the editor
godot --headless --path . --export-release "Windows Desktop" build/windows/Warhost.exe   # Windows build (preset in export_presets.cfg; build/ is ignored by git)
godot --headless --path . --quit-after 30    # smoke-run the main scene without a window
dotnet run --project server                  # the dedicated server, on port 7420 (--port N for another)
godot --path . -- --connect=127.0.0.1 --room=test --name=Ann --auto-start=2   # straight into a room; this one starts the match once two are in it
godot --path . -- --connect=127.0.0.1 --room=test --name=Bo                   # the second player (in another window, or on another machine with the server's address)
godot --headless --path . -- --connect=127.0.0.1 --room=test --name=Bo --online-log   # a player with no window, printing its state hash every 100 ticks: for checking two games agree
godot --path . -- --no-splash --online-shot=/tmp/online.png                   # a picture of the connect screen (with --connect, of the room), then quit
dotnet publish server -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o build/server/linux-x64   # the server as one file for a Linux machine: see server/README.md
```

In the game: F1 War (the full match: three towns, you play the humans, the computer plays
the others), F2 battlefield (three armies, no towns), F3 sandbox (humans v orcs), F4 to F7
the M1 test scenarios (humans on both sides, so equal stats; they start paused), F8 the
scripted long war, F12 the 10,000-soldier benchmark. **Those, and every other key that
throws the match away or changes sides (R, G, K, F, Tab, F10), work only while the
developer read-out is showing** (the ` key): see "GUI". Left-drag or click picks soldiers (double click:
the whole group), Ctrl + 1 to 9 makes them a control group and 1 to 9 picks it again (twice:
look at it), H holds, Shift + right-click queues an order after the present one. In a match: B builds a barracks,
N builds an archery range, M builds a stables, C builds a farm, T trains 25 soldiers (at a
barracks), Y trains 25 archers (at an archery range), U trains riders (at a stables), a click on a building then a right-click on the ground sets its rally point, V switches "keep training" on and off, and the panel at the bottom
right has the same, under "Train" and "Build", plus where new soldiers are sent. F9 saves a replay of the session so far, F10 plays the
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
- **Archers come from an archery range and nowhere else** (decided by the owner after the
  first playtest). `BuildingKind.ArcheryRange` is built on a plot like a barracks
  (`archeryRangeCost`, `archeryRangeBuildTicks`, `archeryRangeHealth`) and works like one,
  but everything it trains is the side's archer unit: `TrainArchers` is taken only by a
  range and `Train` only by a barracks, and an order at the wrong door is dropped with no
  gold spent. "Keep training", rallying and mustering apply to both (`Building.Trains`).
  The computer player builds one and keeps a share of its army as archers.
- **New soldiers gather outside their own building, and a building can be given a rally
  point** (the owner: "act like a regular RTS"). They used to be marched to a row out in
  front of the town, with buttons to send them to the town or to a picked group; all of
  that is gone from the game. `Plot.MusterX/Y` is now a few steps outside the plot's
  door. `CommandType.RallyPoint` gives one building a place on the map instead
  (`Building.Waypoint`, `MusterX/Y` moved there, snapped to open ground): its soldiers
  walk out and gather there. `Rally` with -1 clears it; whoever already gathered stays.
  In the game: click a building to pick it (twice: every one of that kind), right-click
  the ground for its rally point, right-click the building to clear it. A picked
  building has an outline, and its rally point a flag with a dashed line from the door.
  Training goes to a picked building of the right kind, else to the shortest queue.
  `Rally` to a regiment still exists in the sim and its tests; nothing in the game sends it.
- A training building **musters**: recruits join the regiment it is gathering at its
  gathering place, it starts another when that one is full (`musterRegimentSize`), and it
  stops feeding one that has marched away.
- **Food and farms** (the first piece of M4). Food is how big an army a side can keep.
  - A standing headquarters feeds `hqFood` (400) and every finished farm `farmFood` (500)
    more: `Simulation.FoodCap`. Every living soldier eats what its unit's `food` says in
    `units.json`: 1, and 2 for a rider (`FoodUsed`). **A rider eats in proportion to its
    price on purpose**: at 1, an army at its limit would be better off all riders, which
    would undo "riders lose narrowly to foot for the same gold".
  - **A farm is a building** (`BuildingKind.Farm`): `Command.Build` puts it on the next
    free plot for `farmCost` (300), it takes `farmBuildTicks` (15 seconds) and has
    `farmHealth` (25,000, less than a barracks). It trains nobody (`Building.Trains` is
    false, so training and rally orders sent to it are dropped) and feeds nobody until it
    is finished. So a farm costs a plot as well as gold: six plots have to hold the
    barracks, the range, the stables and the farms.
  - **Nobody starves.** A side eating more than it can feed (a farm was pulled down)
    keeps every soldier and trains nobody until it is back under. A `Train` order is cut
    down to what there is food for, after what there is gold for, so no gold is taken
    for a soldier who cannot be fed; "keep training" takes no gold while there is no
    food; and soldiers already paid for at one door have first call on what food is left
    (`FoodFree` is what is spare after the army and every queue).
  - **Nothing about food is stored or hashed.** What a side can feed follows from its
    buildings and what it eats from its soldiers, and both of those are hashed. The
    running count (`_teamFood`) is kept beside the head count, in `AddSoldier` and `Kill`.
  - A side with no town (the F-key test scenarios) can feed nobody and is asked for
    nothing: food only ever stops training.
  - **The numbers were chosen by whether matches still end**, not by feel: see "Food and
    farms" in `data/README.md` before changing them. With a low limit the side that is
    ahead cannot grow big enough to finish, and computer matches stop being decided.
  - The computer player builds a farm when it has food for fewer than 60 more soldiers
    (`FarmWhenFreeBelow`), stopping training for the few seconds it takes to put the
    price by. It keeps plots back for the buildings it has none of and for a second
    barracks, which leaves it two farms (`FarmPlots`): one barracks cannot spend what
    five mines pay. That is why `MaxBarracks` is 2 at every level now (it was 2, 3, 4).
    With every plot built on and no food to spare it marches whatever the enemy has,
    since it will never have more.
  - In the game: the food figure is on the top row beside gold (eaten / can feed, red
    when there is none to spare), the farm is the fourth Build square (C), the train
    squares count food as well as gold, and the status line says once when the army has
    reached what can be fed. The farm on its plot is a placeholder made of boxes
    (`BuildingLayer.MakeFarm`: tilled earth, rows of corn, a gray barn with the side's
    cap), so that it does not look like a barracks.
  - `tests/FoodTests.cs` pins all of the above.
- Soldiers attack an enemy **building** they are touching when there is no enemy soldier to
  fight. Buildings do not fight back yet. A side whose headquarters falls is defeated;
  the last side with one standing wins, and the economy stops.
- The **computer player** (`sim/Ai/SimpleAi.cs`) is not part of the simulation. It reads
  the state and queues commands like a person, so its orders are in the command log and
  a replay runs without it. Whoever hosts the match calls `AiDirector.BeforeTick`.
  It keeps to the sim's rules (integers, no randomness) so the same position always gives
  the same orders.
  - **Three levels: easy, medium, hard** (asked for by the owner), picked on the main
    menu ("Opponents") and passed to `AiDirector`. Everything that differs between them
    is one `AiProfile`. **No level cheats**: same gold, same units, same view. A harder
    one looks more often and plays better. The level is not part of the map recipe and
    need not be: the computer's orders are in the recording.
  - What it does: keeps training; stops training to save for an archery range and then
    holds the share of archers it wants by switching the range's training on and off;
    sends parties to the nearest mines it does not hold (medium and hard count the
    guards first); answers an enemy close to its town; draws its army together and
    marches when it has enough, and enough more than the enemy; once the defenders are
    broken sends the army right up to the headquarters; hard picks the weakest enemy
    and pulls a beaten attack back.
  - **Mines before towns** (asked for by the owner on 3 December 2026, who saw it "run
    straight at the player's base instead of fighting around the map for points").
    Medium and hard do not march on a town until they hold their share of the map's
    mines (all of them divided by the sides with a town: four on a generated map) or the
    match is six minutes old (`AiProfile.MinesFirstUntil`). Nothing but the clock
    overrides it, not even an army of `AttackAnyway`. Easy has its own five-minute wait
    and no mines rule.
  - **Level neighbours are shared out** (same request). Every neighbour on a generated
    map is the same distance away to within a metre or two, and that metre sent both
    neighbours of side 0 at side 0 on every open map tried. `PickTarget` now counts
    enemies whose scores are within `TargetTie` (30 m, or 15 soldiers for hard) as level
    and takes the first counting up from its own side number, so each side has one
    attacker to begin with. Hard still goes for the weakest when one enemy is clearly
    weaker, so two hard computers both come for a player who has fallen behind.
  - It remembers almost nothing. What a regiment is doing is read off where it was last
    sent (`GoalX/Y`), so a reused regiment number cannot be mistaken for the old one.
  - **Riders** are a small share (a tenth) at every level and the stables comes late,
    because they cost twice a soldier: see the measurements in `data/README.md`. The
    barracks stands idle while another line is short of its share, or the cheap lines
    would take every coin before it added up to a dearer unit's price.
  - **Goblin camps**: medium and hard count the goblins (and the next wave) before
    sending a party, and keep a regiment standing on a camp they hold, since goblins
    keep coming and take back an empty one. Easy leaves camps alone.
  - **A new unit**: add a line to `_lines` (the building and the share of the army it
    should supply), a case in `CostOf` and `UnitOf`, and a rule in `Unlocked` for when to
    save up for it. The army side needs nothing.
  - Gold only piles up when training stops, so the economy is mines, not buildings: a
    second barracks does not train faster unless there is banked gold to spend.
  - **When it builds** is the main difference in the town. Easy builds its range and
    stables the moment it may, whatever the enemy is doing, and has the smaller army
    when it matters. Medium and hard stop training to save only while their army is
    about level with the strongest enemy's (`SaveWhenAhead`), until each building's "by
    this tick" deadline, after which they build regardless.
  - `tests/AiTests.cs` pins that every level beats an idle side, builds a range and a
    stables and fields archers and riders, that medium and hard garrison a goblin camp,
    that medium and hard take their share of mines before marching (and go at six minutes
    without it), that two computers with level neighbours pick different ones,
    and that hard beats easy in at least two of three mirror matches. Its four classes each play
    whole matches and run side by side; the suite takes about a minute and a half. Hard against medium is
    measured in `data/README.md` and deliberately not asserted.
- **Goblin camps** (added by another session; the wandering asked for by the owner). A
  capture point of kind `GoblinCamp` pays twice a mine and is held by goblins on
  `Simulation.CreepTeam`, more of whom appear every `goblinSpawnTicks`. They go about in
  bands of about a dozen (`_campBand`, up to six a camp): band 0 holds the camp, so it
  cannot be taken while those live, and the others wander: each ambles to a spot within
  `goblinWanderRadius` of the camp, stands about for 7 to 28 seconds (a different time
  every time, from the sim's own RNG), and ambles on. A wandering band is on an
  attack-move to its spot, so it goes for anyone who comes in sight and returns after.
  Goblins never march fast, and stroll at two fifths pace unless chasing somebody. The
  view shows no head count over a goblin band; the camp's label gives the total.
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
  `:forest` or `:grove` (or `:open`) and then the peoples in side order added when they are not the
  defaults (`generated:4:1234:forest:orc+human+elf`). That is what a replay stores and what
  the runner accepts as a scenario. Anything that changes the map or who is on it must be
  in the recipe, or replays of it will not match.
- **Three styles** (`MapStyle`). Open country is scattered rock and woods. **Deep forest**
  (asked for by the owner, after a well-known kind of map in other strategy games: it is
  our own generator and our own name, not a copy of anyone's map) is woods from edge to
  edge: each town in a clearing, a winding road to the middle, a road to each neighbour
  past the mine they will fight over, and tracks to the other mines. The roads are worked
  out once as distances and angles from the middle and repeated for each player. Towns
  sit 70 m further out than in open country so there is road between the clearings.
  **The grove** (asked for by the owner on 3 December 2026 as "the grove from Age of
  Empires"; no map of exactly that name was found, so it follows the nearest, a shared
  forest clearing with trees round a circle in its middle, and like the deep forest it
  is our own generator, not a copy of anyone's map) is one great clearing in woods that
  run to the map's edge. Towns stand on the clearing's ragged edge, as far apart as in
  open country, each in a pocket of the woods (the owner wanted the bases "slightly more
  enclosed by trees"): the edge is set further in for about 150 m either side of a town
  (`GroveShoulder`, less on two and three player maps, where the ring needs the room), so
  trees stand close behind and on both sides and the base is open only toward the middle.
  Clumps of trees are strung along a circle round the middle and left out
  wherever they would crowd a town, a town's straight way to the middle, or a mine: that
  breaks the ring into stands with a gateway facing each town and one between each pair
  of neighbours, where their contested mine sits. Loose copses are scattered over the
  rest, always with a lane between them. The mine behind each town has a pocket in the
  woods and the flank mine a glade at the end of a track. What is kept open is measured
  toward the middle, not along a town's facing: facings are a different slant for each
  player, and everything has to fit every player's copy.
- The game starts on the main menu (`view/MainMenu.cs`), which is where a new world is
  made: land, players, your people, how well the computer plays, seed. G starts another with the same choices (a test
  key: see "GUI").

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
- **A crowd streams: every soldier finds its own way** (built on 4 December 2026, after a
  player said that pathing was "awful around buildings" and that a group "tries to path
  as a group instead of individuals"). Everything under "Routes" above about soldiers
  keeping to an outline behind the anchor now applies only to lines, columns, wedges and
  goblin bands. A `Mob` (which is what the player's groups, the computer's regiments and
  everything a barracks trains are) moves like this:
  - **Every soldier row has a place of its own in a crowd** (`CrowdHome`,
    `InitCrowdHomes`): a point in the unit circle from a Halton sequence on the row
    number, scaled by `MobRadius`. It is not state, it does not depend on who else is
    in the crowd, and a death moves nobody else. A soldier within `HomeSlack` (1.25 m)
    of its place is in it; further off, the pull is only as far as that edge, so it
    fades to nothing there. (Pulled all the way back, a sixth of a standing crowd
    shuffled for ever.)
  - **On the move the places are round where the crowd was sent**, not round the
    anchor (`Regiment.Streams`). Each soldier walks to its own at its own pace: straight
    when it can (`StreamStraight`), by the destination's flow field when it cannot. So
    a crowd already together walks as it stands, one picked from all over closes up as
    it goes, soldiers either side of a building go round their own side, and a file
    squeezed through a gap fans out after it.
  - **Straight only where it gets nearer by the route's own count** (the flow field's
    `Cost` sixteen metres ahead). Without that a soldier walks into a bay of the woods
    toward a place behind its back wall, is turned round by the route, sees the bay
    clear and walks back in. Deep forest is all bays.
  - **The anchor leads nobody.** It walks the planned route at a soldier's own pace and
    is only how the group knows it has arrived: at the end it waits until the crowd's
    middle is close, for at most `StreamWaitLimit` (30 s). It does not wait on the way
    (a crowd going round both sides of a town has its middle nowhere near the route).
  - **Not while fighting on an attack-move** (the rest close in on the fight round the
    stopped anchor, as before), **and not goblins**, who amble as a band.
  - Two earlier tries, so nobody repeats them: aiming each soldier at where it stood in
    the crowd, carried over to the destination, wrapped two arriving files round the
    spot in a ring with a hole; and making the anchor wait whenever the crowd's middle
    fell behind held it for 30 s whenever a crowd split round a town.
  - What it does not change: within `marchSafeRange` of an enemy, **or of an enemy
    building**, nobody gets the marching pace. Round an enemy town a crowd walks at
    plain speed. That is the old rule, and it is half of why moving there feels slow.
  - `tests/StreamTests.cs` pins it; the before and after are in `data/README.md` under
    "Crowds that stream".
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

## Groups (selection is the group)

- An order from the player is `Command.ToSoldiers`: Move, AttackMove or Hold with a list
  of soldier rows in `Command.Soldiers`. `Regroup` turns the list into one regiment, then
  the order applies to it like any other. Orders to a regiment by number still exist and
  are what the computer player and scripted scenarios use.
- **A new group does not form up before it sets off.** Its soldiers go straight to their
  places at the destination from wherever they stand. (They used to walk to a place
  round the new group's middle first, which was the "paths as a group" a player saw.)
- **Regroup rules.** Soldiers that are dead or not the player's are passed over. If a
  regiment they come from is wholly in the list, the biggest such is kept and the rest
  join it, so ordering two whole groups together merges them. Otherwise a new regiment is
  made at their middle, as a `Mob`. A regiment left empty is struck off in the usual way.
  If there is no room for another regiment (`regimentCapacity`, 512) the order is dropped.
- **A mob** has no rows: it stands in a circle with one slot spacing squared per soldier
  (`MobRadius`), every soldier at a place of its own in it, and it streams when it moves
  (see "A crowd streams" above). Generated maps and barracks make mobs.
- **A row can change hands** between the click and the order (a death, then a recruit in
  the same row). The order then takes the recruit. It is rare and harmless; the view
  drops dead soldiers from the selection every tick (`DeathIndex`) to keep it rare.
- **Orders can be queued.** A Move or AttackMove with `Queued` set waits its turn if the
  group is busy (`QueueOrder`, up to `MaxQueued` = 8) and is taken up when the group
  arrives and has finished any fighting or chasing (`TakeNextOrder`). A plain order or a
  Hold drops the queue. The queue is state: it is hashed, and replays store the flag (a
  tenth field). In the game it is Shift + right-click, drawn as a dashed line.
- Replays store the list with each command (a ninth field). Lists are what will go over
  the network in M5: a few bytes per soldier per order.
- In the view, `_picked` is per soldier and is the selection; `_selected` (per regiment)
  only means "all of this regiment is picked" and drives the outline and route line.
  A double click picks a soldier's whole group.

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
- **Near the camera the dead are physics ragdolls made of their own model** (asked for by
  the owner; the first version used coloured boxes as stand-ins). `RagdollRig` takes each
  soldier model apart into the separate blocks it is built from and sorts them into nine
  bones (pelvis, torso, head, arms, legs, two weapons) by the table in `RagdollParts.cs`;
  `RagdollLayer` gives each bone a rigid body with a collision box round every block,
  joints at neck, spine, shoulders and hips, and lets the weapon go. Each bone's piece
  of the model is drawn through MultiMeshes with the soldier shader, so team colour and
  blood carry over; a body at rest is written once into a permanent batch exactly as it
  landed and its physics is reused. At most 48 move at once; other deaths topple as above.
  A new or rebuilt soldier model needs its blocks added to the table (a block takes the
  bone of the nearest entry) and a look with `--ragdoll-shots`.
- **The human foot soldier and the human archer are painted models** (the owner downloaded
  a Meshy farmer and a Meshy archer on 3 December 2026 to replace the block peasant and
  the block archer; `assets/units/human_peasant.gltf` and `human_archer.glb` are the old
  ones, no longer loaded). The files are `human_farmer` and `human_bowman`. Each is one
  textured skin where the other units are flat-coloured blocks, so they go through the
  game a little differently. `tools/unit_convert` (README inside) makes them from the
  downloads with Blender and no handwork: do not edit the `.glb` or the `.png` files by
  hand, change the script and run `build.sh`.
  - **The orc foot soldier is a painted model too** (`orc_brute`, from a rigged orc the
    owner downloaded on 4 December 2026; `orc.gltf` is the old block orc, no longer
    loaded). He came in a T with empty hands, so **the script makes his two-handed axe**
    and closes his fists round it (`AXE_*` at the top of the script). His skeleton is not
    Mixamo's: the script's `RIG` table maps the names. What takes the side's colour is
    what he was painted red: shoulder plate, headband and loincloth. That is much less
    of him than a farmer's tunic, so at a distance he reads as green more than as his
    side: if that matters, the fix is more red in the source model, not the shader.
    The download was painted dark and dull and the owner asked for it not to be, so the
    script brightens and saturates his picture (`GRADE`): change the numbers there, not
    the `.png`.
    The shader's orc idle tells his head by piece (as the farmer's). His gibs are still
    the block orc's.
  - **So is the elf foot soldier** (`elf_dancer`, from a rigged elf downloaded the same
    day; `elf.gltf` is the old block elf, no longer loaded). Same skeleton as the orc's.
    He came with his arms hanging and empty hands, so **the script makes his two curved
    swords** (the right is piece 7, the left piece 8; `E_*` at the top of the script).
    His green tunic and leaf cape take the side's colour. His sleeves and hose came a
    plain mid grey, which the looks would make shine as iron, so the script warms plain
    greys to grey-brown (`GRADE`'s `ungrey`). In the shader the painted elf turns above
    his belt (0.74 to 0.90) in his attacks and idle, not through the thighs, and his
    head is told by piece. His gibs are still the block elf's.
  - **And the elf archer** (`elf_bowman`, downloaded the same day; `elf_archer.glb` is
    the old block one, no longer loaded). He is the human archer over again on the elf's
    skeleton and in the elf's colours: the script's `BOWMAN` covers both, and the
    shader's painted archer attack serves both (`idle_style == 4`, or 6 when painted).
    He is the blade-dancer's build, a little taller than the human, so his draw is the
    human's raised by 0.045: `ELF_ARCHER_LIFT` in the script, `lift` in the shader,
    and the `elf_archer` line of `ArrowLayer.LaunchPoint`. Change them together.
  - **And the orc spear-thrower** (`orc_thrower`, downloaded the same day; `orc_archer.glb`
    is the old block one, no longer loaded). He came with an empty quiver and empty
    hands: **the script makes the javelin cocked over his shoulder** (piece 8) **and the
    three in his quiver**, which it finds on him by its leather and which are part of his
    back. His throw is still the shader's (`idle_style == 5`, with a painted branch that
    takes the javelin and the throwing arm by piece), and it knows the script's `T_GRIP`
    and his throwing shoulder; `ArrowLayer.LaunchPoint` is the middle of the held
    javelin. Change them together. He was downloaded a pale lime green and the brute a
    deeper emerald, so the script moves his green to the brute's (`SKIN_LIKE`: the
    brute's skin as built; measure it again if the brute's `GRADE` changes).
  - **The archer's bow, string and arrow are made by the script**: the download had
    empty hands. His draw is in three places that must agree: the script (`NOCK` and the
    numbers beside it), the shader's human archer attack (under `piece >= 0`), and
    `ArrowLayer.LaunchPoint`, the middle of the arrow on his string. The blue of a
    corner's colour is how far it follows his string hand (the middle of the string).
  - **Its colours are a picture** (`painted` and `paint_map` in the soldier shader, set by
    `SoldierLayer.Paint`): alpha 1 is its own colour, alpha 0 is cloth that takes the
    side's colour. Every material that draws a soldier model or a piece of one must go
    through `Paint`. The picture's import must keep mipmaps on and `fix_alpha_border`
    off (that option repaints wherever alpha is 0, which is all the cloth).
  - **Its corners say what they are**: the red of a corner's colour is the natural mask
    and the green is the ragdoll piece it belongs to. `RagdollRig` takes the pieces from
    that instead of from blocks and the `RagdollParts` table, and the shader (`piece`)
    cuts the fallen's arms, weapon and head, the living head's turn, and the archer's
    arrow, string and arms, by piece, because a collar and a tunic sit where the block
    soldiers' height bands expect other things.
  - **It has a light copy** (`SoldierLayer.UnitFarPaths`: 650 triangles, its own small
    picture) drawn for soldiers more than `FarFrom` (28 m) from the camera and for all
    the fallen. The full model is 3,600 triangles against a block soldier's few hundred.
    Measured on the 10,000-soldier benchmark at 3840x2160, close view, High Summer, about
    7,800 alive: block peasant 9.0 ms of graphics card time a frame, the farmer with
    every soldier in full 21.6 ms (taken while other work was using the card, so read it
    as "about double"), the farmer as built 10.4 ms. The archers' fight (`archers_demo`,
    379 soldiers, same size and look): block archer 10.8 ms, the new one 11.2 ms. Any
    other model this heavy needs a light copy too.
  - The heads and weapons the gore throws (`assets/units/gibs`) are still the block
    peasant's, for both.
- **The four painted soldiers have real animation** (4 December 2026; the owner asked for
  it and downloaded Quaternius's Universal Animation Library, CC0, kept as
  `tools/unit_convert/source/UAL1.glb`). Still no skeleton and no node per soldier:
  - `tools/unit_convert` keeps each corner's bones on the model (the glTF skin; the game
    reads `BONE_INDICES` and `BONE_WEIGHTS` and never uses the skeleton), fits the
    library's clips to the unit's own skeleton, and bakes what every bone does in every
    frame into a small picture, `NAME_anim.exr` (about 120 by 49 dots; the layout is at
    `bone_map` in the shader). Which clips, and how they are put together, is `ANIMS` at
    the top of the script: change it there and run `build.sh`.
  - `SoldierLayer.UnitAnimPaths` and `Animate` give the picture to the living's
    materials only. The fallen, the falling and the ragdolls stay as the model stands.
  - The shader's "REAL ANIMATION" branch plays clip 0 (idle), 1 (run), 2 and 3 (the
    attacks) and replaces the bands for a state the model has a clip for. **A model with
    no clip for a state keeps the bands** (the archer has none for his attack: his draw,
    loose and reload are still the shader's). The hit recoil is still the shader's.
  - **The clips are blended** (asked for by the owner the same day). Under everything a
    soldier stands or runs, and goes from one to the other over a fifth of a second:
    `SoldierLayer._runBlend` follows `_running` and is packed as three bits of the
    instance's fourth number (`PackCustomA`'s `runBlend`). An attack plays on top,
    coming in over its first tenth and going out over its last, so at progress 0 (where
    `HoldTicks` holds a fighter between blows) he is simply standing, still breathing.
    A bone is looked up in two clips only during a change. The review tool's `start`
    and `runatk` states show the changes.
  - **That packed number must stay under 2^23** and `v_custom` must stay `flat`. The
    shader reads it with `floor(x + 0.5)`, and above 2^23 a float has no halves: with a
    fourth bit for the blend every running soldier was drawn black. Interpolated across
    a triangle it also comes out a little off, which speckled the shade. There is no
    room left in it: a new per-soldier value needs somewhere else to live.
  - The `.exr.import` must have `detect_3d/compress_to=0` and
    `process/fix_alpha_border=false` (a new one is imported with neither).
  - Cost, measured on `benchmark_10k` with `--look-shots` (summer, close view, 7,800
    soldiers, a 1152 by 648 window): 7.17 ms of graphics card time a frame with no clips,
    7.84 ms with the orcs', 8.93 ms with the orcs' and the farmers', 9.64 ms with those
    blended (most of that fight is mid-blow).
  - Not done: matching the run's pace to each unit's speed over the ground; clips for the block
    units (they have no bones).
- **The rest of soldier animation is in `view/shaders/soldier.gdshader`** (no clips): for
  every other unit, and for the states above that have no clip,
  it bends bands of each model according to the state `SoldierLayer.Render` packs into the
  instance data. Reviewed and reworked unit by unit on 2026-12-03. Rules that keep it right:
  - **Look before and after.** `tools/anim_review` draws any unit in any state with any copy
    of the shader and saves contact sheets (its README has the commands); `--battle-shots`
    shows a real fight. A change to the shader that was not looked at in a sheet is not done.
  - **Bands are per model.** The shared masks (`upper`, `torso_up`, `weapon_mask`) fit a
    1.5 m human on foot. Goblins, the shaman, archers' bows and all three mounts have their
    own bands inside their own blocks, measured from the model, and several pick parts by
    vertex colour as well as position (the arrow, the held javelin, the staff). **If a
    model is rebuilt or recoloured, check its bands again.**
  - **Every attack is the model's own pose at progress 0 and at 1.** `SoldierLayer` holds
    progress 0 between blows in a fight (`HoldTicks`) so a fighter does not flick into his
    run or an idle gesture and back on every swing.
  - **A ranged attack starts with the release** (the sim fires on the tick the animation
    starts) and spends the rest reloading. `ArrowLayer.LaunchPoint` is where the shader
    draws that release for each shooter: keep the two in step.
  - **Idles, runs and gestures read `clock`, never `TIME`.** `clock` is `anim_time`, game
    time set by `SoldierLayer`, so a paused game stands still and a fast one keeps its feet.
  - **A soldier's phases and gestures come from his sim row**, carried in the whole part of
    the instance colour's blue channel (`SoldierLayer.CodedLiving`), not from `INSTANCE_ID`,
    which shifts for the whole army whenever anyone dies.
  - **The victim reacts when the blow arrives**, not when the sim counts it: `CollectBlood`
    schedules the flash for when the weapon or the arrow gets there, and the flash fades
    (its strength is in the flags above the attack variant) instead of switching on and off.
  - **The fallen know whose body they are** (`ragdoll_style`, one material per model) and
    which way is down, so joints only fold toward the ground; mounts go down on a flank.
    `SoldierLayer.CoreMin`/`CoreMax` are per model.
  - Whether a unit bleeds green is `SoldierLayer.BleedsGreen` (orcs and goblins) and the
    shader's `green_blood`: change both together.
- **The goblin shaman's magic is light with weight in it** (the owner asked on 3 December
  2026 for "better particle physics" on it; before, a bolt was a small flat green ball
  that vanished on arrival). All of it is in `ArrowLayer` ("the shaman's magic") and
  `shaders/magic.gdshader`:
  - The bolt is a glow on a square that faces the camera, white-hot in the middle, and
    it throbs. Its flight is unchanged (`SoldierLayer` times the victim's flinch by it).
  - In flight it sheds **wisps** in two strands that wind round it: they lose their
    speed to the air at once, are pushed about by the engine's particle turbulence and
    float up as they fade. The cast puffs a few off the orb.
  - Where it lands it goes out in a **flash** and throws **sparks**, which have weight:
    gravity, a little drag, and the engine's particle collision against one slab under
    the whole map (`MagicGround`), so they arc, bounce and run out along the ground.
    They are drawn stretched along the way they are going.
  - Three particle systems shared by every bolt, fed with `EmitParticle`: never a node
    per bolt. They are **switched off whenever no magic has been in the air for three
    seconds** (standing by cost about 0.4 ms a frame, measured) and woken by the first
    particle. `SetPace` runs them at the game's speed and stops them when it is paused.
  - The glow is brighter than white so it blooms in the looks that have bloom. It is
    added onto the picture, so it shows against grass and shade but nearly vanishes
    against anything already white.
- **There are two amounts of blood, and the heavy one is the default.** The owner first
  found 12 droplets a blow and 36 a kill "a fountain" and had them cut to 3 and 10 with
  little lift; then, on 3 December 2026, asked for "more blood and dismemberment". So
  Settings has "Heavy gore" (on by default, needs "Blood and gore"): 6 a blow and 20 a
  kill, a mark on the ground from half the blows instead of a quarter, bigger pools
  under the dead, and a line of small marks cast off past each body along the killing
  blow. Off is the old light amount. Both stay under the fountain: do not raise either
  without being asked.
- **Heads and limbs come off** (same request; heavy gore only). Two research passes that
  day found that every game with a documented system does it the same way (parts cut
  apart beforehand, a joint let go, a cap on the cut, blood from the stump in weakening
  beats), which is what a ragdoll here already nearly was:
  - `RagdollLayer` lets a joint go (`Hold`): the neck, a shoulder, a hip, or the waist.
    45% of bodies that die as ragdolls lose something (`SeverChance`, `ChooseCuts`):
    heads most often, the arm usually the one on the side the blow came from, now and
    then the waist or two things at once. What comes away is thrown higher and further
    than the body, turning over.
  - A used body goes back on the pile in pieces and is **joined again when it is next
    used**. A joint is rebuilt from where its node stands, so `Hold` moves the node to
    where the joint now is in the world first. Leave that out and the limb is tied to
    the place the body first stood.
  - **Cut faces** are a slab of flesh with a stub of bone (`stump.gdshader`), one on
    each side of each cut, placed per model from the joint table (`PlaceCaps`). Red, or
    green for orcs. They also hide the hole where a painted (one-skin) model is parted.
  - **Stumps bleed** for about three seconds: pressure falling away times a heartbeat,
    jetting out of the stump on the body's side and dribbling from the part
    (`BleedAndDraw`, through `BloodLayer.Spurt`). A cut end low over the ground leaves a
    mark every half metre (the trail behind a rolling head), and each stump pools when
    the body comes to rest (`BloodLayer.Splat`).
  - `GoreLayer` runs after `SoldierLayer.CollectDeaths` and asks it what became of each
    body. A ragdoll loses its own parts, so `GoreLayer` throws only meat for it. A
    toppled body (too far or too many for a ragdoll) whose head `GoreLayer` throws now
    has it taken off (`SoldierLayer.Behead`, the shader's "no head" flag); before, the
    head flew and the body kept it. Toppled bodies still keep their arms: that needs
    the shader, not a joint.
  - `--ragdoll-shots` stands a row whole, a row each cut a different way, and a row
    whole again out of the bodies that were in pieces, and ends each with a close
    picture: use it after touching any of this.
  - Not built: a blood map painted into the ground (the stains are still separate
    squares, up to 60,000), limbs coming off the living, and anything for riders or
    goblins, which never become ragdolls.
- Bodies and stains are permanent for the battle. Each is written into its MultiMesh once
  and the buffers double when full. Stains from blows stop at a cap; deaths always stain.
- **Battle sounds** (`view/BattleAudio.cs`):
  - Weapons, impacts and gore come from two packs the owner bought: Case Portman Audio's
    "Forge & Fantasy" in `assets/audio/sfx/weapons` and "GoreSFX" in `assets/audio/sfx/gore`.
    Only the files the game loads are copied in, under the packs' own names. Both are paid,
    licensed assets and must not be redistributed outside a built game. The weapon pack's
    licence is in its folder; the gore archive had none, so check its terms before release.
  - **A pack sound takes precedence over a generated one** (owner's rule). The ElevenLabs
    files loose in `assets/audio/sfx` are for what the packs lack: ambience, the death
    cry, mines, match cues. Orders use the pack's sheathes (asked for by the owner): a
    light sheathe to move, an unsheathe to attack-move, a heavy sheathe to hold. When a pack sound replaces one, delete the old file.
  - **Never one sound per event.** Each kind has a shortest gap between plays, a few
    voices at most for a volley, and gets quieter as the camera pulls back. Sounds that
    wait on the picture (an arrow landing, a body reaching the ground) go through
    `PlayFrom` with a delay, not a node or a timer each.
  - Gore sounds follow the Blood setting and sit about 6 dB under the weapons.
  - To add a take: put the file beside the others, add it to its bank in `_Ready`, and
    set its volume from `ffmpeg -i FILE -af volumedetect -f null -` so that mean volume
    plus play volume matches the rest of the bank (the levels are in the `Bank` comment).
    Then `godot --headless --path . --import`. A missing file logs a warning and is silent.

## Looks (view only)

- A **look** (`view/Looks.cs`) is one set of numbers for everything about how the game is
  lit and filmed: the sun's place, colour and width, the sky (which is hardly ever on
  screen but is where the light in the shade comes from), the film curve and exposure,
  fog and mist, shade in the creases, bloom, the colour grade, how soldiers and buildings
  take the light, the ground's colours and grain, cloud shadows, ink outlines, and the
  lens. `Look`'s defaults are the classic look, so a new look only states what differs.
  The one a player gets without choosing is `Looks.DefaultName`.
  A new look is one more entry in `Looks.All`: it appears in Settings and on L by itself.
- **Where it is chosen.** Settings has "Look" (saved as `graphics/look`). L steps to the
  next one while the developer read-out is showing, and `--look=NAME` sets one for a run;
  neither is saved, and choosing one in Settings ends them.
- **Who applies what.** `LookLayer.Apply` hands the world's part to `TerrainLayer.ApplyLook`
  (sun, sky, `Environment`, the ground material, which is made again for every map), sets
  three global shader values, and switches its own two passes. What depends on how far
  out the camera is (focus blur, mist, haze) is set every frame in `LookLayer.Follow`: the
  first two are gone by the time the whole battle is in view, and haze thins as the
  camera climbs, or from high up it washes the map out.
- **Soldiers and buildings share their lighting**: `shaders/look_light.gdshaderinc`, a
  `light()` function included by `soldier.gdshader` and `building.gdshader`. It reads the
  global uniforms `look_unit_rim`, `look_unit_style` and `look_emission`, which are
  declared in `project.godot` under `[shader_globals]` (a global must exist before a
  shader that names it is compiled, so they are declared there and never added at run
  time). With all of them at zero it is the engine's plain lighting. It gives wrapped
  light, light in flat steps, a bright edge on the lit side, and glints on iron.
  **Iron is found by colour**: the models have no material maps, so a face painted a
  mid grey on the natural (not team) part of a model is taken for metal (`look_iron`).
  A model repainted with grey cloth or grey skin would start to shine: look at it.
  Buildings never count as iron, because their greys are stone.
- **The ground's extra detail** is in `ground.gdshader` behind `detail`, `relief` and
  `sheen`, all zero for classic: grain and grass strokes cut from one tiling noise
  picture laid at several sizes (mipmapped, so it melts away with distance instead of
  sparkling), the same noise as bumps for a low sun to rake across, and bands of bright
  grass blown across the field. The picture is made the first time a look wants it.
- **Cloud shadows and ink lines are one sheet over the screen** (`world_pass.gdshader`),
  which multiplies what is already drawn, working from each pixel's depth. That is why
  they fall alike on everything, the nature kit's own shaders included, without any of
  them being edited. The cost of doing it this way: a cloud's shadow also dims what was
  already in shade, where a real one would only take away the sun. Its tint is a cool
  colour, not black, to stand in for that. Ink is measured from how sharply depth bends,
  not how fast it changes, so ground seen at a slant is never inked; it fades out by
  110 m, where outlines would turn an army to soot.
- **The lens** (`screen_pass.gdshader`: sharpening, dark corners, grain) is a `ColorRect`
  on a canvas layer below the HUD's, so the HUD is never touched by it. It is hidden when
  a look uses none of it.
- **The grade is a cube of colours** (`ColorGrade.Build`, 32 a side) made from a look's
  saturation, contrast, shadow and highlight tints, and "keep reds" (blood and red
  banners keep their colour while the rest drains: Iron Sky), set as the environment's
  colour correction. It works on finished colours as the eye sees them.
- **Looks other than classic use the AgX film curve** (except Storybook, which wants
  cleaner colour). ACES was tried first and turned the grass neon and the shade black.
- **Judge a look by pictures of the same scene** (`--look-shots`, which stops a real
  fight and photographs it under each look, locks out the keyboard and mouse while it
  works, and prints the graphics card's time per frame). Numbers measured on the
  owner's machine are in the table below; measure again after adding anything.
- Mist (`Look.Mist`, the engine's volumetric fog) is the dearest single thing a look can
  ask for, and a wide sun (`SunSize`, which softens shadows with distance) the next.
- Not built, on purpose: any change to the nature kit's shaders or materials, a sky worth
  looking at (the camera never sees it), and per-look changes to blood or team colours.

Graphics card time for one frame, close view of a paused fight, anti-aliasing and shadows
on, RTX 5080 (measured 3 December 2026 with `--look-shots`):

| Look | 1920x1080, archers_demo | 3840x2160, benchmark_10k (7,820 alive) |
| --- | --- | --- |
| classic | 0.9 ms | 3.6 ms |
| summer | 2.3 ms | 10.0 ms |
| golden | 2.8 ms | 10.6 ms |
| storybook | 2.1 ms | 7.9 ms |
| ironsky | 2.6 ms | 10.3 ms |
| nightfall | 2.2 ms | 8.5 ms |

So a look costs about three times classic's graphics card time, almost all of it per
pixel (shade in the creases, bounce light, focus blur, finer shadows), and none of it on
the processor. Nothing has been done yet to make them cheaper, and nothing weaker than
this card has been tried.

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
- **Town ground belongs to its people and has no edge** (asked for by the owner). The
  terrain layer writes a `town_ground` texture: per map cell, how strongly it is town
  (fading smoothly from 1 beside a building to 0 about 38 m out) in the channel of whose
  town it is. `ground.gdshader` dresses it per people (humans: trodden earth; orcs:
  scorched ash with rust; elves: moss and clover with pale blossom) and uses noise to
  let grass push in, so the town wears into the country instead of sitting on it as a
  patch. Colours written as numbers in a shader are linear: wrap eye-picked ones in
  `picked()` or they come out washed pale.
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
  the mipmap filter. Text is Uncial Antiqua with a soft shadow, not an outline. The
  developer read-out and the key help stay in the plain default font on purpose.
- Fixed-height pieces (buttons, the title plaque, resource bars, ribbons) stretch
  sideways only. Give them a minimum width at least as wide as their two ends.
- **The developer read-out is off unless asked for** (the owner wanted it gone): the `
  key shows and hides it, and it lists the test keys. It is not a setting and is not
  saved. What a player needs from it ("Paused", "Speed x2", notices) is in the small
  status line at the top centre instead.
- **Test keys are locked unless the developer read-out is showing** (asked for after a
  playtester restarted their match with a stray G). `Main.IsTestKey` lists them: R, G,
  K, F, Tab, F1 to F8, F10, F12. Pressed while locked, one only puts a line in the status
  line. Any new key that ends or replaces the match goes on that list. A player starts
  again from the Esc menu.
- **The town panel is a small command card in the bottom right corner** (asked for by
  the owner: the first version spelled every button out in words and, once riders and
  stables were added, filled the lower third of the screen). Rows "Train" and "Build";
  each of the first three columns is one kind of soldier, with the square that trains it
  above the square that builds its building. The fourth column is "Keep training" above
  "Build a farm". Always on show, nothing to open.
- **Town buttons are small squares** (`view/ActionButton.cs`, 34 units): a picture on the
  pack's square stone, the key on one corner, the price underneath with the gold coin,
  and on a train square how many are in training as a number on the other corner. The
  words live in the line under the card, which describes whichever square the pointer is
  on (or says why it cannot be pressed), in the tooltip, and in the status line when its
  key is pressed and it cannot be done. The train squares show what a press will really
  get (fewer than 25 when gold is short). The card is a fixed size: nothing in it may
  change width or height as numbers change (the owner saw an earlier one shift).
  A new building or unit is one more square (`TownAction`, with an icon from the pack)
  and a line in `WhyNoBuilding` or `WhyNoTraining`.
- **Every square is the same stone, and green means "on" and nothing else.** Playtest
  feedback: a train button that was always green read as switched on; then the owner
  asked why soldiers were blue and the rest brown. Only "Keep training" when on is green.
  Do not colour squares by kind.
- **The unit card** (`view/UnitCard.cs`, bottom left above the controls) shows what is
  picked: people, head count, groups, health left as a bar, and the five stats of the
  unit type with an icon each. It is filled from the selection tally every frame.
- **Controls are shown as pictures** (`view/KeyHints.cs`, bottom left): stone key caps and
  a little mouse with the button lit, as other games do it, and only the keys a player
  needs. Test keys do not belong there.
- **Music** (`view/MusicPlayer.cs`), all generated by the owner with Suno, in
  `assets/audio/music`. The main menu theme (`main_menu.mp3`, "The Gathering Feast")
  loops while the menu is up. In a match the calm pieces (`match_calm_*.mp3`, "Camp at
  Dusk") play in no fixed order with a few seconds of silence between, 6 dB quieter than
  the menu so the battle stays on top. Settings has one music volume for both. When the
  player's soldiers are in a real fight (blows a second above `BattleStartsAt` for a
  moment) a battle piece (`battle_*.mp3`, "Iron March", "The Unbroken March") takes over,
  and the calm music returns once it has been quiet for `BattleEndsAfter` seconds. To add
  a piece, drop it in and add its name to `MatchPieces` or `BattlePieces`.
- No sound on hover. Sounds are for things the player did.
- HUD buttons are never focusable, so Space stays "pause".
- Print Screen saves a full-size screenshot to `user://` (the path is printed), which is
  the way to inspect the GUI closely: the editor bridge's screenshots are scaled down.

## Online play

- **Shape.** A dedicated server (`/server`, a thin shell round `RelayServer` and
  `TcpRelayHost` in `/net`) keeps rooms. In a match it is a metronome: every 50 ms it
  takes the orders that have arrived, stamps each with the tick it runs on, who gave it
  and a sequence number, and sends the bundle (a turn) to every game. A game runs tick T
  only once it holds turn T. **The server never runs the simulation** and needs none of
  the game's data, so changes to rules and tunables do not touch it: only a change to
  what goes over the wire does, and then `Protocol.Version` goes up.
- **The one rule in the view: online, an order never goes straight into the sim.**
  `Main.Send` hands it to `NetClient.SendOrder`; it comes back in a turn like everyone
  else's, and `NetClient.FeedOrders` queues it with `Simulation.TryEnqueue`, which
  refuses a late order instead of moving it (moving it is how games fall out of step).
  Anything that changes this game's sim alone is off in an online match: pause, speed,
  restart, the F-key scenarios, Tab, flipping the formation style (`IsOfflineOnlyKey`),
  and the menu no longer stops the sim. **A new key or button that pauses, restarts or
  changes rules must be added there too.**
- **The computer's sides are played on every machine**, not on the server. `SimpleAi`
  reads only sim state and uses no chance, so every game gives its sides the same orders
  on the same tick and none of them cross the wire. `AiDirector.ForSides` takes the set
  of sides people have. If the computer player is ever given randomness or memory that
  is not a pure function of the match so far, online play breaks.
- **Who may play together.** A game tells the server one number (`Main.GameId`): the
  build of `Warhost.Sim` it runs (the assembly's module id) and the text of `sim.json`
  and `units.json`. The server keeps games with different numbers out of the same room.
  So two players need the same exported build, not just the same source: a game run
  from the editor will not meet an exported one unless both are started with
  `--any-build`.
- **Out of step.** Games send their state hash every `hashInterval` ticks; the server
  compares them and tells everyone when two differ. Each game then stops and saves its
  recording to `user://replays/out_of_step_tick<N>_side<S>.json`. Compare the
  players' files. If their order lists differ, a game put an order into its own sim
  without the server (a bug in the view). If the orders are the same and the hashes are
  not, the sim itself computes differently on the two machines: play each file with
  `runner replay` on one machine and the one that fails there shows the first tick.
  `--online-break=TICK` puts a game out of step on purpose, to see all this happen.
- **Dropping and coming back.** When a player's connection is lost the match stands
  still for everyone, for up to 90 seconds in all per player (`AwayBudgetMillis`). The
  game tries to reconnect by itself; a player whose game crashed starts it again and
  joins the same room under the same name. Either way the server sends the match's turn
  log (only turns that had orders in them) and the game plays the whole match again
  from tick 0, flat out, with most effects off, until it is level. **There is no saved
  state anywhere, and none is needed.** A player who is away too long, or who leaves by
  the menu, resigns (`CommandType.Resign`): the side is defeated, its soldiers and
  buildings stay where they are.
- **Pace.** The game keeps two turns in hand (`OnlineCushion`) so there is always one
  ready, runs a little slow or fast to hold that, and past two seconds behind runs flat
  out (`CatchUpFrom`). Orders take effect about a tenth of a second plus the round trip
  after they are given.
- **Not built, on purpose:** matchmaking, a list of rooms, accounts, spectators, pausing
  an online match, chat, the server running the sim as a referee, and handing a departed
  player's side to the computer.
- **Never tried:** a Windows game against a Linux one. Every check so far ran on this
  machine. Nothing in `/sim` looks able to differ between them, but it is unproven: the
  cheap check is a replay saved with F9 on Windows, played with `runner replay` here.
- `tests/NetTests.cs` plays whole matches through a server in one process (several
  games, each with its own sim, on loopback links) and one over real sockets. It pins:
  identical hashes on every game, a forged order arriving as its real sender's, a game
  that goes its own way being caught, dropping and rejoining, the seat key, and
  resigning by absence and by leaving.

## Code conventions

- `/sim` and `/tests` have implicit usings off. Add `using` lines explicitly.
- `/sim` builds with warnings as errors.
- Tests may use floats, `BigInteger`, LINQ and so on to check the sim. The rules above
  bind `/sim` only.
