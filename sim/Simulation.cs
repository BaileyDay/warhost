using System;

namespace Warhost.Sim
{
    /// <summary>
    /// The whole game state and the fixed-order tick that advances it.
    ///
    /// Everything outside reads state through the read-only views below and changes it
    /// only by calling <see cref="Enqueue"/>. Same config + scenario + commands always
    /// produces the same state, bit for bit.
    ///
    /// Tick pipeline (PLAN.md 3.4), in this order and no other:
    ///   1. apply commands   2. rebuild spatial grid   3. regiment logic
    ///   4. steering         5. combat                 6. integrate   7. state hash
    /// </summary>
    public sealed partial class Simulation
    {
        public const int MaxTeams = 9;
        /// <summary>Reserved neutral-hostile team index for jungle creeps (Goblins &amp; Shamans).</summary>
        public const byte CreepTeam = 8;

        public readonly SimConfig Config;
        public readonly MapGrid Map;
        public readonly string ScenarioName;
        public readonly int TeamCount;

        private readonly FlowFieldCache _flow;
        private SimRng _rng;
        private int _tick;
        private ulong _lastHash;
        private int _lastHashTick;

        // ---- soldiers: struct of arrays, capacity fixed up front -----------------------
        private readonly int _capacity;
        private int _highWater;                 // indices at or above this have never been used
        private readonly int[] _posX, _posY, _prevX, _prevY, _velX, _velY;
        private readonly int[] _faceX, _faceY;
        private readonly int[] _hp, _attackCooldown;
        private readonly byte[] _team, _unitType;
        private readonly short[] _regiment;
        private readonly bool[] _alive;
        private readonly bool[] _enRoute;       // a reinforcement still walking to its regiment
        private readonly int[] _target;         // nearest enemy seen last tick, or -1
        private readonly int[] _free;           // stack of dead indices
        private int _freeCount;
        private readonly int[] _teamAlive = new int[MaxTeams];
        // Food each side's living soldiers eat. Like the head count it follows from the
        // soldiers themselves (who are hashed), so it is not hashed again.
        private readonly int[] _teamFood = new int[MaxTeams];

        // ---- per-tick scratch (never read across ticks, not hashed) ---------------------
        private readonly int[] _ordinal;        // position in the regiment's index order
        private readonly bool[] _regroupMark;   // scratch for Regroup: this soldier is one of those picked
        private readonly int[] _regroupCount;   // scratch for Regroup: how many picked from each regiment
        private readonly int[] _newVelX, _newVelY, _pushX, _pushY, _newFaceX, _newFaceY;
        private readonly int[] _contactTarget, _contactDist;
        private readonly int[] _buildingTarget;    // enemy building within reach, or -1
        private readonly int[] _damage;

        // ---- regiments ------------------------------------------------------------------
        private readonly Regiment[] _regs;
        private int _regCount;

        // ---- commands ---------------------------------------------------------------------
        private Command[] _pending = new Command[64];
        private int _pendingCount;
        private Command[] _due = new Command[64];

        // Every command queued after the scenario was set up, exactly as queued (with the
        // tick it will really run on). This is what a replay stores. Not hashed.
        private Command[] _log = new Command[64];
        private int _logCount;
        private bool _logging;

        /// <summary>
        /// Told when each step of a tick finishes, so an outside tool can time the
        /// steps. The sim itself never looks at a clock.
        /// </summary>
        public ITickObserver? Observer;

        // ---- deaths and landed blows this tick, for the view's effects. Output only: -----
        // ---- nothing in the sim reads these back, and they are not part of the hash. ----
        private readonly int[] _deathX, _deathY, _deathFromX, _deathFromY;
        private readonly byte[] _deathTeam, _deathUnit;
        private int _deathCount;
        private readonly int[] _hitX, _hitY, _hitFromX, _hitFromY;
        private readonly byte[] _hitUnit;
        private readonly int[] _hitAttacker, _hitVictim, _deathIndex;
        private readonly int[] _lastHitFromX, _lastHitFromY;
        private int _hitCount;
        // Ranged arrow/spear shots fired this tick (output only, for view projectile trails; not hashed).
        private readonly int[] _shotFromX, _shotFromY, _shotToX, _shotToY, _shotTarget;
        private readonly byte[] _shotTeam, _shotUnit;
        private int _shotCount;

