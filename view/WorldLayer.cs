using System.Collections.Generic;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>The ground, the sun and the sky. The ground is rebuilt when a scenario loads.</summary>
    public partial class TerrainLayer : Node3D
    {
        public DirectionalLight3D Sun { get; private set; } = null!;

        /// <summary>The air and the film: fog, shade in the creases, bloom, the grade. Set by the look.</summary>
        public Environment Air { get; private set; } = null!;

        private MeshInstance3D? _ground;
        private ShaderMaterial? _groundMaterial;
        private ProceduralSkyMaterial _sky = null!;
        private Look _look = Looks.Classic;
        private NoiseTexture2D? _grain, _grainBumps;

        public override void _Ready()
        {
            Sun = new DirectionalLight3D
            {
                Name = "Sun",
                ShadowEnabled = true,
                DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
                DirectionalShadowMaxDistance = 300f,
            };
            AddChild(Sun);

            _sky = new ProceduralSkyMaterial();
            Air = new Environment
            {
                BackgroundMode = Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = _sky },
                AmbientLightSource = Environment.AmbientSource.Sky,
                // A little haze, so distant woods fade toward the sky.
                FogEnabled = true,
                FogSkyAffect = 0f,
            };
            AddChild(new WorldEnvironment { Name = "Environment", Environment = Air });
            ApplyLook(_look);
        }

        /// <summary>
        /// Sets the sun, the sky, the air and the ground to a look. Everything a look
        /// says about the world outside the soldiers and the lens is applied here.
        /// </summary>
        public void ApplyLook(Look look)
        {
            _look = look;

            Sun.RotationDegrees = new Vector3(look.SunPitch, look.SunYaw, 0f);
            Sun.LightColor = look.SunColor;
            Sun.LightEnergy = look.SunEnergy;
            // A sun with some width gives shadows that are crisp at the feet and soft at
            // the far end, as real ones are.
            Sun.LightAngularDistance = look.SunSize;
            Sun.DirectionalShadowBlendSplits = look.SunSize > 0f;

            _sky.SkyTopColor = look.SkyTop;
            _sky.SkyHorizonColor = look.SkyHorizon;
            _sky.GroundHorizonColor = look.SkyHorizon;
            _sky.GroundBottomColor = look.GroundBounce;

            Air.AmbientLightEnergy = look.AmbientEnergy;
            Air.TonemapMode = look.Tonemap;
            Air.TonemapExposure = look.Exposure;
            Air.TonemapWhite = look.White;

            Air.FogLightColor = look.FogColor;
            Air.FogDensity = look.FogDensity;
            Air.FogAerialPerspective = look.FogAerial;
            Air.FogSunScatter = look.FogSunScatter;

            Air.VolumetricFogEnabled = look.Mist > 0f;
            Air.VolumetricFogDensity = look.Mist;
            Air.VolumetricFogAlbedo = look.MistColor;
            Air.VolumetricFogAnisotropy = 0.6f;        // glows toward the sun
            Air.VolumetricFogSkyAffect = 0f;
            Air.VolumetricFogAmbientInject = 0.3f;

            Air.SsaoEnabled = look.Occlusion > 0f;
            Air.SsaoIntensity = look.Occlusion;
            Air.SsaoRadius = look.OcclusionRadius;
            Air.SsaoPower = 1.6f;
            Air.SsaoLightAffect = look.OcclusionInSun;
            Air.SsilEnabled = look.Bounce > 0f;
            Air.SsilIntensity = look.Bounce;
            Air.SsilRadius = 6f;

            Air.GlowEnabled = look.Glow > 0f;
            Air.GlowIntensity = look.Glow;
            Air.GlowBloom = look.GlowBloom;
            Air.GlowHdrThreshold = look.GlowThreshold;
            Air.GlowBlendMode = Environment.GlowBlendModeEnum.Screen;

            Air.AdjustmentEnabled = look.Graded;
            Air.AdjustmentColorCorrection = look.Graded ? ColorGrade.Build(look) : null;

            ApplyGroundLook();
        }

        private void ApplyGroundLook()
        {
            if (_groundMaterial == null) return;
            Look look = _look;
            _groundMaterial.SetShaderParameter("grass_light", look.GrassLight);
            _groundMaterial.SetShaderParameter("grass_dark", look.GrassDark);
            _groundMaterial.SetShaderParameter("dry_grass", look.DryGrass);
            _groundMaterial.SetShaderParameter("earth", look.Earth);
            _groundMaterial.SetShaderParameter("forest_floor", look.ForestFloor);
            _groundMaterial.SetShaderParameter("scree", look.Scree);
            _groundMaterial.SetShaderParameter("detail", look.GroundDetail);
            _groundMaterial.SetShaderParameter("relief", look.GroundRelief);
            _groundMaterial.SetShaderParameter("sheen", look.GrassSheen);
            if (look.GroundDetail > 0f)
            {
                // The noise the grain is cut from: made the first time a look wants it.
                _grain ??= LookNoise.Tiling(0.022f, 5, false);
                _grainBumps ??= LookNoise.Tiling(0.022f, 5, true);
                _groundMaterial.SetShaderParameter("grain", _grain);
                _groundMaterial.SetShaderParameter("grain_bumps", _grainBumps);
            }
        }

        public void SetMap(Simulation sim)
        {
            MapGrid map = sim.Map;
            _ground?.QueueFree();

            float cell = map.CellSizeUnits;
            float width = map.Width * cell, depth = map.Height * cell;

            // One texel per map cell telling the ground shader what stands there:
            // red for woodland, green for rock.
            Image kinds = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.Rgb8);
            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    TerrainKind kind = map.KindAt(x, y);
                    if (kind == TerrainKind.Forest) kinds.SetPixel(x, y, new Color(1f, 0f, 0f));
                    else if (kind == TerrainKind.Rock) kinds.SetPixel(x, y, new Color(0f, 1f, 0f));
                }
            }
            ShaderMaterial material = new ShaderMaterial { Shader = GD.Load<Shader>("res://view/shaders/ground.gdshader") };
            material.SetShaderParameter("terrain_kinds", ImageTexture.CreateFromImage(kinds));
            material.SetShaderParameter("town_ground", ImageTexture.CreateFromImage(TownGround(sim)));
            material.SetShaderParameter("map_size", new Vector2(width, depth));
            _groundMaterial = material;
            ApplyGroundLook();

            // One sheet, far larger than the map, so the ground runs on under the
            // surrounding woods to the horizon.
            _ground = new MeshInstance3D
            {
                Name = "Ground",
                Mesh = new PlaneMesh { Size = new Vector2(width + 6000f, depth + 6000f) },
                MaterialOverride = material,
                Position = new Vector3(width / 2f, 0f, depth / 2f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_ground);
        }
    }

    public partial class TerrainLayer
    {
        // How far a town's ground reaches from its buildings, in map cells: solid this
        // close to a wall, gone by the far distance, fading smoothly in between.
        private const float TownGroundSolid = 2f, TownGroundGone = 19f;

        /// <summary>
        /// One texel per map cell saying how much it is town ground and whose: red for a
        /// human town, green for an orc one, blue for an elf one, each from 0 (open
        /// country) to 1 (hard by a building). The strength falls away smoothly with
        /// distance from the town's buildings, so the shader can blend the town into the
        /// grass instead of drawing a patch with edges, and can dress each people's
        /// ground differently.
        /// </summary>
        private static Image TownGround(Simulation sim)
        {
            MapGrid map = sim.Map;
            int w = map.Width, h = map.Height;
            Image image = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
            float[] strength = new float[w * h];
            byte[] whose = new byte[w * h];
            int reach = Mathf.CeilToInt(TownGroundGone) + 1;

            // Every footprint of every town: the six plots, and the headquarters in the middle.
            void Mark(int x0, int y0, int x1, int y1, byte people)
            {
                for (int y = Mathf.Max(0, y0 - reach); y <= Mathf.Min(h - 1, y1 + reach); y++)
                {
                    for (int x = Mathf.Max(0, x0 - reach); x <= Mathf.Min(w - 1, x1 + reach); x++)
                    {
                        float dx = x < x0 ? x0 - x : x > x1 ? x - x1 : 0f;
                        float dy = y < y0 ? y0 - y : y > y1 ? y - y1 : 0f;
                        float away = Mathf.Sqrt(dx * dx + dy * dy);
                        float t = 1f - Mathf.SmoothStep(TownGroundSolid, TownGroundGone, away);
                        int i = y * w + x;
                        if (t > strength[i])
                        {
                            strength[i] = t;
                            whose[i] = people;
                        }
                    }
                }
            }

            UnitStats[] units = sim.Config.Units;
            byte People(int team)
            {
                TeamState info = sim.TeamInfo(team);
                string name = info.UnitType < units.Length ? units[info.UnitType].Name : "human";
                return (byte)(name == "orc" ? 1 : name == "elf" ? 2 : 0);
            }

            foreach (Plot plot in sim.Plots)
            {
                Mark(plot.CellX, plot.CellY, plot.CellX + plot.CellW - 1, plot.CellY + plot.CellH - 1, People(plot.Team));
            }
            for (int team = 0; team < sim.TeamCount; team++)
            {
                TeamState info = sim.TeamInfo(team);
                if (!info.HasTown) continue;
                int cx = info.TownX >> map.CellShift, cy = info.TownY >> map.CellShift;
                Mark(cx - 4, cy - 4, cx + 3, cy + 3, People(team));
            }

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float t = strength[y * w + x];
                    if (t <= 0f) continue;
                    byte people = whose[y * w + x];
                    image.SetPixel(x, y, new Color(people == 0 ? t : 0f, people == 1 ? t : 0f, people == 2 ? t : 0f));
                }
            }
            return image;
        }
    }

    /// <summary>
    /// Flat markings drawn over the 3D view: regiment banners, selection outlines, order
    /// lines and the drag-select box. Each one is a ground position projected to the
    /// screen, so the banners stay a readable size at any zoom. Redrawn every frame.
    /// </summary>
    public partial class RegimentOverlay : Control
    {
        public Simulation? Sim;
        /// <summary>The buildings the player has picked: each gets an outline, and its rally point a flag.</summary>
        public System.Collections.Generic.List<int>? PickedBuildings;
        public Camera3D? Camera;
        public bool[] Selected = System.Array.Empty<bool>();
        public bool DragActive;
        public Rect2 DragRect;

        // Uncial Antiqua: round manuscript lettering, the same face as the rest of the GUI.
        // Its numerals are old-style: 3, 4, 5, 7 and 9 hang below the line.
        private const string CountFontPath = "res://assets/fonts/UncialAntiqua.ttf";
        private const int CountFontSize = 24, CountOutline = 4;

        private readonly Vector2[] _outline = new Vector2[5];
        private Font _countFont = ThemeDB.FallbackFont;

        public override void _Ready()
        {
            _countFont = LoadCountFont();
        }

        /// <summary>
        /// The font for head counts. Uses the editor's imported copy when there is
        /// one, reads the .ttf directly when the editor has not imported it yet, and
        /// falls back to the engine's default font if the file is missing altogether.
        /// </summary>
        private static Font LoadCountFont()
        {
            if (ResourceLoader.Exists(CountFontPath))
            {
                Font? imported = GD.Load<Font>(CountFontPath);
                if (imported != null) return imported;
            }
            if (FileAccess.FileExists(CountFontPath))
            {
                FontFile file = new FontFile();
                if (file.LoadDynamicFont(CountFontPath) == Error.Ok) return file;
            }
            GD.PushWarning("Head-count font " + CountFontPath + " could not be loaded; using the default font.");
            return ThemeDB.FallbackFont;
        }

        public override void _Draw()
        {
            if (Sim == null || Camera == null) return;
            Font font = ThemeDB.FallbackFont;
            var regiments = Sim.Regiments;

            for (int r = 0; r < regiments.Length; r++)
            {
                Regiment reg = regiments[r];
                if (!reg.Alive || reg.Count == 0) continue;
                Vector3 centre = FixView.ToGround(reg.CentroidX, reg.CentroidY);

                if (r < Selected.Length && Selected[r])
                {
                    // The regiment's footprint on the ground, as a four-sided outline.
                    Vector3 min = FixView.ToGround(reg.MinX, reg.MinY) - new Vector3(1f, 0f, 1f);
                    Vector3 max = FixView.ToGround(reg.MaxX, reg.MaxY) + new Vector3(1f, 0f, 1f);
                    bool allVisible = Project(new Vector3(min.X, 0.05f, min.Z), out _outline[0])
                        & Project(new Vector3(max.X, 0.05f, min.Z), out _outline[1])
                        & Project(new Vector3(max.X, 0.05f, max.Z), out _outline[2])
                        & Project(new Vector3(min.X, 0.05f, max.Z), out _outline[3]);
                    if (allVisible)
                    {
                        _outline[4] = _outline[0];
                        DrawPolyline(_outline, new Color(1f, 1f, 1f, 0.85f), 1.5f, true);
                    }

                    // The route it is walking: one leg per waypoint, bending round terrain.
                    if (!reg.Arrived)
                    {
                        Color line = reg.Mode == RegimentMode.AttackMove ? new Color(1f, 0.55f, 0.2f, 0.9f) : new Color(0.6f, 1f, 0.6f, 0.9f);
                        bool fromVisible = Project(centre, out Vector2 from);
                        int legs = Sim.WaypointCount(r);
                        for (int w = 0; w <= legs; w++)
                        {
                            // The last leg always ends at the target, even when the route
                            // has not been worked out yet or is longer than the list holds.
                            int wx = reg.TargetX, wy = reg.TargetY;
                            if (w < legs) Sim.GetWaypoint(r, w, out wx, out wy);
                            else if (legs > 0) Sim.GetWaypoint(r, legs - 1, out wx, out wy);
                            bool last = w == legs;
                            if (last && legs > 0 && wx == reg.TargetX && wy == reg.TargetY) break;
                            if (last) { wx = reg.TargetX; wy = reg.TargetY; }

                            bool toVisible = Project(FixView.ToGround(wx, wy), out Vector2 to);
                            if (fromVisible && toVisible) DrawLine(from, to, line, 1.5f, true);
                            if (toVisible) DrawCircle(to, wx == reg.TargetX && wy == reg.TargetY ? 4f : 2.5f, line);
                            from = to;
                            fromVisible = toVisible;
                        }
                    }

                    // What it has been told to do after that: dashed, from where the
                    // present order ends, a dot at each place in turn.
                    int queued = Sim.QueuedCount(r);
                    if (queued > 0)
                    {
                        bool fromVisible = Project(FixView.ToGround(reg.GoalX, reg.GoalY), out Vector2 from);
                        for (int q = 0; q < queued; q++)
                        {
                            Sim.GetQueued(r, q, out int qx, out int qy, out bool attack);
                            Color line = attack ? new Color(1f, 0.55f, 0.2f, 0.75f) : new Color(0.6f, 1f, 0.6f, 0.75f);
                            bool toVisible = Project(FixView.ToGround(qx, qy), out Vector2 to);
                            if (fromVisible && toVisible) DrawDashedLine(from, to, line, 1.5f, 5f, true, true);
                            if (toVisible) DrawCircle(to, 3f, line);
                            from = to;
                            fromVisible = toVisible;
                        }
                    }
                }

                // The head count, floating above the regiment: white hand lettering with a thin
                // black outline, readable over grass, soldiers or blood alike.
                // Not over goblins: a camp's goblins go about in several small bands, and a
                // number over each was clutter. The camp's own label says how many there are.
                if (reg.Team == Simulation.CreepTeam) continue;
                if (!Project(centre + new Vector3(0f, 3.4f, 0f), out Vector2 at)) continue;
                string count = reg.Count.ToString();
                Vector2 size = _countFont.GetStringSize(count, HorizontalAlignment.Left, -1, CountFontSize);
                Vector2 baseline = new Vector2(at.X - size.X / 2f, at.Y);
                DrawStringOutline(_countFont, baseline, count, HorizontalAlignment.Left, -1, CountFontSize, CountOutline, Colors.Black);
                DrawString(_countFont, baseline, count, HorizontalAlignment.Left, -1, CountFontSize, Colors.White);
            }

            DrawTowns(font);
            DrawRallyFlags(font);

            if (DragActive)
            {
                DrawRect(DragRect, new Color(1f, 1f, 1f, 0.12f));
                DrawRect(DragRect, new Color(1f, 1f, 1f, 0.9f), false, 1f);
            }
        }

        /// <summary>Health and progress bars over buildings and mines.</summary>
        /// <summary>
        /// A picked building: a line round its foot, and if it has a rally point, a flag
        /// there in the side's colour with a line to it from the building's door.
        /// </summary>
        private void DrawRallyFlags(Font font)
        {
            if (PickedBuildings == null) return;
            var buildings = Sim!.Buildings;
            float cell = Sim.Map.CellSizeUnits;
            Color dark = new Color(0.06f, 0.05f, 0.04f, 0.9f);
            foreach (int id in PickedBuildings)
            {
                if (id < 0 || id >= buildings.Length) continue;
                Building b = buildings[id];
                if (!b.Alive) continue;

                // The outline, laid on the ground round the footprint.
                float x0 = b.CellX * cell - 0.6f, x1 = (b.CellX + b.CellW) * cell + 0.6f;
                float z0 = b.CellY * cell - 0.6f, z1 = (b.CellY + b.CellH) * cell + 0.6f;
                if (Project(new Vector3(x0, 0.1f, z0), out Vector2 c0) && Project(new Vector3(x1, 0.1f, z0), out Vector2 c1)
                    && Project(new Vector3(x1, 0.1f, z1), out Vector2 c2) && Project(new Vector3(x0, 0.1f, z1), out Vector2 c3))
                {
                    Vector2[] ring = { c0, c1, c2, c3, c0 };
                    DrawPolyline(ring, dark, 4f, true);
                    DrawPolyline(ring, Colors.White, 2f, true);
                }

                if (!b.Trains || !b.Waypoint || b.Rally >= 0) continue;
                Vector3 foot = FixView.ToGround(b.MusterX, b.MusterY);
                if (!Project(foot, out Vector2 at) || !Project(foot + new Vector3(0f, 6f, 0f), out Vector2 top)) continue;
                if (Project(FixView.ToGround(b.DoorX, b.DoorY), out Vector2 door))
                {
                    DrawDashedLine(door, at, new Color(1f, 1f, 1f, 0.75f), 1.5f, 6f);
                }

                Color cloth = TeamColors.Body[b.Team];
                float tall = at.DistanceTo(top);
                Vector2 up = tall > 0.01f ? (top - at) / tall : Vector2.Up;
                Vector2 side = new Vector2(-up.Y, up.X);
                float wide = Mathf.Clamp(tall * 0.55f, 5f, 26f);
                DrawLine(at, top, dark, 3f, true);
                DrawLine(at, top, new Color(0.93f, 0.90f, 0.82f), 1.5f, true);
                Vector2[] pennant = { top, top + side * wide - up * (wide * 0.32f), top - up * (wide * 0.64f) };
                DrawColoredPolygon(pennant, cloth);
                DrawPolyline(new[] { pennant[0], pennant[1], pennant[2], pennant[0] }, dark, 1f, true);
                DrawString(font, at + new Vector2(-14f, 13f), "Rally", HorizontalAlignment.Left, -1, 11, Colors.White);
            }
        }

        private void DrawTowns(Font font)
        {
            float cell = Sim!.Map.CellSizeUnits;
            var buildings = Sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (!b.Alive) continue;
                Vector3 top = new Vector3((b.CellX + b.CellW / 2f) * cell, b.Kind == BuildingKind.Headquarters ? 12f : b.Kind == BuildingKind.Farm ? 5.5f : 8f, (b.CellY + b.CellH / 2f) * cell);
                if (!Project(top, out Vector2 at)) continue;
                Color team = TeamColors.Body[b.Team];

                string name = b.Kind == BuildingKind.Headquarters ? "Headquarters"
                    : b.Kind == BuildingKind.ArcheryRange ? "Archery range"
                    : b.Kind == BuildingKind.Stables ? "Stables"
                    : b.Kind == BuildingKind.Farm ? "Farm"
                    : "Barracks";
                if (b.BuildTicksLeft > 0) name += " (building)";
                else if (b.Trains && b.Waiting > 0) name += "  " + b.Waiting + " to train";
                else if (b.Trains && b.AutoTrain) name += "  training";
                else if (b.Kind == BuildingKind.Farm) name += "  +" + Sim.Config.FarmFood + " food";
                DrawString(font, at + new Vector2(-40, -6), name, HorizontalAlignment.Left, -1, 11, Colors.White);

                if (b.BuildTicksLeft > 0)
                {
                    float totalTicks = b.Kind == BuildingKind.ArcheryRange ? Sim.Config.ArcheryRangeBuildTicks
                        : b.Kind == BuildingKind.Stables ? Sim.Config.StablesBuildTicks
                        : b.Kind == BuildingKind.Farm ? Sim.Config.FarmBuildTicks
                        : Sim.Config.BarracksBuildTicks;
                    float done = 1f - b.BuildTicksLeft / totalTicks;
                    Bar(at, done, new Color(0.9f, 0.9f, 0.5f));
                }
                else if (b.Hp < b.MaxHp)
                {
                    Bar(at, b.Hp / (float)b.MaxHp, team);
                }
            }

            var mines = Sim.CapturePoints;
            for (int m = 0; m < mines.Length; m++)
            {
                CapturePoint mine = mines[m];
                bool isCamp = mine.Kind == CapturePointKind.GoblinCamp;
                if (!Project(FixView.ToGround(mine.X, mine.Y, isCamp ? 7.2f : 4.5f), out Vector2 at)) continue;
                string text = isCamp
                    ? "Goblin Camp  +" + Sim.Config.GoblinCampIncome + "/s  (" + Sim.AliveCount(Simulation.CreepTeam) + " goblins)"
                    : "Mine  +" + Sim.Config.MineIncome + "/s";
                if (mine.Contested) text += "  contested";
                DrawString(font, at + new Vector2(isCamp ? -62 : -34, -6), text, HorizontalAlignment.Left, -1, 11,
                    mine.Owner >= 0 ? TeamColors.Body[mine.Owner].Lightened(0.35f)
                    : isCamp ? TeamColors.Body[Simulation.CreepTeam].Lightened(0.35f) : Colors.White);
                if (mine.Taker >= 0 && mine.Progress > 0)
                {
                    Bar(at, mine.Progress / (float)Sim.Config.CaptureThreshold, TeamColors.Body[mine.Taker]);
                }
            }
        }

        private void Bar(Vector2 at, float fraction, Color colour)
        {
            DrawRect(new Rect2(at.X - 31, at.Y - 1, 62, 7), new Color(0f, 0f, 0f, 0.7f));
            DrawRect(new Rect2(at.X - 30, at.Y, 60 * Mathf.Clamp(fraction, 0f, 1f), 5), colour);
        }

        private bool Project(Vector3 world, out Vector2 screen)
        {
            if (Camera!.IsPositionBehind(world))
            {
                screen = Vector2.Zero;
                return false;
            }
            screen = Camera.UnprojectPosition(world);
            return true;
        }
    }
}
