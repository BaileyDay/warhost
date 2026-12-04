using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Towns and mines. Uses bespoke faction meshes where available (e.g. Human HQ Keep)
    /// and clean gray placeholder blocks for buildings without custom meshes yet.
    ///
    /// There are only a few dozen of these, so each is an ordinary node. Reads the sim,
    /// never writes it.
    /// </summary>
    public partial class BuildingLayer : Node3D
    {
        private static readonly string[] HqPaths =
        {
            "res://assets/buildings/human_hq.glb", // 0 = Human
            "res://assets/buildings/orc_hq.glb",   // 1 = Orc
            "res://assets/buildings/elf_hq.glb",   // 2 = Elf
        };
        private static readonly string[] BarracksPaths =
        {
            "res://assets/buildings/human_barracks.glb", // 0 = Human
            "res://assets/buildings/orc_barracks.glb",   // 1 = Orc
            "res://assets/buildings/elf_barracks.glb",   // 2 = Elf
        };
        // Made to the barracks' measure: the same footprint, standing on its base.
        private static readonly string[] ArcheryRangePaths =
        {
            "res://assets/buildings/human_archery_range.glb", // 0 = Human
            "res://assets/buildings/orc_archery_range.glb",   // 1 = Orc
            "res://assets/buildings/elf_archery_range.glb",   // 2 = Elf
        };
        private static readonly string[] StablesPaths =
        {
            "res://assets/buildings/human_stables.glb", // 0 = Human
            "res://assets/buildings/orc_stables.glb",   // 1 = Orc
            "res://assets/buildings/elf_stables.glb",   // 2 = Elf
        };
        private const string MinePath = "res://assets/buildings/gold_mine.glb";
        private const string GoblinCampPath = "res://assets/buildings/goblin_camp.glb";
        private const string BuildingShaderPath = "res://view/shaders/building.gdshader";
        private const float HqBaseFootprint = 14.4f;
        private const float BarracksBaseFootprint = 10.8f;

        private const float HqHeight = 9f, BarracksHeight = 5f, RuinHeight = 0.7f, SlabHeight = 0.15f;

        private static readonly Color Gray = new Color(0.55f, 0.55f, 0.57f);
        private static readonly Color DarkGray = new Color(0.22f, 0.22f, 0.23f);
        private static readonly Color SlabGray = new Color(0.40f, 0.40f, 0.41f);
        private static readonly Color Neutral = new Color(0.85f, 0.85f, 0.85f);
        // A farm, until it is modelled: tilled earth, rows of ripe corn, and a gray barn.
        private static readonly Color Earth = new Color(0.33f, 0.24f, 0.15f);
        private static readonly Color Corn = new Color(0.86f, 0.70f, 0.28f);

        private enum Look { None, Constructing, Standing, Ruin }

        private sealed class Visual
        {
            public Node3D? Root;
            public Look Look;
            public Node3D? Body;
            public float FullHeight;
            public Vector3 BaseScale = Vector3.One;
            public bool PivotAtBase;
        }

        private Visual[] _visuals = System.Array.Empty<Visual>();
        private StandardMaterial3D[] _mineMaterials = System.Array.Empty<StandardMaterial3D>();
        private ShaderMaterial?[] _mineShaderMaterials = System.Array.Empty<ShaderMaterial?>();
        private StandardMaterial3D _gray = null!, _dark = null!, _slab = null!, _earth = null!, _corn = null!;
        private StandardMaterial3D[] _teamMaterials = System.Array.Empty<StandardMaterial3D>();
        private ShaderMaterial[] _buildingTeamMaterials = System.Array.Empty<ShaderMaterial>();
        private Mesh?[] _hqMeshes = System.Array.Empty<Mesh?>();
        private Mesh?[] _barracksMeshes = System.Array.Empty<Mesh?>();
        private Mesh?[] _rangeMeshes = System.Array.Empty<Mesh?>();
        private Mesh?[] _stablesMeshes = System.Array.Empty<Mesh?>();
        private Mesh? _mineMesh;
        private Mesh? _goblinCampMesh;

        public void Build(Simulation sim)
        {
            foreach (Node child in GetChildren()) child.QueueFree();

            _gray = Flat(Gray);
            _dark = Flat(DarkGray);
            _slab = Flat(SlabGray);
            _earth = Flat(Earth);
            _corn = Flat(Corn);
            _teamMaterials = new StandardMaterial3D[TeamColors.Body.Length];
            for (int t = 0; t < _teamMaterials.Length; t++) _teamMaterials[t] = Flat(TeamColors.Body[t]);

            _hqMeshes = new Mesh?[HqPaths.Length];
            for (int u = 0; u < HqPaths.Length; u++) _hqMeshes[u] = LoadMeshFromScene(HqPaths[u]);
            _barracksMeshes = new Mesh?[BarracksPaths.Length];
            for (int u = 0; u < BarracksPaths.Length; u++) _barracksMeshes[u] = LoadMeshFromScene(BarracksPaths[u]);
            _rangeMeshes = new Mesh?[ArcheryRangePaths.Length];
            for (int u = 0; u < ArcheryRangePaths.Length; u++) _rangeMeshes[u] = LoadMeshFromScene(ArcheryRangePaths[u]);
            _stablesMeshes = new Mesh?[StablesPaths.Length];
            for (int u = 0; u < StablesPaths.Length; u++) _stablesMeshes[u] = LoadMeshFromScene(StablesPaths[u]);
            _mineMesh = LoadMeshFromScene(MinePath);
            _goblinCampMesh = LoadMeshFromScene(GoblinCampPath);
            Shader? buildingShader = ResourceLoader.Exists(BuildingShaderPath)
                ? GD.Load<Shader>(BuildingShaderPath)
                : null;
            _buildingTeamMaterials = new ShaderMaterial[TeamColors.Body.Length];
            if (buildingShader != null)
            {
                for (int t = 0; t < _buildingTeamMaterials.Length; t++)
                {
                    ShaderMaterial sm = new ShaderMaterial { Shader = buildingShader };
                    sm.SetShaderParameter("team_color", TeamColors.Body[t]);
                    _buildingTeamMaterials[t] = sm;
                }
            }

            _visuals = new Visual[128];
            for (int i = 0; i < _visuals.Length; i++) _visuals[i] = new Visual();

            float cell = sim.Map.CellSizeUnits;

            // A slab under every plot, so an empty one still reads as "something goes here".
            var plots = sim.Plots;
            for (int p = 0; p < plots.Length; p++)
            {
                Plot plot = plots[p];
                AddBox(this, Centre(plot.CellX, plot.CellY, plot.CellW, plot.CellH, cell, SlabHeight / 2f),
                    new Vector3(plot.CellW * cell - 0.4f, SlabHeight, plot.CellH * cell - 0.4f), _slab, shadows: false);
            }

            // Mines: bespoke Blender gold mine model with team-colored banner/awning + capture ring.
            var mines = sim.CapturePoints;
            _mineMaterials = new StandardMaterial3D[mines.Length];
            _mineShaderMaterials = new ShaderMaterial?[mines.Length];
            float radius = FixView.ToFloat(sim.Config.CaptureRadius);
            Vector3 mapCentre = new Vector3(sim.Map.Width * cell * 0.5f, 0f, sim.Map.Height * cell * 0.5f);
            for (int m = 0; m < mines.Length; m++)
            {
                Vector3 at = FixView.ToGround(mines[m].X, mines[m].Y);
                bool isCamp = mines[m].Kind == CapturePointKind.GoblinCamp;
                Mesh? pointMesh = isCamp ? (_goblinCampMesh ?? _mineMesh) : _mineMesh;
                Color defaultCol = isCamp ? TeamColors.Body[Simulation.CreepTeam] : Neutral;
                _mineMaterials[m] = new StandardMaterial3D
                {
                    AlbedoColor = defaultCol,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                };
                if (pointMesh != null && buildingShader != null)
                {
                    ShaderMaterial sm = new ShaderMaterial { Shader = buildingShader };
                    sm.SetShaderParameter("team_color", defaultCol);
                    _mineShaderMaterials[m] = sm;

                    // Orient the mine tunnel mouth gently toward the centre of the battlefield.
                    Vector3 toCentre = mapCentre - at;
                    float yaw = toCentre.LengthSquared() > 1f ? Mathf.Atan2(-toCentre.Z, toCentre.X) : 0f;
                    AddChild(new MeshInstance3D
                    {
                        Name = (isCamp ? "GoblinCamp_" : "GoldMine_") + m,
                        Mesh = pointMesh,
                        MaterialOverride = sm,
                        Position = at,
                        Rotation = new Vector3(0f, yaw, 0f),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    });
                }
                else
                {
                    AddBox(this, at + new Vector3(0f, 0.9f, 0f), new Vector3(3f, 1.8f, 3f), _gray, shadows: true);
                    AddBox(this, at + new Vector3(0f, 2.1f, 0f), new Vector3(3.2f, 0.6f, 3.2f), _mineMaterials[m], shadows: false);
                }
                AddChild(new MeshInstance3D
                {
                    Mesh = new TorusMesh { InnerRadius = radius - 0.35f, OuterRadius = radius, Rings = 64, RingSegments = 4 },
                    MaterialOverride = _mineMaterials[m],
                    Position = at + new Vector3(0f, 0.06f, 0f),
                    Scale = new Vector3(1f, 0.15f, 1f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }

            Refresh(sim);
        }

        /// <summary>Call every frame: buildings appear, rise, and fall as the sim says.</summary>
        public void Refresh(Simulation sim)
        {
            float cell = sim.Map.CellSizeUnits;
            var buildings = sim.Buildings;
            var plots = sim.Plots;

            for (int id = 0; id < buildings.Length && id < _visuals.Length; id++)
            {
                Building b = buildings[id];
                Look want = !b.Alive ? Look.Ruin : b.BuildTicksLeft > 0 ? Look.Constructing : Look.Standing;
                // A ruin that has been built over is gone.
                if (!b.Alive && b.Plot >= 0 && plots[b.Plot].Building != id) want = Look.None;

                Visual v = _visuals[id];
                if (v.Look != want)
                {
                    v.Root?.QueueFree();
                    v.Root = null;
                    v.Body = null;
                    v.Look = want;
                    if (want != Look.None) Make(v, sim, b, cell);
                }

                if (want == Look.Constructing && v.Body != null)
                {
                    // Rises out of the ground as it is built.
                    float total = b.Kind == BuildingKind.ArcheryRange ? sim.Config.ArcheryRangeBuildTicks
                        : b.Kind == BuildingKind.Stables ? sim.Config.StablesBuildTicks
                        : b.Kind == BuildingKind.Farm ? sim.Config.FarmBuildTicks
                        : sim.Config.BarracksBuildTicks;
                    float done = Mathf.Clamp(1f - b.BuildTicksLeft / total, 0.05f, 1f);
                    if (v.PivotAtBase)
                    {
                        v.Body.Scale = new Vector3(v.BaseScale.X, v.BaseScale.Y * done, v.BaseScale.Z);
                        v.Body.Position = Vector3.Zero;
                    }
                    else
                    {
                        v.Body.Scale = new Vector3(1f, done, 1f);
                        v.Body.Position = new Vector3(0f, v.FullHeight * done / 2f, 0f);
                    }
                }
            }

            var mines = sim.CapturePoints;
            for (int m = 0; m < mines.Length && m < _mineMaterials.Length; m++)
            {
                Color fallback = mines[m].Kind == CapturePointKind.GoblinCamp ? TeamColors.Body[Simulation.CreepTeam] : Neutral;
                Color col = mines[m].Owner >= 0 ? TeamColors.Body[mines[m].Owner] : fallback;
                _mineMaterials[m].AlbedoColor = col;
                if (m < _mineShaderMaterials.Length && _mineShaderMaterials[m] != null)
                {
                    _mineShaderMaterials[m]!.SetShaderParameter("team_color", col);
                }
            }
        }

        private void Make(Visual v, Simulation sim, Building b, float cell)
        {
            float width = b.CellW * cell - 1.2f, depth = b.CellH * cell - 1.2f;
            Node3D root = new Node3D { Position = Centre(b.CellX, b.CellY, b.CellW, b.CellH, cell, 0f) };
            AddChild(root);
            v.Root = root;

            if (v.Look == Look.Ruin)
            {
                AddBox(root, new Vector3(0f, RuinHeight / 2f, 0f), new Vector3(width, RuinHeight, depth), _dark, shadows: true);
                return;
            }

            if (b.Kind == BuildingKind.Farm)
            {
                MakeFarm(v, root, sim.TeamInfo(b.Team), b.Team, width, depth);
                return;
            }

            // Each people's own headquarters, barracks and archery range.
            if (b.Team >= 0)
            {
                TeamState team = sim.TeamInfo(b.Team);
                bool isHq = b.Kind == BuildingKind.Headquarters;
                Mesh?[] pool = isHq ? _hqMeshes
                    : b.Kind == BuildingKind.ArcheryRange ? _rangeMeshes
                    : b.Kind == BuildingKind.Stables ? _stablesMeshes
                    : _barracksMeshes;
                Mesh? mesh = team.UnitType < pool.Length ? pool[team.UnitType] : null;
                if (mesh != null)
                {
                    float yaw = Mathf.Atan2(-team.FaceY, team.FaceX);
                    float baseFootprint = isHq ? HqBaseFootprint : BarracksBaseFootprint;
                    float sx = width / baseFootprint;
                    float sz = depth / baseFootprint;
                    float sy = (sx + sz) * 0.5f;
                    Vector3 baseScale = new Vector3(sx, sy, sz);

                    Material mat = b.Team < _buildingTeamMaterials.Length && _buildingTeamMaterials[b.Team] != null
                        ? _buildingTeamMaterials[b.Team]
                        : _gray;

                    MeshInstance3D building = new MeshInstance3D
                    {
                        Name = (isHq ? "FactionHQ_" : b.Kind == BuildingKind.ArcheryRange ? "FactionArcheryRange_" : b.Kind == BuildingKind.Stables ? "FactionStables_" : "FactionBarracks_") + team.UnitType,
                        Mesh = mesh,
                        MaterialOverride = mat,
                        Rotation = new Vector3(0f, yaw, 0f),
                        Scale = baseScale,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                    };
                    root.AddChild(building);
                    v.Body = building;
                    v.FullHeight = isHq ? HqHeight : BarracksHeight;
                    v.BaseScale = baseScale;
                    v.PivotAtBase = true;
                    return;
                }
            }

            float height = b.Kind == BuildingKind.Headquarters ? HqHeight : BarracksHeight;
            v.FullHeight = height;
            v.BaseScale = Vector3.One;
            v.PivotAtBase = false;
            v.Body = AddBox(root, new Vector3(0f, height / 2f, 0f), new Vector3(width, height, depth), _gray, shadows: true);
            if (v.Look == Look.Standing)
            {
                // The only colour on it: a cap showing whose it is.
                AddBox(root, new Vector3(0f, height + 0.25f, 0f), new Vector3(width + 0.3f, 0.5f, depth + 0.3f), _teamMaterials[b.Team], shadows: false);
            }
        }

        /// <summary>
        /// A farm, as a placeholder like the other gray buildings (nothing is modelled
        /// until the owner asks): its plot as a field of tilled earth with rows of ripe
        /// corn, and a gray barn at the back with a cap in its side's colour. It has to
        /// look unlike a barracks at a glance, which a plain gray block would not.
        /// </summary>
        private void MakeFarm(Visual v, Node3D root, TeamState team, int side, float width, float depth)
        {
            // Local x runs the way the town faces: the barn at the back, the corn in front of it.
            Node3D farm = new Node3D { Name = "Farm", Rotation = new Vector3(0f, Mathf.Atan2(-team.FaceY, team.FaceX), 0f) };
            root.AddChild(farm);
            // The plot is square, so the same size serves whichever way it is turned.
            float size = Mathf.Min(width, depth);
            const float BarnDeep = 3.6f, BarnHeight = 3.2f, RowHeight = 0.6f;
            const int Rows = 6;

            AddBox(farm, new Vector3(0f, SlabHeight + 0.03f, 0f), new Vector3(size, 0.06f, size), _earth, shadows: false);
            float fieldLength = size - BarnDeep - 0.8f;
            float fieldMiddle = -size / 2f + BarnDeep + 0.6f + fieldLength / 2f;
            for (int r = 0; r < Rows; r++)
            {
                float z = (r - (Rows - 1) / 2f) * (size - 1.4f) / (Rows - 1);
                AddBox(farm, new Vector3(fieldMiddle, SlabHeight + 0.06f + RowHeight / 2f, z), new Vector3(fieldLength, RowHeight, 0.8f), _corn, shadows: false);
            }
            float barnAt = -size / 2f + BarnDeep / 2f;
            AddBox(farm, new Vector3(barnAt, BarnHeight / 2f, 0f), new Vector3(BarnDeep, BarnHeight, size * 0.6f), _gray, shadows: true);
            if (v.Look == Look.Standing)
            {
                AddBox(farm, new Vector3(barnAt, BarnHeight + 0.25f, 0f), new Vector3(BarnDeep + 0.3f, 0.5f, size * 0.6f + 0.3f), _teamMaterials[side], shadows: false);
            }

            // While it is being built the whole of it rises out of the ground.
            v.Body = farm;
            v.FullHeight = BarnHeight;
            v.BaseScale = Vector3.One;
            v.PivotAtBase = true;
        }

        private static Mesh? LoadMeshFromScene(string path)
        {
            if (!ResourceLoader.Exists(path)) return null;
            PackedScene? scene = GD.Load<PackedScene>(path);
            if (scene == null) return null;
            Node root = scene.Instantiate();
            Mesh? found = FindFirstMesh(root);
            root.QueueFree();
            return found;
        }

        private static Mesh? FindFirstMesh(Node node)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null) return mi.Mesh;
            foreach (Node child in node.GetChildren())
            {
                Mesh? m = FindFirstMesh(child);
                if (m != null) return m;
            }
            return null;
        }

        private static Vector3 Centre(int cellX, int cellY, int cellW, int cellH, float cell, float height)
        {
            return new Vector3((cellX + cellW / 2f) * cell, height, (cellY + cellH / 2f) * cell);
        }

        private static MeshInstance3D AddBox(Node parent, Vector3 position, Vector3 size, Material material, bool shadows)
        {
            MeshInstance3D box = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = size },
                MaterialOverride = material,
                Position = position,
                CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            parent.AddChild(box);
            return box;
        }

        private static StandardMaterial3D Flat(Color colour)
        {
            return new StandardMaterial3D { AlbedoColor = colour, Roughness = 0.9f };
        }
    }
}