        // ---- precomputed per unit type ----------------------------------------------------
        /// <summary>Each soldier row's own place in a crowd, as a point in the unit circle. Raw Fix; fixed for the match.</summary>
        private int[] _homeX = System.Array.Empty<int>(), _homeY = System.Array.Empty<int>();
        private readonly int[] _unitSpeed;
        private readonly int[] _unitMarchSpeed;
        private readonly int _maxUnitSpeed;
        private readonly int _boostedMaxSpeed;      // the fastest any soldier can go, march boost included

        public Simulation(SimConfig config, ScenarioDef scenario)
        {
            Config = config;
            ScenarioName = scenario.Name;
            TeamCount = scenario.TeamCount;
            if (TeamCount < 1 || TeamCount >= MaxTeams) throw new ArgumentException("teamCount must be 1.." + (MaxTeams - 1));
            if (config.Units.Length == 0) throw new ArgumentException("config has no unit types");

            // Town plots are terrain, so they have to be known before the map is made.
            System.Collections.Generic.List<CellRect> hqRects = new System.Collections.Generic.List<CellRect>();
            CellRect[] blocked = LayOutTowns(scenario, hqRects);
            Map = new MapGrid(
                scenario.MapWidth > 0 ? scenario.MapWidth : config.MapWidthUnits,
                scenario.MapHeight > 0 ? scenario.MapHeight : config.MapHeightUnits,
                config.CellSizeUnits, blocked);
            // A flow field costs five bytes a cell. On a very large map keep fewer of them,
            // so the cache stays within about 60 MB whatever the map size.
            int fields = 12000000 / Map.CellCount;
            if (fields < 8) fields = 8;
            if (fields > config.FlowFieldCacheSize) fields = config.FlowFieldCacheSize;
            _flow = new FlowFieldCache(Map, fields);
            _rng = new SimRng(scenario.Seed);

            int n = config.SoldierCapacity;
            _capacity = n;
            _posX = new int[n]; _posY = new int[n];
            _prevX = new int[n]; _prevY = new int[n];
            _velX = new int[n]; _velY = new int[n];
            _faceX = new int[n]; _faceY = new int[n];
            _hp = new int[n]; _attackCooldown = new int[n];
            _team = new byte[n]; _unitType = new byte[n];
            _regiment = new short[n];
            _alive = new bool[n];
            _enRoute = new bool[n];
            _target = new int[n];
            _free = new int[n];
            _ordinal = new int[n];
            _regroupMark = new bool[n];
            _regroupCount = new int[config.RegimentCapacity];
            _newVelX = new int[n]; _newVelY = new int[n];
            _pushX = new int[n]; _pushY = new int[n];
            _newFaceX = new int[n]; _newFaceY = new int[n];
            _contactTarget = new int[n]; _contactDist = new int[n];
            _buildingTarget = new int[n];
            _damage = new int[n];
            _deathX = new int[n]; _deathY = new int[n];
            _deathFromX = new int[n]; _deathFromY = new int[n];
            _deathTeam = new byte[n]; _deathUnit = new byte[n];
            _hitX = new int[n]; _hitY = new int[n];
            _hitFromX = new int[n]; _hitFromY = new int[n];
            _hitUnit = new byte[n];
            _hitAttacker = new int[n]; _hitVictim = new int[n]; _deathIndex = new int[n];
            _lastHitFromX = new int[n]; _lastHitFromY = new int[n];
            _shotFromX = new int[n]; _shotFromY = new int[n];
            _shotToX = new int[n]; _shotToY = new int[n]; _shotTarget = new int[n];
            _shotTeam = new byte[n]; _shotUnit = new byte[n];

            _regs = new Regiment[config.RegimentCapacity];
            InitPaths();

            _unitSpeed = new int[config.Units.Length];
            _unitMarchSpeed = new int[config.Units.Length];
            for (int u = 0; u < config.Units.Length; u++)
            {
                _unitSpeed[u] = config.Units[u].SpeedPerTick;
                _unitMarchSpeed[u] = (int)((long)config.Units[u].SpeedPerTick * config.MarchSpeedFactor / Fix.OneRaw);
                if (_unitSpeed[u] > _maxUnitSpeed) _maxUnitSpeed = _unitSpeed[u];
            }

            _boostedMaxSpeed = (int)((long)_maxUnitSpeed * (config.MarchBoost > Fix.OneRaw ? config.MarchBoost : Fix.OneRaw) / Fix.OneRaw);

            InitGrid();
            FoundTowns(scenario, hqRects);

            _points = new CapturePoint[scenario.MineX.Length];
            for (int m = 0; m < _points.Length; m++)
            {
                // A mine marked on rock is moved to the nearest open ground.
                int cell = Map.NearestOpenCell(scenario.MineX[m].Raw >> Map.CellShift, scenario.MineY[m].Raw >> Map.CellShift);
                _points[m].X = Map.CellCenter(cell % Map.Width);
                _points[m].Y = Map.CellCenter(cell / Map.Width);
                _points[m].Kind = m < scenario.MineIsGoblinCamp.Length && scenario.MineIsGoblinCamp[m]
                    ? CapturePointKind.GoblinCamp
                    : CapturePointKind.Mine;
                _points[m].Owner = -1;
                _points[m].Taker = -1;
                _points[m].CampRegiment = -1;
            }
            InitGoblinCamps();

            for (int r = 0; r < scenario.Regiments.Length; r++) SpawnRegiment(scenario.Regiments[r]);

            for (int o = 0; o < scenario.Orders.Length; o++)
            {
                ScenarioOrder order = scenario.Orders[o];
                if (order.Regiment < 0 || order.Regiment >= _regCount) continue;
                Command c = default;
                c.Tick = order.Tick < 1 ? 1 : order.Tick;
                c.Player = _regs[order.Regiment].Team;
                c.Sequence = o;
                c.Type = order.Type;
                c.Regiment = (short)order.Regiment;
                c.X = order.X.Raw;
                c.Y = order.Y.Raw;
                c.Formation = order.Formation;
                Enqueue(c);
            }

            // Fill the derived regiment fields so the view has something sensible to draw
            // before the first tick.
            RebuildGrid();
            UpdateRegimentStats();
            _lastHash = ComputeHash();

            // The scenario's own scripted orders are part of the scenario, not of a
            // recording: only what is queued from here on is logged.
            _logging = true;
        }

