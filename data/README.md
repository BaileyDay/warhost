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

Three peoples, each with a foot soldier, an archer and a rider. Foot and archers cost 5
gold, riders 10. All nine were set together in the balance pass of 3 December 2026 (see
"Balance" below); change them as a set, not one at a time.

| | Health | Attack | Defense | Swing every | Speed | Range |
|---|---|---|---|---|---|---|
| Human Peasants | 100 | 26 | 6 | 10 ticks | 2.0 | |
| Orc Brutes | 140 | 43 | 2 | 21 ticks | 1.8 | |
| Elf Blade-dancers | 80 | 20 | 3 | 5 ticks | 2.3 | |
| Human Archers | 50 | 16 | 2 | 60 ticks | 2.0 | 36 |
| Orc Spear-throwers | 65 | 30 | 1 | 100 ticks | 1.8 | 26 |
| Elf Archers | 42 | 13 | 1 | 40 ticks | 2.3 | 46 |
| Human Militia riders | 150 | 34 | 7 | 11 ticks | 3.5 | |
| Orc Warg riders | 220 | 51 | 3 | 21 ticks | 3.2 | |
| Elf Griffin riders | 120 | 30 | 4 | 7 ticks | 4.0 | |

What each people is:

- **Humans** are the middle of everything and the best armoured. Armour is worth most
  against many light blows, so they are at their best against elves and arrows.
- **Orcs** have the most health and by far the heaviest blow, one swing a second, little
  armour and the slowest feet. A heavy blow hardly notices armour, so they are at their
  best against humans; nothing protects them from a rain of light blows except health.
- **Elves** are the quickest on foot and swing four times a second, lightly, and die
  easily. They win the race for the mines and lose the stand-up fight.

What each kind of unit is for:

- **Foot** is the line. It beats archers it can reach and, for the same gold, beats riders.
- **Archers** are support. Every archer in range shoots at once, where only the front of
  a crowd of foot can strike, so archers are worth more the bigger the battle: weak
  alone, strong behind a line. Human bows are the middle; orc spears are short-ranged,
  slow and go through armour; elf bows reach furthest and shoot fastest, with light
  arrows that armour turns.
- **Riders** are fast and ride down archers (two blows each, and they arrive before many
  volleys have landed). For the same gold they lose narrowly to foot, so they are not
  simply a better line. Massed spear-throwers stop them.

## Balance (3 December 2026)

Measured with `dotnet run --project runner -c Release -- balance ...` (`runner/Balance.cs`).
A **score** is the share of the winner's gold still standing when a fight ends, averaged
over the fight run both ways round: 100 is a walkover, 0 a draw.

### What the measurements showed before anything was changed

- **Speed decides matches.** Kills trade close to one for one whatever the stats; the
  side with more mines wins, and the faster side gets to the mines first. With the old
  numbers elves (speed 2.4) won 31 of 40 matches between computer players and all 20
  against orcs (1.7), while losing the head-on fight to humans. With every speed made
  equal (an earlier run, five maps) they won 2 of 20. In a trial set where humans won
  the head-on fight by 12, elves won 3 of 20 matches against them at speed 2.0, 4 at
  2.1, 9 at 2.2 and 12 of 12 at 2.3: there is a cliff, not a slope.
- **A fight is counted in whole blows.** A point of attack or health either changes
  nothing or changes the number of blows a kill takes. Orc health 150 or 160: no
  difference. Elf attack 20 to 21: humans die in seven blows, not eight, and a fight
  humans won by 12 becomes one elves win by 10. `balance show` prints the blows.
- **Spear-throwers beat nearly everything**, orc and elf foot included, for the same gold.
- **Riders lost to every kind of archer** at any size worth calling a battle (scores of
  29 to 49 against them), because three hundred archers all shoot and half as many
  riders, each needing three blows a kill, cannot kill them fast enough.
- **Human and elf riders beat their own foot** for the same gold, as well as being faster.

### What was changed, and why

- **Speeds drawn in**: orcs 1.7 to 1.8, elves 2.4 to 2.3 (riders 3.2 / 3.5 / 4.0, were
  3.4 / 3.6 / 4.2). Still slow, middling and quick, by 10% and 15%.
