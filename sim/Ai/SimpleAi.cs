using System;

namespace Warhost.Sim
{
    /// <summary>How well the computer plays. Chosen when a match is set up; it is not part of the map.</summary>
    public enum AiLevel : byte
    {
        Easy = 0,
        Medium = 1,
        Hard = 2,
    }

    /// <summary>
    /// Everything that differs between an easy, a medium and a hard computer player.
    /// No level is given anything a person does not have: the same gold, the same units,
    /// the same view of the map. A harder one thinks more often and plays better.
    /// </summary>
    public struct AiProfile
    {
        /// <summary>Ticks between looks at the map. 20 ticks is a second.</summary>
        public int ThinkEvery;

        // ---- the town ----
        /// <summary>
        /// The most barracks it will have. More than one only helps it spend gold it has
        /// banked. Two at every level since farms came in: a town has six plots, and a
        /// range, a stables and two farms leave two.
        /// </summary>
        public int MaxBarracks;
        /// <summary>Gold it keeps back, beyond the price, before putting up a building it could do without.</summary>
        public int BuildReserve;
        /// <summary>
        /// Until a building's "by this tick" deadline, it only stops training to save for it
        /// while its army is at least this many hundredths of the strongest enemy's. Zero: it saves whatever the enemy has,
        /// and is caught with its purse full and its walls empty.
        /// </summary>
        public int SaveWhenAhead;
        /// <summary>The share of its army, in hundredths, it wants to be archers.</summary>
        public int ArcherShare;
        /// <summary>It saves up for an archery range once it holds this many mines...</summary>
        public int RangeAtMines;
        /// <summary>...or once the match is this many ticks old, whichever comes first.</summary>
        public int RangeByTick;
        /// <summary>
        /// The share of its army, in hundredths, it wants to be riders. Small and late at
        /// every level: a rider costs twice a soldier and a stables more than a barracks,
        /// and when hard bought a fifth of its army as riders early it lost four of six to
        /// medium (measured). Raise it when riders are worth their price.
        /// </summary>
        public int RiderShare;
        /// <summary>It saves up for a stables once it holds this many mines, or the match is this old. Always after the range.</summary>
        public int StablesAtMines, StablesByTick;

        // ---- mines ----
        /// <summary>Mines it goes after at once.</summary>
        public int MineParties;
        /// <summary>Counts the enemy standing on a mine and sends a party big enough, or leaves it.</summary>
        public bool ChecksMineGuards;

        // ---- home ----
        /// <summary>
        /// Enemy this close to its town, in metres, is answered. Zero: it does not defend.
        /// Kept well inside the distance to the nearest mines: an enemy taking a mine is
        /// the mine parties' business, and calling the whole army to every skirmish over
        /// one fed it into the fight a few soldiers at a time (measured: it lost every match).
        /// </summary>
        public int DefendRadius;
        /// <summary>Regiments within this many metres of the town are called back to answer.</summary>
        public int RecallRadius;

        // ---- attacking ----
        /// <summary>No attack before the match is this many ticks old.</summary>
        public int FirstAttackTick;
        /// <summary>
        /// Mines first. Until the match is this many ticks old it does not march on a town
        /// unless it holds its share of the map's mines (all of them, divided by the sides
        /// that have a town). Zero: it does not wait for mines. Nothing overrides it but
        /// the clock: without it a side with the bigger army walked past every mine on the
        /// map to the nearest headquarters three minutes in (measured, an idle opponent).
        /// </summary>
        public int MinesFirstUntil;
        /// <summary>The fewest soldiers it will march with.</summary>
        public int AttackMin;
        /// <summary>Its army must be this many hundredths of the enemy's whole army before it marches. Zero: it does not look.</summary>
        public int AttackRatio;
        /// <summary>With this many it marches whatever the enemy has, so two cautious sides cannot sit for ever.</summary>
        public int AttackAnyway;
        /// <summary>Draws its regiments together first and sends them as one. Without it they arrive in dribs and drabs.</summary>
        public bool Gathers;
        /// <summary>Regiments raised after the army has gone follow it once they are this big.</summary>
        public int ReinforceSize;
        /// <summary>Pulls the attack back when it is down to this many hundredths of what set out. Zero: fights to the last.</summary>
        public int RetreatPercent;
        /// <summary>Goes for the weakest enemy within reach, not simply the nearest.</summary>
        public bool PicksWeakest;

