using System;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Physics-driven ballistic 3D projectile renderer:
    /// sleek jet-black arrows for Humans &amp; Elves, and heavy dark iron-tipped throwing spears
    /// for Orcs. Integrates true gravity physics, embeds hits directly into the living soldier
    /// models they strike (moving and turning with them), and leaves missed/dropped shafts
    /// stuck in the battlefield ground. Batched via MultiMeshInstance3D. View-only.
    /// </summary>
    public partial class ArrowLayer : Node3D
    {
        private const int MaxFlyingArrows = 2048;
        private const int MaxFlyingSpears = 1024;
        private const int MaxBodyArrows = 1536;
        private const int MaxBodySpears = 768;
        private const int MaxGroundArrows = 3072;
        private const int MaxGroundSpears = 1024;
        private const int MaxFlyingBolts = 512;
        private const int FloatsPerInstance = 12; // Transform3D only

        private const float ArrowGravity = 28f;
        private const float SpearGravity = 24f;
        private const float ArrowHorizSpeed = 38f;
        private const float SpearHorizSpeed = 27f;
        // A shaman's bolt is magic, not a thrown weight: slower than an arrow and nearly flat.
        private const float BoltGravity = 4f;
        private const float BoltHorizSpeed = 22f;

        // ---- the bolt's light (see "the shaman's magic" below) ----
        private const int MaxWisps = 8192, MaxSparks = 4096, MaxFlashes = 128;
        private const float BoltSize = 0.50f;           // the glow's width, metres
        private const float WispsPerSecond = 150f;      // shed by each bolt in flight
        private const float SpiralSpeed = 16f;          // radians a second: the two strands wind round the bolt
        private const int SparksPerBurst = 26, WispsPerBurst = 14, WispsPerCast = 10;

        private struct Projectile
        {
            public bool Active;
            public Vector3 Pos;
            public Vector3 Vel;
            public float Age;
            public float FlightTime;
            public int TargetSoldier;
            public Vector3 HitLocalOffset; // chest/shoulder hit spot in soldier local space
            public float Shed;             // bolts only: wisps owed to the trail, carried between frames
            public float Wind;             // bolts only: where round the bolt its spiral starts
        }

        private struct BodyStuck
        {
            public bool Active;
            public int Soldier;
            public Vector3 LocalOffset; // position in soldier's local frame (X forward, Y up, Z right)
            public Vector3 LocalDir;    // arrow travel direction in soldier's local frame
            public Vector3 LastWorldPos;
            public Vector3 LastWorldDir;
        }

        private readonly Projectile[] _arrows = new Projectile[MaxFlyingArrows];
        private readonly Projectile[] _spears = new Projectile[MaxFlyingSpears];
        private readonly BodyStuck[] _bodyArrows = new BodyStuck[MaxBodyArrows];
        private readonly BodyStuck[] _bodySpears = new BodyStuck[MaxBodySpears];
        private readonly Projectile[] _bolts = new Projectile[MaxFlyingBolts];
        private int _arrowCursor, _spearCursor, _boltCursor;
        private int _bodyArrowCursor, _bodySpearCursor;

        private MultiMesh _arrowMesh = null!;
        private MultiMesh _spearMesh = null!;
        private MultiMesh _groundArrowMesh = null!;
        private MultiMesh _groundSpearMesh = null!;
        private MultiMesh _boltMesh = null!;
        private GpuParticles3D _wisps = null!, _sparks = null!, _flashes = null!;

        private readonly float[] _arrowBuf = new float[(MaxFlyingArrows + MaxBodyArrows) * FloatsPerInstance];
        private readonly float[] _spearBuf = new float[(MaxFlyingSpears + MaxBodySpears) * FloatsPerInstance];
        private readonly float[] _groundArrowBuf = new float[MaxGroundArrows * FloatsPerInstance];
        private readonly float[] _groundSpearBuf = new float[MaxGroundSpears * FloatsPerInstance];
        private readonly float[] _boltBuf = new float[MaxFlyingBolts * FloatsPerInstance];
        private int _groundArrowCount, _groundArrowCursor;
        private int _groundSpearCount, _groundSpearCursor;
        private bool _groundArrowsDirty, _groundSpearsDirty;

        private readonly Random _rng = new Random(91);

        public void Build(float mapWidth, float mapHeight)
        {
            foreach (Node child in GetChildren()) child.QueueFree();
            for (int i = 0; i < MaxFlyingArrows; i++) _arrows[i].Active = false;
            for (int i = 0; i < MaxFlyingSpears; i++) _spears[i].Active = false;
            for (int i = 0; i < MaxBodyArrows; i++) _bodyArrows[i].Active = false;
            for (int i = 0; i < MaxBodySpears; i++) _bodySpears[i].Active = false;
            for (int i = 0; i < MaxFlyingBolts; i++) _bolts[i].Active = false;
            _arrowCursor = _spearCursor = _boltCursor = 0;
            // Awake for their first few seconds, then asleep until wanted. (In Godot 4.7 a
            // particle system that has never drawn a frame loses what it is first given.)
            _magicQuiet = 0f;
            _bodyArrowCursor = _bodySpearCursor = 0;
            _groundArrowCount = _groundArrowCursor = 0;
            _groundSpearCount = _groundSpearCursor = 0;
            _groundArrowsDirty = _groundSpearsDirty = false;

            Aabb bounds = new Aabb(new Vector3(-10f, -2f, -10f), new Vector3(mapWidth + 20f, 35f, mapHeight + 20f));

            // Compact, razor-sharp jet-black arrow (0.68 m long, proportional to a 1.45 m soldier)
            ArrayMesh arrowGeo = BuildArrowMesh(length: 0.68f, shaftRadius: 0.015f, headLen: 0.13f, headRadius: 0.036f, fletchLen: 0.12f, fletchWidth: 0.042f);
            StandardMaterial3D blackArrowMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.05f, 0.05f, 0.06f),
                Metallic = 0.55f,
                Roughness = 0.30f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };

            // Heavy dark iron-tipped Orc throwing spear (1.25 m long)
            ArrayMesh spearGeo = BuildArrowMesh(length: 1.25f, shaftRadius: 0.025f, headLen: 0.22f, headRadius: 0.060f, fletchLen: 0.08f, fletchWidth: 0.032f);
            StandardMaterial3D blackSpearMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.10f, 0.08f, 0.07f),
                Metallic = 0.45f,
                Roughness = 0.42f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };

            _arrowMesh = MakeBatch("ActiveArrows", arrowGeo, blackArrowMat, MaxFlyingArrows + MaxBodyArrows, bounds, castShadows: true);
            _spearMesh = MakeBatch("ActiveSpears", spearGeo, blackSpearMat, MaxFlyingSpears + MaxBodySpears, bounds, castShadows: true);
            _groundArrowMesh = MakeBatch("GroundArrows", arrowGeo, blackArrowMat, MaxGroundArrows, bounds, castShadows: false);
            _groundSpearMesh = MakeBatch("GroundSpears", spearGeo, blackSpearMat, MaxGroundSpears, bounds, castShadows: false);

            BuildMagic(bounds, mapWidth, mapHeight);
        }

        // ---- the shaman's magic ---------------------------------------------------------------------
        //
        // A hex bolt is a ball of green light the colour of the orb in the shaman's hand. In
        // flight it sheds wisps in two strands that wind round it, hang in the air, curl in
        // the wind and float up as they die. Where it lands it goes out in a flash and
        // throws sparks, which are thrown as things with weight: they arc, fall, bounce on
        // the ground and skitter to a stop. The cast itself puffs a few wisps off the orb.
        //
        // All of it is three particle systems shared by every bolt on the field, fed one
        // particle at a time with EmitParticle (as BloodLayer feeds its droplets): never a
        // node per bolt. The sparks' bounce is the engine's own particle collision against
        // one slab under the whole map, which is all the ground a flat battlefield has.

        private static readonly Color MagicGreen = new Color(0.30f, 1.0f, 0.28f);

        private void BuildMagic(Aabb bounds, float mapWidth, float mapHeight)
        {
            Shader glow = GD.Load<Shader>("res://view/shaders/magic.gdshader");
            ShaderMaterial Glow(float energy, float core, float streak, bool faceCamera)
            {
                ShaderMaterial material = new ShaderMaterial { Shader = glow };
                material.SetShaderParameter("tint", MagicGreen);
                material.SetShaderParameter("energy", energy);
                material.SetShaderParameter("core", core);
                material.SetShaderParameter("streak", streak);
                material.SetShaderParameter("face_camera", faceCamera);
                return material;
            }

            // The bolt itself: a square that always faces the camera, with the glow drawn on it.
            _boltMesh = MakeBatch("ActiveBolts", new QuadMesh { Size = Vector2.One }, Glow(5.5f, 0.42f, 0f, true), MaxFlyingBolts, bounds, castShadows: false);

            // Wisps: light as smoke. They lose their speed to the air in a fraction of a
            // second, are pushed about by turbulence, and drift upward as they fade.
            ParticleProcessMaterial wispMotion = new ParticleProcessMaterial
            {
                Gravity = new Vector3(0f, 1.1f, 0f),
                DampingMin = 4.5f,
                DampingMax = 8f,
                ScaleMin = 0.55f,
                ScaleMax = 1.25f,
                ScaleCurve = SizeOverLife(1f, 0.75f, 0f),
                ColorRamp = ColourOverLife(new Color(1f, 1f, 1f, 1f), new Color(0.75f, 1f, 0.7f, 0.85f), new Color(0.25f, 0.85f, 0.55f, 0f)),
                LifetimeRandomness = 0.45f,
                TurbulenceEnabled = true,
                TurbulenceNoiseStrength = 1.6f,
                TurbulenceNoiseScale = 2.2f,
                TurbulenceNoiseSpeed = new Vector3(0.4f, 0.9f, 0.3f),
                TurbulenceInfluenceMin = 0.12f,
                TurbulenceInfluenceMax = 0.4f,
            };
            _wisps = MagicEmitter("MagicWisps", MaxWisps, 0.8, wispMotion, 0.17f, Glow(2.6f, 0.25f, 0f, false), bounds,
                GpuParticles3D.TransformAlignEnum.ZBillboard);

            // Sparks: things with weight. Full gravity, a little air, and the ground under them.
            ParticleProcessMaterial sparkMotion = new ParticleProcessMaterial
            {
                Gravity = new Vector3(0f, -12f, 0f),
                DampingMin = 0.5f,
                DampingMax = 1.4f,
                ScaleMin = 0.6f,
                ScaleMax = 1.3f,
                ScaleCurve = SizeOverLife(1f, 0.9f, 0f),
                ColorRamp = ColourOverLife(new Color(1f, 1f, 1f, 1f), new Color(0.8f, 1f, 0.7f, 1f), new Color(0.2f, 0.7f, 0.3f, 0f)),
                LifetimeRandomness = 0.5f,
                CollisionMode = ParticleProcessMaterial.CollisionModeEnum.Rigid,
                CollisionBounce = 0.45f,
                CollisionFriction = 0.35f,
            };
            _sparks = MagicEmitter("MagicSparks", MaxSparks, 1.7, sparkMotion, 0.075f, Glow(4.5f, 0.5f, 1.6f, false), bounds,
                GpuParticles3D.TransformAlignEnum.ZBillboardYToVelocity);
            _sparks.CollisionBaseSize = 0.03f;
            AddChild(new GpuParticlesCollisionBox3D
            {
                Name = "MagicGround",
                Size = new Vector3(mapWidth + 40f, 6f, mapHeight + 40f),
                Position = new Vector3(mapWidth / 2f, -3f, mapHeight / 2f),
            });

            // The flash where a bolt lands: one big glow that swells and is gone in a blink.
            ParticleProcessMaterial flashMotion = new ParticleProcessMaterial
            {
                Gravity = Vector3.Zero,
                ScaleCurve = SizeOverLife(0.35f, 1f, 1.15f),
                ColorRamp = ColourOverLife(new Color(1f, 1f, 1f, 0.9f), new Color(0.8f, 1f, 0.75f, 0.45f), new Color(0.3f, 0.9f, 0.4f, 0f)),
            };
            _flashes = MagicEmitter("MagicFlashes", MaxFlashes, 0.26, flashMotion, 1.7f, Glow(3.2f, 0.3f, 0f, false), bounds,
                GpuParticles3D.TransformAlignEnum.ZBillboard);
        }

        private GpuParticles3D MagicEmitter(string name, int amount, double lifetime, ParticleProcessMaterial motion, float size,
            Material material, Aabb bounds, GpuParticles3D.TransformAlignEnum align)
        {
            GpuParticles3D emitter = new GpuParticles3D
            {
                Name = name,
                Amount = amount,
                Lifetime = lifetime,
                OneShot = false,
                Emitting = false,
                Explosiveness = 0f,
                LocalCoords = false,
                FixedFps = 60,
                ProcessMaterial = motion,
                DrawPass1 = new QuadMesh { Size = new Vector2(size, size) },
                MaterialOverride = material,
                TransformAlign = align,
                VisibilityAabb = bounds,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(emitter);
            return emitter;
        }

        /// <summary>A size-over-life curve through three values: at birth, half way, at death.</summary>
        private static CurveTexture SizeOverLife(float born, float middle, float dying)
        {
            Curve curve = new Curve { MaxValue = Mathf.Max(1f, Mathf.Max(born, Mathf.Max(middle, dying))) };
            curve.AddPoint(new Vector2(0f, born));
            curve.AddPoint(new Vector2(0.5f, middle));
            curve.AddPoint(new Vector2(1f, dying));
            return new CurveTexture { Curve = curve };
        }

        /// <summary>A colour-over-life ramp through three colours.</summary>
        private static GradientTexture1D ColourOverLife(Color born, Color middle, Color dying)
        {
            Gradient gradient = new Gradient
            {
                Offsets = new[] { 0f, 0.35f, 1f },
                Colors = new[] { born, middle, dying },
            };
            return new GradientTexture1D { Gradient = gradient };
        }

        /// <summary>
        /// How fast the magic's particles live, to match the game: 0 while it is paused (so
        /// a paused battle is a still picture, sparks hanging in the air), 2 at double speed.
        /// </summary>
        public void SetPace(float speed)
        {
            if (_wisps == null) return;
            _wisps.SpeedScale = speed;
            _sparks.SpeedScale = speed;
            _flashes.SpeedScale = speed;
        }

        private const uint PlaceAndPush = (uint)(GpuParticles3D.EmitFlags.Position | GpuParticles3D.EmitFlags.Velocity);

        // The three systems are switched off while there is no magic in the air (they cost
        // about 0.4 ms a frame on the graphics card just standing by, measured), and on
        // again by the first particle asked for. Seconds since the last one:
        private float _magicQuiet;
        private const float MagicSleepsAfter = 3f;      // longer than any particle lives

        private void Emit(GpuParticles3D emitter, Vector3 at, Vector3 velocity)
        {
            _magicQuiet = 0f;
            if (!_wisps.Visible)
            {
                _wisps.Visible = true;
                _sparks.Visible = true;
                _flashes.Visible = true;
            }
            emitter.EmitParticle(new Transform3D(Basis.Identity, at), velocity, Colors.White, Colors.White, PlaceAndPush);
        }

        /// <summary>A direction picked evenly from all of them.</summary>
        private Vector3 AnyWay()
        {
            float y = Rand(-1f, 1f), turn = Rand(0f, Mathf.Tau), flat = Mathf.Sqrt(1f - y * y);
            return new Vector3(flat * Mathf.Cos(turn), y, flat * Mathf.Sin(turn));
        }

        /// <summary>The cast: a puff of wisps off the orb, thrown mostly the way the bolt goes.</summary>
        private void CastPuff(Vector3 at, Vector3 velocity)
        {
            Vector3 way = velocity.Normalized();
            for (int n = 0; n < WispsPerCast; n++)
            {
                Emit(_wisps, at + AnyWay() * 0.06f, way * Rand(1.5f, 5f) + AnyWay() * Rand(0.6f, 2.2f));
            }
        }

        /// <summary>
        /// The bolt going out: a flash, sparks thrown every way but mostly onward and up
        /// (they have to clear the body it hit before they can fall), and a knot of wisps
        /// left hanging where it was.
        /// </summary>
        private void Burst(Vector3 at, Vector3 velocity)
        {
            Vector3 onward = velocity.LengthSquared() > 1e-4f ? velocity.Normalized() : Vector3.Down;
            Vector3 flat = new Vector3(onward.X, 0f, onward.Z);
            Emit(_flashes, at, Vector3.Zero);
            for (int n = 0; n < SparksPerBurst; n++)
            {
                Vector3 way = AnyWay();
                way.Y = Mathf.Abs(way.Y) * 0.7f + 0.1f;
                // Slow enough to come down again well inside a spark's life: most land,
                // bounce once or twice and run out along the ground before they go dark.
                Emit(_sparks, at + way * 0.08f, way * Rand(2f, 6f) + flat * Rand(0.5f, 4f));
            }
            for (int n = 0; n < WispsPerBurst; n++)
            {
                Emit(_wisps, at + AnyWay() * 0.12f, AnyWay() * Rand(1f, 4.5f) + flat * Rand(0f, 2f));
            }
        }

        /// <summary>
        /// Flies the bolts: the same flight as before (SoldierLayer times the victim's
        /// flinch by it), with the trail shed along the way and the burst at the end.
        /// </summary>
        private void StepBolts(Simulation sim, float dt)
        {
            var alive = sim.Alive;
            int highWater = sim.HighWater;
            int visible = 0;
            for (int i = 0; i < _bolts.Length; i++)
            {
                if (!_bolts[i].Active) continue;
                ref Projectile p = ref _bolts[i];
                Vector3 before = p.Pos;
                p.Age += dt;
                p.Vel.Y -= BoltGravity * dt;
                p.Pos += p.Vel * dt;

                bool struck = p.Age >= p.FlightTime && p.TargetSoldier >= 0 && p.TargetSoldier < highWater && alive[p.TargetSoldier];
                if (struck || p.Pos.Y <= 0.05f || p.Age > 3.5f)
                {
                    // On a body, on the ground, or spent in the air: it goes out here.
                    Burst(new Vector3(p.Pos.X, Mathf.Max(p.Pos.Y, 0.12f), p.Pos.Z), p.Vel);
                    p.Active = false;
                    continue;
                }

                // The trail. So many wisps a second whatever the frame rate, laid evenly
                // along the stretch flown this frame, each a little way out from the bolt
                // on one of two strands that wind round its path, and flung off sideways
                // and round, so the strands open into a spiral before the air stops them.
                Vector3 way = p.Vel.Normalized();
                Vector3 side = way.Cross(Vector3.Up);
                side = side.LengthSquared() > 1e-5f ? side.Normalized() : Vector3.Right;
                Vector3 over = side.Cross(way);
                p.Shed += dt * WispsPerSecond;
                int shed = (int)p.Shed;
                p.Shed -= shed;
                for (int n = 0; n < shed; n++)
                {
                    float along = (n + Rand(0f, 1f)) / shed;
                    float angle = p.Wind + (p.Age - dt * (1f - along)) * SpiralSpeed + (n % 2) * Mathf.Pi;
                    Vector3 outward = side * Mathf.Cos(angle) + over * Mathf.Sin(angle);
                    Vector3 round = way.Cross(outward);
                    Emit(_wisps, before.Lerp(p.Pos, along) + outward * 0.09f,
                        p.Vel * Rand(0.10f, 0.22f) + outward * Rand(0.8f, 2.0f) + round * Rand(1.2f, 2.4f) + AnyWay() * 0.35f);
                }

                // The bolt's own glow throbs as it flies.
                float size = BoltSize * (1f + 0.16f * Mathf.Sin(p.Age * 34f + p.Wind));
                WriteTransform(_boltBuf, visible++, Basis.Identity.Scaled(new Vector3(size, size, size)), p.Pos);
            }
            _boltMesh.VisibleInstanceCount = visible;
            if (visible > 0) _boltMesh.Buffer = _boltBuf;

            _magicQuiet += dt;
            if (_magicQuiet > MagicSleepsAfter && _wisps.Visible)
            {
                _wisps.Visible = false;
                _sparks.Visible = false;
                _flashes.Visible = false;
            }
        }

        private MultiMesh MakeBatch(string name, Mesh geo, Material mat, int capacity, Aabb bounds, bool castShadows)
        {
            MultiMesh mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = geo,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                CustomAabb = bounds,
            };
            AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = castShadows
                    ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off,
            });
            return mm;
        }

        private static ArrayMesh BuildArrowMesh(float length, float shaftRadius, float headLen, float headRadius, float fletchLen, float fletchWidth)
        {
            SurfaceTool st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);

            float zTip = -length * 0.5f;
            float zHeadBase = zTip + headLen;
            float zTail = length * 0.5f;
            float zFletchStart = zTail - fletchLen;

            Vector3[] front =
            {
                new Vector3( shaftRadius, 0f, zHeadBase),
                new Vector3(0f,  shaftRadius, zHeadBase),
                new Vector3(-shaftRadius, 0f, zHeadBase),
                new Vector3(0f, -shaftRadius, zHeadBase),
            };
            Vector3[] back =
            {
                new Vector3( shaftRadius, 0f, zTail),
                new Vector3(0f,  shaftRadius, zTail),
                new Vector3(-shaftRadius, 0f, zTail),
                new Vector3(0f, -shaftRadius, zTail),
            };
            for (int i = 0; i < 4; i++)
            {
                int ni = (i + 1) % 4;
                AddQuad(st, front[i], front[ni], back[ni], back[i]);
            }

            Vector3 tip = new Vector3(0f, 0f, zTip);
            Vector3[] headRing =
            {
                new Vector3( headRadius, 0f, zHeadBase),
                new Vector3(0f,  headRadius * 0.55f, zHeadBase),
                new Vector3(-headRadius, 0f, zHeadBase),
                new Vector3(0f, -headRadius * 0.55f, zHeadBase),
            };
            for (int i = 0; i < 4; i++)
            {
                int ni = (i + 1) % 4;
                AddTri(st, tip, headRing[ni], headRing[i]);
            }

            AddQuad(st,
                new Vector3(-fletchWidth, 0f, zTail),
                new Vector3( fletchWidth, 0f, zTail),
                new Vector3( shaftRadius, 0f, zFletchStart),
                new Vector3(-shaftRadius, 0f, zFletchStart));
            AddQuad(st,
                new Vector3(0f, -fletchWidth, zTail),
                new Vector3(0f,  fletchWidth, zTail),
                new Vector3(0f,  shaftRadius, zFletchStart),
                new Vector3(0f, -shaftRadius, zFletchStart));

            st.GenerateNormals();
            return st.Commit();
        }

        private static void AddTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c)
        {
            st.AddVertex(a);
            st.AddVertex(b);
            st.AddVertex(c);
        }

        private static void AddQuad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            AddTri(st, a, b, c);
            AddTri(st, a, c, d);
        }

        /// <summary>Launches physics-based ballistic arrows &amp; spears for every shot fired this tick.</summary>
        public void Collect(Simulation sim)
        {
            int count = sim.ShotCount;
            if (count == 0) return;

            var fx = sim.ShotFromX;
            var fy = sim.ShotFromY;
            var tx = sim.ShotToX;
            var ty = sim.ShotToY;
            var targets = sim.ShotTarget;
            var units = sim.ShotUnit;
            var unitDefs = sim.Config.Units;

            for (int s = 0; s < count; s++)
            {
                string shooter = units[s] < unitDefs.Length ? unitDefs[units[s]].Name : "";
                bool isSpear = shooter == "orc_archer";
                bool isBolt = shooter == "goblin_shaman";
                int targetIdx = targets[s];

                // Launch from where the shot leaves the model at the first frame of its attack
                // animation (the shader starts every ranged attack with the release): the nocked
                // arrow on the bow, the throwing hand's follow-through, the shaman's orb. The
                // shooter faces its target, so the line to the target stands in for its facing.
                Vector3 from = new Vector3(FixView.ToFloat(fx[s]), 0f, FixView.ToFloat(fy[s]));
                Vector3 ahead = new Vector3(FixView.ToFloat(tx[s]), 0f, FixView.ToFloat(ty[s])) - from;
                ahead = ahead.LengthSquared() > 1e-6f ? ahead.Normalized() : new Vector3(1f, 0f, 0f);
                Vector3 across = new Vector3(-ahead.Z, 0f, ahead.X);        // the model's +z
                Vector3 launch = LaunchPoint(shooter);
                Vector3 start = from + ahead * launch.X + Vector3.Up * launch.Y + across * launch.Z;

                // Pick a specific chest/shoulder/torso hit spot on the target soldier so embedded arrows look organic
                Vector3 hitLocal = new Vector3(
                    Rand(-0.10f, 0.12f),
                    Rand(0.62f, 1.18f),
                    Rand(-0.14f, 0.14f));

                float scatterX = targetIdx >= 0 ? hitLocal.X : Rand(-0.7f, 0.7f);
                float scatterZ = targetIdx >= 0 ? hitLocal.Z : Rand(-0.7f, 0.7f);
                Vector3 target = new Vector3(FixView.ToFloat(tx[s]) + scatterX, targetIdx >= 0 ? hitLocal.Y : 0.7f, FixView.ToFloat(ty[s]) + scatterZ);

                Vector3 delta = target - start;
                float horizDist = Mathf.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
                if (horizDist < 0.2f) continue;

                float g = isBolt ? BoltGravity : isSpear ? SpearGravity : ArrowGravity;
                float speed = (isBolt ? BoltHorizSpeed : isSpear ? SpearHorizSpeed : ArrowHorizSpeed) * Rand(0.93f, 1.07f);
                float flightTime = Mathf.Clamp(horizDist / speed, 0.14f, 1.45f);

                Vector3 vel = new Vector3(
                    delta.X / flightTime,
                    (delta.Y + 0.5f * g * flightTime * flightTime) / flightTime,
                    delta.Z / flightTime);

                Projectile proj = new Projectile
                {
                    Active = true,
                    Pos = start,
                    Vel = vel,
                    Age = 0f,
                    FlightTime = flightTime,
                    TargetSoldier = targetIdx,
                    HitLocalOffset = hitLocal,
                };

                if (isBolt)
                {
                    proj.Wind = Rand(0f, Mathf.Tau);
                    CastPuff(start, vel);
                    _bolts[_boltCursor] = proj;
                    _boltCursor = (_boltCursor + 1) % MaxFlyingBolts;
                }
                else if (isSpear)
                {
                    _spears[_spearCursor] = proj;
                    _spearCursor = (_spearCursor + 1) % MaxFlyingSpears;
                }
                else
                {
                    _arrows[_arrowCursor] = proj;
                    _arrowCursor = (_arrowCursor + 1) % MaxFlyingArrows;
                }
            }
        }

        /// <summary>
        /// Where each kind of shot leaves its shooter, in the shooter's own frame (x ahead, y up,
        /// z across), as the soldier shader draws the release. Keep in step with the attack
        /// branches of <c>shaders/soldier.gdshader</c>.
        /// </summary>
        private static Vector3 LaunchPoint(string shooter)
        {
            switch (shooter)
            {
                case "human_archer": return new Vector3(0.58f, 1.14f, 0.06f);    // the nocked arrow's middle (tools/unit_convert prints it: launch_point)
                case "elf_archer": return new Vector3(0.58f, 1.185f, 0.06f);    // the same on the elf bowman, who holds it a little higher (launch_point again)
                case "orc_archer": return new Vector3(0.16f, 1.34f, 0.28f);      // the middle of the javelin cocked over his shoulder (tools/unit_convert prints it: launch_point)
                case "goblin_shaman": return new Vector3(0.72f, 1.00f, -0.21f);  // the orb, thrust out
                default: return new Vector3(0.40f, 1.10f, 0f);
            }
        }

        /// <summary>Integrates ballistic physics, updates arrows stuck inside living soldiers, and bakes ground hits.</summary>
        public void Step(Simulation sim, float delta)
        {
            if (_arrowMesh == null) return;

            StepKind(sim, _arrows, _bodyArrows, ref _bodyArrowCursor, _arrowMesh, _arrowBuf, ArrowGravity, isSpear: false, delta);
            StepKind(sim, _spears, _bodySpears, ref _bodySpearCursor, _spearMesh, _spearBuf, SpearGravity, isSpear: true, delta);
            StepBolts(sim, delta);

            if (_groundArrowsDirty)
            {
                _groundArrowMesh.VisibleInstanceCount = _groundArrowCount;
                _groundArrowMesh.Buffer = _groundArrowBuf;
                _groundArrowsDirty = false;
            }
            if (_groundSpearsDirty)
            {
                _groundSpearMesh.VisibleInstanceCount = _groundSpearCount;
                _groundSpearMesh.Buffer = _groundSpearBuf;
                _groundSpearsDirty = false;
            }
        }

        private void StepKind(
            Simulation sim, Projectile[] flying, BodyStuck[] bodyStuck, ref int bodyCursor,
            MultiMesh mesh, float[] buffer, float gravity, bool isSpear, float dt, bool sticks = true)
        {
            var alive = sim.Alive;
            var posX = sim.PosX;
            var posY = sim.PosY;
            var faceX = sim.FaceX;
            var faceY = sim.FaceY;
            int highWater = sim.HighWater;

            int visible = 0;

            // 1. Step all flying projectiles under gravity
            for (int i = 0; i < flying.Length; i++)
            {
                if (!flying[i].Active) continue;
                ref Projectile p = ref flying[i];

                p.Age += dt;
                p.Vel.Y -= gravity * dt;
                p.Pos += p.Vel * dt;

                // Did it reach its target soldier?
                if (p.Age >= p.FlightTime && p.TargetSoldier >= 0 && p.TargetSoldier < highWater && alive[p.TargetSoldier])
                {
                    if (!sticks)
                    {
                        p.Active = false;       // a bolt bursts on arrival and leaves nothing
                        continue;
                    }
                    int s = p.TargetSoldier;
                    Vector3 worldDir = p.Vel.LengthSquared() > 1e-4f ? p.Vel.Normalized() : Vector3.Down;
                    Basis soldierBasis = SoldierBasis(faceX[s], faceY[s]);
                    // Transform arrow direction into the soldier's local frame so it rotates with them!
                    Vector3 localDir = soldierBasis.Inverse() * worldDir;
                    // Pull slightly back along localDir so the shaft juts cleanly out of the torso
                    Vector3 embedLocal = p.HitLocalOffset - localDir * (isSpear ? 0.34f : 0.18f);

                    Vector3 sPos = new Vector3(FixView.ToFloat(posX[s]), 0f, FixView.ToFloat(posY[s]));
                    bodyStuck[bodyCursor] = new BodyStuck
                    {
                        Active = true,
                        Soldier = s,
                        LocalOffset = embedLocal,
                        LocalDir = localDir,
                        LastWorldPos = sPos + soldierBasis * embedLocal,
                        LastWorldDir = worldDir,
                    };
                    bodyCursor = (bodyCursor + 1) % bodyStuck.Length;
                    p.Active = false;
                    continue;
                }

                // Missed or target died in flight: embed into the ground on impact
                if (p.Pos.Y <= 0.05f || p.Age > 3.5f)
                {
                    if (sticks && p.Pos.Y <= 0.05f && p.Vel.LengthSquared() > 1f)
                    {
                        Vector3 dir = p.Vel.Normalized();
                        Vector3 stuckPos = new Vector3(p.Pos.X, 0.04f, p.Pos.Z) - dir * (isSpear ? 0.34f : 0.18f);
                        RecordGroundStuck(isSpear, Basis.LookingAt(dir, Vector3.Up), stuckPos);
                    }
                    p.Active = false;
                    continue;
                }

                Basis basis = p.Vel.LengthSquared() > 1e-4f
                    ? Basis.LookingAt(p.Vel.Normalized(), Vector3.Up)
                    : Basis.Identity;
                WriteTransform(buffer, visible++, basis, p.Pos);
            }

            // 2. Render all arrows/spears currently stuck inside living soldiers (moving & turning with them!)
            for (int i = 0; i < bodyStuck.Length; i++)
            {
                if (!bodyStuck[i].Active) continue;
                ref BodyStuck b = ref bodyStuck[i];
                int s = b.Soldier;
                if (s < 0 || s >= highWater || !alive[s])
                {
                    // Soldier died: leave the embedded arrow resting on the ground where they fell
                    Vector3 dropDir = b.LastWorldDir.LengthSquared() > 1e-4f ? b.LastWorldDir.Normalized() : Vector3.Forward;
                    Vector3 flatDir = new Vector3(dropDir.X, -0.35f, dropDir.Z).Normalized();
                    Vector3 groundPos = new Vector3(b.LastWorldPos.X, 0.08f, b.LastWorldPos.Z);
                    RecordGroundStuck(isSpear, Basis.LookingAt(flatDir, Vector3.Up), groundPos);
                    b.Active = false;
                    continue;
                }

                Basis sBasis = SoldierBasis(faceX[s], faceY[s]);
                Vector3 worldPos = new Vector3(FixView.ToFloat(posX[s]), 0f, FixView.ToFloat(posY[s])) + sBasis * b.LocalOffset;
                Vector3 worldDir = (sBasis * b.LocalDir).Normalized();
                b.LastWorldPos = worldPos;
                b.LastWorldDir = worldDir;

                WriteTransform(buffer, visible++, Basis.LookingAt(worldDir, Vector3.Up), worldPos);
            }

            mesh.VisibleInstanceCount = visible;
            if (visible > 0)
            {
                mesh.Buffer = buffer;
            }
        }

        private static Basis SoldierBasis(int fxRaw, int fyRaw)
        {
            float fx = fxRaw * FixView.RawToUnits;
            float fz = fyRaw * FixView.RawToUnits;
            float len = Mathf.Sqrt(fx * fx + fz * fz);
            if (len < 1e-4f) { fx = 1f; fz = 0f; }
            else { fx /= len; fz /= len; }
            return new Basis(new Vector3(fx, 0f, fz), Vector3.Up, new Vector3(-fz, 0f, fx));
        }

        private void RecordGroundStuck(bool isSpear, Basis basis, Vector3 pos)
        {
            if (isSpear)
            {
                WriteTransform(_groundSpearBuf, _groundSpearCursor, basis, pos);
                _groundSpearCursor = (_groundSpearCursor + 1) % MaxGroundSpears;
                if (_groundSpearCount < MaxGroundSpears) _groundSpearCount++;
                _groundSpearsDirty = true;
            }
            else
            {
                WriteTransform(_groundArrowBuf, _groundArrowCursor, basis, pos);
                _groundArrowCursor = (_groundArrowCursor + 1) % MaxGroundArrows;
                if (_groundArrowCount < MaxGroundArrows) _groundArrowCount++;
                _groundArrowsDirty = true;
            }
        }

        private static void WriteTransform(float[] buffer, int index, Basis basis, Vector3 pos)
        {
            int o = index * FloatsPerInstance;
            buffer[o + 0] = basis.X.X; buffer[o + 1] = basis.Y.X; buffer[o + 2] = basis.Z.X; buffer[o + 3] = pos.X;
            buffer[o + 4] = basis.X.Y; buffer[o + 5] = basis.Y.Y; buffer[o + 6] = basis.Z.Y; buffer[o + 7] = pos.Y;
            buffer[o + 8] = basis.X.Z; buffer[o + 9] = basis.Y.Z; buffer[o + 10] = basis.Z.Z; buffer[o + 11] = pos.Z;
        }

        private float Rand(float from, float to)
        {
            return from + (float)_rng.NextDouble() * (to - from);
        }
    }
}