- **Speed is paid for in the fight.** Head-on, orcs beat humans and humans beat elves by
  10 to 15, and orcs beat elves by 20 to 25: about what the speed is worth. To get that
  from orcs they hit harder and slower (attack 36 to 43, swing 16 to 21 ticks, health
  130 to 140): 43 is the least that fells a human in three blows and an elf in two.
  Humans and elves on foot are unchanged apart from elf speed.
- **Archers are lighter and shoot for less**: about a quarter less health, and less
  damage a second, most of all the spear-thrower (a throw every 5 seconds, was 3.8).
  A rider now kills an archer in two blows where it mostly took three (a griffin rider
  still needs three for a spear-thrower). Ranges are further apart (26 / 36 / 46, were
  30 / 38 / 48).
- **Riders**: wargs are tougher and hit like the brutes do (220 health, attack 51, a
  swing every 21 ticks); human and griffin riders lost a little health (165 to 150, 140
  to 120), which is what puts them just behind their own foot.

### The fights now

| | Humans v orcs | Humans v elves | Orcs v elves |
|---|---|---|---|
| Foot, 300 each | orcs by 14 | humans by 12 | orcs by 21 |
| Riders, 150 each | orcs by 19 | humans by 26 | orcs by 24 |
| Foot and archers 70/30, 3000 gold | orcs by 12 | humans by 24 | orcs by 18 |
| Foot, archers and riders 55/25/20, 3000 gold | orcs by 14 | humans by 3 | orcs by 15 |
| The same, 1000 gold | orcs by 28 | humans by 29 | orcs by 37 |

Between kinds, same gold (the row's score against each people's unit; + the row wins):

| | Least | Most | Was |
|---|---|---|---|
| Foot against archers, 300 each | +35 | +69 | -23 to +46 |
| Riders against archers, 1500 gold | -35 | +52 | -49 to -29 |
| Riders against foot, 1500 gold | -22 | +4 | -20 to +29 |

The two fights riders still lose to archers are griffin and warg riders against
spear-throwers (-35, -9), and that grows with the size of the battle: at 4000 gold
warg riders lose to spear-throwers by 42. Everything else in that row is +15 or better.

A line of foot with archers behind it beats the same gold in foot alone for orcs and
elves (by 28 and 27). For humans it does not (foot alone wins by 11): human arrows are
poor against human armour. That only matters when humans fight humans.

### Whole matches

Computer players against each other on generated two-player maps, every pairing from
both seats, 30,000 ticks at most:

| | Elves v humans | Elves v orcs | Humans v orcs | Won, of 40: humans / orcs / elves |
|---|---|---|---|---|
| Old numbers, medium | 11 : 9 | 20 : 0 | 6 : 13 | 15 / 13 / 31 |
| New, medium, maps 1 to 10 | 10 : 10 | 8 : 12 | 10 : 10 | 20 / 22 / 18 |
| New, medium, maps 11 to 20 (not used for tuning) | 12 : 8 | 9 : 11 | 10 : 10 | 18 / 21 / 21 |
| New, medium, maps 1 to 10, computer player as of 17:25 | 8 : 12 | 10 : 10 | 12 : 8 | 24 / 18 / 18 |
| New, hard | 7 : 12 | 9 : 11 | 14 : 6 | 26 / 17 / 16 |
| New, hard, computer player as of 17:25 | 12 : 7 | 17 : 3 | 12 : 7 | 19 / 10 / 29 |
| Medium, maps 1 to 10, the evening's computer player, food switched off | 7 : 13 | 7 : 10 | 10 : 9 | 23 / 19 / 14 |
| The same with food and farms | 2 : 14 | 15 : 4 | 8 : 9 | 22 / 13 / 17 |
| The same, computer player with "mines first" and shared-out targets | 1 : 15 | 15 : 4 | 8 : 9 | 23 / 13 / 16 |
| Hard, maps 1 to 10, with food and farms (the same before and after "mines first") | 8 : 3 | 5 : 1 | 3 : 1 | 6 / 2 / 13 |