        public static AiProfile For(AiLevel level)
        {
            AiProfile p = default;
            switch (level)
            {
                case AiLevel.Easy:
                    // Slow to notice, slow to grow, leaves you alone for five minutes, then
                    // walks at you without looking and without waiting for its friends.
                    p.ThinkEvery = 100;
                    // It also builds everything the moment it may, whatever the enemy is
                    // doing: its gold goes into buildings while a better player's goes
                    // into soldiers, and it has the smaller army when it matters.
                    p.MaxBarracks = 2; p.BuildReserve = 300; p.SaveWhenAhead = 0;
                    p.ArcherShare = 15; p.RangeAtMines = 1; p.RangeByTick = 2400;
                    p.RiderShare = 10; p.StablesAtMines = 2; p.StablesByTick = 4800;
                    p.MineParties = 1; p.ChecksMineGuards = false;
                    p.DefendRadius = 0; p.RecallRadius = 0;
                    p.FirstAttackTick = 6000; p.AttackMin = 400; p.AttackRatio = 0; p.AttackAnyway = 400;
                    p.MinesFirstUntil = 0;          // it does not look at the map: the five minutes are its only rule
                    p.Gathers = false; p.ReinforceSize = 20; p.RetreatPercent = 0; p.PicksWeakest = false;
                    break;
                case AiLevel.Hard:
                    // Looks every second, takes three mines at a time, has archers early,
                    // comes home when its town is threatened, attacks the weakest side with
                    // everything at once and only when it should win, and knows when to leave.
                    p.ThinkEvery = 20;
                    p.MaxBarracks = 2; p.BuildReserve = 0; p.SaveWhenAhead = 100;
                    p.ArcherShare = 30; p.RangeAtMines = 1; p.RangeByTick = 3600;
                    p.RiderShare = 10; p.StablesAtMines = 3; p.StablesByTick = 8400;
                    p.MineParties = 3; p.ChecksMineGuards = true;
                    p.DefendRadius = 90; p.RecallRadius = 250;
                    p.FirstAttackTick = 0; p.AttackMin = 200; p.AttackRatio = 130; p.AttackAnyway = 900;
                    p.MinesFirstUntil = 7200;
                    p.Gathers = true; p.ReinforceSize = 200; p.RetreatPercent = 35; p.PicksWeakest = true;
                    break;
                default:
                    p.ThinkEvery = 40;
                    p.MaxBarracks = 2; p.BuildReserve = 100; p.SaveWhenAhead = 90;
                    p.ArcherShare = 25; p.RangeAtMines = 2; p.RangeByTick = 6000;
                    p.RiderShare = 10; p.StablesAtMines = 3; p.StablesByTick = 9600;
                    p.MineParties = 2; p.ChecksMineGuards = true;
                    p.DefendRadius = 70; p.RecallRadius = 150;
                    p.FirstAttackTick = 0; p.AttackMin = 250; p.AttackRatio = 110; p.AttackAnyway = 700;
                    p.MinesFirstUntil = 7200;
                    p.Gathers = true; p.ReinforceSize = 120; p.RetreatPercent = 0; p.PicksWeakest = false;
                    break;
            }
            return p;
        }
    }

    /// <summary>
    /// The computer opponent. It runs its town (keeps training, saves up for an archery
    /// range, keeps the mix of soldiers and archers it wants, adds a farm when its army
    /// has grown to what it can feed), takes and retakes mines, answers an enemy at its
    /// gates, and marches on an enemy headquarters when it judges the time is right, or
    /// when it has as big an army as it will ever be able to feed. How well it does each of those is its <see cref="AiProfile"/>.
    ///
    /// It is not part of the simulation. It plays the way a person does: it looks at
    /// the state and queues commands, which are recorded like anyone else's. So a replay
    /// needs no AI at all, and in a networked game only one machine would run it.
    /// It follows the sim's rules all the same (whole numbers only, no randomness), so
    /// that the same position always produces the same orders.
    ///
    /// It keeps almost nothing in its head. What a regiment is doing is read back off
    /// the regiment (where it was last sent), not remembered, so a regiment that dies and
    /// has its number reused cannot be mistaken for the old one.
    ///
    /// A NEW UNIT: everything it trains comes from a "line", a kind of building and the
    /// share of the army it should supply (see <see cref="_lines"/>). A new building that
    /// trains a new unit is one more line there, a case in <see cref="CostOf"/> and
    /// <see cref="UnitOf"/>, and a rule for when to save up for it in <see cref="Unlocked"/>.
    /// The army side needs nothing: it orders regiments about whatever they are made of.
    /// </summary>
    public sealed class SimpleAi
    {
        private const int MinPartySize = 40;            // the fewest it sends to take a mine
        private const int ArmyRegimentSize = 20;        // regiments smaller than this are left to grow
        private const int ThreatSize = 15;              // enemy soldiers near the town that count as an attack
        private const int GuardRadius = 45;             // metres round a mine in which enemy count as its guard
        private const int GatherRadius = 70;            // metres from the gathering point that count as "there"
        private const int GatherTimeout = 900;          // ticks it will wait for stragglers before going anyway
        private const int RestAfterRetreat = 900;       // ticks it licks its wounds before thinking of attacking again
        private const int SiegeRadius = 60;             // metres from an enemy town within which a regiment sent there is "at it"
        private const int TargetTie = 30;               // enemies whose scores (metres) are this close are as good as each other to march on
        private const int MaxMineParties = 4;
        private const int MaxGarrisons = 2;             // goblin camps it will keep a regiment standing on
        private const int FarmPlots = 2;                // plots it keeps for farms: with six plots, two barracks, a range and a stables leave two
        private const int FarmWhenFreeBelow = 60;       // food to spare, under which it puts up another farm: about 15 seconds of one barracks

        private enum Phase : byte
        {
            /// <summary>At home, growing.</summary>
            BuildUp,
            /// <summary>Drawing the army together before an attack.</summary>
            Gather,
            /// <summary>Marching on, or fighting at, the target's town.</summary>
            March,
        }