        // ---- read-only views ----------------------------------------------------------------

        public int CurrentTick { get { return _tick; } }
        /// <summary>Soldier indices below this may be alive. Check <see cref="Alive"/>.</summary>
        public int HighWater { get { return _highWater; } }
        public int Capacity { get { return _capacity; } }
        public ulong LastHash { get { return _lastHash; } }
        public int LastHashTick { get { return _lastHashTick; } }
        public int RegimentCount { get { return _regCount; } }
        public int FlowFieldBuilds { get { return _flow.BuildCount; } }

        public ReadOnlySpan<int> PosX { get { return _posX; } }
        public ReadOnlySpan<int> PosY { get { return _posY; } }
        public ReadOnlySpan<int> PrevX { get { return _prevX; } }
        public ReadOnlySpan<int> PrevY { get { return _prevY; } }
        public ReadOnlySpan<int> VelX { get { return _velX; } }
        public ReadOnlySpan<int> VelY { get { return _velY; } }
        public ReadOnlySpan<int> FaceX { get { return _faceX; } }
        public ReadOnlySpan<int> FaceY { get { return _faceY; } }
        public ReadOnlySpan<int> Hp { get { return _hp; } }
        public ReadOnlySpan<int> AttackCooldown { get { return _attackCooldown; } }
        public ReadOnlySpan<byte> Team { get { return _team; } }
        public ReadOnlySpan<byte> UnitType { get { return _unitType; } }
        public ReadOnlySpan<short> RegimentOf { get { return _regiment; } }
        public ReadOnlySpan<bool> Alive { get { return _alive; } }
        /// <summary>True for a reinforcement that has not yet reached its regiment.</summary>
        public ReadOnlySpan<bool> EnRoute { get { return _enRoute; } }
        public ReadOnlySpan<Regiment> Regiments { get { return new ReadOnlySpan<Regiment>(_regs, 0, _regCount); } }

        /// <summary>Every command queued since the scenario started, in the order queued. What a replay needs.</summary>
        public ReadOnlySpan<Command> CommandLog { get { return new ReadOnlySpan<Command>(_log, 0, _logCount); } }

        public int DeathCount { get { return _deathCount; } }
        public ReadOnlySpan<int> DeathX { get { return _deathX; } }
        public ReadOnlySpan<int> DeathY { get { return _deathY; } }
        public ReadOnlySpan<int> DeathFromX { get { return _deathFromX; } }
        public ReadOnlySpan<int> DeathFromY { get { return _deathFromY; } }
        public ReadOnlySpan<byte> DeathTeam { get { return _deathTeam; } }
        public ReadOnlySpan<byte> DeathUnit { get { return _deathUnit; } }
        /// <summary>
        /// Which soldier it was (its row in the soldier arrays). The row may already have
        /// been handed to a new recruit by the time the view reads this: use it only to
        /// look up what the view itself was keeping about the one who died.
        /// </summary>
        public ReadOnlySpan<int> DeathIndex { get { return _deathIndex; } }