The last two rows are from the evening of 3 December, when food and farms went in; see
"Food and farms" below for what they show.

Three-player matches at medium, every seating, 30 matches: humans won 9, orcs 6, elves 8,
and 7 were still undecided at 30,000 ticks. A decided two-player match takes about
16,500 ticks (14 minutes) at the middle; with the old numbers 14,800.

**Medium is level. Hard is not settled.** The computer player was being changed the same
afternoon, and the rows marked 17:25 are the same maps an hour and a half later, after
it learned not to save for a building while its army is the smaller (`SaveWhenAhead`).
Medium stayed level through that. Hard swung from humans ahead to elves well ahead, so
at hard the result follows how the computer plays more than it follows these numbers.
Measure again once the computer player has stopped changing
(`balance matches --level hard`). If elves are still ahead, the lever is their speed:
try 2.25 for foot and archers, then check that medium has not tipped the other way.

### Before changing a number

- Run `balance show` and look at the blows-to-kill columns, then `balance card`. A change
  that moves no blow count does nothing; one that moves a count moves the matchup a lot.
- A change to speed, or to anything the computer player does, needs `balance matches`:
  no head-on fight shows what it does. Twenty matches a pairing cannot tell 10 : 10 from
  12 : 8, so do not chase single results.
- Small archer changes move mixed-army fights a long way, because every archer shoots.
  Human archer attack 16 to 18 with a slightly quicker draw turned "orcs by 12" into
  "humans by 14" in the 70/30 fight.
- The goblin units were not part of this pass.

## Food and farms (3 December 2026)

The first piece of M4. A side can keep only as big an army as it can feed: its
headquarters feeds 400, and each farm it builds in its town feeds 500 more. A soldier
eats 1 and a rider 2. A farm costs 300 gold and a plot, takes 15 seconds to build, has
25,000 health (a barracks has 40,000) and trains nobody. A side that loses a farm keeps
its soldiers and trains no more until it is back under what it can feed.

| In `sim.json` | Value | |
|---|---|---|
| `hqFood` | 400 | A side starts a generated match with 300 soldiers, so there is room for 100 before the first farm. |
| `farmFood` | 500 | See below: chosen by whether matches still end. |
| `farmCost` | 300 | All the gold a side starts with, so the first choice of a match is a farm or 60 soldiers. |
| `farmBuildTicks` | 300 | |
| `farmHealth` | 25000 | Easier to pull down than a barracks, so raiding a town's farms is worth doing. |

Riders eat 2 because they cost twice a soldier. At 1, an army that had reached its limit
would be better off made of riders alone (a rider beats a foot soldier one against one),
which would undo "riders lose narrowly to foot for the same gold".

### Why 500

Before food, an even match had 900 to 1,100 soldiers a side, and the side that got ahead
grew to 2,000 or 3,000 and walked over the other. A limit takes that ending away: the
side ahead sits at its limit with gold piling up, the side behind replaces its losses
at home as fast as it loses them, and nobody wins. So the limit has to be high enough
for a lead to become a win. Twelve computer matches for each value (medium, two maps,
every pairing from both seats, 30,000 ticks at most), counting those with no winner:

| | No winner, of 12 |
|---|---|
| No food limit | 1 |
| A farm feeds 400 (two farms: 1,200) | 6 |
| A farm feeds 500 (two farms: 1,400) | 2 |
| A farm feeds 700 (two farms: 1,800) | 1 |

Twelve matches is a small sample; it was enough to see 400 was too low. Then sixty
(ten maps), with food as shipped and with it switched off, the computer player the same:

| | Decided, of 60 | Decided match, middle length | Humans / orcs / elves, of 40 each |
|---|---|---|---|
| Food off | 56 | 20,500 ticks (17 minutes) | 23 / 19 / 14 |
| Food and farms | 52 | 21,300 ticks (18 minutes) | 22 / 13 / 17 |