        /// <summary>One thing it trains: the building that trains it and how much of the army it should be.</summary>
        private struct Line
        {
            public BuildingKind Kind;
            /// <summary>Hundredths of the army. The first line is the staple and is never held back.</summary>
            public int Share;
            public int Max;
        }

        public readonly byte Team;
        public readonly AiLevel Level;
        private readonly AiProfile _p;
        private readonly Line[] _lines;

        // Starts high so its sequence numbers never collide with a person ordering the same side.
        private int _sequence = 1000000;

        // The little it remembers between looks. None of it is simulation state.
        private Phase _phase = Phase.BuildUp;
        private int _phaseSince;
        private int _target = -1;
        private int _gatherX, _gatherY;
        private int _launchStrength;
        private int _restUntil;

        // Worked out afresh each time it thinks.
        private int _tick;
        private int _threatCount, _threatX, _threatY;
        private bool _hungry;                           // it can feed few more soldiers than it has: time for a farm
        private bool _full;                             // hungry, and no farm can be added: this is all the army it will ever have
        private readonly int[] _have;                   // soldiers of each line's unit, in the field or on their way

        public SimpleAi(byte team, AiLevel level = AiLevel.Medium)
        {
            Team = team;
            Level = level;
            _p = AiProfile.For(level);
            _lines = new[]
            {
                new Line { Kind = BuildingKind.Barracks, Share = 100 - _p.ArcherShare - _p.RiderShare, Max = _p.MaxBarracks },
                new Line { Kind = BuildingKind.ArcheryRange, Share = _p.ArcherShare, Max = 1 },
                new Line { Kind = BuildingKind.Stables, Share = _p.RiderShare, Max = 1 },
            };
            _have = new int[_lines.Length];
        }

        /// <summary>The side whose town it is gathering against or marching on, or -1 while it is at home.</summary>
        public int Target { get { return _target; } }

        /// <summary>Call before every tick. It only acts every so often.</summary>
        public void Think(Simulation sim)
        {
            if (sim.CurrentTick % _p.ThinkEvery != (Team * 7) % _p.ThinkEvery) return;       // sides think on different ticks
            if (sim.Winner >= 0) return;
            TeamState me = sim.TeamInfo(Team);
            if (!me.HasTown || me.Defeated) return;
            _tick = sim.CurrentTick + 1;

            LookAround(sim, me);
            RunTheTown(sim, me);
            CommandTheArmy(sim, me);
        }

        // ---- looking ------------------------------------------------------------------------------

        /// <summary>Counts what it has of each unit, and any enemy close to its town.</summary>
        private void LookAround(Simulation sim, TeamState me)
        {
            var regiments = sim.Regiments;
            for (int l = 0; l < _have.Length; l++) _have[l] = 0;
            long near2 = Square(Metres(_p.DefendRadius));
            long sumX = 0, sumY = 0;
            _threatCount = 0;

            for (int r = 0; r < regiments.Length; r++)
            {
                Regiment reg = regiments[r];
                if (!reg.Alive) continue;
                if (reg.Team == Team)
                {
                    for (int l = 0; l < _lines.Length; l++)
                    {
                        if (reg.UnitType == UnitOf(sim, me, _lines[l].Kind)) { _have[l] += reg.Count + reg.EnRoute; break; }
                    }
                }
                else if (_p.DefendRadius > 0 && reg.Count > 0 && !sim.IsDefeated(reg.Team)
                    && Distance2(reg.CentroidX, reg.CentroidY, me.TownX, me.TownY) <= near2)
                {
                    _threatCount += reg.Count;
                    sumX += (long)reg.CentroidX * reg.Count;
                    sumY += (long)reg.CentroidY * reg.Count;
                }
            }
            if (_threatCount > 0)
            {
                _threatX = (int)(sumX / _threatCount);
                _threatY = (int)(sumY / _threatCount);
            }

            _hungry = sim.FoodFree(Team) < FarmWhenFreeBelow;
            _full = false;          // settled in the town, which knows whether there is room for a farm
        }

        private bool Threatened { get { return _threatCount >= ThreatSize; } }

        // ---- the town -----------------------------------------------------------------------------

        private static int CostOf(Simulation sim, BuildingKind kind)
        {
            if (kind == BuildingKind.ArcheryRange) return sim.Config.ArcheryRangeCost;
            if (kind == BuildingKind.Stables) return sim.Config.StablesCost;
            return sim.Config.BarracksCost;
        }

        /// <summary>The unit a kind of building trains for this side.</summary>
        private static int UnitOf(Simulation sim, TeamState me, BuildingKind kind)
        {
            if (kind == BuildingKind.ArcheryRange) return sim.Config.FindArcherFor(me.UnitType);
            if (kind == BuildingKind.Stables) return sim.Config.FindRiderFor(me.UnitType);
            return me.UnitType;
        }

        /// <summary>Whether it is time to stop training and save up for the first building of a line.</summary>
        private bool Unlocked(BuildingKind kind, int mines)
        {
            if (kind == BuildingKind.Barracks) return true;         // without one it trains nothing: always worth saving for
            if (kind == BuildingKind.Stables) return mines >= _p.StablesAtMines || _tick >= _p.StablesByTick;
            return mines >= _p.RangeAtMines || _tick >= _p.RangeByTick;
        }

