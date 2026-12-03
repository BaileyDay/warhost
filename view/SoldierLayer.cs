using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Draws every soldier with one MultiMesh per team (no node per soldier), plus
    /// per-faction ballistic tumbling deaths that settle permanently onto the battlefield.
    /// Reads sim state, never writes it.
    /// </summary>
    public partial class SoldierLayer : Node3D
    {
        private const int FloatsPerInstance = 16;       // 12 for the 3D transform, 4 for custom data
        private const int FirstBodyCapacity = 1024;
        private const int MaxActiveFalls = 512;

        private static readonly string[] TeamUnitPaths =
        {
            "res://assets/units/human_peasant.gltf",
            "res://assets/units/orc.gltf",
            "res://assets/units/elf.gltf",
            "res://assets/units/human_archer.glb",
            "res://assets/units/orc_archer.glb",
            "res://assets/units/elf_archer.glb",
        };

        // Attack animation durations (seconds) per model: Human, Orc, Elf, HumanArcher, OrcArcher, ElfArcher.
        private static readonly float[] AttackDurations = { 0.36f, 0.50f, 0.24f, 0.34f, 0.42f, 0.28f };

        /// <summary>When off, the fallen are hidden. They are still recorded, so turning it back on shows them all.</summary>
        public bool ShowDeathMarks = true;

        /// <summary>Optional real-physics articulated ragdoll layer for nearby kills.</summary>
        public RagdollLayer? Ragdolls;

        /// <summary>The soldier models, in batch order: what the ragdolls are made from.</summary>
        internal Mesh[] UnitMeshes { get { return _unitMeshes; } }

        private MultiMesh[] _teamMeshes = System.Array.Empty<MultiMesh>();
        private float[][] _teamBuffers = System.Array.Empty<float[]>();

        // View-only per-soldier combat animation state (keyed by sim soldier index).
        private int[] _prevCooldown = System.Array.Empty<int>();
        private int[] _prevHp = System.Array.Empty<int>();
        private float[] _atkTimer = System.Array.Empty<float>();
        private byte[] _atkVariant = System.Array.Empty<byte>();
        private uint[] _atkCount = System.Array.Empty<uint>();
        private float[] _hitFlashTimer = System.Array.Empty<float>();
        private int _lastSeenTick = -1;

        // How much blood each soldier is wearing, 0 to 1: red (humans' and elves') and the
        // orcs' green kept apart. It builds up from blows landed, blows taken and standing
        // in the spray of someone else's, never washes off, and goes with the body when
        // the soldier falls. View only.
        private float[] _bloodRed = System.Array.Empty<float>();
        private float[] _bloodGreen = System.Array.Empty<float>();
        private const int BloodLevels = 15;
        // Tuned down after the first try turned a whole melee solid red within seconds: a
        // soldier in a press is near several blows a second, so the spray has to be slight.
        private const float BloodPerBlowLanded = 0.035f;
        private const float BloodPerBlowTaken = 0.05f;
        private const float BloodPerKill = 0.08f;
        private const float BloodSprayed = 0.006f;          // on a bystander right in the spray of a blow
        private const float BloodSprayedByKill = 0.025f;
        private const float SprayReach = 1.8f;

        // A throwaway grid of who stands where, rebuilt on ticks with blows, to find the bystanders.
        private const int BucketCount = 16384;
        private readonly int[] _bucketHead = new int[BucketCount];
        private int[] _bucketNext = System.Array.Empty<int>();

        // Per-unit static settled corpses (Humans, Orcs, Elves + their Archers).
        private const int FactionMeshCount = 6;
        private Mesh[] _unitMeshes = new Mesh[FactionMeshCount];
        private MultiMesh[] _bodyMeshes = new MultiMesh[FactionMeshCount];
        private float[][] _bodyBuffers = new float[FactionMeshCount][];
        private int[] _bodyCapacities = new int[FactionMeshCount];
        private int[] _bodyCounts = new int[FactionMeshCount];

        // A body on its way down. Soldiers are batched meshes with no skeleton, so this is
        // a ragdoll by other means: the body topples about its feet like something with no
        // strength left in it (it speeds up as it goes over, thumps, settles), while the
        // shader lets the legs, waist, head and weapon arm go slack by amounts picked per
        // body. Every one ends up lying differently.
        private struct ActiveFall
        {
            public bool Active;
            public int Unit;
            public int Team;
            public Vector3 Feet;            // where it was standing; slides a little
            public Vector3 Slide;           // ground velocity from the blow
            public Vector3 FallDir;         // which way it goes over (unit, horizontal)
            public Vector3 Facing;          // which way it was facing (unit, horizontal)
            public float Tilt;              // 0 upright, quarter turn = flat
            public float TiltSpeed;
            public float Twist;             // roll about its own length, reached as it lands
            public float Limp;              // 0..1, how far the limbs have gone slack
            public int Pose;                // 0..255, picks this body's slack pose in the shader
            public float BloodRed, BloodGreen;  // what he was wearing when he fell
            public int Pattern;             // his splatter pattern, so it does not change as he dies
            public float Lift;              // a hair of extra height so piled bodies do not flicker
            public bool Thumped;
            public float Age;
        }

        private readonly ActiveFall[] _falls = new ActiveFall[MaxActiveFalls];
        private MultiMesh[] _fallMeshes = new MultiMesh[FactionMeshCount];
        private float[][] _fallBuffers = new float[FactionMeshCount][];
        private readonly System.Random _rng = new System.Random(19);

        public int BodyCount
        {
            get
            {
                int total = 0;
                for (int u = 0; u < _bodyCounts.Length; u++) total += _bodyCounts[u];
                for (int i = 0; i < _falls.Length; i++) if (_falls[i].Active) total++;
                if (Ragdolls != null) total += Ragdolls.BodyCount;
                return total;
            }
        }

        private Mesh _fallbackMesh = null!;
        private Shader _shader = null!;
        private ShaderMaterial _bodyMaterial = null!;
        private Aabb _bounds;

        public void Build(int teamCount, float mapWidth, float mapHeight)
        {
            foreach (Node child in GetChildren()) child.QueueFree();

            _prevCooldown = System.Array.Empty<int>();
            _prevHp = System.Array.Empty<int>();
            _atkTimer = System.Array.Empty<float>();
            _atkVariant = System.Array.Empty<byte>();
            _atkCount = System.Array.Empty<uint>();
            _hitFlashTimer = System.Array.Empty<float>();
            _bloodRed = System.Array.Empty<float>();
            _bloodGreen = System.Array.Empty<float>();
            _bucketNext = System.Array.Empty<int>();
            _lastSeenTick = -1;
            for (int i = 0; i < _falls.Length; i++) _falls[i].Active = false;

            _fallbackMesh = MeshFactory.Soldier();
            _shader = GD.Load<Shader>("res://view/shaders/soldier.gdshader");
            _bodyMaterial = new ShaderMaterial { Shader = _shader };
            _bodyMaterial.SetShaderParameter("idle_style", 0);
            _bodyMaterial.SetShaderParameter("blood_coded", true);
            _bodyMaterial.SetShaderParameter("ragdoll", true);      // the fallen go slack: see the shader

            _bounds = new Aabb(new Vector3(-10f, -2f, -10f), new Vector3(mapWidth + 20f, 12f, mapHeight + 20f));

            for (int u = 0; u < FactionMeshCount; u++)
            {
                _unitMeshes[u] = LoadUnitMesh(TeamUnitPaths[u]) ?? _fallbackMesh;

                _bodyCapacities[u] = FirstBodyCapacity;
                _bodyBuffers[u] = new float[FirstBodyCapacity * FloatsPerInstance];
                _bodyCounts[u] = 0;
                _bodyMeshes[u] = NewMesh(FirstBodyCapacity, _unitMeshes[u]);
                _bodyMeshes[u].VisibleInstanceCount = 0;
                AddChild(new MultiMeshInstance3D
                {
                    Multimesh = _bodyMeshes[u],
                    MaterialOverride = _bodyMaterial,
                    Name = "Bodies" + u,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });

                _fallBuffers[u] = new float[MaxActiveFalls * FloatsPerInstance];
                _fallMeshes[u] = NewMesh(MaxActiveFalls, _unitMeshes[u]);
                _fallMeshes[u].VisibleInstanceCount = 0;
                AddChild(new MultiMeshInstance3D
                {
                    Multimesh = _fallMeshes[u],
                    MaterialOverride = _bodyMaterial,
                    Name = "FallingBodies" + u,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                });
            }

            // The living: one batch per faction, not per side. What a soldier looks like and
            // how it moves comes from its unit type; which side it is on is only its colour,
            // which every instance carries for itself. (Batching by side number drew side
            // two as orcs whatever it was, and sides four and up as the placeholder shape.)
            _unitModel = System.Array.Empty<int>();
            _teamMeshes = new MultiMesh[FactionMeshCount];
            _teamBuffers = new float[FactionMeshCount][];
            for (int u = 0; u < FactionMeshCount; u++)
            {
                ShaderMaterial material = new ShaderMaterial { Shader = _shader };
                material.SetShaderParameter("idle_style", (u % 3) + 1);
                material.SetShaderParameter("blood_coded", true);

                _teamMeshes[u] = NewMesh(1024, _unitMeshes[u]);
                _teamBuffers[u] = new float[1024 * FloatsPerInstance];
                AddChild(new MultiMeshInstance3D { Multimesh = _teamMeshes[u], MaterialOverride = material, Name = "Living" + u });
            }
        }

        // Which of the three models each unit type in the data is drawn with.
        private int[] _unitModel = System.Array.Empty<int>();

        private int ModelOf(Simulation sim, int unitType)
        {
            if (_unitModel.Length != sim.Config.Units.Length)
            {
                UnitStats[] units = sim.Config.Units;
                _unitModel = new int[units.Length];
                for (int u = 0; u < units.Length; u++)
                {
                    _unitModel[u] = units[u].Name switch
                    {
                        "orc" => 1,
                        "elf" => 2,
                        "human_archer" => 3,
                        "orc_archer" => 4,
                        "elf_archer" => 5,
                        _ => 0,
                    };
                }
            }
            return unitType < _unitModel.Length ? _unitModel[unitType] : 0;
        }

        private static Mesh? LoadUnitMesh(string scenePath)
        {
            if (!ResourceLoader.Exists(scenePath)) return null;
            PackedScene? packed = GD.Load<PackedScene>(scenePath);
            if (packed == null) return null;
            Node root = packed.Instantiate();
            Mesh? found = FindFirstMesh(root);
            root.Free();
            return found;
        }

        private static Mesh? FindFirstMesh(Node node)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null) return mi.Mesh;
            foreach (Node child in node.GetChildren())
            {
                Mesh? found = FindFirstMesh(child);
                if (found != null) return found;
            }
            return null;
        }

        private MultiMesh NewMesh(int instances, Mesh mesh)
        {
            return new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                Mesh = mesh,
                InstanceCount = instances,
                CustomAabb = _bounds,
            };
        }

        /// <summary>
        /// Packs shade, selection, moving, hit-flash, attack variant (0..2) and progress (0..1) into one exact float.
        /// The fallen reuse the last two: the variant carries their pose number (0..255) and the progress how limp they are.
        /// </summary>
        public static float PackCustomA(float shade, bool selected, bool moving, bool hitFlash, int atkVariant, float atkProgress)
        {
            int shadeQ = Mathf.Clamp((int)(shade * 63f + 0.5f), 0, 63);
            int atkQ = Mathf.Clamp((int)(atkProgress * 63f + 0.5f), 0, 63);
            int flags = (selected ? 1 : 0) + (moving ? 2 : 0) + (hitFlash ? 4 : 0) + (atkVariant * 8);
            return flags * 4096f + atkQ * 64f + shadeQ;
        }

        private void EnsureAnimCapacity(int highWater)
        {
            if (_prevCooldown.Length >= highWater) return;
            int cap = _prevCooldown.Length == 0 ? 1024 : _prevCooldown.Length;
            while (cap < highWater) cap *= 2;
            System.Array.Resize(ref _prevCooldown, cap);
            System.Array.Resize(ref _prevHp, cap);
            System.Array.Resize(ref _atkTimer, cap);
            System.Array.Resize(ref _atkVariant, cap);
            System.Array.Resize(ref _atkCount, cap);
            System.Array.Resize(ref _hitFlashTimer, cap);
            System.Array.Resize(ref _bloodRed, cap);
            System.Array.Resize(ref _bloodGreen, cap);
            System.Array.Resize(ref _bucketNext, cap);
        }

        private static int BucketOf(int cellX, int cellY)
        {
            return ((cellX * 73856093) ^ (cellY * 19349663)) & (BucketCount - 1);
        }

        private void AddBlood(int soldier, bool green, float amount)
        {
            if (soldier < 0 || soldier >= _bloodRed.Length) return;
            float[] store = green ? _bloodGreen : _bloodRed;
            float now = store[soldier] + amount;
            store[soldier] = now > 1f ? 1f : now;
        }

        /// <summary>
        /// Call once per sim tick, right after it and before <see cref="CollectDeaths"/>:
        /// this tick's blows put blood on whoever struck, whoever was struck, and anyone
        /// standing where it sprayed.
        /// </summary>
        public void CollectBlood(Simulation sim)
        {
            int hits = sim.HitCount;
            if (hits == 0) return;
            EnsureAnimCapacity(sim.HighWater);

            var alive = sim.Alive;
            var posX = sim.PosX; var posY = sim.PosY;
            const float Cell = 2f;

            System.Array.Fill(_bucketHead, -1);
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!alive[i]) continue;
                int b = BucketOf((int)(posX[i] * FixView.RawToUnits / Cell), (int)(posY[i] * FixView.RawToUnits / Cell));
                _bucketNext[i] = _bucketHead[b];
                _bucketHead[b] = i;
            }

            var attackers = sim.HitAttacker; var victims = sim.HitVictim; var hitUnit = sim.HitUnit;
            for (int h = 0; h < hits; h++)
            {
                int attacker = attackers[h], victim = victims[h];
                bool green = (ModelOf(sim, hitUnit[h]) % 3) == 1;   // it is the victim's blood: orcs & orc archers bleed green
                bool killed = victim >= 0 && victim < alive.Length && !alive[victim];

                bool meleeAttacker = attacker >= 0 && attacker < sim.UnitType.Length
                    && sim.Config.Units[sim.UnitType[attacker]].Range == 0;
                if (meleeAttacker) AddBlood(attacker, green, killed ? BloodPerBlowLanded + BloodPerKill : BloodPerBlowLanded);
                AddBlood(victim, green, BloodPerBlowTaken);

                // The spray carries on the way the blow was going, so the men behind the
                // victim catch most of it and those to the sides a little.
                float vx = sim.HitX[h] * FixView.RawToUnits, vz = sim.HitY[h] * FixView.RawToUnits;
                Vector2 blow = new Vector2(sim.HitFromX[h], sim.HitFromY[h]);
                blow = blow.LengthSquared() > 0f ? blow.Normalized() : Vector2.Right;
                float most = killed ? BloodSprayedByKill : BloodSprayed;
                int cellX = (int)(vx / Cell), cellY = (int)(vz / Cell);
                for (int oy = -1; oy <= 1; oy++)
                {
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int wantX = cellX + ox, wantY = cellY + oy;
                        for (int j = _bucketHead[BucketOf(wantX, wantY)]; j >= 0; j = _bucketNext[j])
                        {
                            if (j == attacker || j == victim) continue;
                            float jx = posX[j] * FixView.RawToUnits, jz = posY[j] * FixView.RawToUnits;
                            if ((int)(jx / Cell) != wantX || (int)(jz / Cell) != wantY) continue;     // another cell sharing the bucket
                            float dx = jx - vx, dz = jz - vz;
                            float dist = Mathf.Sqrt(dx * dx + dz * dz);
                            if (dist >= SprayReach) continue;
                            float inPath = dx * blow.X + dz * blow.Y > 0f ? 1f : 0.35f;
                            AddBlood(j, green, most * inPath * (1f - dist / SprayReach));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// A soldier's instance colour: its side's colour, with how bloody it is and a
        /// number for its own splatter pattern folded into the whole part of each channel
        /// (see "blood_coded" in the soldier shader).
        /// </summary>
        internal static Color Coded(Color team, float red, float green, int pattern)
        {
            return new Color(
                Mathf.Floor(red * BloodLevels + 0.5f) + 0.25f + 0.5f * Mathf.Clamp(team.R, 0f, 1f),
                Mathf.Floor(green * BloodLevels + 0.5f) + 0.25f + 0.5f * Mathf.Clamp(team.G, 0f, 1f),
                (pattern & 15) + 0.25f + 0.5f * Mathf.Clamp(team.B, 0f, 1f));
        }

        /// <summary>Call once per sim tick, right after it: that tick's dead start to fall or launch as physics ragdolls.</summary>
        public void CollectDeaths(Simulation sim, Vector3 cameraFocus, float cameraDistance)
        {
            var dxSpan = sim.DeathFromX;
            var dySpan = sim.DeathFromY;
            var unitSpan = sim.DeathUnit;
            var indexSpan = sim.DeathIndex;
            EnsureAnimCapacity(sim.HighWater);

            for (int d = 0; d < sim.DeathCount; d++)
            {
                // The blood goes down with the body, and the row starts clean for whoever gets it next.
                int row = indexSpan[d];
                float bloodRed = 0f, bloodGreen = 0f;
                if (row >= 0 && row < _bloodRed.Length)
                {
                    bloodRed = _bloodRed[row];
                    bloodGreen = _bloodGreen[row];
                    _bloodRed[row] = 0f;
                    _bloodGreen[row] = 0f;
                }

                float x = FixView.ToFloat(sim.DeathX[d]), z = FixView.ToFloat(sim.DeathY[d]);
                int team = sim.DeathTeam[d];
                int unit = ModelOf(sim, unitSpan[d]);

                // The way the killing blow travelled, attacker to victim.
                Vector3 blow = new Vector3(dxSpan[d], 0f, dySpan[d]);
                if (blow.LengthSquared() > 1f) blow = blow.Normalized();
                else blow = Turned(Vector3.Right, Rand(0f, Mathf.Tau));

                // He was facing whoever killed him, near enough. Most go over backwards,
                // away from the blow; some fold up and pitch forward onto it.
                Vector3 facing = Turned(-blow, Rand(-0.5f, 0.5f));

                // Nearby kills launch as real multi-bone articulated physics ragdolls, made of
                // the soldier's own model and starting as he stood. (His row still holds
                // where he was facing, unless a recruit has taken it this same tick.)
                Vector3 stood = facing;
                if (row >= 0 && row < sim.HighWater && !sim.Alive[row])
                {
                    stood = new Vector3(sim.FaceX[row], 0f, sim.FaceY[row]);
                    stood = stood.LengthSquared() > 0f ? stood.Normalized() : facing;
                }
                if (Ragdolls != null && Ragdolls.TrySpawn(unit, team, new Vector3(x, 0f, z), blow, stood,
                    cameraFocus, cameraDistance, bloodRed, bloodGreen, row))
                {
                    continue;
                }

                bool forward = _rng.NextDouble() < 0.22;
                Vector3 fallDir = Turned(forward ? -blow : blow, Rand(-0.7f, 0.7f));

                ActiveFall fall = new ActiveFall
                {
                    Active = true,
                    Unit = unit,
                    Team = team,
                    Feet = new Vector3(x, 0f, z),
                    Slide = blow * (forward ? Rand(0.0f, 0.4f) : Rand(0.3f, 1.5f)),
                    FallDir = fallDir,
                    Facing = facing,
                    Tilt = Rand(0.05f, 0.16f),
                    TiltSpeed = Rand(0.9f, 2.6f),
                    Twist = Rand(-0.45f, 0.45f),
                    Limp = 0f,
                    Pose = _rng.Next(256),
                    BloodRed = bloodRed,
                    BloodGreen = bloodGreen,
                    Pattern = row,
                    Lift = Rand(0f, 0.05f),
                    Thumped = false,
                    Age = 0f,
                };

                int slot = -1;
                for (int i = 0; i < _falls.Length; i++)
                {
                    if (!_falls[i].Active) { slot = i; break; }
                }
                if (slot < 0)
                {
                    // More dying at once than can be animated: this one is simply down.
                    fall.Tilt = Mathf.Pi * 0.5f;
                    fall.Limp = 1f;
                    BakeSettledBody(ref fall);
                    continue;
                }
                _falls[slot] = fall;
            }
        }

        private float Rand(float from, float to)
        {
            return from + (float)_rng.NextDouble() * (to - from);
        }

        private static Vector3 Turned(Vector3 flat, float angle)
        {
            float c = Mathf.Cos(angle), sn = Mathf.Sin(angle);
            return new Vector3(flat.X * c - flat.Z * sn, 0f, flat.X * sn + flat.Z * c);
        }

        // The body's core as a box (the soldier models: x forward, y up, z across), for
        // working out how high a body at some angle must sit to rest on the ground.
        private static readonly Vector3 CoreMin = new Vector3(-0.20f, 0f, -0.24f);
        private static readonly Vector3 CoreMax = new Vector3(0.24f, 1.42f, 0.24f);

        /// <summary>Where a falling or fallen body is: toppled about its feet, twisted, and resting on the ground.</summary>
        private static Transform3D FallTransform(ref ActiveFall f)
        {
            Vector3 fwd = f.Facing;
            Basis standing = new Basis(new Vector3(fwd.X, 0f, fwd.Z), Vector3.Up, new Vector3(-fwd.Z, 0f, fwd.X));
            float down = Mathf.Clamp(f.Tilt / (Mathf.Pi * 0.5f), 0f, 1f);
            Basis basis = new Basis(Vector3.Up.Cross(f.FallDir).Normalized(), f.Tilt)
                * standing
                * new Basis(Vector3.Up, f.Twist * down * down);

            // Sit it on its lowest corner, so it pivots on its heels going over and lies on
            // its back, front or side at the right height once down.
            float lowest = float.MaxValue;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 c = new Vector3(
                    (corner & 1) == 0 ? CoreMin.X : CoreMax.X,
                    (corner & 2) == 0 ? CoreMin.Y : CoreMax.Y,
                    (corner & 4) == 0 ? CoreMin.Z : CoreMax.Z);
                float y = (basis * c).Y;
                if (y < lowest) lowest = y;
            }
            return new Transform3D(basis, f.Feet + new Vector3(0f, 0.02f + f.Lift * down - lowest, 0f));
        }

        private static float FallCustom(ref ActiveFall f)
        {
            // Bodies darken as they go down, so the fallen read as ground, not as troops.
            float shade = Mathf.Lerp(0.62f, 0.40f, f.Limp);
            return PackCustomA(shade, false, false, false, f.Pose, f.Limp);
        }

        private void StepFalls(float dt)
        {
            System.Span<int> used = stackalloc int[FactionMeshCount];
            const float Flat = Mathf.Pi * 0.5f;
            const float Pull = 13f;             // how hard gravity tips it: about right for a man's height

            for (int i = 0; i < _falls.Length; i++)
            {
                if (!_falls[i].Active) continue;
                ref ActiveFall f = ref _falls[i];
                f.Age += dt;

                // Topple: slow to start, then faster the further over it is.
                f.TiltSpeed += Pull * Mathf.Sin(Mathf.Max(f.Tilt, 0.02f)) * dt;
                f.Tilt += f.TiltSpeed * dt;
                f.Feet += f.Slide * dt;
                f.Slide *= Mathf.Max(0f, 1f - 2.2f * dt);

                // The limbs go slack on the way down and never tighten again.
                float limp = Mathf.Clamp(f.Tilt / Flat, 0f, 1f);
                limp = Mathf.Sqrt(limp);
                if (limp > f.Limp) f.Limp = limp;

                bool settle = f.Age > 2.5f;
                if (f.Tilt >= Flat)
                {
                    f.Tilt = Flat;
                    if (!f.Thumped && f.TiltSpeed > 3.2f)
                    {
                        // One small bounce off the ground, and the slide mostly stops.
                        f.TiltSpeed = -f.TiltSpeed * 0.18f;
                        f.Slide *= 0.35f;
                        f.Thumped = true;
                    }
                    else
                    {
                        settle = true;
                    }
                }
                if (settle)
                {
                    f.Tilt = Flat;
                    f.Limp = 1f;
                    BakeSettledBody(ref f);
                    f.Active = false;
                    continue;
                }

                int u = f.Unit;
                int o = used[u]++ * FloatsPerInstance;
                Transform3D at = FallTransform(ref f);
                WriteTransformAndColor(_fallBuffers[u], o, at.Basis, at.Origin,
                    Coded(TeamColors.Body[f.Team], f.BloodRed, f.BloodGreen, f.Pattern), FallCustom(ref f));
            }

            for (int u = 0; u < FactionMeshCount; u++)
            {
                if (used[u] > 0) _fallMeshes[u].Buffer = _fallBuffers[u];
                _fallMeshes[u].VisibleInstanceCount = ShowDeathMarks ? used[u] : 0;
            }
        }

        /// <summary>Writes a body that has come to rest into the permanent batch for its faction.</summary>
        private void BakeSettledBody(ref ActiveFall f)
        {
            int unit = f.Unit;
            if (_bodyCounts[unit] == _bodyCapacities[unit]) GrowBodies(unit);

            int idx = _bodyCounts[unit];
            Transform3D at = FallTransform(ref f);
            Color tc = Coded(TeamColors.Body[f.Team], f.BloodRed, f.BloodGreen, f.Pattern);
            float packed = FallCustom(ref f);

            WriteTransformAndColor(_bodyBuffers[unit], idx * FloatsPerInstance, at.Basis, at.Origin, tc, packed);
            _bodyMeshes[unit].SetInstanceTransform(idx, at);
            _bodyMeshes[unit].SetInstanceCustomData(idx, new Color(tc.R, tc.G, tc.B, packed));
            _bodyCounts[unit]++;
        }

        internal static void WriteTransformAndColor(float[] buf, int o, Basis b, Vector3 pos, Color tc, float packedA)
        {
            buf[o + 0] = b.X.X; buf[o + 1] = b.Y.X; buf[o + 2] = b.Z.X; buf[o + 3] = pos.X;
            buf[o + 4] = b.X.Y; buf[o + 5] = b.Y.Y; buf[o + 6] = b.Z.Y; buf[o + 7] = pos.Y;
            buf[o + 8] = b.X.Z; buf[o + 9] = b.Y.Z; buf[o + 10] = b.Z.Z; buf[o + 11] = pos.Z;
            buf[o + 12] = tc.R; buf[o + 13] = tc.G; buf[o + 14] = tc.B; buf[o + 15] = packedA;
        }

        private void GrowBodies(int unit)
        {
            _bodyCapacities[unit] *= 2;
            System.Array.Resize(ref _bodyBuffers[unit], _bodyCapacities[unit] * FloatsPerInstance);
            _bodyMeshes[unit].InstanceCount = _bodyCapacities[unit];
            _bodyMeshes[unit].Buffer = _bodyBuffers[unit];
        }

        /// <summary>
        /// Rebuilds the instance buffers. alpha is how far the frame is between the
        /// previous tick (0) and the current one (1).
        /// </summary>
        public void Render(Simulation sim, float alpha, double delta, bool[] picked)
        {
            int teamCount = _teamMeshes.Length;         // batches of the living: one per model
            EnsureAnimCapacity(sim.HighWater);

            float dt = (float)delta;
            if (dt > 0f) StepFalls(dt);

            var alive = sim.Alive; var team = sim.Team;
            var unitOf = sim.UnitType;
            System.Span<int> needed = stackalloc int[teamCount];
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (alive[i]) needed[ModelOf(sim, unitOf[i])]++;
            }
            for (int t = 0; t < teamCount; t++)
            {
                int have = _teamMeshes[t].InstanceCount;
                if (needed[t] > have)
                {
                    while (have < needed[t]) have *= 2;
                    _teamMeshes[t].InstanceCount = have;
                    _teamBuffers[t] = new float[have * FloatsPerInstance];
                }
            }

            System.Span<int> used = stackalloc int[teamCount];
            var posX = sim.PosX; var posY = sim.PosY;
            var prevX = sim.PrevX; var prevY = sim.PrevY;
            var faceX = sim.FaceX; var faceY = sim.FaceY;
            var regiment = sim.RegimentOf; var hp = sim.Hp; var unit = sim.UnitType;
            var cooldown = sim.AttackCooldown;
            UnitStats[] units = sim.Config.Units;

            bool tickAdvanced = sim.CurrentTick != _lastSeenTick;
            bool firstSnapshot = _lastSeenTick < 0;
            _lastSeenTick = sim.CurrentTick;

            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!alive[i])
                {
                    _prevCooldown[i] = 0;
                    _prevHp[i] = 0;
                    _atkTimer[i] = 0f;
                    _hitFlashTimer[i] = 0f;
                    continue;
                }

                int t = ModelOf(sim, unitOf[i]);        // which batch: by what it is, not whose it is
                float[] buffer = _teamBuffers[t];
                int o = used[t] * FloatsPerInstance;
                used[t]++;

                int cd = cooldown[i];
                int curHp = hp[i];
                if (tickAdvanced)
                {
                    if (!firstSnapshot)
                    {
                        if (cd > _prevCooldown[i])
                        {
                            _atkTimer[i] = 0.0001f;
                            _atkCount[i]++;
                            _atkVariant[i] = (byte)(1 + (((int)_atkCount[i] + i) & 1));
                        }
                        if (curHp < _prevHp[i])
                        {
                            _hitFlashTimer[i] = 0.10f;
                        }
                    }
                    _prevCooldown[i] = cd;
                    _prevHp[i] = curHp;
                }

                int atkVar = 0;
                float atkProg = 0f;
                if (_atkTimer[i] > 0f)
                {
                    float dur = t < AttackDurations.Length ? AttackDurations[t] : 0.36f;
                    _atkTimer[i] += dt;
                    if (_atkTimer[i] >= dur) _atkTimer[i] = 0f;
                    else
                    {
                        atkVar = _atkVariant[i];
                        atkProg = _atkTimer[i] / dur;
                    }
                }

                bool hitFlash = false;
                if (_hitFlashTimer[i] > 0f)
                {
                    hitFlash = true;
                    _hitFlashTimer[i] -= dt;
                }

                int stepX = posX[i] - prevX[i], stepY = posY[i] - prevY[i];
                float x = (prevX[i] + stepX * alpha) * FixView.RawToUnits;
                float z = (prevY[i] + stepY * alpha) * FixView.RawToUnits;
                float fx = faceX[i] * FixView.RawToUnits, fz = faceY[i] * FixView.RawToUnits;

                bool isMoving = stepX > 600 || stepX < -600 || stepY > 600 || stepY < -600;

                buffer[o + 0] = fx; buffer[o + 1] = 0f; buffer[o + 2] = -fz; buffer[o + 3] = x;
                buffer[o + 4] = 0f; buffer[o + 5] = 1f; buffer[o + 6] = 0f; buffer[o + 7] = 0f;
                buffer[o + 8] = fz; buffer[o + 9] = 0f; buffer[o + 10] = fx; buffer[o + 11] = z;

                Color c = Coded(TeamColors.Body[team[i]], _bloodRed[i], _bloodGreen[i], i);
                float health = 0.5f + 0.5f * curHp / units[unit[i]].MaxHp;
                buffer[o + 12] = c.R;
                buffer[o + 13] = c.G;
                buffer[o + 14] = c.B;
                buffer[o + 15] = PackCustomA(health, i < picked.Length && picked[i], isMoving, hitFlash, atkVar, atkProg);
            }

            for (int t = 0; t < teamCount; t++)
            {
                _teamMeshes[t].Buffer = _teamBuffers[t];
                _teamMeshes[t].VisibleInstanceCount = used[t];
            }

            for (int u = 0; u < FactionMeshCount; u++)
            {
                _bodyMeshes[u].VisibleInstanceCount = ShowDeathMarks ? _bodyCounts[u] : 0;
            }
        }
    }
}