        /// <summary>Blows that landed this tick. At most one per soldier, so never more than Capacity.</summary>
        public int HitCount { get { return _hitCount; } }
        /// <summary>Where the soldier who was struck stood.</summary>
        public ReadOnlySpan<int> HitX { get { return _hitX; } }
        public ReadOnlySpan<int> HitY { get { return _hitY; } }
        public ReadOnlySpan<byte> HitUnit { get { return _hitUnit; } }
        /// <summary>Who struck the blow and who took it (rows in the soldier arrays). The victim may be dead by now.</summary>
        public ReadOnlySpan<int> HitAttacker { get { return _hitAttacker; } }
        public ReadOnlySpan<int> HitVictim { get { return _hitVictim; } }
        /// <summary>Vector from the attacker to the victim (not unit length): the way the blow travelled.</summary>
        public ReadOnlySpan<int> HitFromX { get { return _hitFromX; } }
        public ReadOnlySpan<int> HitFromY { get { return _hitFromY; } }

        /// <summary>Ranged arrows fired this tick. Output-only, cleared each tick.</summary>
        public int ShotCount { get { return _shotCount; } }
        public ReadOnlySpan<int> ShotFromX { get { return _shotFromX; } }
        public ReadOnlySpan<int> ShotFromY { get { return _shotFromY; } }
        public ReadOnlySpan<int> ShotToX { get { return _shotToX; } }
        public ReadOnlySpan<int> ShotToY { get { return _shotToY; } }
        public ReadOnlySpan<byte> ShotTeam { get { return _shotTeam; } }
        public ReadOnlySpan<byte> ShotUnit { get { return _shotUnit; } }
        /// <summary>Soldier index targeted by each shot, or -1 for a building.</summary>
        public ReadOnlySpan<int> ShotTarget { get { return _shotTarget; } }

        public int AliveCount(int team)
        {
            return team >= 0 && team < MaxTeams ? _teamAlive[team] : 0;
        }

        public int TotalAlive
        {
            get
            {
                int total = 0;
                for (int t = 0; t < TeamCount; t++) total += _teamAlive[t];
                return total;
            }
        }

        /// <summary>World position of a soldier's formation slot, raw Fix. For debug drawing.</summary>
        public void GetSlot(int soldier, out int x, out int y)
        {
            if (Config.FormationStyle == FormationStyle.Fluid) ShapePoint(ref _regs[_regiment[soldier]], _posX[soldier], _posY[soldier], out x, out y);
            else SlotPosition(ref _regs[_regiment[soldier]], _ordinal[soldier], out x, out y);
        }

        // ---- commands -------------------------------------------------------------------------

        /// <summary>
        /// Queues a command. It runs at the start of tick <see cref="Command.Tick"/>, or
        /// the next tick if that one has already passed.
        /// </summary>
        public void Enqueue(Command command)
        {
            if (command.Tick <= _tick) command.Tick = _tick + 1;
            if (_pendingCount == _pending.Length) Array.Resize(ref _pending, _pendingCount * 2);
            _pending[_pendingCount++] = command;

            if (_logging)
            {
                if (_logCount == _log.Length) Array.Resize(ref _log, _logCount * 2);
                _log[_logCount++] = command;
            }
        }

        /// <summary>
        /// Queues a command only if its tick is still to come, and says whether it did.
        /// For an online match: there a command that turns up after its tick has run must
        /// not be quietly moved to the next one, as <see cref="Enqueue"/> does, because the
        /// other machines ran it on time and the two would no longer agree.
        /// </summary>
        public bool TryEnqueue(Command command)
        {
            if (command.Tick <= _tick) return false;
            Enqueue(command);
            return true;
        }

        // ---- tick -----------------------------------------------------------------------------

        public void Tick()
        {
            _tick++;
            _deathCount = 0;
            _hitCount = 0;
            _shotCount = 0;

            ITickObserver? observer = Observer;
            ApplyCommands();
            observer?.PhaseDone(TickPhase.Commands);
            RebuildGrid();
            observer?.PhaseDone(TickPhase.Grid);
            UpdateRegiments();
            observer?.PhaseDone(TickPhase.Regiments);
            Steer();
            observer?.PhaseDone(TickPhase.Steering);
            Combat();
            observer?.PhaseDone(TickPhase.Combat);
            Integrate();
            observer?.PhaseDone(TickPhase.Integrate);
            Economy();
            observer?.PhaseDone(TickPhase.Economy);

            if (_tick % Config.HashInterval == 0)
            {
                _lastHash = ComputeHash();
                _lastHashTick = _tick;
            }
            observer?.PhaseDone(TickPhase.Hash);
        }

