using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Dismemberment and battlefield debris: severed heads, arms, meat chunks, and
    /// spinning weapons launched on ~35% of kills. Simulated in a fixed-size ballistic
    /// pool with ground bounces (leaving blood stains) before baking permanently into
    /// batched MultiMeshInstance3D layers. View only.
    /// </summary>
    public partial class GoreLayer : Node3D
    {
        private const int FloatsPerInstance = 16;
        private const int MaxActiveGibs = 512;
        private const int FirstSettledCapacity = 512;
        private const int MaxSettledPerType = 8192;
        private const float DismemberChance = 0.35f, HeavyDismemberChance = 0.5f;
        private const float WeaponDropChance = 0.20f;

        private const int GibHumanHead = 0;
        private const int GibOrcHead = 1;
        private const int GibElfHead = 2;
        private const int GibArm = 3;
        private const int GibChunk = 4;
        private const int GibWeaponHuman = 5;
        private const int GibWeaponOrc = 6;
        private const int GibWeaponElf = 7;
        private const int GibTypeCount = 8;

        private static readonly string[] GibPaths =
        {
            "res://assets/units/gibs/gib_human_head.gltf",
            "res://assets/units/gibs/gib_orc_head.gltf",
            "res://assets/units/gibs/gib_elf_head.gltf",
            "res://assets/units/gibs/gib_arm.gltf",
            "res://assets/units/gibs/gib_chunk.gltf",
            "res://assets/units/gibs/gib_weapon_human.gltf",
            "res://assets/units/gibs/gib_weapon_orc.gltf",
            "res://assets/units/gibs/gib_weapon_elf.gltf",
        };

        private static readonly Color CrimsonMeat = new Color(0.58f, 0.04f, 0.05f);
        private static readonly Color OrcIchorMeat = new Color(0.10f, 0.28f, 0.07f);

        public bool Enabled = true;
        public bool ShowSettled = true;
        /// <summary>More of it, and matched to the bodies: see CollectDeaths. (Settings: "Heavy gore".)</summary>
        public bool Heavy = true;

        private struct ActiveGib
        {
            public bool Active;
            public int Type;
            public int Unit;
            public Vector3 Pos;
            public Vector3 Vel;
            public Vector3 Rot;
            public Vector3 Spin;
            public float Scale;
            public Color Tint;
            public int Bounces;
            public float Age;
        }

        private readonly ActiveGib[] _active = new ActiveGib[MaxActiveGibs];
        private readonly Mesh[] _meshes = new Mesh[GibTypeCount];
        private readonly MultiMesh[] _activeMM = new MultiMesh[GibTypeCount];
        private readonly float[][] _activeBuf = new float[GibTypeCount][];
        private readonly MultiMesh[] _settledMM = new MultiMesh[GibTypeCount];
        private readonly float[][] _settledBuf = new float[GibTypeCount][];
        private readonly int[] _settledCap = new int[GibTypeCount];
        private readonly int[] _settledCount = new int[GibTypeCount];

        private readonly System.Random _rng = new System.Random(42);
        private ShaderMaterial _material = null!;
        private Aabb _bounds;

        public void Build(float mapWidth, float mapHeight)
        {
            foreach (Node child in GetChildren()) child.QueueFree();
            for (int i = 0; i < _active.Length; i++) _active[i].Active = false;

            _bounds = new Aabb(new Vector3(-10f, -2f, -10f), new Vector3(mapWidth + 20f, 20f, mapHeight + 20f));
            _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://view/shaders/soldier.gdshader") };
            _material.SetShaderParameter("idle_style", 0);

            for (int g = 0; g < GibTypeCount; g++)
            {
                _meshes[g] = GibMeshFactory.Build(g);

                _activeBuf[g] = new float[MaxActiveGibs * FloatsPerInstance];
                _activeMM[g] = NewMM(MaxActiveGibs, _meshes[g]);
                _activeMM[g].VisibleInstanceCount = 0;
                AddChild(new MultiMeshInstance3D
                {
                    Name = "FlyingGibs" + g,
                    Multimesh = _activeMM[g],
                    MaterialOverride = _material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                });

                _settledCap[g] = FirstSettledCapacity;
                _settledBuf[g] = new float[FirstSettledCapacity * FloatsPerInstance];
                _settledCount[g] = 0;
                _settledMM[g] = NewMM(FirstSettledCapacity, _meshes[g]);
                _settledMM[g].VisibleInstanceCount = 0;
                AddChild(new MultiMeshInstance3D
                {
                    Name = "SettledGibs" + g,
                    Multimesh = _settledMM[g],
                    MaterialOverride = _material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }
        }

        private static Mesh? LoadMesh(string path)
        {
            if (!ResourceLoader.Exists(path)) return null;
            PackedScene? packed = GD.Load<PackedScene>(path);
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

        private MultiMesh NewMM(int count, Mesh mesh)
        {
            return new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                Mesh = mesh,
                InstanceCount = count,
                CustomAabb = _bounds,
            };
        }

        /// <summary>The gibs a unit type can give: 0 human, 1 orc, 2 elf, or -1 for none of them.</summary>
        private static int GibFaction(Simulation sim, int unitType, out bool infantry)
        {
            string name = unitType >= 0 && unitType < sim.Config.Units.Length ? sim.Config.Units[unitType].Name : "";
            infantry = name == "human" || name == "orc" || name == "elf";
            // A rider's head is two metres up and his body stays whole on the mount; goblins
            // have no gib models of their own.
            if (name.Contains("rider") || name.StartsWith("goblin")) return -1;
            if (name.StartsWith("orc")) return 1;
            if (name.StartsWith("elf")) return 2;
            return 0;
        }

        /// <summary>
        /// Spawns flying body parts & weapons for this tick's kills. Runs after
        /// SoldierLayer.CollectDeaths, which says what became of each body. With heavy
        /// gore on, a body that became a ragdoll loses its own head and limbs there
        /// (RagdollLayer), so here it only throws meat; and a toppled body whose head is
        /// thrown from here has it taken off, where before the head flew and the body kept it.
        /// </summary>
        public void CollectDeaths(Simulation sim, float cameraDistance, SoldierLayer soldiers)
        {
            if (!Enabled || cameraDistance > 320f) return;

            var dxSpan = sim.DeathFromX;
            var dySpan = sim.DeathFromY;
            var unitSpan = sim.DeathUnit;

            for (int d = 0; d < sim.DeathCount; d++)
            {
                Vector3 ground = FixView.ToGround(sim.DeathX[d], sim.DeathY[d]);
                int team = sim.DeathTeam[d];
                // By what the unit is, not its number in the data: archers, riders and goblins
                // used to come out as human peasants here, straw hat, pitchfork and red blood.
                // Only the three infantry carry what the gib weapons show.
                int unit = GibFaction(sim, unitSpan[d], out bool infantry);
                if (unit < 0) continue;
                Color teamCol = TeamColors.Body[team];
                Color meatCol = unit == 1 ? OrcIchorMeat : CrimsonMeat;

                Vector3 blow = new Vector3(dxSpan[d], 0f, dySpan[d]);
                if (blow.LengthSquared() > 1f) blow = blow.Normalized();
                else
                {
                    float a = Range(0f, Mathf.Tau);
                    blow = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                }

                if (Heavy && soldiers.DeathWasRagdoll(d))
                {
                    if (_rng.NextDouble() < 0.5) SpawnChunkBurst(unit, ground + new Vector3(0f, 1.0f, 0f), blow, meatCol, 1 + _rng.Next(2));
                    continue;
                }

                double roll = _rng.NextDouble();
                if (roll < (Heavy ? HeavyDismemberChance : DismemberChance))
                {
                    double kind = _rng.NextDouble();
                    if (kind < 0.42)
                    {
                        if (Heavy) soldiers.Behead(d);
                        // Decapitation! High spinning head + 2 meat chunks.
                        int headType = unit == 1 ? GibOrcHead : (unit == 2 ? GibElfHead : GibHumanHead);
                        Spawn(headType, unit, ground + new Vector3(0f, 1.32f, 0f),
                            blow * Range(2.5f, 6.0f) + Vector3.Up * Range(4.2f, 7.6f), 1.05f, teamCol);
                        SpawnChunkBurst(unit, ground + new Vector3(0f, 1.15f, 0f), blow, meatCol, 2);
                    }
                    else if (kind < 0.76)
                    {
                        // Severed limb + 1-2 meat chunks.
                        Spawn(GibArm, unit, ground + new Vector3(0f, 0.95f, 0f),
                            blow * Range(2.8f, 6.2f) + Vector3.Up * Range(3.2f, 6.2f), unit == 1 ? 1.2f : 1.0f, teamCol);
                        SpawnChunkBurst(unit, ground + new Vector3(0f, 0.90f, 0f), blow, meatCol, 2);
                    }
                    else if (infantry)
                    {
                        // Dramatic weapon fling + meat chunk.
                        int wType = unit == 1 ? GibWeaponOrc : (unit == 2 ? GibWeaponElf : GibWeaponHuman);
                        Spawn(wType, unit, ground + new Vector3(0f, 1.0f, 0f),
                            blow * Range(2.5f, 5.5f) + Vector3.Up * Range(4.5f, 7.8f), 1.0f, teamCol);
                        SpawnChunkBurst(unit, ground + new Vector3(0f, 0.95f, 0f), blow, meatCol, 1);
                    }
                }
                else if (infantry && _rng.NextDouble() < WeaponDropChance)
                {
                    // Dropped weapon clattering off to the side.
                    int wType = unit == 1 ? GibWeaponOrc : (unit == 2 ? GibWeaponElf : GibWeaponHuman);
                    Spawn(wType, unit, ground + new Vector3(0f, 0.85f, 0f),
                        blow * Range(1.2f, 3.2f) + Vector3.Up * Range(2.2f, 4.4f), 1.0f, teamCol);
                }
            }
        }

        private void SpawnChunkBurst(int unit, Vector3 pos, Vector3 blow, Color meatCol, int count)
        {
            for (int c = 0; c < count; c++)
            {
                Spawn(GibChunk, unit, pos,
                    blow * Range(2.0f, 5.8f) + Vector3.Up * Range(3.0f, 6.4f),
                    Range(0.75f, 1.35f), meatCol);
            }
        }

        private void Spawn(int type, int unit, Vector3 pos, Vector3 vel, float scale, Color tint)
        {
            int slot = -1;
            for (int i = 0; i < _active.Length; i++)
            {
                if (!_active[i].Active) { slot = i; break; }
            }
            if (slot < 0) return;

            vel += new Vector3(Range(-1.8f, 1.8f), 0f, Range(-1.8f, 1.8f));
            _active[slot] = new ActiveGib
            {
                Active = true,
                Type = type,
                Unit = unit,
                Pos = pos,
                Vel = vel,
                Rot = new Vector3(Range(0f, Mathf.Tau), Range(0f, Mathf.Tau), Range(0f, Mathf.Tau)),
                Spin = new Vector3(Range(-14f, 14f), Range(-14f, 14f), Range(-14f, 14f)),
                Scale = scale,
                Tint = tint,
                Bounces = 0,
                Age = 0f,
            };
        }

        public void Step(float dt, BloodLayer blood)
        {
            System.Span<int> used = stackalloc int[GibTypeCount];
            const float Gravity = -15.5f;

            for (int i = 0; i < _active.Length; i++)
            {
                if (!_active[i].Active) continue;
                ref ActiveGib g = ref _active[i];
                g.Age += dt;
                g.Vel.Y += Gravity * dt;
                g.Pos += g.Vel * dt;
                g.Rot += g.Spin * dt;

                float restY = g.Type >= GibWeaponHuman ? 0.04f : 0.09f;
                if (g.Pos.Y <= restY)
                {
                    g.Pos.Y = restY;
                    if (g.Bounces < 2 && Mathf.Abs(g.Vel.Y) > 1.3f)
                    {
                        // Leave a blood splatter where the severed part bounces!
                        if (g.Type < GibWeaponHuman) blood.AddBounceStain(g.Pos, g.Unit);
                        g.Vel.Y = -g.Vel.Y * 0.38f;
                        g.Vel.X *= 0.55f;
                        g.Vel.Z *= 0.55f;
                        g.Spin *= 0.55f;
                        g.Bounces++;
                    }
                    else
                    {
                        BakeSettled(in g);
                        g.Active = false;
                        continue;
                    }
                }
                else if (g.Age > 2.5f)
                {
                    g.Pos.Y = restY;
                    BakeSettled(in g);
                    g.Active = false;
                    continue;
                }

                int t = g.Type;
                int idx = used[t]++;
                int o = idx * FloatsPerInstance;
                Basis basis = Basis.FromEuler(g.Rot) * Basis.FromScale(new Vector3(g.Scale, g.Scale, g.Scale));
                float packedA = SoldierLayer.PackCustomA(0.88f, false, false, false, 0, 0f);
                WriteInstance(_activeBuf[t], o, basis, g.Pos, g.Tint, packedA);
            }

            for (int t = 0; t < GibTypeCount; t++)
            {
                if (used[t] > 0) _activeMM[t].Buffer = _activeBuf[t];
                _activeMM[t].VisibleInstanceCount = Enabled ? used[t] : 0;
                _settledMM[t].VisibleInstanceCount = (Enabled && ShowSettled) ? _settledCount[t] : 0;
            }
        }

        private void BakeSettled(in ActiveGib g)
        {
            int t = g.Type;
            if (_settledCount[t] >= MaxSettledPerType) return;
            if (_settledCount[t] == _settledCap[t])
            {
                _settledCap[t] *= 2;
                System.Array.Resize(ref _settledBuf[t], _settledCap[t] * FloatsPerInstance);
                _settledMM[t].InstanceCount = _settledCap[t];
                _settledMM[t].Buffer = _settledBuf[t];
            }

            int idx = _settledCount[t];
            int o = idx * FloatsPerInstance;
            // Flatten weapons slightly on the ground; heads/chunks keep their tumble angle.
            // (Weapons are built lying in the x-z plane: the quarter turn about z this used to
            // add stood every dropped weapon upright, half in the ground.)
            Vector3 finalRot = t >= GibWeaponHuman ? new Vector3(0f, g.Rot.Y, 0f) : g.Rot;
            Basis basis = Basis.FromEuler(finalRot) * Basis.FromScale(new Vector3(g.Scale, g.Scale, g.Scale));
            float packedA = SoldierLayer.PackCustomA(0.55f, false, false, false, 0, 0f);

            WriteInstance(_settledBuf[t], o, basis, g.Pos, g.Tint, packedA);
            _settledMM[t].SetInstanceTransform(idx, new Transform3D(basis, g.Pos));
            _settledMM[t].SetInstanceCustomData(idx, new Color(g.Tint.R, g.Tint.G, g.Tint.B, packedA));
            _settledCount[t]++;
        }

        private static void WriteInstance(float[] buf, int o, Basis b, Vector3 pos, Color tc, float packedA)
        {
            buf[o + 0] = b.X.X; buf[o + 1] = b.Y.X; buf[o + 2] = b.Z.X; buf[o + 3] = pos.X;
            buf[o + 4] = b.X.Y; buf[o + 5] = b.Y.Y; buf[o + 6] = b.Z.Y; buf[o + 7] = pos.Y;
            buf[o + 8] = b.X.Z; buf[o + 9] = b.Y.Z; buf[o + 10] = b.Z.Z; buf[o + 11] = pos.Z;
            buf[o + 12] = tc.R; buf[o + 13] = tc.G; buf[o + 14] = tc.B; buf[o + 15] = packedA;
        }

        private float Range(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }
    }
}