So with food twice as many matches run out the clock (8 against 4) and the rest take
about as long as before. **It also moved the peoples**: elves against orcs went from
7 : 10 to 15 : 4, and elves against humans from 7 : 13 to 2 : 14. Nothing was changed
to answer that (the stats are the owner's to balance, and twenty matches a pairing is
few), but it is the first thing to look at if elves and orcs feel wrong. A guess at
the reason, not checked: at a limit counted in heads, what matters is how good each
head is, where before it was how good each coin's worth was.

Humans were already ahead with food off (23 of 40), against the level table further
up: the computer player has changed a good deal since that was measured.

### What the computer player does about it

- It builds a farm when it has food for fewer than 60 more soldiers, and stops training
  for the few seconds it takes to put 300 gold by.
- It keeps plots for a range, a stables and a second barracks, which leaves two farms:
  1,400 soldiers at most. An earlier version let farms take every spare plot. It ended
  with three farms and one barracks, could not spend what its mines paid, and sat at
  700 soldiers of the 1,300 it could feed with 9,000 gold in hand.
- So every level now has at most two barracks (medium had three and hard four).
- With every plot built on and no food to spare, it marches whatever the enemy has.

### Thrown away: farms as capture points

The first version put two farms on the map in front of every town, taken by standing on
them like mines (PLAN.md's wording). The owner asked for farms built in the base
instead, and it was removed the same day. For the record, with a headquarters feeding
400 and each farm held 200, nine of twelve computer matches had no winner; with 300 a
farm, two of twelve.

## Generated maps

`generated:PLAYERS:SEED` in place of a scenario name. Sizes and contents by player count:

| Players | Map across | Mines |
|---|---|---|
| 2 | 960 m | 9 |
| 3 | 1024 m | 13 |
| 4 | 1152 m | 17 |
| 5 | 1216 m | 26 |
| 6 | 1344 m | 31 |
| 7 | 1472 m | 36 |
| 8 | 1600 m | 41 |

Deep forest maps (`generated:PLAYERS:SEED:forest`) are a little smaller, because less is
left beyond the ring: 896 m across for two players, 960 for three, 1088 for four, 1472
for eight. Woods cover 82 to 89% of them. Roads are 18 m wide. Marching one of them takes
1.0 x the route time for 150 men and 1.2 to 1.3 x for 500, who have to string out.

The grove (`generated:PLAYERS:SEED:grove`) keeps open country's distances between towns
and has the forest's shallower margin: 768 m across for two players, 832 for three, 896
for four, 1024 for five, 1152 for six, 1216 for seven, 1344 for eight. Woods cover 75%
of the map for two players, falling to 57% for eight, nearly all of it the wall round
the clearing. A 3,000-tick match between computer players runs headless in 1.7 s for two
players and 5.5 s for eight.

Neighbouring towns are 330 to 400 m apart at every size. A 3,000-tick match between
computer players runs headless in 1.4 s for two players and 6 s for eight.

## Marching (routes round terrain)

Measured with one regiment ordered across each map and nothing to fight. "Time" is ticks
until every soldier is standing in formation at the destination, against walking the
planned route without ever slowing. Before and after the route rework:

| March | Before | After |
|---|---|---|
| War: human town to orc town | never arrived (stuck on rock part way) | 1.00 x |
| War: human town to map centre | 1.07 x | 1.13 x |
| Battlefield: across the plain past the outcrops | 1.05 x | 1.09 x |
| Battlefield: through the ridge pass | never settled | 1.37 x |
| Wall with a 10 m gap, wide line of 200 from the side | 1.62 x | 1.41 x |
| Generated, 5 players: town to centre | 2.30 x | 1.12 x |
| Generated, 8 players: town to far side | 2.39 x | 1.01 x |
| Soldiers more than 4 m out of place, worst march | 61% of the time | 16% |

### By regiment size, before and after marching loose

A regiment on the move with no enemy within 50 m now marches loose (no squeezing of the
formation, no waiting for the tail). Same measure as above:

| Men | War, town to orc town | Generated 5, town to centre | Wall with a 10 m gap |
|---|---|---|---|
| 50 | 1.00 x, was 1.00 | 1.02 x, was 1.03 | 1.00 x, was 1.00 |
| 150 | 1.01 x, was 1.00 | 1.08 x, was 1.12 | 1.11 x, was 1.16 |
| 300 | 1.02 x, was 1.63 | 1.16 x, was 1.27 | 1.31 x, was 2.18 |
| 500 | 1.00 x, was 1.79 | 1.26 x, was 1.39 | 1.49 x, was 3.37 |

What is left in the last two columns is men queueing to get through a narrow place: 500
men cannot pass a 10 m gap in much under 1.4 x. The table further up was measured before
this; with it, the eleven marches there average 1.10 x (ridge pass 1.19, gap 1.17).

(Earlier note, from before marching loose:) The two that stay well over 1.0 are regiments re-forming a wide line after filing through
a gap narrower than the line. Two short marches past scattered rocks got slightly slower:
the formation now closes up to pass them and takes a moment to spread out again. Every planned route is as short as, or shorter than, the
shortest path over the grid in eight directions. The 10,000-soldier benchmark is unchanged
(3.2 ms a tick); the tick that plans a long route costs about 4 ms, nearly all of it
building the flow field.

Fixed in code rather than in `sim.json`: wall penalties in `FlowField`, `WaitLimit` and
`MinColumns` in `Simulation.Paths.cs`, `WallShy` in `Simulation.Steering.cs`.

## Formation style

`formationStyle` is `"fluid"` (the default) or `"slots"`.

| | Slots | Fluid |
|---|---|---|
| Changing from wide to deep, 200 soldiers | up to 600 ticks (30 s) | under 260 ticks (13 s) |
| 10,000-soldier benchmark, average tick | 2.9 ms | 3.2 ms |
| Line vs column, 300 each | line wins, 25 left | line wins, 34 left |
| Chokepoint, 600 attacking 400 | attackers win, 224 left | attackers win, 284 left |

The fluid column was measured again after attack-moving regiments learned to go after
enemies in sight (`pursueRange`). The slots column was not.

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
from each barracks, 300 gold to start. An archery range costs and takes the same as a
barracks and trains archers at the same pace and price; archers come from nowhere else.
(Food and farms came later: see "Food and farms".)

## The computer player's three levels (measured, not tuned)

Two towns of the same people facing each other with four mines, one level against another,
both ways round, for each people (`tests/AiTests.cs`, `Mirror`):

- Easy lost nine of its twelve matches against medium and hard. The three it won were all
  from the red side: as orcs and as elves against medium, and as elves against hard.
- Hard beat medium in five of six. The one it lost was as orcs starting on the blue side.
- Matches ended between 10,400 and 18,100 ticks (9 to 15 minutes).
- Before riders and the "staple waits" rule below, easy lost all twelve and matches were
  shorter (7,200 to 16,900 ticks). Riders cost the two better players tempo: they stop
  training to save 500 gold for a stables that easy never builds in a match this short.

Riders (added after the first measurements) cost twice a soldier. Two things followed:

- With gold coming in a little at a time, the barracks and the range took every coin
  before it added up to a rider's price, so none were ever trained. The barracks now
  stands idle while any other line is short of its share of the army.
- Hard first wanted a fifth of its army as riders, early. It then lost four of six to
  medium. Every level now wants a tenth, and saves for the stables late (three mines, or
  seven to eight minutes in). On that measure riders are not yet worth their price.

After new soldiers were made to gather outside their own building (not in a row in front
of the town), easy won five of twelve. Medium and hard were stopping all training to
save for a range and a stables just as easy's first attack arrived. Three attempts:

- Save only while the army is at least level with the strongest enemy's. Hard then beat
  easy six times of six, but two even sides each stopped saving the moment the other
  pulled a soldier ahead, and neither ever built a range.
- The same, but keep saving once begun down to two thirds of the mark. Easy beat hard
  again from one side.
- What is in now: the caution lasts only until the building's "by this tick" deadline,
  after which it builds regardless; and easy does the opposite of caution, building its
  range and stables the moment it may. Hard beat easy three times of three (humans,
  orcs, elves, alternating sides; `AHardComputerBeatsAnEasyOne_MoreOftenThanNot`).
  The other pairings have not been measured again since this change.

With a goblin camp in the middle of the same map: medium first held it at tick 2,439 and
hard at 3,701, each keeping a regiment on it for about three quarters of the time they
held it. Easy never goes for it.

Nine computer-only matches on generated maps (three and four players, open and forest),
run for 30,000 ticks (25 minutes): seven had a winner. The other two were three evenly
matched players still fighting: on the forest map three hard players took until tick
28,500 for the first headquarters to be touched.

An earlier version of hard lost every match to medium. It called its whole army home
whenever an enemy came within 150 m of its town, which on these maps included every
skirmish over the middle mines, and fed its soldiers into that fight a few at a time.
Defence is now only for an enemy within 90 m (70 m for medium), and parties already
on a mine stay on it.

### Mines first, and who it marches on (3 December 2026)

The owner saw the computer "run straight at the player's base instead of fighting around
the map for points". Measured with nobody playing side 0, logging every order: medium
marched on side 0 about three minutes in, holding two to four mines, and on every open
map tried with three or four sides both of side 0's neighbours chose side 0. The second
was an accident: it marches on the nearest town, every neighbour on a generated map is
360 m away, and a metre of rounding decided it the same way each time.

Two rules went in (`AiProfile.MinesFirstUntil`, `SimpleAi.PickTarget`; see CLAUDE.md):
medium and hard do not march until they hold their share of the mines (four on a
generated map) or six minutes have passed, and enemies who are level are shared out by
side number. First march on the idle side 0, before and after:

| Match | Before | After |
|---|---|---|
| 3 players, medium | 3:02 and 3:30, both computers | 4:42, one computer; the other goes for its neighbour at 6:02 |
| 2 players, medium | 2:36, holding 2 mines | 4:02, holding 4 |
| 4 players, medium | 3:33 and 3:38, both neighbours | 4:33, one neighbour; the other goes the other way |
| 3 players, medium, forest | 3:22, one computer, holding 4 | the same |
| 3 players, hard | 3:11 and 4:45, both, holding 5 each | the same |

Hard did not change against an idle side: it has five mines in three minutes, and an idle
side is the weakest, which is who hard goes for on purpose. Against somebody who takes
their own mines it has to win its share first, which nothing here measures.

Whole matches between computers (`balance matches`, the same maps before and after):

- Two players, medium: 23 / 13 / 16 where it was 22 / 13 / 17, 8 of 60 undecided both
  times, a decided match 21,600 ticks where it was 21,400. Nothing moved.
- Two players, hard: identical to the last tick. Two hard computers each hold their
  share before either would have marched anyway.
- Three players, medium, 30 matches: 11 decided where 5 were (humans 1, orcs 6, elves 4;
  before 0, 3, 2). Probably the shared-out targets, since two-player matches did not
  move; the two rules were not measured apart.

**Found on the way, and not touched: most hard matches and most three-player matches do
not end.** With food and farms as shipped, 39 of 60 two-player hard matches and (after
this change) 19 of 30 three-player medium matches had no winner at 30,000 ticks. The
last figure on record for three players was 7 of 30 undecided, before food went in.
Both sides sit at what they can feed (about 1,270) and neither can finish.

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

(Slots style, last measured after M3. In two of these the last few survivors on each side
ended up apart and stopped fighting. That no longer happens: an attack-moving regiment
now goes after any enemy regiment it can see within `pursueRange` (40 m). In the default
fluid style the head-on fight ends 0 against 3. The flank attack ended 23 against 0 for
the flanking side, and 0 against 9 the other way after marching loose went in: with no
bonus for a blow from the side or rear, that fight is a coin toss and small changes tip
it. Not chased, on the owner's instruction.)

(Re-measured after the stat change. The numbers moved a little from the first M1
measurement because a cooldown off-by-one was fixed at the same time: a 10-tick cooldown
used to swing every 11 ticks.)

So the direction is right for (a) and (b), but the margins are thin, and (c) does not
hold: with identical soldiers a contact fight trades about one for one, so the gap stops
the big army using its numbers all at once but does not let the smaller one beat it.
Not tuned further on the owner's instruction: faction stats will shape these.
