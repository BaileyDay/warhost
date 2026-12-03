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
        private const int FloatsPerInstance = 12; // Transform3D only

        private const float ArrowGravity = 28f;
        private const float SpearGravity = 24f;
        private const float ArrowHorizSpeed = 38f;
        private const float SpearHorizSpeed = 27f;

        private struct Projectile
        {
            public bool Active;
            public Vector3 Pos;
            public Vector3 Vel;
            public float Age;
            public float FlightTime;
            public int TargetSoldier;
            public Vector3 HitLocalOffset; // chest/shoulder hit spot in soldier local space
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
        private int _arrowCursor, _spearCursor;
        private int _bodyArrowCursor, _bodySpearCursor;

        private MultiMesh _arrowMesh = null!;
        private MultiMesh _spearMesh = null!;
        private MultiMesh _groundArrowMesh = null!;
        private MultiMesh _groundSpearMesh = null!;

        private readonly float[] _arrowBuf = new float[(MaxFlyingArrows + MaxBodyArrows) * FloatsPerInstance];
        private readonly float[] _spearBuf = new float[(MaxFlyingSpears + MaxBodySpears) * FloatsPerInstance];
        private readonly float[] _groundArrowBuf = new float[MaxGroundArrows * FloatsPerInstance];
        private readonly float[] _groundSpearBuf = new float[MaxGroundSpears * FloatsPerInstance];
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
            _arrowCursor = _spearCursor = 0;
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
                bool isSpear = units[s] < unitDefs.Length && unitDefs[units[s]].Name == "orc_archer";
                int targetIdx = targets[s];
                Vector3 start = new Vector3(FixView.ToFloat(fx[s]), isSpear ? 1.38f : 1.22f, FixView.ToFloat(fy[s]));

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

                float g = isSpear ? SpearGravity : ArrowGravity;
                float speed = (isSpear ? SpearHorizSpeed : ArrowHorizSpeed) * Rand(0.93f, 1.07f);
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

                if (isSpear)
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

        /// <summary>Integrates ballistic physics, updates arrows stuck inside living soldiers, and bakes ground hits.</summary>
        public void Step(Simulation sim, float delta)
        {
            if (_arrowMesh == null) return;

            StepKind(sim, _arrows, _bodyArrows, ref _bodyArrowCursor, _arrowMesh, _arrowBuf, ArrowGravity, isSpear: false, delta);
            StepKind(sim, _spears, _bodySpears, ref _bodySpearCursor, _spearMesh, _spearBuf, SpearGravity, isSpear: true, delta);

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
            MultiMesh mesh, float[] buffer, float gravity, bool isSpear, float dt)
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
                    if (p.Pos.Y <= 0.05f && p.Vel.LengthSquared() > 1f)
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