        private void ApplyCommands()
        {
            int dueCount = 0;
            int kept = 0;
            for (int i = 0; i < _pendingCount; i++)
            {
                if (_pending[i].Tick == _tick)
                {
                    if (dueCount == _due.Length) Array.Resize(ref _due, dueCount * 2);
                    _due[dueCount++] = _pending[i];
                }
                else
                {
                    _pending[kept++] = _pending[i];
                }
            }
            _pendingCount = kept;

            // Insertion sort by (player, sequence). All due commands share the same tick.
            for (int i = 1; i < dueCount; i++)
            {
                Command c = _due[i];
                int j = i - 1;
                while (j >= 0 && (_due[j].Player > c.Player || (_due[j].Player == c.Player && _due[j].Sequence > c.Sequence)))
                {
                    _due[j + 1] = _due[j];
                    j--;
                }
                _due[j + 1] = c;
            }

            for (int i = 0; i < dueCount; i++) Apply(ref _due[i]);
        }

        private void Apply(ref Command c)
        {
            // Only a real side gives orders. Without this a command naming the goblins'
            // team as its player would pass the "your own regiment" check below.
            if (c.Player >= TeamCount) return;
            if (c.Type >= CommandType.Build && c.Type != CommandType.Guard)
            {
                ApplyEconomyCommand(ref c);
                return;
            }
            if (c.Soldiers != null)
            {
                // An order to soldiers picked by hand: gather them into one group first,
                // then the order is an ordinary one to that group.
                if (c.Type != CommandType.Move && c.Type != CommandType.AttackMove
                    && c.Type != CommandType.Hold && c.Type != CommandType.Guard) return;
                int group = Regroup(c.Player, c.Soldiers);
                if (group < 0) return;
                c.Regiment = (short)group;
            }
            if (c.Regiment < 0 || c.Regiment >= _regCount) return;
            ref Regiment reg = ref _regs[c.Regiment];
            if (!reg.Alive) return;
            if (reg.Team != c.Player) return;          // a player may only order its own regiments

            switch (c.Type)
            {
                case CommandType.Move:
                case CommandType.AttackMove:
                {
                    bool attack = c.Type == CommandType.AttackMove;
                    // "Do this next": if it is busy, the order waits its turn. If it is
                    // standing idle, next is now.
                    bool busy = !reg.Arrived || reg.QueueCount > 0;
                    if (c.Queued && busy)
                    {
                        QueueOrder(c.Regiment, c.X, c.Y, attack);
                        break;
                    }
                    reg.QueueCount = 0;         // a plain order replaces everything it was going to do
                    SendTo(ref reg, c.X, c.Y, attack);
                    break;
                }
                case CommandType.Hold:
                    reg.QueueCount = 0;
                    reg.TargetX = reg.AnchorX;
                    reg.TargetY = reg.AnchorY;
                    reg.TargetCell = Map.CellIndexOf(reg.AnchorX, reg.AnchorY);
                    reg.GoalX = reg.AnchorX;
                    reg.GoalY = reg.AnchorY;
                    reg.Pursuing = false;
                    reg.Arrived = true;
                    reg.WayCount = 0;
                    reg.WayIndex = 0;
                    reg.Mode = RegimentMode.Hold;
                    break;
                case CommandType.Guard:
                    reg.QueueCount = 0;
                    reg.TargetX = reg.AnchorX;
                    reg.TargetY = reg.AnchorY;
                    reg.TargetCell = Map.CellIndexOf(reg.AnchorX, reg.AnchorY);
                    reg.GoalX = reg.AnchorX;
                    reg.GoalY = reg.AnchorY;
                    reg.Pursuing = false;
                    reg.Arrived = true;
                    reg.WayCount = 0;
                    reg.WayIndex = 0;
                    reg.Mode = RegimentMode.AttackMove;
                    break;
                case CommandType.SetFormation:
                    if (c.Formation != reg.Formation)
                    {
                        reg.Formation = c.Formation;
                        reg.Reversed = false;
                    }
                    break;
            }
        }

        // ---- spawning ---------------------------------------------------------------------------

