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
            "res://assets/units/human_farmer.glb",
            "res://assets/units/orc_brute.glb",
            "res://assets/units/elf_dancer.glb",
            "res://assets/units/human_bowman.glb",
            "res://assets/units/orc_thrower.glb",
            "res://assets/units/elf_bowman.glb",
            "res://assets/units/human_rider.glb",
            "res://assets/units/orc_rider.glb",
            "res://assets/units/elf_rider.glb",
            "res://assets/units/goblin.glb",
            "res://assets/units/goblin_shaman.glb",
            "res://assets/units/human_guard.glb",
            "res://assets/units/orc_ogre.glb",
            "res://assets/units/elf_warden.glb",
        };

        // A painted model's picture, by model: null for the models that carry their colours
        // on their corners. Such a model also says on each corner which piece of the body
        // it is (see RagdollRig), and is made by tools/unit_convert.
        private static readonly string?[] UnitPaintPaths =
        {
            "res://assets/units/human_farmer.png",
            "res://assets/units/orc_brute.png",
            "res://assets/units/elf_dancer.png",
            "res://assets/units/human_bowman.png",
            "res://assets/units/orc_thrower.png",
            "res://assets/units/elf_bowman.png",
            null, null, null, null, null,
            "res://assets/units/human_guard.png",
            "res://assets/units/orc_ogre.png",
            "res://assets/units/elf_warden.png",
        };

        // A lighter copy of a model, by model, for soldiers far from the camera and for the
        // fallen (who are never removed, so there are soon more of them than of the living).
        // The farmer is 3,600 triangles where a block soldier is a few hundred: with every
        // one of 7,800 drawn in full the graphics card's frame doubled (measured 3 December
        // 2026 on the 10,000-soldier benchmark). Null: the model is light enough as it is.
        private static readonly string?[] UnitFarPaths =
        {
            "res://assets/units/human_farmer_far.glb",
            "res://assets/units/orc_brute_far.glb",
            "res://assets/units/elf_dancer_far.glb",
            "res://assets/units/human_bowman_far.glb",
            "res://assets/units/orc_thrower_far.glb",
            "res://assets/units/elf_bowman_far.glb",
            null, null, null, null, null,
            "res://assets/units/human_guard_far.glb",
            "res://assets/units/orc_ogre_far.glb",
            "res://assets/units/elf_warden_far.glb",
        };
        // The lighter copy has a picture of its own, small and in few pieces: every seam in
        // a picture is a corner stored twice, and corners are what a soldier costs to draw.
        private static readonly string?[] UnitFarPaintPaths =
        {
            "res://assets/units/human_farmer_far.png",
            "res://assets/units/orc_brute_far.png",
            "res://assets/units/elf_dancer_far.png",
            "res://assets/units/human_bowman_far.png",
            "res://assets/units/orc_thrower_far.png",
            "res://assets/units/elf_bowman_far.png",
            null, null, null, null, null,
            "res://assets/units/human_guard_far.png",
            "res://assets/units/orc_ogre_far.png",
            "res://assets/units/elf_warden_far.png",
        };
        // A model with real animation, by model: the picture of what its bones do in each
        // frame of its clips (tools/unit_convert bakes it with --anim, from an animation
        // library; the model and its lighter copy carry the bones and share the picture).
        // Null: the model is still, and the soldier shader bends it by bands of height.
        private static readonly string?[] UnitAnimPaths =
        {
            "res://assets/units/human_farmer_anim.exr",
            "res://assets/units/orc_brute_anim.exr",
            "res://assets/units/elf_dancer_anim.exr",
            "res://assets/units/human_bowman_anim.exr",
            "res://assets/units/orc_thrower_anim.exr",
            "res://assets/units/elf_bowman_anim.exr",
            null, null, null, null, null,
            "res://assets/units/human_guard_anim.exr",
            "res://assets/units/orc_ogre_anim.exr",
            "res://assets/units/elf_warden_anim.exr",
        };

        /// <summary>
        /// Gives a living soldier's material its model's clips, if the model has them. Not
        /// for the fallen or the ragdolls: those stay as the model stands.
        /// </summary>
        internal static void Animate(ShaderMaterial material, int model)
        {
            if (model < 0 || model >= UnitAnimPaths.Length || UnitAnimPaths[model] == null) return;
            Texture2D? clips = GD.Load<Texture2D>(UnitAnimPaths[model]!);
            if (clips == null) return;
            material.SetShaderParameter("skinned", true);
            material.SetShaderParameter("bone_map", clips);
        }

        // Further from the camera than this a soldier is drawn with the lighter copy: he is
        // then under about a twentieth of the screen's height.
        private const float FarFrom = 28f;

        /// <summary>Whether a model takes its colours from a picture (and names its ragdoll pieces itself).</summary>
        internal static bool IsPainted(int model)
        {
            return model >= 0 && model < UnitPaintPaths.Length && UnitPaintPaths[model] != null;
        }

        /// <summary>
        /// Gives a soldier-shader material its model's picture, if the model has one. Every
        /// material that draws a soldier model or a piece of one needs this: the living,
        /// the fallen and the ragdolls.
        /// </summary>
        internal static void Paint(ShaderMaterial material, int model, bool far = false)
        {
            if (!IsPainted(model)) return;
            string path = far && UnitFarPaintPaths[model] != null ? UnitFarPaintPaths[model]! : UnitPaintPaths[model]!;
            Texture2D? picture = GD.Load<Texture2D>(path);
            if (picture == null) return;
            material.SetShaderParameter("painted", true);
            material.SetShaderParameter("paint_map", picture);
        }

        // Attack animation durations (seconds) per model: Infantry (0-2), Archers (3-5), Riders (6-8), Goblins (9-10).
        // A ranged attack starts with the release and spends the rest reloading (archers reach
        // the quiver, nock and draw; the spear-thrower fetches a javelin), so it is given time
        // to be seen: it shoots only every 2.3 to 3.8 s.
        private static readonly float[] AttackDurations = { 0.36f, 0.50f, 0.24f, 0.60f, 0.60f, 0.50f, 0.36f, 0.44f, 0.28f, 0.28f, 0.50f, 0.44f, 0.56f, 0.36f };

        /// <summary>When off, the fallen are hidden. They are still recorded, so turning it back on shows them all.</summary>
        public bool ShowDeathMarks = true;

        /// <summary>Optional real-physics articulated ragdoll layer for nearby kills.</summary>
        public RagdollLayer? Ragdolls;

        /// <summary>The soldier models, in batch order: what the ragdolls are made from.</summary>
        internal Mesh[] UnitMeshes { get { return _unitMeshes; } }

        private MultiMesh[] _teamMeshes = System.Array.Empty<MultiMesh>();
        // The same batches again for the models that have a lighter copy (null for the rest):
        // each frame a soldier goes into one or the other by how far he is from the camera.
        private MultiMesh?[] _farMeshes = System.Array.Empty<MultiMesh?>();
        private float[]?[] _farBuffers = System.Array.Empty<float[]?>();
        private Mesh?[] _farUnitMeshes = new Mesh?[FactionMeshCount];
        private readonly System.Collections.Generic.List<ShaderMaterial> _farMaterials = new System.Collections.Generic.List<ShaderMaterial>();
        private ShaderMaterial[] _livingMaterials = System.Array.Empty<ShaderMaterial>();

        // The clock the living's idles, runs and gestures follow ("anim_time" in the soldier
        // shader). It is game time: it stops when the game is paused and runs faster at
        // higher speeds, as the soldiers do. The shader's TIME does neither, so a paused army
        // ran on the spot and a sped-up one slid along with its legs at normal pace.
        private double _animTime;
        private float[][] _teamBuffers = System.Array.Empty<float[]>();

        // View-only per-soldier combat animation state (keyed by sim soldier index).
        private int[] _prevCooldown = System.Array.Empty<int>();
        private int[] _prevHp = System.Array.Empty<int>();
        private float[] _atkTimer = System.Array.Empty<float>();
        private byte[] _atkVariant = System.Array.Empty<byte>();
        private uint[] _atkCount = System.Array.Empty<uint>();
        private float[] _hitFlashTimer = System.Array.Empty<float>();
        private int _lastSeenTick = -1;

        // Whether each soldier is drawn running. The sim's step wobbles round any fixed
        // threshold while a crowd settles, eases apart or is shoved, and run and idle are
        // different poses with no blend, so a raw "stepped this tick" flickered: in a
        // 5,200-tick war over half of all switches lasted one or two ticks. The speed is
        // smoothed over a few ticks and has to pass RunFrom to start running and fall
        // under RunUntil to stop.
        private float[] _speedSeen = System.Array.Empty<float>();
        private bool[] _running = System.Array.Empty<bool>();
        // How far each is from his idle to his run, 0 to 1: it follows _running over
        // RunBlendTime, so a soldier with real animation eases into his run and out of it.
        private float[] _runBlend = System.Array.Empty<float>();
        private const float RunBlendTime = 0.2f;
        private const float RunFrom = 0.60f;           // m/s
        private const float RunUntil = 0.30f;
        private const float SpeedSmoothing = 0.35f;     // share of the new tick's speed taken in

        // A blow is seen when it lands, not when the sim counts it. The sim counts a melee
        // blow on the tick the swing starts, and the attacker's weapon only arrives about a
        // third of the way through his attack; it counts a shot when it is loosed, and the
        // arrow arrives up to a second and a half later. So each blow waits here (seconds
        // to go, 0 for none) before the victim flashes and flinches.
        private float[] _hitDelay = System.Array.Empty<float>();
        // Where in an attack the weapon reaches the enemy: the shader's strike is full at 0.36.
        private const float StrikeAt = 0.36f;
        // The flash fades out over this long, and is sent to the shader as how much is left,
        // so a soldier hit several times a second pulses instead of strobing on and off.
        private const float HitFlashSeconds = 0.20f;
        // Arrow, spear and bolt flight, as ArrowLayer flies them (horizontal speed, clamp).
        private const float ArrowSpeed = 38f, SpearSpeed = 27f, BoltSpeed = 22f, ShortestFlight = 0.14f, LongestFlight = 1.45f;

        // In a fight the gap between one attack ending and the next starting is short (an
        // elf's is under a frame, a peasant's 0.14 s, an orc's 0.3 s), and an attack replaces
        // the run or idle entirely, so the soldier jumped into his run or an idle gesture and
        // straight back out on every swing. For the last HoldTicks of a cooldown that is
        // still running he holds the pose his next attack starts from instead. (Eight, not
        // six, so the orcs' 0.3 s gap is covered whichever frame their attack ends on.)
        private const int HoldTicks = 8;

        // The way each soldier is drawn facing. The sim turns a soldier at most 14 degrees a
        // tick, so facing came in steps twenty times a second while position glides, and it
        // often swings back and forth by a step as the soldier's goal or nearest enemy
        // changes. The drawn facing follows the sim's with a short lag instead.
        private float[] _drawnFaceX = System.Array.Empty<float>();
        private float[] _drawnFaceZ = System.Array.Empty<float>();
        private const float FacingLag = 0.06f;          // seconds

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

        // Per-unit static settled corpses (Infantry, Archers, Cavalry Riders, Goblins).
        private const int FactionMeshCount = 14;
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
            public bool Headless;           // GoreLayer has thrown the head off: the shader takes it away
        }

        // What became of each of this tick's deaths, in the sim's order, for GoreLayer (which
        // runs next): whether it went to the ragdolls, and if it is being toppled here,
        // which fall it is (-1 if neither).
        private bool[] _deathRagdoll = new bool[64];
        private int[] _deathFall = new int[64];

        /// <summary>Whether this tick's death number `d` became a physics ragdoll (which loses its own head and limbs).</summary>
        public bool DeathWasRagdoll(int d) { return d < _deathRagdoll.Length && _deathRagdoll[d]; }

        /// <summary>Takes the head off the toppling body of this tick's death number `d`, if it has one here.</summary>
        public void Behead(int d)
        {
            if (d >= _deathFall.Length || _deathFall[d] < 0) return;
            _falls[_deathFall[d]].Headless = true;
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
        // One material per model for the fallen, so the shader knows whose body it is bending
        // (ragdoll_style): a goblin's joints are lower, and a mount has joints of its own.
        private ShaderMaterial[] _bodyMaterials = new ShaderMaterial[FactionMeshCount];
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
            _hitDelay = System.Array.Empty<float>();
            _drawnFaceX = System.Array.Empty<float>();
            _drawnFaceZ = System.Array.Empty<float>();
            _speedSeen = System.Array.Empty<float>();
            _running = System.Array.Empty<bool>();
            _runBlend = System.Array.Empty<float>();
            _bloodRed = System.Array.Empty<float>();
            _bloodGreen = System.Array.Empty<float>();
            _bucketNext = System.Array.Empty<int>();
            _lastSeenTick = -1;
            for (int i = 0; i < _falls.Length; i++) _falls[i].Active = false;

            _fallbackMesh = MeshFactory.Soldier();
            _shader = GD.Load<Shader>("res://view/shaders/soldier.gdshader");

            _bounds = new Aabb(new Vector3(-10f, -2f, -10f), new Vector3(mapWidth + 20f, 12f, mapHeight + 20f));

            for (int u = 0; u < FactionMeshCount; u++)
            {
                _unitMeshes[u] = LoadUnitMesh(TeamUnitPaths[u]) ?? _fallbackMesh;
                _farUnitMeshes[u] = UnitFarPaths[u] != null ? LoadUnitMesh(UnitFarPaths[u]!) : null;

                ShaderMaterial bodyMaterial = new ShaderMaterial { Shader = _shader };
                bodyMaterial.SetShaderParameter("idle_style", 0);
                bodyMaterial.SetShaderParameter("blood_coded", true);
                bodyMaterial.SetShaderParameter("ragdoll", true);      // the fallen go slack: see the shader
                bodyMaterial.SetShaderParameter("ragdoll_style", u + 1);
                Paint(bodyMaterial, u, far: _farUnitMeshes[u] != null);       // the fallen lie in the lighter copy
                _bodyMaterials[u] = bodyMaterial;

                _bodyCapacities[u] = FirstBodyCapacity;
                _bodyBuffers[u] = new float[FirstBodyCapacity * FloatsPerInstance];
                _bodyCounts[u] = 0;
                _bodyMeshes[u] = NewMesh(FirstBodyCapacity, _farUnitMeshes[u] ?? _unitMeshes[u]);
                _bodyMeshes[u].VisibleInstanceCount = 0;
                AddChild(new MultiMeshInstance3D
                {
                    Multimesh = _bodyMeshes[u],
                    MaterialOverride = _bodyMaterials[u],
                    Name = "Bodies" + u,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });

                _fallBuffers[u] = new float[MaxActiveFalls * FloatsPerInstance];
                _fallMeshes[u] = NewMesh(MaxActiveFalls, _unitMeshes[u]);
                _fallMeshes[u].VisibleInstanceCount = 0;
                AddChild(new MultiMeshInstance3D
                {
                    Multimesh = _fallMeshes[u],
                    MaterialOverride = FallingMaterial(u),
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
            _livingMaterials = new ShaderMaterial[FactionMeshCount];
            _farMeshes = new MultiMesh?[FactionMeshCount];
            _farMaterials.Clear();
            _farBuffers = new float[]?[FactionMeshCount];
            for (int u = 0; u < FactionMeshCount; u++)
            {
                ShaderMaterial material = new ShaderMaterial { Shader = _shader };
                material.SetShaderParameter("idle_style", u + 1);
                material.SetShaderParameter("blood_coded", true);
                material.SetShaderParameter("anim_time", 0f);
                Paint(material, u);
                Animate(material, u);
                _livingMaterials[u] = material;

                _teamMeshes[u] = NewMesh(1024, _unitMeshes[u]);
                _teamBuffers[u] = new float[1024 * FloatsPerInstance];
                AddChild(new MultiMeshInstance3D { Multimesh = _teamMeshes[u], MaterialOverride = material, Name = "Living" + u });

                if (_farUnitMeshes[u] != null)
                {
                    ShaderMaterial farMaterial = (ShaderMaterial)material.Duplicate();
                    Paint(farMaterial, u, far: true);
                    _farMaterials.Add(farMaterial);
                    _farMeshes[u] = NewMesh(1024, _farUnitMeshes[u]!);
                    _farBuffers[u] = new float[1024 * FloatsPerInstance];
                    AddChild(new MultiMeshInstance3D { Multimesh = _farMeshes[u], MaterialOverride = farMaterial, Name = "LivingFar" + u });
                }
            }
        }

        // A body on its way down is still the full model, so where the fallen wear the
        // lighter copy's picture the falling need the full one's.
        private ShaderMaterial FallingMaterial(int u)
        {
            if (_farUnitMeshes[u] == null || !IsPainted(u)) return _bodyMaterials[u];
            ShaderMaterial falling = (ShaderMaterial)_bodyMaterials[u].Duplicate();
            Paint(falling, u);
            return falling;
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
                        "human_rider" => 6,
                        "orc_rider" => 7,
                        "elf_rider" => 8,
                        "goblin" => 9,
                        "goblin_shaman" => 10,
                        "human_guard" => 11,
                        "orc_guard" => 12,
                        "elf_guard" => 13,
                        _ => 0,
                    };
                }
            }
            return unitType < _unitModel.Length ? _unitModel[unitType] : 0;
        }

        /// <summary>
        /// Whether a unit bleeds green: every orc (brutes, spear-throwers, warg riders) and
        /// every goblin. The blood on soldiers, the droplets and stains (BloodLayer) and the
        /// shader's hit flash and grime (green_blood in soldier.gdshader) all follow this.
        /// </summary>
        public static bool BleedsGreen(string unitName)
        {
            return unitName.StartsWith("orc", System.StringComparison.Ordinal)
                || unitName.StartsWith("goblin", System.StringComparison.Ordinal);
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
        /// A living soldier's flash also carries how much of it is left (hitLevel, 0..1) in
        /// sevenths above the variant (flags 32 to 224); the shader reads 0 there as a full flash.
        /// </summary>
        public static float PackCustomA(float shade, bool selected, bool moving, bool hitFlash, int atkVariant, float atkProgress, float hitLevel = 1f, float runBlend = 0f)
        {
            int shadeQ = Mathf.Clamp((int)(shade * 63f + 0.5f), 0, 63);
            int atkQ = Mathf.Clamp((int)(atkProgress * 63f + 0.5f), 0, 63);
            int levelQ = hitFlash ? Mathf.Clamp(Mathf.CeilToInt(hitLevel * 7f), 1, 7) : 0;
            // How far a living soldier is from his idle to his run, in sevenths, above the
            // rest (flags 256 to 1792): the real animation goes from one clip to the other by
            // it. No more bits than these three: the whole number must stay under 2^23,
            // because the shader reads it with floor(x + 0.5) and above that a float has no
            // halves (with four bits every running soldier was drawn black). The fallen
            // leave it 0: their pose number is read from the same bits.
            int runQ = Mathf.Clamp((int)(runBlend * 7f + 0.5f), 0, 7);
            int flags = (selected ? 1 : 0) + (moving ? 2 : 0) + (hitFlash ? 4 : 0) + (atkVariant * 8) + levelQ * 32 + runQ * 256;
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
            System.Array.Resize(ref _hitDelay, cap);
            System.Array.Resize(ref _drawnFaceX, cap);
            System.Array.Resize(ref _drawnFaceZ, cap);
            System.Array.Resize(ref _speedSeen, cap);
            System.Array.Resize(ref _running, cap);
            System.Array.Resize(ref _runBlend, cap);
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
                bool green = BleedsGreen(sim.Config.Units[hitUnit[h]].Name);   // it is the victim's blood
                bool killed = victim >= 0 && victim < alive.Length && !alive[victim];

                bool meleeAttacker = attacker >= 0 && attacker < sim.UnitType.Length
                    && sim.Config.Units[sim.UnitType[attacker]].Range == 0;
                if (meleeAttacker) AddBlood(attacker, green, killed ? BloodPerBlowLanded + BloodPerKill : BloodPerBlowLanded);
                AddBlood(victim, green, BloodPerBlowTaken);

                // When the victim will see it: when the swing that started this tick connects,
                // or when the arrow gets there. An earlier blow still waiting goes first.
                if (!killed && victim >= 0 && victim < _hitDelay.Length && attacker >= 0 && attacker < sim.UnitType.Length)
                {
                    float wait;
                    if (meleeAttacker)
                    {
                        int model = ModelOf(sim, sim.UnitType[attacker]);
                        wait = StrikeAt * (model < AttackDurations.Length ? AttackDurations[model] : 0.36f);
                    }
                    else
                    {
                        float reach = new Vector2(sim.HitFromX[h], sim.HitFromY[h]).Length() * FixView.RawToUnits;
                        string shooter = sim.Config.Units[sim.UnitType[attacker]].Name;
                        float flies = shooter == "orc_archer" ? SpearSpeed : shooter == "goblin_shaman" ? BoltSpeed : ArrowSpeed;
                        wait = Mathf.Clamp(reach / flies, ShortestFlight, LongestFlight);
                    }
                    if (_hitDelay[victim] <= 0f || wait < _hitDelay[victim]) _hitDelay[victim] = wait;
                }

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

        /// <summary>
        /// The same for a living soldier, whose blue whole part is 16 + his sim row instead:
        /// the shader takes his idle and run phases and his gestures from it, so they stay his
        /// for life. (The batch index shifts for everyone after a soldier who dies or a recruit
        /// who joins.) Modulo 16 it is still the splatter pattern Coded gives. Kept under 2^14
        /// so the fraction still holds the side's colour to better than a 1/256 step.
        /// </summary>
        internal static Color CodedLiving(Color team, float red, float green, int row)
        {
            Color c = Coded(team, red, green, row);
            c.B += 16 + (row & 16383) - (row & 15);
            return c;
        }

        /// <summary>Call once per sim tick, right after it: that tick's dead start to fall or launch as physics ragdolls.</summary>
        public void CollectDeaths(Simulation sim, Vector3 cameraFocus, float cameraDistance)
        {
            var dxSpan = sim.DeathFromX;
            var dySpan = sim.DeathFromY;
            var unitSpan = sim.DeathUnit;
            var indexSpan = sim.DeathIndex;
            EnsureAnimCapacity(sim.HighWater);
            if (_deathRagdoll.Length < sim.DeathCount)
            {
                System.Array.Resize(ref _deathRagdoll, sim.DeathCount * 2);
                System.Array.Resize(ref _deathFall, sim.DeathCount * 2);
            }

            for (int d = 0; d < sim.DeathCount; d++)
            {
                _deathRagdoll[d] = false;
                _deathFall[d] = -1;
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
                    cameraFocus, cameraDistance, bloodRed, bloodGreen, row,
                    unitSpan[d] < sim.Config.Units.Length && BleedsGreen(sim.Config.Units[unitSpan[d]].Name)))
                {
                    _deathRagdoll[d] = true;
                    continue;
                }

                bool forward = _rng.NextDouble() < 0.22;
                Vector3 fallDir = Turned(forward ? -blow : blow, Rand(-0.7f, 0.7f));
                bool mounted = IsMounted(unit);
                if (mounted)
                {
                    // A horse, warg or griffin goes down on its flank, not over its tail.
                    Vector3 flank = new Vector3(-facing.Z, 0f, facing.X);
                    fallDir = Turned(_rng.NextDouble() < 0.5 ? flank : -flank, Rand(-0.25f, 0.25f));
                }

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
                    Twist = mounted ? 0f : Rand(-0.45f, 0.45f),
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
                _deathFall[d] = slot;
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

        // Each model's core as a box (x forward, y up, z across), for working out how high a
        // body at some angle must sit to rest on the ground. Measured from the models, leaving
        // out weapons, capes and quivers (the shader lays those flat on the ground itself).
        // For the mounts it is the mount's trunk: they go down on their flank.
        private static readonly Vector3[] CoreMin =
        {
            new Vector3(-0.22f, 0f, -0.25f), new Vector3(-0.20f, 0f, -0.32f), new Vector3(-0.14f, 0f, -0.22f),
            new Vector3(-0.24f, 0f, -0.25f), new Vector3(-0.18f, 0f, -0.26f), new Vector3(-0.16f, 0f, -0.20f),
            new Vector3(-0.85f, 0f, -0.30f), new Vector3(-0.85f, 0f, -0.30f), new Vector3(-0.75f, 0f, -0.28f),
            new Vector3(-0.14f, 0f, -0.20f), new Vector3(-0.15f, 0f, -0.22f),
            new Vector3(-0.18f, 0f, -0.35f),
            new Vector3(-0.38f, 0f, -0.56f),
            new Vector3(-0.17f, 0f, -0.21f),
        };
        private static readonly Vector3[] CoreMax =
        {
            new Vector3(0.25f, 1.48f, 0.25f), new Vector3(0.27f, 1.52f, 0.32f), new Vector3(0.17f, 1.46f, 0.22f),
            new Vector3(0.22f, 1.50f, 0.25f), new Vector3(0.20f, 1.45f, 0.26f), new Vector3(0.16f, 1.42f, 0.20f),
            new Vector3(0.85f, 1.35f, 0.30f), new Vector3(0.85f, 1.30f, 0.30f), new Vector3(0.75f, 1.33f, 0.28f),
            new Vector3(0.22f, 1.08f, 0.20f), new Vector3(0.25f, 1.25f, 0.22f),
            new Vector3(0.41f, 1.55f, 0.36f),
            new Vector3(0.54f, 2.04f, 0.71f),
            new Vector3(0.37f, 1.62f, 0.38f),
        };

        // How hard gravity tips each model over: shorter bodies go over faster, and a mount
        // carrying its rider is slower than a man.
        private static readonly float[] PullScale = { 1f, 0.95f, 1f, 1f, 0.95f, 1f, 0.8f, 0.8f, 0.8f, 1.25f, 1.15f, 0.95f, 0.85f, 0.98f };

        private static bool IsMounted(int unit)
        {
            return unit >= 6 && unit <= 8;
        }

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
            int model = f.Unit >= 0 && f.Unit < CoreMin.Length ? f.Unit : 0;
            Vector3 coreMin = CoreMin[model], coreMax = CoreMax[model];
            float lowest = float.MaxValue;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 c = new Vector3(
                    (corner & 1) == 0 ? coreMin.X : coreMax.X,
                    (corner & 2) == 0 ? coreMin.Y : coreMax.Y,
                    (corner & 4) == 0 ? coreMin.Z : coreMax.Z);
                float y = (basis * c).Y;
                if (y < lowest) lowest = y;
            }
            return new Transform3D(basis, f.Feet + new Vector3(0f, 0.02f + f.Lift * down - lowest, 0f));
        }

        private static float FallCustom(ref ActiveFall f)
        {
            // Bodies darken as they go down, so the fallen read as ground, not as troops. They
            // start from about where a soldier near death already is (0.5 + 0.5 * health), so
            // the body does not brighten for a moment as it begins to fall.
            float shade = Mathf.Lerp(0.52f, 0.40f, f.Limp);
            // (The "moving" flag means nothing to the fallen: the shader reads it as "no head".)
            return PackCustomA(shade, false, f.Headless, false, f.Pose, f.Limp);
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
                f.TiltSpeed += Pull * PullScale[f.Unit] * Mathf.Sin(Mathf.Max(f.Tilt, 0.02f)) * dt;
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

            // Wrapped every 1000 pi seconds (52 minutes) so the float the shader gets stays
            // precise. Every rate the shader multiplies it by is a multiple of 1/500, so each
            // cycle is whole at the wrap; only the idle gesture slots skip, once.
            _animTime += dt;
            if (_animTime > 3141.592653589793) _animTime -= 3141.592653589793;
            foreach (ShaderMaterial material in _livingMaterials) material.SetShaderParameter("anim_time", (float)_animTime);
            foreach (ShaderMaterial material in _farMaterials) material.SetShaderParameter("anim_time", (float)_animTime);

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
                    if (_farMeshes[t] != null)      // either batch may have to hold all of them
                    {
                        _farMeshes[t]!.InstanceCount = have;
                        _farBuffers[t] = new float[have * FloatsPerInstance];
                    }
                }
            }

            System.Span<int> used = stackalloc int[teamCount];
            System.Span<int> usedFar = stackalloc int[teamCount];
            Camera3D? camera = GetViewport()?.GetCamera3D();
            Vector3 eye = camera != null ? camera.GlobalPosition : Vector3.Zero;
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
                    _hitDelay[i] = 0f;
                    _drawnFaceX[i] = 0f;
                    _drawnFaceZ[i] = 0f;
                    _speedSeen[i] = 0f;
                    _running[i] = false;
                    _runBlend[i] = 0f;
                    continue;
                }

                int t = ModelOf(sim, unitOf[i]);        // which batch: by what it is, not whose it is
                int cd = cooldown[i];
                int curHp = hp[i];
                int stepX = posX[i] - prevX[i], stepY = posY[i] - prevY[i];
                float x = (prevX[i] + stepX * alpha) * FixView.RawToUnits;
                float z = (prevY[i] + stepY * alpha) * FixView.RawToUnits;

                // A model with a lighter copy is drawn with it when far from the camera.
                float[] buffer = _teamBuffers[t];
                int o;
                float[]? farBuffer = _farBuffers[t];
                if (farBuffer != null && camera != null
                    && (x - eye.X) * (x - eye.X) + eye.Y * eye.Y + (z - eye.Z) * (z - eye.Z) > FarFrom * FarFrom)
                {
                    buffer = farBuffer;
                    o = usedFar[t] * FloatsPerInstance;
                    usedFar[t]++;
                }
                else
                {
                    o = used[t] * FloatsPerInstance;
                    used[t]++;
                }
                if (tickAdvanced)
                {
                    float speed = Mathf.Sqrt((float)stepX * stepX + (float)stepY * stepY) * FixView.RawToUnits * sim.Config.TickRate;
                    _speedSeen[i] += (speed - _speedSeen[i]) * SpeedSmoothing;
                    _running[i] = _running[i] ? _speedSeen[i] > RunUntil : _speedSeen[i] > RunFrom;

                    if (!firstSnapshot)
                    {
                        if (cd > _prevCooldown[i])
                        {
                            _atkTimer[i] = 0.0001f;
                            _atkCount[i]++;
                            _atkVariant[i] = (byte)(1 + (((int)_atkCount[i] + i) & 1));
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
                if (atkVar == 0 && cd > 0 && cd <= HoldTicks && _atkVariant[i] != 0)
                {
                    atkVar = _atkVariant[i];        // progress 0: every attack starts from the model's own pose
                }

                // Blows waiting to land (see CollectBlood) start the flash when they get there.
                if (_hitDelay[i] > 0f)
                {
                    _hitDelay[i] -= dt;
                    if (_hitDelay[i] <= 0f)
                    {
                        _hitDelay[i] = 0f;
                        _hitFlashTimer[i] = HitFlashSeconds;
                    }
                }

                bool hitFlash = false;
                float hitLevel = 0f;
                if (_hitFlashTimer[i] > 0f)
                {
                    hitFlash = true;
                    hitLevel = _hitFlashTimer[i] / HitFlashSeconds;
                    _hitFlashTimer[i] -= dt;
                }

                float fx = faceX[i] * FixView.RawToUnits, fz = faceY[i] * FixView.RawToUnits;
                float wasX = _drawnFaceX[i], wasZ = _drawnFaceZ[i];
                if (wasX * fx + wasZ * fz > 0f)     // a new soldier, or more than a quarter turn out: take the sim's
                {
                    float follow = dt > 0f ? 1f - Mathf.Exp(-dt / FacingLag) : 0f;
                    float nx = wasX + (fx - wasX) * follow, nz = wasZ + (fz - wasZ) * follow;
                    float len = Mathf.Sqrt(nx * nx + nz * nz);
                    if (len > 1e-4f)
                    {
                        fx = nx / len;
                        fz = nz / len;
                    }
                }
                _drawnFaceX[i] = fx;
                _drawnFaceZ[i] = fz;

                bool isMoving = _running[i];
                _runBlend[i] = firstSnapshot ? (isMoving ? 1f : 0f) : Mathf.MoveToward(_runBlend[i], isMoving ? 1f : 0f, dt / RunBlendTime);

                buffer[o + 0] = fx; buffer[o + 1] = 0f; buffer[o + 2] = -fz; buffer[o + 3] = x;
                buffer[o + 4] = 0f; buffer[o + 5] = 1f; buffer[o + 6] = 0f; buffer[o + 7] = 0f;
                buffer[o + 8] = fz; buffer[o + 9] = 0f; buffer[o + 10] = fx; buffer[o + 11] = z;

                Color c = CodedLiving(TeamColors.Body[team[i]], _bloodRed[i], _bloodGreen[i], i);
                float health = 0.5f + 0.5f * curHp / units[unit[i]].MaxHp;
                buffer[o + 12] = c.R;
                buffer[o + 13] = c.G;
                buffer[o + 14] = c.B;
                buffer[o + 15] = PackCustomA(health, i < picked.Length && picked[i], isMoving, hitFlash, atkVar, atkProg, hitLevel, _runBlend[i]);
            }

            for (int t = 0; t < teamCount; t++)
            {
                _teamMeshes[t].Buffer = _teamBuffers[t];
                _teamMeshes[t].VisibleInstanceCount = used[t];
                if (_farMeshes[t] != null)
                {
                    _farMeshes[t]!.Buffer = _farBuffers[t];
                    _farMeshes[t]!.VisibleInstanceCount = usedFar[t];
                }
            }

            for (int u = 0; u < FactionMeshCount; u++)
            {
                _bodyMeshes[u].VisibleInstanceCount = ShowDeathMarks ? _bodyCounts[u] : 0;
            }
        }
    }
}