        /// <summary>The tick past which it saves for a kind of building however the armies compare.</summary>
        private int DeadlineOf(BuildingKind kind)
        {
            return kind == BuildingKind.Stables ? _p.StablesByTick : kind == BuildingKind.ArcheryRange ? _p.RangeByTick : 0;
        }

        private void RunTheTown(Simulation sim, TeamState me)
        {
            var buildings = sim.Buildings;
            Span<int> standing = stackalloc int[_lines.Length];
            Span<int> working = stackalloc int[_lines.Length];
            bool underway = false, farmUnderway = false;
            int farms = 0;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team == Team && b.Alive && b.Kind == BuildingKind.Farm)
                {
                    farms++;
                    if (b.BuildTicksLeft > 0) farmUnderway = true;
                }
                if (b.Team != Team || !b.Trains || !b.Alive) continue;
                for (int l = 0; l < _lines.Length; l++)
                {
                    if (_lines[l].Kind != b.Kind) continue;
                    standing[l]++;
                    if (b.Working) working[l]++;
                }
                if (b.BuildTicksLeft > 0) underway = true;
            }

            int mines = 0;
            var points = sim.CapturePoints;
            for (int p = 0; p < points.Length; p++) if (points[p].Owner == Team) mines++;

            int gold = sim.Gold(Team);
            int freePlots = sim.FreePlots(Team);

            // Farms. When its army has grown to nearly what it can feed, the next coins go
            // on a farm: gold is no use to a side that can train nobody with it. It stops
            // training for the few seconds it takes to put the price by, or the barracks
            // would spend every coin on the last few soldiers there is food for and then
            // stand idle while the farm went up. One at a time, never with the enemy at
            // the gates, and never on a plot it still needs for a building that trains
            // something it has none of, or for its second barracks: one barracks cannot
            // spend what five mines pay, and a side with three farms and one barracks sat
            // on thousands in gold with half the army it could feed (measured).
            int unbuilt = 0;
            for (int l = 0; l < _lines.Length; l++) if (standing[l] == 0) unbuilt++;
            int secondBarracks = standing[0] == 1 && _lines[0].Max >= 2 ? 1 : 0;
            bool roomForFarm = freePlots > unbuilt + secondBarracks;
            bool wantsFarm = _hungry && !farmUnderway && roomForFarm && standing[0] > 0 && !Threatened;
            bool savingForFarm = wantsFarm && gold < sim.Config.FarmCost;
            if (wantsFarm && !savingForFarm)
            {
                sim.Enqueue(Command.Build(_tick, Team, _sequence++, BuildingKind.Farm));
                gold -= sim.Config.FarmCost;
                freePlots--;
                farmUnderway = true;
            }
            _full = _hungry && !farmUnderway && !roomForFarm;

            // What to build next, one thing at a time. A line it has nothing of comes first
            // and is worth going without soldiers for; a spare of something it already has
            // is only bought out of gold it could not spend anyway.
            bool saving = false;
            if (!underway && freePlots > 0)
            {
                int want = -1;
                for (int l = 0; l < _lines.Length && want < 0; l++)
                {
                    if (standing[l] == 0 && Unlocked(_lines[l].Kind, mines)) want = l;
                }
                if (want >= 0)
                {
                    // Not with the enemy at the gates, and (for a player who looks) not while
                    // the strongest enemy has the bigger army: then every coin goes on soldiers.
                    // Without a barracks there is nothing else to spend on.
                    int mine = sim.AliveCount(Team), strongest = 0;
                    for (int t = 0; t < sim.TeamCount; t++)
                    {
                        if (t == Team || sim.IsDefeated(t) || !sim.TeamInfo(t).HasTown) continue;
                        if (sim.AliveCount(t) > strongest) strongest = sim.AliveCount(t);
                    }
                    // That caution has a time limit, the same "by this tick" that unlocks the
                    // building whatever the mines: past it, it builds regardless. Without a
                    // limit two even sides each stopped saving the moment the other pulled a
                    // soldier ahead, spent what they had put by, and neither ever built
                    // anything (measured: no range in a whole match).
                    bool overdue = _tick >= DeadlineOf(_lines[want].Kind);
                    bool behind = !overdue && (long)mine * 100 < (long)strongest * _p.SaveWhenAhead;
                    saving = standing[0] == 0 || (!Threatened && !behind);
                    if (saving && gold >= CostOf(sim, _lines[want].Kind))
                    {
                        sim.Enqueue(Command.Build(_tick, Team, _sequence++, _lines[want].Kind));
                        saving = false;
                    }
                }
                else
                {
                    // Not on a plot kept for a farm or for a building it has none of yet, and
                    // not with gold a farm is about to need.
                    int kept = unbuilt + (farms < FarmPlots ? FarmPlots - farms : 0);
                    for (int l = 0; l < _lines.Length && freePlots > kept && !wantsFarm; l++)
                    {
                        if (standing[l] == 0 || standing[l] >= _lines[l].Max) continue;
                        if (gold < CostOf(sim, _lines[l].Kind) + _p.BuildReserve + 100) continue;
                        sim.Enqueue(Command.Build(_tick, Team, _sequence++, _lines[l].Kind));
                        break;
                    }
                }
            }