        private void SpawnRegiment(RegimentSpawn spawn)
        {
            int unit = Config.FindUnit(spawn.Unit);
            if (unit < 0) throw new ArgumentException("unknown unit type '" + spawn.Unit + "'");
            if (spawn.Team >= TeamCount) throw new ArgumentException("regiment team " + spawn.Team + " out of range");

            int id = CreateRegiment(spawn.Team, (byte)unit, spawn.X.Raw, spawn.Y.Raw, spawn.FaceX.Raw, spawn.FaceY.Raw,
                spawn.Formation, spawn.Mode == RegimentMode.Move ? RegimentMode.Hold : spawn.Mode);
            if (id < 0) throw new InvalidOperationException("regiment capacity exceeded");

            ref Regiment reg = ref _regs[id];
            reg.Count = spawn.Count;
            FormationLayout.Dimensions(reg.Formation, reg.Count, Config.WideRanks, Config.DeepFiles,
                out reg.Columns, out reg.Rows);

            int radius = Config.SoldierRadius;
            // In a fluid formation nobody stands exactly on a grid point: start them a
            // little off, and they settle into an uneven but evenly spread mass.
            int scatter = Config.FormationStyle == FormationStyle.Fluid ? Config.SlotSpacing * 2 / 5 : 0;
            for (int k = 0; k < spawn.Count; k++)
            {
                SlotPosition(ref reg, k, out int x, out int y);
                if (scatter > 0)
                {
                    x += _rng.NextInt(2 * scatter + 1) - scatter;
                    y += _rng.NextInt(2 * scatter + 1) - scatter;
                }
                x = Clamp(x, radius, Map.WidthRaw - radius);
                y = Clamp(y, radius, Map.HeightRaw - radius);
                // Never start a soldier inside terrain: fall back to its exact slot.
                if (scatter > 0 && Map.IsBlockedCell(x >> Map.CellShift, y >> Map.CellShift))
                {
                    SlotPosition(ref reg, k, out x, out y);
                    x = Clamp(x, radius, Map.WidthRaw - radius);
                    y = Clamp(y, radius, Map.HeightRaw - radius);
                }
                AddSoldier(id, x, y);
            }
        }

        /// <summary>
        /// Starts an empty regiment standing at a point. Reuses the slot of a regiment
        /// that has been wiped out, lowest first, before taking a new one. Returns -1 if
        /// there is no room.
        /// </summary>
        private int CreateRegiment(byte team, byte unit, int x, int y, int faceX, int faceY, Formation formation, RegimentMode mode)
        {
            int id = -1;
            for (int r = 0; r < _regCount && id < 0; r++)
            {
                if (!_regs[r].Alive) id = r;
            }
            if (id < 0)
            {
                if (_regCount >= _regs.Length) return -1;
                id = _regCount++;
            }

            ref Regiment reg = ref _regs[id];
            reg = default;
            reg.Alive = true;
            reg.Team = team;
            reg.UnitType = unit;
            reg.Formation = formation;
            reg.Mode = mode;
            reg.Arrived = true;
            int radius = Config.SoldierRadius;
            reg.AnchorX = Clamp(x, radius, Map.WidthRaw - radius);
            reg.AnchorY = Clamp(y, radius, Map.HeightRaw - radius);
            Fix.Normalize(Fix.FromRaw(faceX), Fix.FromRaw(faceY), out Fix fx, out Fix fy);
            if (fx.Raw == 0 && fy.Raw == 0) fx = Fix.One;
            reg.FaceX = fx.Raw;
            reg.FaceY = fy.Raw;
            reg.WantFaceX = fx.Raw;
            reg.WantFaceY = fy.Raw;
            reg.TargetX = reg.AnchorX;
            reg.TargetY = reg.AnchorY;
            reg.TargetCell = Map.CellIndexOf(reg.AnchorX, reg.AnchorY);
            reg.GoalX = reg.AnchorX;
            reg.GoalY = reg.AnchorY;
            reg.CentroidX = reg.AnchorX;
            reg.CentroidY = reg.AnchorY;
            reg.MinX = reg.MaxX = reg.AnchorX;
            reg.MinY = reg.MaxY = reg.AnchorY;
            reg.Columns = 1;
            return id;
        }

