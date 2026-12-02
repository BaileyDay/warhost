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

        private readonly Vector2[] _outline = new Vector2[5];

        public override void _Draw()
        {
            if (Sim == null || Camera == null) return;
            Font font = ThemeDB.FallbackFont;
            var regiments = Sim.Regiments;

            for (int r = 0; r < regiments.Length; r++)
            {
                Regiment reg = regiments[r];
                if (!reg.Alive || reg.Count == 0) continue;
                Color team = TeamColors.Body[reg.Team];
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

                    if (!reg.Arrived && Project(centre, out Vector2 from)
                        && Project(FixView.ToGround(reg.TargetX, reg.TargetY), out Vector2 to))
                    {
                        Color line = reg.Mode == RegimentMode.AttackMove ? new Color(1f, 0.55f, 0.2f, 0.9f) : new Color(0.6f, 1f, 0.6f, 0.9f);
                        DrawLine(from, to, line, 1.5f, true);
                        DrawCircle(to, 4f, line);
                    }
                }

                // Banner floating above the regiment: head count, mode and formation.
                if (!Project(centre + new Vector3(0f, 3.2f, 0f), out Vector2 at)) continue;
                string mode = reg.Mode == RegimentMode.AttackMove ? "A" : reg.Mode == RegimentMode.Hold ? "H" : "M";
                string shape = reg.Formation == Formation.Wide ? "wide" : reg.Formation == Formation.Deep ? "deep" : "wedge";
                DrawRect(new Rect2(at.X - 27, at.Y - 11, 54, 22), new Color(0f, 0f, 0f, 0.55f));
                DrawRect(new Rect2(at.X - 27, at.Y - 11, 4, 22), team);
                string head = reg.Count + " " + mode + (reg.EnRoute > 0 ? " +" + reg.EnRoute : "");
                DrawString(font, at + new Vector2(-20, -1), head, HorizontalAlignment.Left, -1, 12, Colors.White);
                DrawString(font, at + new Vector2(-20, 9), shape, HorizontalAlignment.Left, -1, 9, new Color(1f, 1f, 1f, 0.7f));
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
