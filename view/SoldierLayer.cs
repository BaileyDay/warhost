using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Draws every soldier with one MultiMesh per team (no node per soldier), plus the
    /// bodies of the fallen, which stay where they fell for the rest of the battle.
    /// Reads sim state, never writes it.
    /// </summary>
    public partial class SoldierLayer : Node3D
    {
        private const int FloatsPerInstance = 16;       // 12 for the 3D transform, 4 for custom data
        private const int FirstBodyCapacity = 2048;

        private static readonly string[] TeamUnitPaths =
        {
            "res://assets/units/human_peasant.gltf",
            "res://assets/units/orc.gltf",
        };

        /// <summary>When off, the fallen are hidden. They are still recorded, so turning it back on shows them all.</summary>
        public bool ShowDeathMarks = true;

        private MultiMesh[] _teamMeshes = System.Array.Empty<MultiMesh>();
        private float[][] _teamBuffers = System.Array.Empty<float[]>();

        // The fallen never move, so each is written into the mesh once, when it dies.
        // The array is the full instance buffer, kept so the mesh can be refilled when it grows.
        private MultiMesh _bodyMesh = null!;
        private float[] _bodyBuffer = new float[FirstBodyCapacity * FloatsPerInstance];
        private int _bodyCapacity = FirstBodyCapacity;
        private int _bodyCount;
        private double _clock;

        public int BodyCount { get { return _bodyCount; } }

        private Mesh _fallbackMesh = null!;
        private Material _material = null!;
        private Aabb _bounds;

        public void Build(int teamCount, float mapWidth, float mapHeight)
        {
            foreach (Node child in GetChildren()) child.QueueFree();

            _fallbackMesh = MeshFactory.Soldier();
            _material = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://view/shaders/soldier.gdshader"),
            };
            // One fixed box around the whole map, so the engine never has to work out
            // where thousands of moving instances are just to decide whether to draw them.
            _bounds = new Aabb(new Vector3(-10f, -2f, -10f), new Vector3(mapWidth + 20f, 8f, mapHeight + 20f));

            Mesh humanMesh = LoadUnitMesh(TeamUnitPaths[0]) ?? _fallbackMesh;

            _bodyCapacity = FirstBodyCapacity;
            _bodyBuffer = new float[_bodyCapacity * FloatsPerInstance];
            _bodyCount = 0;
            _bodyMesh = NewMesh(_bodyCapacity, humanMesh);
            _bodyMesh.VisibleInstanceCount = 0;
            AddChild(new MultiMeshInstance3D { Multimesh = _bodyMesh, MaterialOverride = _material, Name = "Bodies",
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

            _teamMeshes = new MultiMesh[teamCount];
            _teamBuffers = new float[teamCount][];
            for (int t = 0; t < teamCount; t++)
            {
                Mesh teamMesh = (t < TeamUnitPaths.Length ? LoadUnitMesh(TeamUnitPaths[t]) : null) ?? _fallbackMesh;
                _teamMeshes[t] = NewMesh(1024, teamMesh);
                _teamBuffers[t] = new float[1024 * FloatsPerInstance];
                AddChild(new MultiMeshInstance3D { Multimesh = _teamMeshes[t], MaterialOverride = _material, Name = "Team" + t });
            }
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

        /// <summary>Call once per sim tick, right after it, to lay down that tick's dead.</summary>
        public void CollectDeaths(Simulation sim)
        {
            for (int d = 0; d < sim.DeathCount; d++)
            {
                if (_bodyCount == _bodyCapacity) GrowBodies();

                float x = FixView.ToFloat(sim.DeathX[d]), z = FixView.ToFloat(sim.DeathY[d]);
                // Which way a body falls is decoration, so any spread of angles will do.
                int scatter = sim.DeathX[d] * 31 + sim.DeathY[d] * 17;
                float yaw = (scatter & 1023) * (Mathf.Tau / 1024f);
                // A slightly different height each, so bodies lying across each other do not flicker.
                float height = 0.24f + ((scatter >> 10) & 15) * 0.006f;
                float c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);

                int o = _bodyCount * FloatsPerInstance;
                // Lying on its side: the mesh's up axis and its front both run along the
                // ground, so the weapon lies flat instead of sticking up.
                _bodyBuffer[o + 0] = -sn; _bodyBuffer[o + 1] = c; _bodyBuffer[o + 2] = 0f; _bodyBuffer[o + 3] = x;
                _bodyBuffer[o + 4] = 0f; _bodyBuffer[o + 5] = 0f; _bodyBuffer[o + 6] = 1f; _bodyBuffer[o + 7] = height;
                _bodyBuffer[o + 8] = c; _bodyBuffer[o + 9] = sn; _bodyBuffer[o + 10] = 0f; _bodyBuffer[o + 11] = z;

                Color team = TeamColors.Body[sim.DeathTeam[d]];
                _bodyBuffer[o + 12] = team.R;
                _bodyBuffer[o + 13] = team.G;
                _bodyBuffer[o + 14] = team.B;
                _bodyBuffer[o + 15] = 0.38f;

                Basis basis = new Basis(new Vector3(-sn, 0f, c), new Vector3(c, 0f, sn), new Vector3(0f, 1f, 0f));
                _bodyMesh.SetInstanceTransform(_bodyCount, new Transform3D(basis, new Vector3(x, height, z)));
                _bodyMesh.SetInstanceCustomData(_bodyCount, new Color(team.R, team.G, team.B, 0.38f));
                _bodyCount++;
            }
        }

        /// <summary>Doubles the room for bodies. Changing a MultiMesh's size empties it, so it is refilled.</summary>
        private void GrowBodies()
        {
            _bodyCapacity *= 2;
            System.Array.Resize(ref _bodyBuffer, _bodyCapacity * FloatsPerInstance);
            _bodyMesh.InstanceCount = _bodyCapacity;
            _bodyMesh.Buffer = _bodyBuffer;
        }

        /// <summary>
        /// Rebuilds the instance buffers. alpha is how far the frame is between the
        /// previous tick (0) and the current one (1).
        /// </summary>
        public void Render(Simulation sim, float alpha, double delta, bool[] regimentSelected)
        {
            _clock += delta;
            float time = (float)_clock;

            int teamCount = _teamMeshes.Length;

            // Grow a team's mesh when it runs out of instances.
            for (int t = 0; t < teamCount; t++)
            {
                int needed = sim.AliveCount(t);
                int have = _teamMeshes[t].InstanceCount;
                if (needed > have)
                {
                    while (have < needed) have *= 2;
                    _teamMeshes[t].InstanceCount = have;
                    _teamBuffers[t] = new float[have * FloatsPerInstance];
                }
            }

            System.Span<int> used = stackalloc int[teamCount];
            var posX = sim.PosX; var posY = sim.PosY;
            var prevX = sim.PrevX; var prevY = sim.PrevY;
            var faceX = sim.FaceX; var faceY = sim.FaceY;
            var alive = sim.Alive; var team = sim.Team;
            var regiment = sim.RegimentOf; var hp = sim.Hp; var unit = sim.UnitType;
            UnitStats[] units = sim.Config.Units;

            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!alive[i]) continue;
                int t = team[i];
                float[] buffer = _teamBuffers[t];
                int o = used[t] * FloatsPerInstance;
                used[t]++;

                int stepX = posX[i] - prevX[i], stepY = posY[i] - prevY[i];
                float x = (prevX[i] + stepX * alpha) * FixView.RawToUnits;
                float z = (prevY[i] + stepY * alpha) * FixView.RawToUnits;
                float fx = faceX[i] * FixView.RawToUnits, fz = faceY[i] * FixView.RawToUnits;

                // A small bounce while walking, so a marching regiment reads as alive.
                float y = 0f;
                if (stepX > 600 || stepX < -600 || stepY > 600 || stepY < -600)
                {
                    y = Mathf.Abs(Mathf.Sin(time * 9f + i * 1.7f)) * 0.07f;
                }

                // Rows of the 3x4 transform. The mesh faces +X, so +X maps to the facing.
                buffer[o + 0] = fx; buffer[o + 1] = 0f; buffer[o + 2] = -fz; buffer[o + 3] = x;
                buffer[o + 4] = 0f; buffer[o + 5] = 1f; buffer[o + 6] = 0f; buffer[o + 7] = y;
                buffer[o + 8] = fz; buffer[o + 9] = 0f; buffer[o + 10] = fx; buffer[o + 11] = z;

                Color c = TeamColors.Body[t];
                // Wounded soldiers darken. Selected regiments pack +2.0 into alpha for the shader.
                float health = 0.5f + 0.5f * hp[i] / units[unit[i]].MaxHp;
                float sel = regimentSelected[regiment[i]] ? 2.0f : 0f;
                buffer[o + 12] = c.R;
                buffer[o + 13] = c.G;
                buffer[o + 14] = c.B;
                buffer[o + 15] = health + sel;
            }

            for (int t = 0; t < teamCount; t++)
            {
                _teamMeshes[t].Buffer = _teamBuffers[t];
                _teamMeshes[t].VisibleInstanceCount = used[t];
            }

            _bodyMesh.VisibleInstanceCount = ShowDeathMarks ? _bodyCount : 0;
        }
    }
}
