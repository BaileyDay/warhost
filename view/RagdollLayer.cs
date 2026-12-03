using System;
using System.Collections.Generic;
using Godot;

namespace Warhost.View
{
    /// <summary>
    /// Physics ragdolls for soldiers killed near the camera, made of the soldier's own model.
    /// <see cref="RagdollRig"/> takes each model apart into its head, torso, pelvis, arms,
    /// legs and weapon; a ragdoll is one rigid body per piece, jointed at the neck, spine,
    /// shoulders and hips, with the weapon let go. The collision boxes are fitted to the
    /// model's own blocks, so the body comes to rest on what can be seen.
    ///
    /// Nothing is drawn per ragdoll: each piece of each model has two MultiMeshes, one for
    /// the bodies still moving (rewritten every frame) and one for those that have come to
    /// rest (written once, kept for the battle). A body at rest gives its physics back and
    /// stays exactly as it landed. At most <see cref="MaxFlying"/> are in motion at once;
    /// past that, and for deaths away from the camera, SoldierLayer topples the body instead.
    /// View only.
    /// </summary>
    public partial class RagdollLayer : Node3D
    {
        private const int MaxFlying = 48;
        private const int FloatsPerInstance = 16;
        private const int FirstLyingCapacity = 256;
        private const uint GroundLayer = 1u << 15; // Layer 16: dedicated ragdoll ground plane
        private const uint BoneLayer = 1u << 16;   // Layer 17: ragdoll bones

        // Pelvis, torso, head, two arms, two legs, two weapons.
        private static readonly float[] BoneMass = { 2.4f, 3.2f, 1.1f, 0.9f, 0.9f, 1.4f, 1.4f, 0.8f, 0.6f };

        // Bodies darken as they go down, so the fallen read as ground, not as troops
        // (the same two shades as SoldierLayer's toppled bodies).
        private const float StandingShade = 0.62f, FallenShade = 0.40f, DarkensOver = 0.9f;

        private sealed class Doll
        {
            public int Model, Team, Pattern;
            public float Age, RestTime, BloodRed, BloodGreen;
            public readonly RigidBody3D?[] Bones = new RigidBody3D?[RagdollRig.BoneCount];
        }

        /// <summary>One soldier model: its pieces, the batches they are drawn in, and physics bodies waiting for use.</summary>
        private sealed class Batch
        {
            public RagdollRig Rig = null!;
            public readonly MultiMesh?[] Flying = new MultiMesh?[RagdollRig.BoneCount];
            public readonly MultiMesh?[] Lying = new MultiMesh?[RagdollRig.BoneCount];
            public readonly float[][] FlyingBuffers = new float[RagdollRig.BoneCount][];
            public readonly float[][] LyingBuffers = new float[RagdollRig.BoneCount][];
            public int LyingCount, LyingCapacity;
            public readonly Stack<Doll> Spare = new Stack<Doll>();
        }

        private Batch[] _batches = Array.Empty<Batch>();
        private readonly List<Doll> _flying = new List<Doll>();
        private readonly Random _rng = new Random(73);
        private PhysicsMaterial _bonePhysMat = null!;

        public bool ShowDeathMarks = true;

        /// <summary>How many bodies this layer is drawing, in motion and at rest.</summary>
        public int BodyCount
        {
            get
            {
                int total = _flying.Count;
                for (int m = 0; m < _batches.Length; m++) total += _batches[m].LyingCount;
                return total;
            }
        }