        /// <summary>Puts one fresh soldier of the regiment's kind (or an explicit unit type) at a point. Returns its index.</summary>
        private int AddSoldier(int regiment, int x, int y, int unitTypeOverride = -1)
        {
            ref Regiment reg = ref _regs[regiment];
            byte unitType = unitTypeOverride >= 0 ? (byte)unitTypeOverride : reg.UnitType;
            UnitStats stats = Config.Units[unitType];
            int i = AllocateSoldier();
            _posX[i] = x; _posY[i] = y;
            _prevX[i] = x; _prevY[i] = y;
            _velX[i] = 0; _velY[i] = 0;
            _faceX[i] = reg.FaceX; _faceY[i] = reg.FaceY;
            _hp[i] = stats.MaxHp;
            // Stagger the first swing so a whole line does not strike on the same tick.
            _attackCooldown[i] = _rng.NextInt(stats.CooldownTicks);
            _team[i] = reg.Team;
            _unitType[i] = unitType;
            _regiment[i] = (short)regiment;
            _target[i] = -1;
            _enRoute[i] = false;
            _alive[i] = true;
            _teamAlive[reg.Team]++;
            _teamFood[reg.Team] += stats.Food;
            return i;
        }

        /// <summary>Deterministic slot reuse: most recently freed index first, else a new one.</summary>
        private int AllocateSoldier()
        {
            if (_freeCount > 0) return _free[--_freeCount];
            if (_highWater >= _capacity) throw new InvalidOperationException("soldier capacity exceeded");
            return _highWater++;
        }

        /// <summary>
        /// Gathers a player's hand-picked soldiers into one group and returns it, or -1.
        ///
        /// If one of the regiments they come from is wholly among them, that regiment is
        /// kept and the others join it (so selecting two whole groups and ordering them
        /// merges the two). Otherwise they leave their regiments and form a new one, a
        /// loose mob standing where they are. A regiment left with nobody is struck off
        /// in the ordinary way on the next count. Soldiers in the list that are dead, or
        /// not this player's, are passed over; a row can have been handed to someone else
        /// between the click and the order.
        /// </summary>
        private int Regroup(byte team, int[] soldiers)
        {
            for (int r = 0; r < _regCount; r++) _regroupCount[r] = 0;

            // Mark who is really coming, and count them by the regiment they are in now.
            int coming = 0, firstSoldier = -1;
            long sumX = 0, sumY = 0;
            for (int k = 0; k < soldiers.Length; k++)
            {
                int i = soldiers[k];
                if (i < 0 || i >= _highWater || !_alive[i] || _team[i] != team || _regroupMark[i]) continue;
                _regroupMark[i] = true;
                _regroupCount[_regiment[i]]++;
                sumX += _posX[i];
                sumY += _posY[i];
                if (firstSoldier < 0 || i < firstSoldier) firstSoldier = i;
                coming++;
            }
            if (coming == 0) return -1;

            // A regiment all of whose soldiers are coming: the biggest such is kept (lowest number on a tie).
            int keep = -1;
            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                if (!reg.Alive || reg.Team != team || _regroupCount[r] == 0) continue;
                if (_regroupCount[r] != reg.Count + reg.EnRoute) continue;
                if (keep < 0 || _regroupCount[r] > _regroupCount[keep]) keep = r;
            }

            if (keep < 0)
            {
                int cx = (int)(sumX / coming), cy = (int)(sumY / coming);
                // Not on a wall: a crowd's middle can fall inside one.
                int cell = Map.CellIndexOf(cx, cy);
                if (Map.IsBlockedIndex(cell))
                {
                    cell = Map.NearestOpenCell(cx >> Map.CellShift, cy >> Map.CellShift);
                    if (cell >= 0)
                    {
                        cx = Map.CellCenter(cell % Map.Width);
                        cy = Map.CellCenter(cell / Map.Width);
                    }
                }
                ref Regiment from = ref _regs[_regiment[firstSoldier]];
                keep = CreateRegiment(team, _unitType[firstSoldier], cx, cy, from.FaceX, from.FaceY, Formation.Mob, RegimentMode.Hold);
            }

            for (int k = 0; k < soldiers.Length; k++)
            {
                int i = soldiers[k];
                if (i < 0 || i >= _highWater || !_regroupMark[i]) continue;
                _regroupMark[i] = false;
                if (keep >= 0)
                {
                    _regiment[i] = (short)keep;
                    _enRoute[i] = false;        // a reinforcement picked up on its way is simply in the new group
                }
            }
            if (keep >= 0)
            {
                // The counts are stale until the next tick's tally: set the one that
                // matters now, so the order that follows sees a regiment with soldiers in it.
                _regs[keep].Count = coming;
                _regs[keep].EnRoute = 0;
            }
            return keep;
        }

        private void Kill(int i)
        {
            _alive[i] = false;
            _teamAlive[_team[i]]--;
            _teamFood[_team[i]] -= Config.Units[_unitType[i]].Food;
            _free[_freeCount++] = i;
            _deathX[_deathCount] = _posX[i];
            _deathY[_deathCount] = _posY[i];
            _deathFromX[_deathCount] = _lastHitFromX[i];
            _deathFromY[_deathCount] = _lastHitFromY[i];
            _deathTeam[_deathCount] = _team[i];
            _deathUnit[_deathCount] = _unitType[i];
            _deathIndex[_deathCount] = i;
            _deathCount++;
        }

