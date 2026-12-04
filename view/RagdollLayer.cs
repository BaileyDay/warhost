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

        // ---- dismemberment (the owner asked for it; Settings: "Heavy gore") ----
        // A ragdoll is already a body in pieces held by joints, so a limb comes off by
        // letting its joint go. Which joint, the bone on the body's side of it, and the
        // bone that comes away:
        private static readonly int[] JointBody = { RagdollRig.Pelvis, RagdollRig.Torso, RagdollRig.Torso, RagdollRig.Torso, RagdollRig.Pelvis, RagdollRig.Pelvis };
        private static readonly int[] JointPart = { RagdollRig.Torso, RagdollRig.Head, RagdollRig.ArmA, RagdollRig.ArmB, RagdollRig.LegA, RagdollRig.LegB };
        private const int JointCount = 6;
        /// <summary>How often a body that dies as a ragdoll loses something.</summary>
        private const float SeverChance = 0.45f;
        // A stump bleeds in beats that weaken: so many drops a second at full pressure from
        // the body's side (where the heart is) and from the part's, for this long.
        private const float JetRate = 85f, PartRate = 28f, BleedsFor = 2.8f, BeatsPerSecond = 2.4f;
        // How wide each cut face is (across, and front to back), before the model's own
        // build is allowed for: waist, neck, shoulders, hips. And how thick the slab is.
        private static readonly float[] CapAcross = { 0.34f, 0.17f, 0.15f, 0.15f, 0.18f, 0.18f };
        private static readonly float[] CapDeep = { 0.23f, 0.17f, 0.15f, 0.15f, 0.18f, 0.18f };
        private static readonly float[] ModelBuild = { 1.0f, 1.3f, 0.95f, 1.0f, 1.3f, 0.95f };      // humans, orcs, elves, and their archers
        private const int CapFloats = 16;      // a transform and a colour
        private static readonly Color RedFlesh = new Color(0.80f, 0.07f, 0.07f), GreenFlesh = new Color(0.30f, 0.62f, 0.16f);

        // Bodies darken as they go down, so the fallen read as ground, not as troops
        // (the same two shades as SoldierLayer's toppled bodies).
        private const float StandingShade = 0.62f, FallenShade = 0.40f, DarkensOver = 0.9f;

        private sealed class Doll
        {
            public int Model, Team, Pattern;
            public float Age, RestTime, BloodRed, BloodGreen;
            public readonly RigidBody3D?[] Bones = new RigidBody3D?[RagdollRig.BoneCount];
            public readonly ConeTwistJoint3D?[] Joints = new ConeTwistJoint3D?[JointCount];
            public int Cut;                 // one bit for each joint that has been let go
            public bool Green;              // bleeds green
            // Where each cut end last left a mark on the ground (the body's side, then the part's).
            public readonly Vector3[] LastMark = new Vector3[JointCount * 2];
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
            // Where the cut face sits on each side of each joint, in the model's own space.
            public readonly Transform3D[] CapOnBody = new Transform3D[JointCount];
            public readonly Transform3D[] CapOnPart = new Transform3D[JointCount];
            public readonly Vector3[] CutAxis = new Vector3[JointCount];       // from the joint toward the part
        }

        private Batch[] _batches = Array.Empty<Batch>();
        private readonly List<Doll> _flying = new List<Doll>();
        private readonly Random _rng = new Random(73);
        private PhysicsMaterial _bonePhysMat = null!;

        public bool ShowDeathMarks = true;
        /// <summary>Whether bodies may lose heads and limbs. (Settings: "Heavy gore", and blood must be on.)</summary>
        public bool Heavy = true;
        /// <summary>Where the stumps' blood goes. Without it they are cut but dry.</summary>
        public BloodLayer? Blood;

        // The cut faces, all models together: those on bodies still moving, and those at rest.
        private MultiMesh _capsFlying = null!, _capsLying = null!;
        private float[] _capsFlyingBuffer = Array.Empty<float>();
        private int _capsLyingCount, _capsLyingCapacity;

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
                // A painted model wants its picture, so it gets a material of its own.
                ShaderMaterial pieces = material;
                if (SoldierLayer.IsPainted(m))
                {
                    pieces = (ShaderMaterial)material.Duplicate();
                    SoldierLayer.Paint(pieces, m);
                }
                for (int b = 0; b < RagdollRig.BoneCount; b++)
                {
                    Mesh? part = batch.Rig.Parts[b];
                    if (part == null) continue;

                    batch.FlyingBuffers[b] = new float[MaxFlying * FloatsPerInstance];
                    batch.Flying[b] = NewMesh(MaxFlying, part, bounds);
                    AddChild(new MultiMeshInstance3D
                    {
                        Multimesh = batch.Flying[b],
                        MaterialOverride = pieces,
                        Name = "Flying" + m + "_" + b,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    });

                    batch.LyingBuffers[b] = new float[FirstLyingCapacity * FloatsPerInstance];
                    batch.Lying[b] = NewMesh(FirstLyingCapacity, part, bounds);
                    AddChild(new MultiMeshInstance3D
                    {
                        Multimesh = batch.Lying[b],
                        MaterialOverride = pieces,
                        Name = "Lying" + m + "_" + b,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                }
                PlaceCaps(batch, m);
                _batches[m] = batch;
            }

            // The cut faces. One slab-and-bone mesh serves every joint of every model: each
            // instance is stretched to its joint's width.
            ShaderMaterial flesh = new ShaderMaterial { Shader = GD.Load<Shader>("res://view/shaders/stump.gdshader") };
            Mesh cap = CapMesh();
            _capsFlyingBuffer = new float[MaxFlying * JointCount * 2 * CapFloats];
            _capsFlying = NewCaps(MaxFlying * JointCount * 2, cap, bounds);
            AddChild(new MultiMeshInstance3D { Name = "CutsFlying", Multimesh = _capsFlying, MaterialOverride = flesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _capsLyingCount = 0;
            _capsLyingCapacity = FirstLyingCapacity;
            _capsLying = NewCaps(_capsLyingCapacity, cap, bounds);
            AddChild(new MultiMeshInstance3D { Name = "CutsLying", Multimesh = _capsLying, MaterialOverride = flesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        private static MultiMesh NewCaps(int instances, Mesh mesh, Aabb bounds)
        {
            return new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = mesh,
                InstanceCount = instances,
                VisibleInstanceCount = 0,
                CustomAabb = bounds,
            };
        }

        /// <summary>
        /// Works out where a model's cut faces go: at each joint, square to the line from
        /// the joint to the middle of the part that comes away, a finger's width inside
        /// each of the two pieces.
        /// </summary>
        private static void PlaceCaps(Batch batch, int model)
        {
            RagdollRig rig = batch.Rig;
            float build = model < ModelBuild.Length ? ModelBuild[model] : 1f;
            for (int j = 0; j < JointCount; j++)
            {
                Vector3 pivot = rig.Joints[j];
                Vector3 axis = rig.Middle[JointPart[j]] - pivot;
                axis = axis.LengthSquared() > 1e-6f ? axis.Normalized() : Vector3.Up;
                // The waist and the neck are cut level whatever the pose of the model.
                if (j == RagdollRig.Spine || j == RagdollRig.Neck) axis = Vector3.Up;
                Vector3 reference = Mathf.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right;
                Vector3 across = reference.Cross(axis).Normalized();
                Vector3 deep = across.Cross(axis);
                Basis basis = new Basis(across * (CapAcross[j] * build), axis, deep * (CapDeep[j] * build));
                batch.CutAxis[j] = axis;
                batch.CapOnBody[j] = new Transform3D(basis, pivot - axis * 0.02f);
                batch.CapOnPart[j] = new Transform3D(basis, pivot + axis * 0.02f);
            }
        }

        /// <summary>
        /// The cut face's shape: a thin slab one unit square (stretched per joint), with a
        /// stub of bone through its middle that stands a little proud on both sides.
        /// </summary>
        private static ArrayMesh CapMesh()
        {
            SurfaceTool tool = new SurfaceTool();
            tool.Begin(Mesh.PrimitiveType.Triangles);
            AddBlock(tool, new Vector3(1f, 0.07f, 1f), 1f);
            AddBlock(tool, new Vector3(0.36f, 0.17f, 0.36f), 0f);
            return tool.Commit();
        }

        private static void AddBlock(SurfaceTool tool, Vector3 size, float fleshFlag)
        {
            Vector3 h = size * 0.5f;
            Vector3[] normals = { Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Back, Vector3.Forward };
            foreach (Vector3 n in normals)
            {
                // Two directions across this face, and its four corners.
                Vector3 u = Mathf.Abs(n.Y) > 0.5f ? Vector3.Right : Vector3.Up;
                Vector3 v = n.Cross(u);
                Vector3 centre = n * h;
                Vector3 a = centre + (-u - v) * h, b = centre + (u - v) * h, c = centre + (u + v) * h, d = centre + (-u + v) * h;
                foreach (Vector3 corner in new[] { a, b, c, a, c, d })
                {
                    tool.SetNormal(n);
                    tool.SetUV(new Vector2(fleshFlag, 0f));
                    tool.SetColor(Colors.White);
                    tool.AddVertex(corner);
                }
            }
        }

        /// <summary>
        /// Lets a joint go, or takes hold again. A joint is rebuilt from where its node is
        /// when it takes hold, so the node is first put where the joint now is in the world.
        /// </summary>
        private void Hold(Doll doll, int j, bool hold, Transform3D stands)
        {
            ConeTwistJoint3D? joint = doll.Joints[j];
            RigidBody3D? body = doll.Bones[JointBody[j]], part = doll.Bones[JointPart[j]];
            if (joint == null || body == null || part == null) return;
            if (hold)
            {
                joint.GlobalTransform = stands * new Transform3D(Basis.Identity, _batches[doll.Model].Rig.Joints[j]);
                joint.NodeA = body.GetPath();
                joint.NodeB = part.GetPath();
            }
            else
            {
                joint.NodeA = new NodePath();
                joint.NodeB = new NodePath();
            }
        }

        /// <summary>
        /// What a killing blow takes off, as one bit per joint. Heads go most often; an arm
        /// is usually the one on the side the blow came from; now and then the body is cut
        /// in two at the waist, or loses two things at once.
        /// </summary>
        private int ChooseCuts(Doll doll, Vector3 blow, Vector3 across)
        {
            int nearArm = blow.Dot(across) > 0f ? RagdollRig.ShoulderA : RagdollRig.ShoulderB;
            int farArm = nearArm == RagdollRig.ShoulderA ? RagdollRig.ShoulderB : RagdollRig.ShoulderA;
            int arm = _rng.NextDouble() < 0.75 ? nearArm : farArm;
            int leg = _rng.NextDouble() < 0.5 ? RagdollRig.HipA : RagdollRig.HipB;
            double roll = _rng.NextDouble();
            int cuts = roll < 0.34 ? 1 << RagdollRig.Neck
                : roll < 0.60 ? 1 << arm
                : roll < 0.76 ? 1 << leg
                : roll < 0.88 ? 1 << RagdollRig.Spine
                : roll < 0.94 ? (1 << RagdollRig.Neck) | (1 << arm)
                : (1 << arm) | (1 << leg);
            // Only what this model has.
            for (int j = 0; j < JointCount; j++)
            {
                if (doll.Joints[j] == null) cuts &= ~(1 << j);
            }
            return cuts;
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
            doll.Joints[RagdollRig.Spine] = AddJoint(root, "Spine", doll.Bones[RagdollRig.Pelvis], doll.Bones[RagdollRig.Torso], rig.Joints[RagdollRig.Spine], 0.70f, 0.45f);
            doll.Joints[RagdollRig.Neck] = AddJoint(root, "Neck", doll.Bones[RagdollRig.Torso], doll.Bones[RagdollRig.Head], rig.Joints[RagdollRig.Neck], 0.85f, 0.65f);
            doll.Joints[RagdollRig.ShoulderA] = AddJoint(root, "ShoulderA", doll.Bones[RagdollRig.Torso], doll.Bones[RagdollRig.ArmA], rig.Joints[RagdollRig.ShoulderA], 1.45f, 0.90f);
            doll.Joints[RagdollRig.ShoulderB] = AddJoint(root, "ShoulderB", doll.Bones[RagdollRig.Torso], doll.Bones[RagdollRig.ArmB], rig.Joints[RagdollRig.ShoulderB], 1.45f, 0.90f);
            doll.Joints[RagdollRig.HipA] = AddJoint(root, "HipA", doll.Bones[RagdollRig.Pelvis], doll.Bones[RagdollRig.LegA], rig.Joints[RagdollRig.HipA], 1.15f, 0.55f);
            doll.Joints[RagdollRig.HipB] = AddJoint(root, "HipB", doll.Bones[RagdollRig.Pelvis], doll.Bones[RagdollRig.LegB], rig.Joints[RagdollRig.HipB], 1.15f, 0.55f);
            return doll;
        }

        private static ConeTwistJoint3D? AddJoint(Node3D parent, string name, RigidBody3D? a, RigidBody3D? b, Vector3 pivot, float swingRad, float twistRad)
        {
            if (a == null || b == null) return null;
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
            return joint;
        }

        /// <summary>
        /// Attempts to spawn a physics ragdoll for a nearby dying soldier, standing where and
        /// as the soldier stood. Returns true if one was spawned (so SoldierLayer does not
        /// also topple a body).
        /// </summary>
        public bool TrySpawn(
            int unit, int team, Vector3 feet, Vector3 blowDir, Vector3 facing,
            Vector3 cameraFocus, float cameraDistance,
            float bloodRed, float bloodGreen, int pattern, bool greenBlood = false, int forceCuts = -1)
        {
            if (cameraDistance > 175f) return false;
            float dx = feet.X - cameraFocus.X;
            float dz = feet.Z - cameraFocus.Z;
            if (dx * dx + dz * dz > 78f * 78f) return false;
            if (unit < 0 || unit >= _batches.Length || _flying.Count >= MaxFlying) return false;
            // Only models RagdollParts has a table for. Any other takes the peasant's table,
            // which tears a horse, warg or griffin into loose blocks (head, hooves and wings
            // sorted as weapons fly off on their own) and puts a goblin's joints at a man's
            // height; SoldierLayer's topple handles those.
            if (unit >= RagdollParts.Blocks.Length) return false;

            Batch batch = _batches[unit];
            if (batch.Rig.Parts[RagdollRig.Torso] == null || batch.Rig.Parts[RagdollRig.Pelvis] == null) return false;
            Doll s = batch.Spare.Count > 0 ? batch.Spare.Pop() : MakeDoll(unit);
            s.Age = 0f;
            s.RestTime = 0f;
            s.Team = team;
            s.BloodRed = bloodRed;
            s.BloodGreen = bloodGreen;
            s.Pattern = pattern;
            s.Green = greenBlood;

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
            // A body used before may have come back in pieces: put it together again as
            // it now stands, then decide what this death takes off.
            for (int j = 0; j < JointCount; j++)
            {
                if ((s.Cut & (1 << j)) != 0) Hold(s, j, true, baseXf);
            }
            s.Cut = 0;
            Vector3 acrossBody = new Vector3(-fwd.Z, 0f, fwd.X);
            int cuts = forceCuts >= 0 ? forceCuts : (Heavy && _rng.NextDouble() < SeverChance ? ChooseCuts(s, blowDir, acrossBody) : 0);
            for (int j = 0; j < JointCount; j++)
            {
                if ((cuts & (1 << j)) == 0 || s.Joints[j] == null) continue;
                Hold(s, j, false, baseXf);
                s.Cut |= 1 << j;
                s.LastMark[j * 2] = s.LastMark[j * 2 + 1] = new Vector3(feet.X, 100f, feet.Z);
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

            // What was cut off goes its own way, higher and further than the body, turning
            // end over end; and the cut gushes once as it parts.
            for (int j = 0; j < JointCount; j++)
            {
                if ((s.Cut & (1 << j)) == 0) continue;
                RigidBody3D part = s.Bones[JointPart[j]]!;
                bool waist = j == RagdollRig.Spine;
                part.LinearVelocity += dir * Rand(0.5f, 4.0f) + side * Rand(-3.2f, 3.2f) + Vector3.Up * (waist ? Rand(1.5f, 3.5f) : Rand(2.5f, 6.5f));
                part.AngularVelocity = new Vector3(Rand(-1f, 1f), Rand(-1f, 1f), Rand(-1f, 1f)).Normalized() * (waist ? Rand(3f, 7f) : Rand(7f, 15f));
                if (waist)
                {
                    // The legs are left behind: they stagger a step and fold.
                    s.Bones[RagdollRig.Pelvis]!.LinearVelocity *= 0.45f;
                    Push(s, RagdollRig.LegA, baseVel * Rand(0.25f, 0.45f));
                    Push(s, RagdollRig.LegB, baseVel * Rand(0.25f, 0.45f));
                }
                Vector3 cutAt = baseXf * batch.Rig.Joints[j];
                Blood?.Spurt(cutAt, dir * 1.5f + Vector3.Up * 3.2f, s.Green, waist ? 26 : 14, 2.4f);
            }

            _flying.Add(s);
            return true;
        }

        /// <summary>
        /// One frame of a cut body's bleeding and of drawing its cut faces. The body's side
        /// of each cut jets in beats that weaken (pressure falling away, times a heartbeat),
        /// out of the stump and carried along with it; the part's side dribbles. A cut end
        /// passing close over the ground leaves a mark every half metre, which is the trail
        /// a rolling head or a sliding arm leaves behind it.
        /// </summary>
        private void BleedAndDraw(Doll s, Batch batch, float dt, ref int caps)
        {
            float beat = Mathf.Max(0f, Mathf.Sin(s.Age * Mathf.Tau * BeatsPerSecond));
            float pressure = s.Age < BleedsFor ? Mathf.Exp(-s.Age * 1.25f) * (0.3f + 0.7f * beat * beat * beat) : 0f;
            Color flesh = s.Green ? GreenFlesh : RedFlesh;
            for (int j = 0; j < JointCount; j++)
            {
                if ((s.Cut & (1 << j)) == 0) continue;
                RigidBody3D body = s.Bones[JointBody[j]]!, part = s.Bones[JointPart[j]]!;
                Transform3D onBody = body.GlobalTransform * batch.CapOnBody[j];
                Transform3D onPart = part.GlobalTransform * batch.CapOnPart[j];
                WriteCap(_capsFlyingBuffer, caps++, onBody, flesh);
                WriteCap(_capsFlyingBuffer, caps++, onPart, flesh);

                if (Blood == null) continue;
                if (pressure > 0.01f)
                {
                    Vector3 outOfBody = body.GlobalTransform.Basis * batch.CutAxis[j];
                    int jet = Whole(JetRate * pressure * dt);
                    if (jet > 0) Blood.Spurt(onBody.Origin, outOfBody * Rand(2.2f, 5.2f) * (0.45f + pressure) + Vector3.Up * 0.8f + body.LinearVelocity * 0.7f, s.Green, jet, 0.7f);
                    Vector3 outOfPart = -(part.GlobalTransform.Basis * batch.CutAxis[j]);
                    int dribble = Whole(PartRate * pressure * dt);
                    if (dribble > 0) Blood.Spurt(onPart.Origin, outOfPart * Rand(0.8f, 2.4f) + part.LinearVelocity * 0.85f, s.Green, dribble, 0.6f);
                }
                Mark(s, j * 2, onBody.Origin, 0.75f);
                Mark(s, j * 2 + 1, onPart.Origin, 0.55f);
            }
        }

        /// <summary>A mark on the ground under a cut end that is low and has moved on from its last mark.</summary>
        private void Mark(Doll s, int which, Vector3 at, float size)
        {
            if (at.Y > 0.5f || s.Age > 3.4f) return;
            Vector3 last = s.LastMark[which];
            float dx = at.X - last.X, dz = at.Z - last.Z;
            if (last.Y < 50f && dx * dx + dz * dz < 0.5f * 0.5f) return;
            s.LastMark[which] = new Vector3(at.X, 0f, at.Z);
            Blood!.Splat(at, size * Rand(0.55f, 1.0f), s.Green, grow: false);
        }

        /// <summary>A fraction of a drop, as a whole drop that often.</summary>
        private int Whole(float amount)
        {
            int whole = (int)amount;
            return whole + (_rng.NextDouble() < amount - whole ? 1 : 0);
        }

        private static void WriteCap(float[] buffer, int index, Transform3D at, Color colour)
        {
            int o = index * CapFloats;
            Basis b = at.Basis;
            buffer[o + 0] = b.X.X; buffer[o + 1] = b.Y.X; buffer[o + 2] = b.Z.X; buffer[o + 3] = at.Origin.X;
            buffer[o + 4] = b.X.Y; buffer[o + 5] = b.Y.Y; buffer[o + 6] = b.Z.Y; buffer[o + 7] = at.Origin.Y;
            buffer[o + 8] = b.X.Z; buffer[o + 9] = b.Y.Z; buffer[o + 10] = b.Z.Z; buffer[o + 11] = at.Origin.Z;
            buffer[o + 12] = colour.R; buffer[o + 13] = colour.G; buffer[o + 14] = colour.B; buffer[o + 15] = 1f;
        }

        /// <summary>A cut body has come to rest: its cut faces stay as they lie, and each stump pools.</summary>
        private void SettleCuts(Doll s, Batch batch)
        {
            Color flesh = s.Green ? GreenFlesh : RedFlesh;
            for (int j = 0; j < JointCount; j++)
            {
                if ((s.Cut & (1 << j)) == 0) continue;
                Transform3D onBody = s.Bones[JointBody[j]]!.GlobalTransform * batch.CapOnBody[j];
                Transform3D onPart = s.Bones[JointPart[j]]!.GlobalTransform * batch.CapOnPart[j];
                if (_capsLyingCount + 2 > _capsLyingCapacity)
                {
                    // Growing a MultiMesh empties it, so what it held is put back.
                    Transform3D[] keptAt = new Transform3D[_capsLyingCount];
                    Color[] keptColour = new Color[_capsLyingCount];
                    for (int i = 0; i < _capsLyingCount; i++)
                    {
                        keptAt[i] = _capsLying.GetInstanceTransform(i);
                        keptColour[i] = _capsLying.GetInstanceColor(i);
                    }
                    _capsLyingCapacity *= 2;
                    _capsLying.InstanceCount = _capsLyingCapacity;
                    for (int i = 0; i < _capsLyingCount; i++)
                    {
                        _capsLying.SetInstanceTransform(i, keptAt[i]);
                        _capsLying.SetInstanceColor(i, keptColour[i]);
                    }
                }
                _capsLying.SetInstanceTransform(_capsLyingCount, onBody);
                _capsLying.SetInstanceColor(_capsLyingCount++, flesh);
                _capsLying.SetInstanceTransform(_capsLyingCount, onPart);
                _capsLying.SetInstanceColor(_capsLyingCount++, flesh);

                if (Blood == null) continue;
                Blood.Splat(onBody.Origin, Rand(1.4f, 2.3f), s.Green, grow: true);
                Blood.Splat(onPart.Origin, Rand(0.7f, 1.2f), s.Green, grow: true);
            }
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
            int caps = 0;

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
                    if (s.Cut != 0) SettleCuts(s, batch);
                    Freeze(s, true);
                    batch.Spare.Push(s);
                    _flying.RemoveAt(i);
                    continue;
                }
                if (s.Cut != 0) BleedAndDraw(s, batch, dt, ref caps);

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

            if (_capsFlying != null)
            {
                if (caps > 0) _capsFlying.Buffer = _capsFlyingBuffer;
                _capsFlying.VisibleInstanceCount = ShowDeathMarks ? caps : 0;
                _capsLying.VisibleInstanceCount = ShowDeathMarks ? _capsLyingCount : 0;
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