        /// <summary>Starts afresh for a battle. The models are SoldierLayer's, in its order.</summary>
        public void Build(Mesh[] unitMeshes, float mapWidth, float mapHeight)
        {
            foreach (Node child in GetChildren()) child.QueueFree();
            _flying.Clear();

            _bonePhysMat = new PhysicsMaterial
            {
                Friction = 0.78f,
                Bounce = 0.24f,
            };

            // Dedicated infinite ground collider at Y = 0 for ragdoll bones.
            StaticBody3D ground = new StaticBody3D
            {
                Name = "RagdollGround",
                CollisionLayer = GroundLayer,
                CollisionMask = 0,
                PhysicsMaterialOverride = new PhysicsMaterial { Friction = 0.85f, Bounce = 0.18f },
            };
            ground.AddChild(new CollisionShape3D
            {
                Shape = new WorldBoundaryShape3D { Plane = new Plane(Vector3.Up, 0f) },
            });
            AddChild(ground);

            // The soldiers' own shader, standing still: the pieces are moved whole, so
            // neither the living animations nor the toppled bodies' slack limbs apply.
            ShaderMaterial material = new ShaderMaterial { Shader = GD.Load<Shader>("res://view/shaders/soldier.gdshader") };
            material.SetShaderParameter("idle_style", 0);
            material.SetShaderParameter("blood_coded", true);

            Aabb bounds = new Aabb(new Vector3(-10f, -2f, -10f), new Vector3(mapWidth + 20f, 12f, mapHeight + 20f));
            _batches = new Batch[unitMeshes.Length];
            for (int m = 0; m < unitMeshes.Length; m++)
            {
                Batch batch = new Batch { Rig = RagdollRig.For(unitMeshes[m], m), LyingCapacity = FirstLyingCapacity };
                for (int b = 0; b < RagdollRig.BoneCount; b++)
                {
                    Mesh? part = batch.Rig.Parts[b];
                    if (part == null) continue;

                    batch.FlyingBuffers[b] = new float[MaxFlying * FloatsPerInstance];
                    batch.Flying[b] = NewMesh(MaxFlying, part, bounds);
                    AddChild(new MultiMeshInstance3D
                    {
                        Multimesh = batch.Flying[b],
                        MaterialOverride = material,
                        Name = "Flying" + m + "_" + b,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    });

                    batch.LyingBuffers[b] = new float[FirstLyingCapacity * FloatsPerInstance];
                    batch.Lying[b] = NewMesh(FirstLyingCapacity, part, bounds);
                    AddChild(new MultiMeshInstance3D
                    {
                        Multimesh = batch.Lying[b],
                        MaterialOverride = material,
                        Name = "Lying" + m + "_" + b,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                }
                _batches[m] = batch;
            }
        }

        private static MultiMesh NewMesh(int instances, Mesh mesh, Aabb bounds)
        {
            return new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                Mesh = mesh,
                InstanceCount = instances,
                VisibleInstanceCount = 0,
                CustomAabb = bounds,
            };
        }

        /// <summary>A set of bodies and joints for one model, standing at the origin and held still until wanted.</summary>
        private Doll MakeDoll(int model)
        {
            RagdollRig rig = _batches[model].Rig;
            Node3D root = new Node3D { Name = "Doll" };
            AddChild(root);

            // Every body sits at the model's own origin with its boxes where the model has
            // them, so a body's transform is its piece's transform and nothing needs offsetting.
            Doll doll = new Doll { Model = model };
            for (int b = 0; b < RagdollRig.BoneCount; b++)
            {
                if (rig.Parts[b] == null) continue;
                bool weapon = b >= RagdollRig.WeaponA;
                RigidBody3D body = new RigidBody3D
                {
                    Name = "Bone" + b,
                    Mass = BoneMass[b],
                    GravityScale = 1.65f,
                    LinearDamp = 0.25f,
                    AngularDamp = weapon ? 0.3f : 0.45f,
                    CollisionLayer = BoneLayer,
                    CollisionMask = GroundLayer,
                    PhysicsMaterialOverride = _bonePhysMat,
                    FreezeMode = RigidBody3D.FreezeModeEnum.Static,
                    Freeze = true,
                };
                RagdollRig.Box[] boxes = rig.Boxes[b];
                for (int i = 0; i < boxes.Length; i++)
                {
                    body.AddChild(new CollisionShape3D { Shape = boxes[i].Shape, Transform = boxes[i].At });
                }
                root.AddChild(body);
                doll.Bones[b] = body;
            }

            // Real ConeTwistJoint3D constraints (anatomical swing & twist limits). Weapons have none: the hand lets go.
            AddJoint(root, "Spine", doll.Bones[RagdollRig.Pelvis], doll.Bones[RagdollRig.Torso], rig.Joints[RagdollRig.Spine], 0.70f, 0.45f);
            AddJoint(root, "Neck", doll.Bones[RagdollRig.Torso], doll.Bones[RagdollRig.Head], rig.Joints[RagdollRig.Neck], 0.85f, 0.65f);
            AddJoint(root, "ShoulderA", doll.Bones[RagdollRig.Torso], doll.Bones[RagdollRig.ArmA], rig.Joints[RagdollRig.ShoulderA], 1.45f, 0.90f);
            AddJoint(root, "ShoulderB", doll.Bones[RagdollRig.Torso], doll.Bones[RagdollRig.ArmB], rig.Joints[RagdollRig.ShoulderB], 1.45f, 0.90f);
            AddJoint(root, "HipA", doll.Bones[RagdollRig.Pelvis], doll.Bones[RagdollRig.LegA], rig.Joints[RagdollRig.HipA], 1.15f, 0.55f);
            AddJoint(root, "HipB", doll.Bones[RagdollRig.Pelvis], doll.Bones[RagdollRig.LegB], rig.Joints[RagdollRig.HipB], 1.15f, 0.55f);
            return doll;
        }

        private static void AddJoint(Node3D parent, string name, RigidBody3D? a, RigidBody3D? b, Vector3 pivot, float swingRad, float twistRad)
        {
            if (a == null || b == null) return;
            ConeTwistJoint3D joint = new ConeTwistJoint3D
            {
                Name = name,
                Position = pivot,
                NodeA = a.GetPath(),
                NodeB = b.GetPath(),
                ExcludeNodesFromCollision = true,
            };
            joint.SetParam(ConeTwistJoint3D.Param.SwingSpan, swingRad);
            joint.SetParam(ConeTwistJoint3D.Param.TwistSpan, twistRad);
            parent.AddChild(joint);
        }

        /// <summary>
        /// Attempts to spawn a physics ragdoll for a nearby dying soldier, standing where and
        /// as the soldier stood. Returns true if one was spawned (so SoldierLayer does not
        /// also topple a body).
        /// </summary>
        public bool TrySpawn(
            int unit, int team, Vector3 feet, Vector3 blowDir, Vector3 facing,
            Vector3 cameraFocus, float cameraDistance,
            float bloodRed, float bloodGreen, int pattern)
        {
            if (cameraDistance > 175f) return false;
            float dx = feet.X - cameraFocus.X;
            float dz = feet.Z - cameraFocus.Z;
            if (dx * dx + dz * dz > 78f * 78f) return false;
            if (unit < 0 || unit >= _batches.Length || _flying.Count >= MaxFlying) return false;

            Batch batch = _batches[unit];
            if (batch.Rig.Parts[RagdollRig.Torso] == null || batch.Rig.Parts[RagdollRig.Pelvis] == null) return false;
            Doll s = batch.Spare.Count > 0 ? batch.Spare.Pop() : MakeDoll(unit);
            s.Age = 0f;
            s.RestTime = 0f;
            s.Team = team;
            s.BloodRed = bloodRed;
            s.BloodGreen = bloodGreen;
            s.Pattern = pattern;

            // Place the ragdoll upright at the soldier's position, facing their last direction.
            Vector3 fwd = new Vector3(facing.X, 0f, facing.Z);
            if (fwd.LengthSquared() < 1e-4f) fwd = Vector3.Right;
            else fwd = fwd.Normalized();
            Basis orient = new Basis(fwd, Vector3.Up, new Vector3(-fwd.Z, 0f, fwd.X));
            Transform3D baseXf = new Transform3D(orient, new Vector3(feet.X, 0.04f, feet.Z));

            for (int b = 0; b < s.Bones.Length; b++)
            {
                RigidBody3D? bone = s.Bones[b];
                if (bone == null) continue;
                bone.Freeze = true;
                bone.GlobalTransform = baseXf;
                bone.LinearVelocity = Vector3.Zero;
                bone.AngularVelocity = Vector3.Zero;
            }
            Freeze(s, false);

            // Launch the ragdoll with real physics impulse along the killing blow!
            Vector3 dir = new Vector3(blowDir.X, 0f, blowDir.Z);
            if (dir.LengthSquared() < 1e-4f) dir = fwd;
            else dir = dir.Normalized();

            float sideSpread = Rand(-0.35f, 0.35f);
            Vector3 side = new Vector3(-dir.Z, 0f, dir.X);
            Vector3 launchDir = (dir + side * sideSpread).Normalized();

            // Dramatic knockback + upward pop so bodies visibly fly and tumble with limbs flailing!
            float horizSpeed = Rand(6.5f, 13.5f);
            float upSpeed = Rand(4.2f, 8.2f);
            Vector3 baseVel = launchDir * horizSpeed + Vector3.Up * upSpeed;

            // Apply slightly varied velocities across bones so the body whips & rotates organically.
            Push(s, RagdollRig.Torso, baseVel * 1.15f);
            Push(s, RagdollRig.Pelvis, baseVel * 0.95f);
            Push(s, RagdollRig.Head, baseVel * 1.28f + Vector3.Up * Rand(0.5f, 2.2f));
            Push(s, RagdollRig.ArmA, baseVel * Rand(0.95f, 1.35f) + side * Rand(-2.5f, 2.5f));
            Push(s, RagdollRig.ArmB, baseVel * Rand(0.95f, 1.35f) + side * Rand(-2.5f, 2.5f));
            Push(s, RagdollRig.LegA, baseVel * Rand(0.70f, 1.05f));
            Push(s, RagdollRig.LegB, baseVel * Rand(0.70f, 1.05f));

            // Spin torque on torso & pelvis for tumbling somersaults.
            Vector3 tumbleAxis = Vector3.Up.Cross(launchDir).Normalized();
            Spin(s, RagdollRig.Torso, tumbleAxis * Rand(5.0f, 12.0f) + Vector3.Up * Rand(-6.0f, 6.0f));
            Spin(s, RagdollRig.Pelvis, tumbleAxis * Rand(3.0f, 8.0f));

            // The weapon leaves the hand and goes its own way, end over end.
            for (int w = RagdollRig.WeaponA; w <= RagdollRig.WeaponB; w++)
            {
                Push(s, w, baseVel * Rand(0.75f, 1.25f) + side * Rand(-3.0f, 3.0f) + Vector3.Up * Rand(0f, 2.5f));
                Spin(s, w, tumbleAxis * Rand(-9.0f, 9.0f) + Vector3.Up * Rand(-7.0f, 7.0f) + launchDir * Rand(-4.0f, 4.0f));
            }

            _flying.Add(s);
            return true;
        }

        private static void Push(Doll doll, int bone, Vector3 velocity)
        {
            RigidBody3D? body = doll.Bones[bone];
            if (body != null) body.LinearVelocity = velocity;
        }

        private static void Spin(Doll doll, int bone, Vector3 velocity)
        {
            RigidBody3D? body = doll.Bones[bone];
            if (body != null) body.AngularVelocity = velocity;
        }

        private static void Freeze(Doll doll, bool freeze)
        {
            for (int i = 0; i < doll.Bones.Length; i++)
            {
                RigidBody3D? body = doll.Bones[i];
                if (body == null) continue;
                body.Freeze = freeze;
                if (!freeze) body.Sleeping = false;
            }
        }

        private static float SpeedSquared(Doll doll, int bone)
        {
            RigidBody3D? body = doll.Bones[bone];
            return body == null ? 0f : body.LinearVelocity.LengthSquared();
        }

        /// <summary>Whether the ragdoll has come to rest on the ground, weapon and all.</summary>
        private bool AtRest(Doll s, float dt)
        {
            s.Age += dt;
            float body = SpeedSquared(s, RagdollRig.Torso) + SpeedSquared(s, RagdollRig.Pelvis);
            float weapons = SpeedSquared(s, RagdollRig.WeaponA) + SpeedSquared(s, RagdollRig.WeaponB);
            Vector3 pelvis = s.Bones[RagdollRig.Pelvis]!.GlobalTransform * _batches[s.Model].Rig.Middle[RagdollRig.Pelvis];
            if (body < 0.08f && weapons < 0.25f && pelvis.Y < 0.75f)
            {
                s.RestTime += dt;
                if (s.RestTime >= 0.65f || s.Age >= 4.0f) return true;
            }
            else
            {
                s.RestTime = 0f;
            }
            return s.Age >= 4.5f;
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            Span<int> used = stackalloc int[_batches.Length];

            for (int i = _flying.Count - 1; i >= 0; i--)
            {
                Doll s = _flying[i];
                Batch batch = _batches[s.Model];
                Color coded = SoldierLayer.Coded(TeamColors.Body[s.Team], s.BloodRed, s.BloodGreen, s.Pattern);

                if (AtRest(s, dt))
                {
                    // Down for good: written once into the batch of the fallen, exactly as it
                    // lies, and its physics goes back on the pile.
                    if (batch.LyingCount == batch.LyingCapacity) Grow(batch);
                    int row = batch.LyingCount++;
                    float packed = SoldierLayer.PackCustomA(FallenShade, false, false, false, 0, 0f);
                    for (int b = 0; b < RagdollRig.BoneCount; b++)
                    {
                        MultiMesh? lying = batch.Lying[b];
                        if (lying == null) continue;
                        Transform3D at = s.Bones[b]!.GlobalTransform;
                        SoldierLayer.WriteTransformAndColor(batch.LyingBuffers[b], row * FloatsPerInstance, at.Basis, at.Origin, coded, packed);
                        lying.SetInstanceTransform(row, at);
                        lying.SetInstanceCustomData(row, new Color(coded.R, coded.G, coded.B, packed));
                    }
                    Freeze(s, true);
                    batch.Spare.Push(s);
                    _flying.RemoveAt(i);
                    continue;
                }

                float shade = Mathf.Lerp(StandingShade, FallenShade, Mathf.Clamp(s.Age / DarkensOver, 0f, 1f));
                float custom = SoldierLayer.PackCustomA(shade, false, false, false, 0, 0f);
                int o = used[s.Model]++ * FloatsPerInstance;
                for (int b = 0; b < RagdollRig.BoneCount; b++)
                {
                    if (batch.Flying[b] == null) continue;
                    Transform3D at = s.Bones[b]!.GlobalTransform;
                    SoldierLayer.WriteTransformAndColor(batch.FlyingBuffers[b], o, at.Basis, at.Origin, coded, custom);
                }
            }

            for (int m = 0; m < _batches.Length; m++)
            {
                Batch batch = _batches[m];
                for (int b = 0; b < RagdollRig.BoneCount; b++)
                {
                    MultiMesh? flying = batch.Flying[b];
                    if (flying == null) continue;
                    if (used[m] > 0) flying.Buffer = batch.FlyingBuffers[b];
                    flying.VisibleInstanceCount = ShowDeathMarks ? used[m] : 0;
                    batch.Lying[b]!.VisibleInstanceCount = ShowDeathMarks ? batch.LyingCount : 0;
                }
            }
        }

        private static void Grow(Batch batch)
        {
            batch.LyingCapacity *= 2;
            for (int b = 0; b < RagdollRig.BoneCount; b++)
            {
                MultiMesh? lying = batch.Lying[b];
                if (lying == null) continue;
                Array.Resize(ref batch.LyingBuffers[b], batch.LyingCapacity * FloatsPerInstance);
                lying.InstanceCount = batch.LyingCapacity;
                lying.Buffer = batch.LyingBuffers[b];
            }
        }

        private float Rand(float from, float to)
        {
            return from + (float)_rng.NextDouble() * (to - from);
        }
    }
}
