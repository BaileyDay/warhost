using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// High-volume arterial blood sprays and permanent ground pools:
    /// - Rich dark crimson for Humans & Elves; dark green-black ichor for Orcs
    /// - Explosive high-arc elongated droplets flying out on every landed blow and kill
    /// - Expanding ground blood pools that seep out under fallen bodies
    /// View only. Never writes to sim state.
    /// </summary>
    public partial class BloodLayer : Node3D
    {
        private const string StainFolder = "res://PolyBlocks/EffectBlocks/source_files/textures/decals/";
        private static readonly string[] StainTextures = { "decal_bloodsplash_1.png", "decal_bloodsplash_2.png" };

        private const int StainFloatsPerInstance = 16;  // 12 transform + 4 color
        private const int DropletBudget = 16384;
        private const int DropletsPerFrame = 1800;
        // Two amounts. The light one is kept low on purpose (the owner found 12 and 36 "a
        // fountain"): a few drops off a blow, a short burst on a kill. The heavy one is what
        // the owner then asked for ("more blood and dismemberment") and is the default; it
        // is still under the fountain. Neither throws blood much above the wound.
        private const int DropletsPerHit = 3, HeavyDropletsPerHit = 6;
        private const int DropletsPerDeath = 10, HeavyDropletsPerDeath = 20;
        // Heavy only: drops cast off along the line of a killing blow, as marks on the ground.
        private const int CastOffStains = 3;
        private const float DropletRange = 360f;

        private const int FirstStainCapacity = 4096;
        private const int StainLimit = 60000;
        private const float StainChancePerHit = 0.28f, HeavyStainChancePerHit = 0.5f;
        private const int MaxGrowingPools = 256;

        // Vivid wet blood palettes: Humans/Elves = rich arterial crimson, Orcs = dark green-black ichor.
        private static readonly Color CrimsonSpray = new Color(0.66f, 0.015f, 0.02f);
        private static readonly Color CrimsonStain = new Color(0.58f, 0.04f, 0.04f);
        private static readonly Color OrcIchorSpray = new Color(0.08f, 0.28f, 0.05f);
        private static readonly Color OrcIchorStain = new Color(0.08f, 0.24f, 0.06f);

        /// <summary>When off: no droplets, and the stains are hidden (still recorded).</summary>
        public bool Enabled = true;
        /// <summary>More of everything: see the two amounts above. (Settings: "Heavy gore".)</summary>
        public bool Heavy = true;

        private GpuParticles3D? _crimsonDroplets;
        private GpuParticles3D? _orcDroplets;
        private int _launchedDropletsThisFrame;
        private readonly System.Random _random = new System.Random(7);

        private readonly MultiMesh?[] _stainMeshes = new MultiMesh?[StainTextures.Length];
        private readonly float[][] _stainBuffers = new float[StainTextures.Length][];
        private readonly int[] _stainCounts = new int[StainTextures.Length];
        private readonly int[] _stainCapacity = new int[StainTextures.Length];
        private Aabb _bounds;

        private struct GrowingPool
        {
            public bool Active;
            public int MeshIndex;
            public int InstanceIndex;
            public Vector3 Pos;
            public float Yaw;
            public float TargetSize;
            public float Age;
        }

        private readonly GrowingPool[] _growing = new GrowingPool[MaxGrowingPools];
        private int _growingCursor;

        public int StainCount { get { return _stainCounts[0] + _stainCounts[1]; } }

        public void Build(float mapWidth, float mapHeight)
        {
            foreach (Node child in GetChildren()) child.QueueFree();
            for (int i = 0; i < _growing.Length; i++) _growing[i].Active = false;
            _bounds = new Aabb(new Vector3(-10f, -1f, -10f), new Vector3(mapWidth + 20f, 20f, mapHeight + 20f));

            _crimsonDroplets = BuildDropletEmitter("CrimsonDroplets", CrimsonSpray);
            _orcDroplets = BuildDropletEmitter("OrcIchorDroplets", OrcIchorSpray);
            for (int n = 0; n < StainTextures.Length; n++) BuildStains(n);
        }

        private GpuParticles3D BuildDropletEmitter(string name, Color albedo)
        {
            ParticleProcessMaterial motion = new ParticleProcessMaterial
            {
                Gravity = new Vector3(0f, -16.5f, 0f),
                ScaleMin = 0.45f,
                ScaleMax = 1.35f,
                ParticleFlagAlignY = true,
            };

            StandardMaterial3D dropMat = new StandardMaterial3D
            {
                AlbedoColor = albedo,
                Roughness = 0.18f,
                Metallic = 0.04f,
            };

            // Sleek elongated blood streak aligned along velocity so arterial sprays read clearly from above.
            SphereMesh shape = new SphereMesh
            {
                Radius = 0.048f,
                Height = 0.24f,
                RadialSegments = 5,
                Rings = 2,
            };

            GpuParticles3D emitter = new GpuParticles3D
            {
                Name = name,
                Amount = DropletBudget,
                Lifetime = 0.85,
                OneShot = false,
                Emitting = false,
                Explosiveness = 0f,
                LocalCoords = false,
                ProcessMaterial = motion,
                DrawPass1 = shape,
                MaterialOverride = dropMat,
                VisibilityAabb = _bounds,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(emitter);
            return emitter;
        }

        private void BuildStains(int n)
        {
            _stainCounts[n] = 0;
            _stainCapacity[n] = FirstStainCapacity;
            _stainBuffers[n] = new float[FirstStainCapacity * StainFloatsPerInstance];
            _stainMeshes[n] = null;

            string path = StainFolder + StainTextures[n];
            if (!ResourceLoader.Exists(path)) return;

            StandardMaterial3D material = new StandardMaterial3D
            {
                AlbedoTexture = GD.Load<Texture2D>(path),
                VertexColorUseAsAlbedo = true,
                VertexColorIsSrgb = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.35f,
                RenderPriority = 1,
            };
            MultiMesh mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = new PlaneMesh { Size = Vector2.One },
                InstanceCount = FirstStainCapacity,
                VisibleInstanceCount = 0,
                CustomAabb = _bounds,
            };
            _stainMeshes[n] = mesh;
            AddChild(new MultiMeshInstance3D
            {
                Name = "Stains" + n,
                Multimesh = mesh,
                MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        // Per unit type, whether it bleeds green (SoldierLayer.BleedsGreen), filled from the first Collect.
        private bool[] _greenBlood = System.Array.Empty<bool>();

        private bool Green(int unit) { return unit >= 0 && unit < _greenBlood.Length && _greenBlood[unit]; }

        private Color StainColorForUnit(int unit) { return Green(unit) ? OrcIchorStain : CrimsonStain; }

        /// <summary>Called by GoreLayer when a flying body part bounces on the grass.</summary>
        public void AddBounceStain(Vector3 at, int unit)
        {
            if (!Enabled || StainCount >= StainLimit) return;
            AddStain(at, Range(0.55f, 1.15f), StainColorForUnit(unit), grow: false);
        }

        public void Collect(Simulation sim, float cameraDistance)
        {
            bool particles = Enabled && _crimsonDroplets != null && _orcDroplets != null && cameraDistance < DropletRange;
            if (_greenBlood.Length != sim.Config.Units.Length)
            {
                _greenBlood = new bool[sim.Config.Units.Length];
                for (int u = 0; u < _greenBlood.Length; u++) _greenBlood[u] = SoldierLayer.BleedsGreen(sim.Config.Units[u].Name);
            }
            var hitUnits = sim.HitUnit;
            var deathUnits = sim.DeathUnit;
            var deathFromX = sim.DeathFromX;
            var deathFromY = sim.DeathFromY;

            for (int h = 0; h < sim.HitCount; h++)
            {
                Vector3 at = FixView.ToGround(sim.HitX[h], sim.HitY[h]);
                Vector3 blow = new Vector3(sim.HitFromX[h], 0f, sim.HitFromY[h]);
                blow = blow.LengthSquared() > 0f ? blow.Normalized() : Vector3.Right;
                int unit = hitUnits[h];

                if (particles) Spray(Green(unit) ? _orcDroplets! : _crimsonDroplets!, at, blow, Heavy ? HeavyDropletsPerHit : DropletsPerHit, 1.0f);

                if (_random.NextDouble() < (Heavy ? HeavyStainChancePerHit : StainChancePerHit) && StainCount < StainLimit)
                {
                    AddStain(at + blow * Range(0.3f, 1.6f), Range(0.55f, 1.25f), StainColorForUnit(unit), grow: false);
                }
            }

            for (int d = 0; d < sim.DeathCount; d++)
            {
                Vector3 at = FixView.ToGround(sim.DeathX[d], sim.DeathY[d]);
                Vector3 blow = new Vector3(deathFromX[d], 0f, deathFromY[d]);
                blow = blow.LengthSquared() > 0f ? blow.Normalized() : Vector3.Zero;
                int unit = deathUnits[d];

                if (particles) Spray(Green(unit) ? _orcDroplets! : _crimsonDroplets!, at, blow, Heavy ? HeavyDropletsPerDeath : DropletsPerDeath, 1.2f);
                AddStain(at + new Vector3(Range(-0.25f, 0.25f), 0f, Range(-0.25f, 0.25f)),
                    Heavy ? Range(2.2f, 3.8f) : Range(1.7f, 3.1f), StainColorForUnit(unit), grow: true);
                if (Heavy && blow != Vector3.Zero && StainCount < StainLimit)
                {
                    // Cast off the blade: a line of smaller marks carried on past the body.
                    Vector3 across = new Vector3(-blow.Z, 0f, blow.X);
                    for (int n = 0; n < CastOffStains; n++)
                    {
                        AddStain(at + blow * Range(0.9f, 3.6f) + across * Range(-0.5f, 0.5f), Range(0.35f, 0.8f), StainColorForUnit(unit), grow: false);
                    }
                }
            }
        }

        /// <summary>
        /// Blood thrown from an exact place with a speed of its own: a stump's jet, the
        /// spray off a limb in the air. `scatter` is how far each drop's speed strays.
        /// </summary>
        public void Spurt(Vector3 from, Vector3 velocity, bool green, int count, float scatter)
        {
            GpuParticles3D? emitter = green ? _orcDroplets : _crimsonDroplets;
            if (!Enabled || emitter == null) return;
            const uint flags = (uint)(GpuParticles3D.EmitFlags.Position | GpuParticles3D.EmitFlags.Velocity);
            for (int n = 0; n < count; n++)
            {
                if (_launchedDropletsThisFrame >= DropletsPerFrame) return;
                _launchedDropletsThisFrame++;
                Vector3 stray = new Vector3(Range(-scatter, scatter), Range(-scatter, scatter), Range(-scatter, scatter));
                emitter.EmitParticle(new Transform3D(Basis.Identity, from), velocity + stray, Colors.White, Colors.White, flags);
            }
        }

        /// <summary>A mark on the ground from something other than a blow: a severed part landing, a stump at rest. `grow` makes it a pool that spreads.</summary>
        public void Splat(Vector3 at, float size, bool green, bool grow)
        {
            if (StainCount >= StainLimit) return;
            AddStain(at, size, green ? OrcIchorStain : CrimsonStain, grow);
        }

        public override void _Process(double delta)
        {
            _launchedDropletsThisFrame = 0;

            float dt = (float)delta;
            for (int i = 0; i < _growing.Length; i++)
            {
                if (!_growing[i].Active) continue;
                ref GrowingPool g = ref _growing[i];
                g.Age += dt;
                float t = Mathf.Clamp(g.Age / 1.8f, 0f, 1f);
                float eased = 1f - (1f - t) * (1f - t);
                float size = g.TargetSize * Mathf.Lerp(0.32f, 1.0f, eased);

                MultiMesh? mesh = _stainMeshes[g.MeshIndex];
                if (mesh != null && g.InstanceIndex < _stainCounts[g.MeshIndex])
                {
                    Basis basis = new Basis(Vector3.Up, g.Yaw) * Basis.FromScale(new Vector3(size, 1f, size));
                    Transform3D tr = new Transform3D(basis, g.Pos);
                    WriteStainTransform(_stainBuffers[g.MeshIndex], g.InstanceIndex * StainFloatsPerInstance, tr);
                    mesh.SetInstanceTransform(g.InstanceIndex, tr);
                }
                if (t >= 1f) g.Active = false;
            }

            for (int n = 0; n < _stainMeshes.Length; n++)
            {
                MultiMesh? mesh = _stainMeshes[n];
                if (mesh != null) mesh.VisibleInstanceCount = Enabled ? _stainCounts[n] : 0;
            }
        }

        private void Spray(GpuParticles3D emitter, Vector3 ground, Vector3 blow, int count, float force)
        {
            const uint flags = (uint)(GpuParticles3D.EmitFlags.Position | GpuParticles3D.EmitFlags.Velocity);
            for (int n = 0; n < count; n++)
            {
                if (_launchedDropletsThisFrame >= DropletsPerFrame) return;
                _launchedDropletsThisFrame++;

                Vector3 from = ground + new Vector3(Range(-0.20f, 0.20f), Range(0.65f, 1.35f), Range(-0.20f, 0.20f));
                // Mostly carried along the line of the blow, with a little lift: about a
                // hand's height above the wound at most, then it falls.
                Vector3 velocity = blow * Range(1.0f, 3.4f)
                    + new Vector3(Range(-1.1f, 1.1f), Range(0.6f, 2.4f), Range(-1.1f, 1.1f));
                emitter.EmitParticle(new Transform3D(Basis.Identity, from), velocity * force, Colors.White, Colors.White, flags);
            }
        }

        private void AddStain(Vector3 at, float size, Color color, bool grow)
        {
            int n = _random.Next(StainTextures.Length);
            MultiMesh? mesh = _stainMeshes[n];
            if (mesh == null || _stainCounts[n] >= StainLimit) return;

            if (_stainCounts[n] == _stainCapacity[n])
            {
                _stainCapacity[n] *= 2;
                System.Array.Resize(ref _stainBuffers[n], _stainCapacity[n] * StainFloatsPerInstance);
                mesh.InstanceCount = _stainCapacity[n];
                mesh.Buffer = _stainBuffers[n];
            }

            float yaw = Range(0f, Mathf.Tau);
            float height = 0.03f + (_stainCounts[n] % 16) * 0.002f;
            float startSize = grow ? size * 0.32f : size;
            Vector3 pos = new Vector3(at.X, height, at.Z);
            Basis basis = new Basis(Vector3.Up, yaw) * Basis.FromScale(new Vector3(startSize, 1f, startSize));
            Transform3D t = new Transform3D(basis, pos);

            int idx = _stainCounts[n];
            int o = idx * StainFloatsPerInstance;
            float[] buffer = _stainBuffers[n];
            WriteStainTransform(buffer, o, t);
            buffer[o + 12] = color.R;
            buffer[o + 13] = color.G;
            buffer[o + 14] = color.B;
            buffer[o + 15] = 1f;

            mesh.SetInstanceTransform(idx, t);
            mesh.SetInstanceColor(idx, color);
            _stainCounts[n]++;

            if (grow)
            {
                _growing[_growingCursor] = new GrowingPool
                {
                    Active = true,
                    MeshIndex = n,
                    InstanceIndex = idx,
                    Pos = pos,
                    Yaw = yaw,
                    TargetSize = size,
                    Age = 0f,
                };
                _growingCursor = (_growingCursor + 1) % MaxGrowingPools;
            }
        }

        private static void WriteStainTransform(float[] buffer, int o, Transform3D t)
        {
            buffer[o + 0] = t.Basis.X.X; buffer[o + 1] = t.Basis.Y.X; buffer[o + 2] = t.Basis.Z.X; buffer[o + 3] = t.Origin.X;
            buffer[o + 4] = t.Basis.X.Y; buffer[o + 5] = t.Basis.Y.Y; buffer[o + 6] = t.Basis.Z.Y; buffer[o + 7] = t.Origin.Y;
            buffer[o + 8] = t.Basis.X.Z; buffer[o + 9] = t.Basis.Y.Z; buffer[o + 10] = t.Basis.Z.Z; buffer[o + 11] = t.Origin.Z;
        }

        private float Range(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }
    }
}