            // Training. Every building keeps at it, except while saving, and except a line
            // that has already supplied more than its share of the army: that one waits
            // for the others to catch up. And the staple waits while any other line is
            // short of its share. Without that a dearer unit would never be trained at
            // all: gold comes in a little at a time, and the cheap lines would take every
            // coin before it had added up to the dear one's price. This is what holds the mix.
            int army = 0;
            for (int l = 0; l < _have.Length; l++) army += _have[l];
            bool othersShort = false;
            for (int l = 1; l < _lines.Length; l++)
            {
                if (working[l] > 0 && (long)_have[l] * 100 < (long)army * _lines[l].Share) othersShort = true;
            }
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team != Team || !b.Trains || !b.Working) continue;
                int line = 0;
                for (int l = 0; l < _lines.Length; l++) if (_lines[l].Kind == b.Kind) line = l;
                bool held = line == 0 ? othersShort : (long)_have[line] * 100 > (long)army * _lines[line].Share;
                bool on = !saving && !savingForFarm && !held;
                if (b.AutoTrain != on) sim.Enqueue(Command.ToBarracks(_tick, Team, _sequence++, CommandType.AutoTrain, id, on ? 1 : 0));
            }
        }

        // ---- the army -----------------------------------------------------------------------------

        private const byte NotMine = 0, Free = 1, OnMine = 2, InWave = 3, Defending = 4;

        private void CommandTheArmy(Simulation sim, TeamState me)
        {
            var regiments = sim.Regiments;
            var points = sim.CapturePoints;

            // The target, if it has one, may have fallen since it last looked.
            if (_target >= 0)
            {
                TeamState t = sim.TeamInfo(_target);
                if (!t.HasTown || t.Defeated)
                {
                    _target = -1;
                    SetPhase(Phase.BuildUp);
                }
            }
            TeamState target = _target >= 0 ? sim.TeamInfo(_target) : default;

            // What each of its regiments is doing, read off where it was last sent.
            Span<byte> role = stackalloc byte[regiments.Length];
            for (int r = 0; r < regiments.Length; r++)
            {
                Regiment reg = regiments[r];
                if (!reg.Alive || reg.Team != Team || reg.Count == 0) continue;
                role[r] = Free;
                if (_target < 0) continue;
                if (_phase == Phase.March && SentAgainst(reg, target)) role[r] = InWave;
                else if (_phase == Phase.Gather && reg.GoalX == _gatherX && reg.GoalY == _gatherY) role[r] = InWave;
            }

            // Parties already at a mine keep at it; then the town is seen to; then anyone
            // left over may be sent to a mine nobody is on.
            TakeMines(sim, me, role, sendNew: false);
            DefendTheTown(sim, me, role);
            TakeMines(sim, me, role, sendNew: true);
            if (Threatened && _phase == Phase.Gather) SetPhase(Phase.BuildUp);      // the gathering was called home
            PressTheAttack(sim, me, role);
        }

        private void SetPhase(Phase phase)
        {
            _phase = phase;
            _phaseSince = _tick;
        }

        /// <summary>An enemy near the town: everything within call goes for them.</summary>
        private void DefendTheTown(Simulation sim, TeamState me, Span<byte> role)
        {
            if (!Threatened) return;
            var regiments = sim.Regiments;
            long call2 = Square(Metres(_p.RecallRadius));
            long same2 = Square(Metres(20));
            for (int r = 0; r < regiments.Length; r++)
            {
                if (role[r] != Free && role[r] != InWave) continue;
                Regiment reg = regiments[r];
                if (reg.Count < ArmyRegimentSize) continue;
                if (Distance2(reg.CentroidX, reg.CentroidY, me.TownX, me.TownY) > call2) continue;
                role[r] = Defending;
                // Already on its way there: let it get on with it. A fresh order every look
                // would have it working out a new route every second.
                if (Distance2(reg.GoalX, reg.GoalY, _threatX, _threatY) <= same2) continue;
                sim.Enqueue(Command.Move(_tick, Team, _sequence++, r, Fix.FromRaw(_threatX), Fix.FromRaw(_threatY), attack: true));
            }
        }

        /// <summary>Sends a party to each of the nearest mines it does not hold and nobody of its is heading for.</summary>
        /// <param name="sendNew">False: only note which regiments are already on a mine. True: also send parties to mines nobody is on.</param>
        private void TakeMines(Simulation sim, TeamState me, Span<byte> role, bool sendNew)
        {
            var regiments = sim.Regiments;
            var points = sim.CapturePoints;
            int parties = _p.MineParties < MaxMineParties ? _p.MineParties : MaxMineParties;
            Span<int> wanted = stackalloc int[MaxMineParties + MaxGarrisons];
            int wantedCount = 0;

            // A goblin camp is a mine that fights back: it pays twice as much, the goblins
            // on it must be beaten first, and more of them come every so often for ever,
            // who take it back if nobody is standing there. So a camp it holds keeps a
            // regiment on it (an ordinary mine is taken and left), and a player too
            // careless to count a mine's guards leaves camps alone altogether.
            if (_p.ChecksMineGuards)
            {
                for (int p = 0; p < points.Length && wantedCount < MaxGarrisons; p++)
                {
                    if (points[p].Kind == CapturePointKind.GoblinCamp && points[p].Owner == Team) wanted[wantedCount++] = p;
                }
            }

            for (int n = 0; n < parties; n++)
            {
                int best = -1;
                long bestDistance = long.MaxValue;
                for (int p = 0; p < points.Length; p++)
                {
                    if (points[p].Owner == Team) continue;
                    if (points[p].Kind == CapturePointKind.GoblinCamp && !_p.ChecksMineGuards) continue;
                    bool taken = false;
                    for (int k = 0; k < wantedCount; k++) taken |= wanted[k] == p;
                    if (taken) continue;
                    long d = Distance2(points[p].X, points[p].Y, me.TownX, me.TownY);
                    if (d < bestDistance) { bestDistance = d; best = p; }
                }
                if (best < 0) break;
                wanted[wantedCount++] = best;
            }

            long guard2 = Square(Metres(GuardRadius));
            for (int k = 0; k < wantedCount; k++)
            {
                CapturePoint point = points[wanted[k]];
                bool covered = false;
                for (int r = 0; r < regiments.Length && !covered; r++)
                {
                    if (role[r] != Free && role[r] != OnMine) continue;
                    Regiment reg = regiments[r];
                    if (reg.Count >= 10 && reg.GoalX == point.X && reg.GoalY == point.Y)
                    {
                        covered = true;
                        role[r] = OnMine;
                    }
                }
                if (covered || !sendNew) continue;

                // How many it takes. A careless player sends the least; a careful one counts who is there.
                int need = MinPartySize;
                if (_p.ChecksMineGuards)
                {
                    int guard = 0;
                    for (int r = 0; r < regiments.Length; r++)
                    {
                        Regiment reg = regiments[r];
                        if (!reg.Alive || reg.Team == Team || reg.Count == 0) continue;
                        if (Distance2(reg.CentroidX, reg.CentroidY, point.X, point.Y) <= guard2) guard += reg.Count;
                    }
                    if (guard * 5 / 4 > need) need = guard * 5 / 4;
                    if (point.Kind == CapturePointKind.GoblinCamp)
                    {
                        // Enough to see off the next lot of goblins as well as these.
                        int next = sim.Config.GoblinInitialCount + point.Wave * sim.Config.GoblinWaveStep;
                        if (next > sim.Config.GoblinMaxAlive) next = sim.Config.GoblinMaxAlive;
                        if (next * 5 / 4 > need) need = next * 5 / 4;
                    }
                }

                int nearest = -1;
                long nearestDistance = long.MaxValue;
                for (int r = 0; r < regiments.Length; r++)
                {
                    if (role[r] != Free) continue;
                    Regiment reg = regiments[r];
                    if (reg.Count < need) continue;
                    long d = Distance2(reg.CentroidX, reg.CentroidY, point.X, point.Y);
                    if (d < nearestDistance) { nearestDistance = d; nearest = r; }
                }
                if (nearest < 0) continue;
                role[nearest] = OnMine;
                sim.Enqueue(Command.Move(_tick, Team, _sequence++, nearest, Fix.FromRaw(point.X), Fix.FromRaw(point.Y), attack: true));
            }
        }

        /// <summary>Decides whether to attack, draws the army together, sends it, feeds it, and calls it off.</summary>
        private void PressTheAttack(Simulation sim, TeamState me, Span<byte> role)
        {
            var regiments = sim.Regiments;

            // Everyone not on other business, and where they are on the whole.
            int gathered = 0;
            long sumX = 0, sumY = 0;
            for (int r = 0; r < regiments.Length; r++)
            {
                if (role[r] != Free && role[r] != InWave) continue;
                Regiment reg = regiments[r];
                if (reg.Count < ArmyRegimentSize) continue;
                gathered += reg.Count;
                sumX += (long)reg.CentroidX * reg.Count;
                sumY += (long)reg.CentroidY * reg.Count;
            }

            if (_phase == Phase.BuildUp)
            {
                if (Threatened || gathered == 0 || _tick < _restUntil) return;
                if (_tick < _p.MinesFirstUntil && MinesHeld(sim) < FairShareOfMines(sim)) return;
                int enemy = PickTarget(sim, me);
                if (enemy < 0) return;
                int theirs = sim.AliveCount(enemy);
                bool ready = _tick >= _p.FirstAttackTick && gathered >= _p.AttackMin
                    && (long)gathered * 100 >= (long)theirs * _p.AttackRatio;
                // With as big an army as it can ever feed (every plot built on) there is
                // nothing to wait for: it will never have more, and two sides both full
                // would sit and look at each other for ever.
                bool anyway = gathered >= _p.AttackAnyway || (_full && gathered >= _p.AttackMin);
                if (!ready && !anyway) return;
                if (_tick < _p.FirstAttackTick) return;

                _target = enemy;
                _launchStrength = gathered;
                if (_p.Gathers)
                {
                    PickGatherPoint(sim, me, (int)(sumX / gathered), (int)(sumY / gathered));
                    SetPhase(Phase.Gather);
                }
                else
                {
                    SetPhase(Phase.March);
                }
            }
            if (_target < 0) return;
            TeamState target = sim.TeamInfo(_target);

            if (_phase == Phase.Gather)
            {
                // Everyone to the gathering point, and count who has got there.
                long there2 = Square(Metres(GatherRadius));
                int there = 0;
                for (int r = 0; r < regiments.Length; r++)
                {
                    if (role[r] != Free && role[r] != InWave) continue;
                    Regiment reg = regiments[r];
                    if (reg.Count < ArmyRegimentSize) continue;
                    if (Distance2(reg.CentroidX, reg.CentroidY, _gatherX, _gatherY) <= there2) there += reg.Count;
                    if (reg.GoalX == _gatherX && reg.GoalY == _gatherY) continue;
                    sim.Enqueue(Command.Move(_tick, Team, _sequence++, r, Fix.FromRaw(_gatherX), Fix.FromRaw(_gatherY), attack: true));
                }
                if (gathered * 2 < _p.AttackMin)
                {
                    // The army has melted away while it waited. Think again.
                    _target = -1;
                    SetPhase(Phase.BuildUp);
                    return;
                }
                if (there * 4 < gathered * 3 && _tick - _phaseSince < GatherTimeout) return;
                _launchStrength = gathered;
                SetPhase(Phase.March);
            }

            // On the march. Send whoever was gathered, and anyone raised since who is big
            // enough to be worth sending after them.
            int wave = 0;
            for (int r = 0; r < regiments.Length; r++)
            {
                if (role[r] != Free && role[r] != InWave) continue;
                Regiment reg = regiments[r];
                if (!SentAgainst(reg, target))
                {
                    bool wasGathered = _p.Gathers && reg.GoalX == _gatherX && reg.GoalY == _gatherY && reg.Count >= ArmyRegimentSize;
                    if (!wasGathered && reg.Count < _p.ReinforceSize) continue;
                    sim.Enqueue(Command.Move(_tick, Team, _sequence++, r, Fix.FromRaw(target.ApproachX), Fix.FromRaw(target.ApproachY), attack: true));
                }
                wave += reg.Count;
            }

            // The siege. Once the defenders are broken, a regiment that has reached the
            // front of the town is sent right up to the headquarters, so that it pulls
            // the walls down and does not stand outside trading blows with every recruit
            // who walks out of a barracks (measured: sieges dragged on for minutes).
            if ((long)sim.AliveCount(_target) * 4 < wave)
            {
                long close2 = Square(Metres(45));
                for (int r = 0; r < regiments.Length; r++)
                {
                    if (role[r] != InWave) continue;
                    Regiment reg = regiments[r];
                    if (reg.GoalX != target.ApproachX || reg.GoalY != target.ApproachY) continue;
                    if (Distance2(reg.CentroidX, reg.CentroidY, target.ApproachX, target.ApproachY) > close2) continue;
                    sim.Enqueue(Command.Move(_tick, Team, _sequence++, r, Fix.FromRaw(target.TownX), Fix.FromRaw(target.TownY), attack: true));
                }
            }

            if (wave == 0)
            {
                // Nobody left out there.
                _target = -1;
                SetPhase(Phase.BuildUp);
                return;
            }
            if (_p.RetreatPercent > 0 && _tick - _phaseSince > 200
                && (long)wave * 100 < (long)_launchStrength * _p.RetreatPercent && sim.AliveCount(_target) > wave)
            {
                // Beaten. Home, without stopping to fight, and no more attacks for a while.
                for (int r = 0; r < regiments.Length; r++)
                {
                    if (role[r] != Free && role[r] != InWave) continue;
                    Regiment reg = regiments[r];
                    if (!SentAgainst(reg, target)) continue;
                    sim.Enqueue(Command.Move(_tick, Team, _sequence++, r, Fix.FromRaw(me.ApproachX), Fix.FromRaw(me.ApproachY), attack: false));
                }
                _target = -1;
                _restUntil = _tick + RestAfterRetreat;
                SetPhase(Phase.BuildUp);
            }
        }

        /// <summary>
        /// True if a regiment's last order was to go to this enemy's town: to the front of
        /// it, or (the siege) to the headquarters itself, which the sim turns into the
        /// nearest open ground beside it.
        /// </summary>
        private static bool SentAgainst(Regiment reg, TeamState enemy)
        {
            return Distance2(reg.GoalX, reg.GoalY, enemy.TownX, enemy.TownY) <= Square(Metres(SiegeRadius));
        }

        /// <summary>Mines and camps it holds.</summary>
        private int MinesHeld(Simulation sim)
        {
            var points = sim.CapturePoints;
            int held = 0;
            for (int p = 0; p < points.Length; p++) if (points[p].Owner == Team) held++;
            return held;
        }

        /// <summary>
        /// The mines that would be its own if the map were shared out evenly among the
        /// sides with a town, fallen ones included, so it is the same number all match. On
        /// a generated map that is four: the two beside its town and half of those it
        /// disputes with its neighbours.
        /// </summary>
        private static int FairShareOfMines(Simulation sim)
        {
            int towns = 0;
            for (int t = 0; t < sim.TeamCount; t++) if (sim.TeamInfo(t).HasTown) towns++;
            return towns > 0 ? sim.CapturePoints.Length / towns : 0;
        }

        /// <summary>
        /// The enemy to march on: the nearest still standing, or for a canny player the
        /// weakest within reach.
        ///
        /// Enemies who score within <see cref="TargetTie"/> of the best are as good as each
        /// other, and of those it takes the first counting up from its own side number
        /// (side 1 looks at 2, then 3, and the last side looks at 0). On a generated map
        /// every neighbour is the same distance away to within a metre or two; when that
        /// metre was allowed to decide, both neighbours of side 0 marched on side 0 on every
        /// open map tried. Sides are numbered round the ring, so counting up shares level
        /// neighbours out, one attacker each, and it needs no chance and no memory.
        /// </summary>
        private int PickTarget(Simulation sim, TeamState me)
        {
            int teams = sim.TeamCount;
            Span<long> scores = stackalloc long[teams];
            long bestScore = long.MaxValue;
            for (int t = 0; t < teams; t++)
            {
                scores[t] = long.MaxValue;
                if (t == Team) continue;
                TeamState other = sim.TeamInfo(t);
                if (!other.HasTown || other.Defeated) continue;
                long d2 = Distance2(other.TownX, other.TownY, me.TownX, me.TownY);
                long score = (long)(Fix.SqrtFloor((ulong)d2) >> Fix.FractionalBits);      // metres
                // A soldier of theirs counts the same as two metres of road.
                if (_p.PicksWeakest) score += sim.AliveCount(t) * 2L;
                scores[t] = score;
                if (score < bestScore) bestScore = score;
            }
            if (bestScore == long.MaxValue) return -1;
            for (int k = 1; k < teams; k++)
            {
                int t = (Team + k) % teams;
                if (scores[t] != long.MaxValue && scores[t] - bestScore <= TargetTie) return t;
            }
            return -1;
        }

        /// <summary>
        /// Where to draw the army together: of the places it knows can be reached (the
        /// front of its own town, a mine it holds, the front of a town that has fallen),
        /// the one nearest to where the army already is.
        /// </summary>
        private void PickGatherPoint(Simulation sim, TeamState me, int armyX, int armyY)
        {
            _gatherX = me.ApproachX;
            _gatherY = me.ApproachY;
            long best = Distance2(_gatherX, _gatherY, armyX, armyY);

            var points = sim.CapturePoints;
            for (int p = 0; p < points.Length; p++)
            {
                if (points[p].Owner != Team) continue;
                long d = Distance2(points[p].X, points[p].Y, armyX, armyY);
                if (d < best) { best = d; _gatherX = points[p].X; _gatherY = points[p].Y; }
            }
            for (int t = 0; t < sim.TeamCount; t++)
            {
                TeamState other = sim.TeamInfo(t);
                if (t == Team || !other.HasTown || !other.Defeated) continue;
                long d = Distance2(other.ApproachX, other.ApproachY, armyX, armyY);
                if (d < best) { best = d; _gatherX = other.ApproachX; _gatherY = other.ApproachY; }
            }
        }

        // ---- sums ---------------------------------------------------------------------------------

        /// <summary>Whole metres as a raw Fix length.</summary>
        private static long Metres(int metres)
        {
            return (long)metres << Fix.FractionalBits;
        }

        private static long Square(long raw)
        {
            return raw * raw;
        }

        private static long Distance2(int ax, int ay, int bx, int by)
        {
            long dx = (long)ax - bx, dy = (long)ay - by;
            return dx * dx + dy * dy;
        }
    }

    /// <summary>Runs a <see cref="SimpleAi"/> for each side a scenario marks as computer-played.</summary>
    public sealed class AiDirector
    {
        private readonly SimpleAi[] _players;

        /// <param name="humanTeam">A side to leave alone because a person is playing it, or -1.</param>
        /// <param name="level">How well every computer player in the match plays.</param>
        public AiDirector(ScenarioDef scenario, int humanTeam = -1, AiLevel level = AiLevel.Medium)
            : this(scenario, level, humanTeam >= 0 && humanTeam < 32 ? 1 << humanTeam : 0)
        {
        }

        /// <summary>
        /// For a match with several people in it: every side whose bit is set in
        /// <paramref name="humanSides"/> (bit 0 is side 0) is left alone.
        /// </summary>
        public static AiDirector ForSides(ScenarioDef scenario, int humanSides, AiLevel level = AiLevel.Medium)
        {
            return new AiDirector(scenario, level, humanSides);
        }

        private AiDirector(ScenarioDef scenario, AiLevel level, int humanSides)
        {
            Level = level;
            int count = 0;
            for (int t = 0; t < scenario.Towns.Length; t++)
            {
                if (scenario.Towns[t].Ai && (humanSides >> scenario.Towns[t].Team & 1) == 0) count++;
            }
            _players = new SimpleAi[count];
            count = 0;
            for (int t = 0; t < scenario.Towns.Length; t++)
            {
                if (scenario.Towns[t].Ai && (humanSides >> scenario.Towns[t].Team & 1) == 0) _players[count++] = new SimpleAi(scenario.Towns[t].Team, level);
            }
        }

        public AiLevel Level { get; }

        public int Count { get { return _players.Length; } }

        public SimpleAi Player(int index)
        {
            return _players[index];
        }

        /// <summary>Call before every tick.</summary>
        public void BeforeTick(Simulation sim)
        {
            for (int p = 0; p < _players.Length; p++) _players[p].Think(sim);
        }
    }
}
