using System.Collections.Generic;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>The ground, the sun and the sky. The ground is rebuilt when a scenario loads.</summary>
    public partial class TerrainLayer : Node3D
    {
        public DirectionalLight3D Sun { get; private set; } = null!;

        private MeshInstance3D? _ground;

        public override void _Ready()
        {
            Sun = new DirectionalLight3D
            {
                Name = "Sun",
                RotationDegrees = new Vector3(-46f, -38f, 0f),
                LightEnergy = 1.35f,
                LightColor = new Color(1f, 0.95f, 0.85f),
                ShadowEnabled = true,
                DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
                DirectionalShadowMaxDistance = 300f,
            };
            AddChild(Sun);

            ProceduralSkyMaterial sky = new ProceduralSkyMaterial
            {
                SkyTopColor = new Color(0.20f, 0.45f, 0.80f),
                SkyHorizonColor = new Color(0.62f, 0.80f, 0.92f),
                GroundBottomColor = new Color(0.20f, 0.30f, 0.16f),
                GroundHorizonColor = new Color(0.62f, 0.80f, 0.92f),
            };
            Environment environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = sky },
                AmbientLightSource = Environment.AmbientSource.Sky,
                AmbientLightEnergy = 0.95f,
                TonemapMode = Environment.ToneMapper.Filmic,
                // A little haze, so distant woods fade toward the sky.
                FogEnabled = true,
                FogLightColor = new Color(0.66f, 0.80f, 0.90f),
                FogDensity = 0.0003f,
                FogSkyAffect = 0f,
            };
            AddChild(new WorldEnvironment { Name = "Environment", Environment = environment });
        }

        public void SetMap(MapGrid map)
        {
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
            // Blue marks town ground: every plot and the streets a few cells around it.
            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    if (map.KindAt(x, y) != TerrainKind.Plot) continue;
                    for (int dy = -4; dy <= 4; dy++)
                    {
                        for (int dx = -4; dx <= 4; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= map.Width || ny >= map.Height) continue;
                            Color c = kinds.GetPixel(nx, ny);
                            if (c.B < 1f) kinds.SetPixel(nx, ny, new Color(c.R, c.G, 1f));
                        }
                    }
                }
            }

            ShaderMaterial material = new ShaderMaterial { Shader = GD.Load<Shader>("res://view/shaders/ground.gdshader") };
            material.SetShaderParameter("terrain_kinds", ImageTexture.CreateFromImage(kinds));
            material.SetShaderParameter("map_size", new Vector2(width, depth));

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

    /// <summary>
    /// Flat markings drawn over the 3D view: regiment banners, selection outlines, order
    /// lines and the drag-select box. Each one is a ground position projected to the
    /// screen, so the banners stay a readable size at any zoom. Redrawn every frame.
    /// </summary>
    public partial class RegimentOverlay : Control
    {
        public Simulation? Sim;
        public Camera3D? Camera;
        public bool[] Selected = System.Array.Empty<bool>();
        public bool DragActive;
        public Rect2 DragRect;

        // MedievalSharp: thin, hand-lettered, old-looking, with plain upright numerals.
        private const string CountFontPath = "res://assets/fonts/MedievalSharp.ttf";
        private const int CountFontSize = 24, CountOutline = 4;

        private readonly Vector2[] _outline = new Vector2[5];
        private Font _countFont = ThemeDB.FallbackFont;

        public override void _Ready()
        {
            _countFont = LoadCountFont();
        }

        /// <summary>
        /// The comic font for head counts. Uses the editor's imported copy when there is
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
                }

                // The head count, floating above the regiment: white hand lettering with a thin
                // black outline, readable over grass, soldiers or blood alike.
                if (!Project(centre + new Vector3(0f, 3.4f, 0f), out Vector2 at)) continue;
                string count = reg.Count.ToString();
                Vector2 size = _countFont.GetStringSize(count, HorizontalAlignment.Left, -1, CountFontSize);
                Vector2 baseline = new Vector2(at.X - size.X / 2f, at.Y);
                DrawStringOutline(_countFont, baseline, count, HorizontalAlignment.Left, -1, CountFontSize, CountOutline, Colors.Black);
                DrawString(_countFont, baseline, count, HorizontalAlignment.Left, -1, CountFontSize, Colors.White);
            }

            DrawTowns(font);

            if (DragActive)
            {
                DrawRect(DragRect, new Color(1f, 1f, 1f, 0.12f));
                DrawRect(DragRect, new Color(1f, 1f, 1f, 0.9f), false, 1f);
            }
        }

        /// <summary>Health and progress bars over buildings and mines.</summary>
        private void DrawTowns(Font font)
        {
            float cell = Sim!.Map.CellSizeUnits;
            var buildings = Sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (!b.Alive) continue;
                Vector3 top = new Vector3((b.CellX + b.CellW / 2f) * cell, b.Kind == BuildingKind.Headquarters ? 12f : 8f, (b.CellY + b.CellH / 2f) * cell);
                if (!Project(top, out Vector2 at)) continue;
                Color team = TeamColors.Body[b.Team];

                string name = b.Kind == BuildingKind.Headquarters ? "Headquarters" : "Barracks";
                if (b.BuildTicksLeft > 0) name += " (building)";
                else if (b.Kind == BuildingKind.Barracks && b.Queued > 0) name += "  " + b.Queued + " to train";
                else if (b.Kind == BuildingKind.Barracks && b.AutoTrain) name += "  training";
                DrawString(font, at + new Vector2(-40, -6), name, HorizontalAlignment.Left, -1, 11, Colors.White);

                if (b.BuildTicksLeft > 0)
                {
                    float done = 1f - b.BuildTicksLeft / (float)Sim.Config.BarracksBuildTicks;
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
                if (!Project(FixView.ToGround(mine.X, mine.Y, 4.5f), out Vector2 at)) continue;
                string text = "Mine  +" + Sim.Config.MineIncome + "/s";
                if (mine.Contested) text += "  contested";
                DrawString(font, at + new Vector2(-34, -6), text, HorizontalAlignment.Left, -1, 11,
                    mine.Owner >= 0 ? TeamColors.Body[mine.Owner].Lightened(0.35f) : Colors.White);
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
