using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Blood: a spray of droplets whenever a blow lands, and stains on the ground that
    /// stay for the rest of the battle. Built from the EffectBlocks pack (the droplet
    /// mesh and motion from its blood splash, the stain pictures from its decals).
    ///
    /// The pack's own splash scene is one particle system, one light and one decal per
    /// splash, which is fine for a handful and hopeless for hundreds of blows a second.
    /// So there is a single particle system here that every blow feeds droplets into,
    /// and the stains are flat squares in two MultiMeshes.
    ///
    /// View only. It listens to what the sim reports and changes nothing in it.
    /// </summary>
    public partial class BloodLayer : Node3D
    {
        private const string SplashScene = "res://PolyBlocks/EffectBlocks/assets/splash/blood_splash.tscn";
        private const string StainFolder = "res://PolyBlocks/EffectBlocks/source_files/textures/decals/";
        private static readonly string[] StainTextures = { "decal_bloodsplash_1.png", "decal_bloodsplash_2.png" };

        private const int DropletBudget = 8192;         // most droplets in the air at once
        private const int DropletsPerFrame = 600;       // most to launch in one frame
        private const int DropletsPerHit = 5;
        private const int DropletsPerDeath = 14;
        private const float DropletRange = 260f;        // camera further than this: too small to see
        private const int FirstStainCapacity = 4096;
        private const int StainLimit = 60000;           // per picture. Deaths always stain, blows stop at half this.
        private const float StainChancePerHit = 0.12f;

        /// <summary>When off: no droplets, and the stains are hidden (they are still recorded).</summary>
        public bool Enabled = true;

        private GpuParticles3D? _droplets;
        private int _launchedThisFrame;
        private readonly System.Random _random = new System.Random(7);

        private readonly MultiMesh?[] _stainMeshes = new MultiMesh?[StainTextures.Length];
        private readonly float[][] _stainBuffers = new float[StainTextures.Length][];
        private readonly int[] _stainCounts = new int[StainTextures.Length];
        private readonly int[] _stainCapacity = new int[StainTextures.Length];
        private Aabb _bounds;

        public int StainCount { get { return _stainCounts[0] + _stainCounts[1]; } }

        public void Build(float mapWidth, float mapHeight)
        {
            foreach (Node child in GetChildren()) child.QueueFree();
            _bounds = new Aabb(new Vector3(-10f, -1f, -10f), new Vector3(mapWidth + 20f, 12f, mapHeight + 20f));

            BuildDroplets();
            for (int n = 0; n < StainTextures.Length; n++) BuildStains(n);
        }

        private void BuildDroplets()
        {
            _droplets = null;
            if (!ResourceLoader.Exists(SplashScene))
            {
                GD.PushWarning("Blood: " + SplashScene + " is missing, so there will be no droplets.");
                return;
            }

            // Borrow the droplet shape and its motion from the pack's splash, then leave
            // the splash itself unused.
            Node splash = GD.Load<PackedScene>(SplashScene).Instantiate();
            Mesh? shape = null;
            ParticleProcessMaterial? motion = null;
            if (splash is GpuParticles3D source)
            {
                shape = source.DrawPass1;
                motion = source.ProcessMaterial as ParticleProcessMaterial;
            }
            splash.Free();
            if (shape == null || motion == null)
            {
                GD.PushWarning("Blood: the pack's splash scene is not laid out as expected, so there will be no droplets.");
                return;
            }

            motion = (ParticleProcessMaterial)motion.Duplicate();
            motion.Gravity = new Vector3(0f, -11f, 0f);     // the pack's droplets float; these fall
            motion.ScaleMin = 0.045f;
            motion.ScaleMax = 0.10f;
            motion.Color = new Color(0.55f, 0.02f, 0.04f);

            _droplets = new GpuParticles3D
            {
                Name = "Droplets",
                Amount = DropletBudget,
                Lifetime = 0.75,
                OneShot = false,
                Emitting = false,           // nothing comes out by itself: every droplet is launched by hand
                Explosiveness = 0f,
                LocalCoords = false,
                ProcessMaterial = motion,
                DrawPass1 = shape,
                VisibilityAabb = _bounds,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_droplets);
        }

        private void BuildStains(int n)
        {
            _stainCounts[n] = 0;
            _stainCapacity[n] = FirstStainCapacity;
            _stainBuffers[n] = new float[FirstStainCapacity * 12];
            _stainMeshes[n] = null;

            string path = StainFolder + StainTextures[n];
            if (!ResourceLoader.Exists(path))
            {
                GD.PushWarning("Blood: " + path + " is missing, so that stain will not be drawn.");
                return;
            }

            StandardMaterial3D material = new StandardMaterial3D
            {
                AlbedoTexture = GD.Load<Texture2D>(path),
                AlbedoColor = new Color(0.62f, 0.10f, 0.08f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.55f,
                // Drawn just above the grass and never fighting it for depth.
                RenderPriority = 1,
            };
            MultiMesh mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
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

        /// <summary>
        /// Call once per sim tick, right after it. cameraDistance is how far the camera
        /// is from what it is looking at: droplets are skipped when too far to be seen.
        /// </summary>
        public void Collect(Simulation sim, float cameraDistance)
        {
            bool droplets = Enabled && _droplets != null && cameraDistance < DropletRange;

            for (int h = 0; h < sim.HitCount; h++)
            {
                Vector3 at = FixView.ToGround(sim.HitX[h], sim.HitY[h]);
                Vector3 blow = new Vector3(sim.HitFromX[h], 0f, sim.HitFromY[h]);
                blow = blow.LengthSquared() > 0f ? blow.Normalized() : Vector3.Right;

                if (droplets) Spray(at, blow, DropletsPerHit, 1f);
                if (_random.NextDouble() < StainChancePerHit && StainCount < StainLimit)
                {
                    // Flung a little past the victim, the way the blow went.
                    AddStain(at + blow * Range(0.2f, 0.9f), Range(0.5f, 1.0f));
                }
            }

            for (int d = 0; d < sim.DeathCount; d++)
            {
                Vector3 at = FixView.ToGround(sim.DeathX[d], sim.DeathY[d]);
                if (droplets) Spray(at, Vector3.Zero, DropletsPerDeath, 1.25f);
                AddStain(at + new Vector3(Range(-0.3f, 0.3f), 0f, Range(-0.3f, 0.3f)), Range(1.3f, 2.4f));
            }
        }

        public override void _Process(double delta)
        {
            _launchedThisFrame = 0;
            for (int n = 0; n < _stainMeshes.Length; n++)
            {
                MultiMesh? mesh = _stainMeshes[n];
                if (mesh != null) mesh.VisibleInstanceCount = Enabled ? _stainCounts[n] : 0;
            }
        }

        /// <summary>Launches droplets from chest height, thrown the way the blow went and upward.</summary>
        private void Spray(Vector3 ground, Vector3 blow, int count, float force)
        {
            const uint flags = (uint)(GpuParticles3D.EmitFlags.Position | GpuParticles3D.EmitFlags.Velocity);
            for (int n = 0; n < count; n++)
            {
                if (_launchedThisFrame >= DropletsPerFrame) return;
                _launchedThisFrame++;

                Vector3 from = ground + new Vector3(Range(-0.15f, 0.15f), Range(0.7f, 1.25f), Range(-0.15f, 0.15f));
                Vector3 velocity = blow * Range(0.8f, 3.2f)
                    + new Vector3(Range(-1.4f, 1.4f), Range(1.6f, 4.6f), Range(-1.4f, 1.4f));
                _droplets!.EmitParticle(new Transform3D(Basis.Identity, from), velocity * force, Colors.White, Colors.White, flags);
            }
        }

        private void AddStain(Vector3 at, float size)
        {
            int n = _random.Next(StainTextures.Length);
            MultiMesh? mesh = _stainMeshes[n];
            if (mesh == null || _stainCounts[n] >= StainLimit) return;

            if (_stainCounts[n] == _stainCapacity[n])
            {
                // Changing a MultiMesh's size empties it, so it is refilled from the copy.
                _stainCapacity[n] *= 2;
                System.Array.Resize(ref _stainBuffers[n], _stainCapacity[n] * 12);
                mesh.InstanceCount = _stainCapacity[n];
                mesh.Buffer = _stainBuffers[n];
            }

            float yaw = Range(0f, Mathf.Tau);
            // Each a hair higher than the last few, so overlapping stains do not flicker.
            float height = 0.03f + (_stainCounts[n] % 16) * 0.002f;
            Basis basis = new Basis(Vector3.Up, yaw) * Basis.FromScale(new Vector3(size, 1f, size));
            Transform3D t = new Transform3D(basis, new Vector3(at.X, height, at.Z));

            float[] buffer = _stainBuffers[n];
            int o = _stainCounts[n] * 12;
            buffer[o + 0] = t.Basis.X.X; buffer[o + 1] = t.Basis.Y.X; buffer[o + 2] = t.Basis.Z.X; buffer[o + 3] = t.Origin.X;
            buffer[o + 4] = t.Basis.X.Y; buffer[o + 5] = t.Basis.Y.Y; buffer[o + 6] = t.Basis.Z.Y; buffer[o + 7] = t.Origin.Y;
            buffer[o + 8] = t.Basis.X.Z; buffer[o + 9] = t.Basis.Y.Z; buffer[o + 10] = t.Basis.Z.Z; buffer[o + 11] = t.Origin.Z;

            mesh.SetInstanceTransform(_stainCounts[n], t);
            _stainCounts[n]++;
        }

        private float Range(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }
    }
}