        // ---- state hash -------------------------------------------------------------------------

        /// <summary>FNV-1a (64-bit) over the simulation state that carries from one tick to the next.</summary>
        public ulong ComputeHash()
        {
            ulong h = 14695981039346656037UL;
            h = HashInt(h, _tick);
            h = HashInt(h, (int)(_rng.State >> 32));
            h = HashInt(h, (int)_rng.State);
            h = HashInt(h, _highWater);
            h = HashInt(h, _freeCount);
            for (int i = 0; i < _freeCount; i++) h = HashInt(h, _free[i]);

            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i])
                {
                    h = HashInt(h, -1);
                    continue;
                }
                h = HashInt(h, _posX[i]); h = HashInt(h, _posY[i]);
                h = HashInt(h, _prevX[i]); h = HashInt(h, _prevY[i]);
                h = HashInt(h, _velX[i]); h = HashInt(h, _velY[i]);
                h = HashInt(h, _faceX[i]); h = HashInt(h, _faceY[i]);
                h = HashInt(h, _hp[i]); h = HashInt(h, _attackCooldown[i]);
                h = HashInt(h, _team[i] | (_unitType[i] << 8) | (_regiment[i] << 16) | (_enRoute[i] ? 1 << 4 : 0));
                h = HashInt(h, _target[i]);
            }

            h = HashInt(h, _regCount);
            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                h = HashInt(h, (reg.Alive ? 1 : 0) | (reg.Arrived ? 2 : 0) | (reg.Reversed ? 4 : 0)
                    | (reg.Team << 8) | (reg.UnitType << 12) | ((int)reg.Formation << 16) | ((int)reg.Mode << 20));
                h = HashInt(h, reg.AnchorX); h = HashInt(h, reg.AnchorY);
                h = HashInt(h, reg.FaceX); h = HashInt(h, reg.FaceY);
                h = HashInt(h, reg.WantFaceX); h = HashInt(h, reg.WantFaceY);
                h = HashInt(h, reg.TargetX); h = HashInt(h, reg.TargetY);
                h = HashInt(h, reg.TargetCell);
                h = HashInt(h, reg.WayCount | (reg.WayIndex << 8) | (reg.WaitTicks << 16));
                h = HashInt(h, reg.WidthColumns);
                h = HashInt(h, reg.Side);
                h = HashInt(h, reg.Trail);
                h = HashInt(h, reg.GoalX);
                h = HashInt(h, reg.GoalY);
                h = HashInt(h, reg.Pursuing ? 1 : 0);
                h = HashInt(h, reg.QueueCount);
                for (int q = 0; q < reg.QueueCount; q++)
                {
                    h = HashInt(h, _queueX[r * MaxQueued + q]);
                    h = HashInt(h, _queueY[r * MaxQueued + q]);
                    h = HashInt(h, _queueAttack[r * MaxQueued + q] ? 1 : 0);
                }
                for (int w = reg.WayIndex; w < reg.WayCount; w++)
                {
                    h = HashInt(h, _wayX[r * MaxWaypoints + w]);
                    h = HashInt(h, _wayY[r * MaxWaypoints + w]);
                }
                h = HashInt(h, reg.EngagedCount);
                h = HashInt(h, reg.FocusX); h = HashInt(h, reg.FocusY);
            }

            h = HashEconomy(h);

            // Commands still waiting for their tick are deliberately left out. They are not
            // state yet, and two machines in step can hold different waiting lists at the
            // same tick (an order for tick 500 may reach one at tick 480 and the other at
            // 490). A replay likewise queues everything up front. Once a command runs, its
            // effect is in the state above, and any disagreement shows up there.
            return h;
        }

        private static ulong HashInt(ulong h, int value)
        {
            const ulong Prime = 1099511628211UL;
            uint v = (uint)value;
            h = (h ^ (v & 0xFF)) * Prime;
            h = (h ^ ((v >> 8) & 0xFF)) * Prime;
            h = (h ^ ((v >> 16) & 0xFF)) * Prime;
            h = (h ^ (v >> 24)) * Prime;
            return h;
        }

        // ---- small integer helpers ----------------------------------------------------------------

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int Isqrt(long value)
        {
            return (int)Fix.SqrtFloor((ulong)value);
        }
    }
}
