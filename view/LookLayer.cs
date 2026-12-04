using Godot;

namespace Warhost.View
{
    /// <summary>
    /// Puts a <see cref="Look"/> on the game: hands the world's part of it to the terrain
    /// layer (sun, sky, air, ground), sets how soldiers and buildings take the light (one
    /// set of global shader values that every such material reads), and owns the two
    /// passes over the finished picture: cloud shadows and ink lines over the world
    /// (`world_pass.gdshader`), and the lens (`screen_pass.gdshader`: sharpening, dark
    /// corners, grain). It also keeps the camera's focus on what the camera looks at.
    /// View only.
    /// </summary>
    public partial class LookLayer : Node3D
    {
        public Look Current { get; private set; } = Looks.Classic;

        private TerrainLayer _terrain = null!;
        private CameraRig _rig = null!;

        private MeshInstance3D _worldPass = null!;
        private ShaderMaterial _worldMaterial = null!;
        private ColorRect _lens = null!;
        private ShaderMaterial _lensMaterial = null!;
        private CameraAttributesPractical _focus = null!;
        private NoiseTexture2D? _clouds;

        public void Bind(TerrainLayer terrain, CameraRig rig)
        {
            _terrain = terrain;
            _rig = rig;
        }

        public override void _Ready()
        {
            // A sheet across the screen, drawn before every other see-through thing.
            _worldMaterial = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://view/shaders/world_pass.gdshader"),
                RenderPriority = (int)Material.RenderPriorityMin,
            };
            _worldPass = new MeshInstance3D
            {
                Name = "WorldPass",
                Mesh = new QuadMesh { Size = new Vector2(2f, 2f) },
                MaterialOverride = _worldMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                // It has no place in the world, so it must never be judged out of view.
                CustomAabb = new Aabb(new Vector3(-100000f, -100000f, -100000f), new Vector3(200000f, 200000f, 200000f)),
                Visible = false,
            };
            AddChild(_worldPass);

            // The lens sits under the HUD's canvas layer and over the 3D view.
            CanvasLayer lensLayer = new CanvasLayer { Name = "Lens", Layer = -1 };
            AddChild(lensLayer);
            _lensMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://view/shaders/screen_pass.gdshader") };
            _lens = new ColorRect { Material = _lensMaterial, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
            lensLayer.AddChild(_lens);
            _lens.SetAnchorsPreset(Control.LayoutPreset.FullRect);

            _focus = new CameraAttributesPractical();
        }

        private bool _applied;

        public void Apply(Look look)
        {
            // Asked for again whenever any setting changes: only a change of look is work.
            if (_applied && look == Current) return;
            _applied = true;
            Current = look;
            _terrain.ApplyLook(look);

            RenderingServer.GlobalShaderParameterSet("look_unit_rim", new Color(look.Rim.R, look.Rim.G, look.Rim.B, look.RimStrength));
            RenderingServer.GlobalShaderParameterSet("look_unit_style", new Vector4(look.Wrap, look.Bands, look.Gloss, look.FootShade));
            RenderingServer.GlobalShaderParameterSet("look_emission", look.Emission);

            // Finer shadows for the looks that lean on them. Classic keeps the engine's own.
            bool plain = look == Looks.Classic;
            RenderingServer.DirectionalShadowAtlasSetSize(plain ? 4096 : 8192, true);
            RenderingServer.DirectionalSoftShadowFilterSetQuality(plain ? RenderingServer.ShadowQuality.SoftLow : RenderingServer.ShadowQuality.SoftHigh);

            bool worldPass = look.CloudShadow > 0f || look.Outline > 0f;
            _worldPass.Visible = worldPass;
            if (worldPass)
            {
                _clouds ??= LookNoise.Tiling(0.0085f, 4, false);
                _worldMaterial.SetShaderParameter("cloud_noise", _clouds);
                _worldMaterial.SetShaderParameter("cloud_strength", look.CloudShadow);
                _worldMaterial.SetShaderParameter("cloud_tint", look.CloudTint);
                _worldMaterial.SetShaderParameter("cloud_size", look.CloudSize);
                // The clouds go the way the grass is blown (ground.gdshader's `wind`).
                _worldMaterial.SetShaderParameter("cloud_drift", new Vector2(0.86f, 0.51f) * look.CloudSpeed);
                _worldMaterial.SetShaderParameter("to_sun", _terrain.Sun.GlobalBasis.Z);
                _worldMaterial.SetShaderParameter("ink_strength", look.Outline);
                _worldMaterial.SetShaderParameter("ink", look.Ink);
            }

            bool lens = look.Vignette > 0f || look.Grain > 0f || look.Sharpen > 0f;
            _lens.Visible = lens;
            _lensMaterial.SetShaderParameter("vignette", look.Vignette);
            _lensMaterial.SetShaderParameter("grain", look.Grain);
            _lensMaterial.SetShaderParameter("sharpen", look.Sharpen);

            _rig.Camera.Attributes = look.FocusBlur > 0f ? _focus : null;
            Follow();
        }

        public override void _Process(double delta)
        {
            Follow();
        }

        /// <summary>
        /// What depends on how far out the camera is. Close in, the lens has a shallow
        /// focus on what it looks at and mist is thick enough to show shafts of light; far
        /// out, where the whole battle has to be read at once, both are gone.
        /// </summary>
        private void Follow()
        {
            if (_rig == null || _terrain == null) return;
            Look look = Current;
            float distance = _rig.Distance;

            if (look.FocusBlur > 0f)
            {
                float close = 1f - Mathf.SmoothStep(30f, 110f, distance);
                bool on = close > 0.01f;
                _focus.DofBlurFarEnabled = on;
                _focus.DofBlurNearEnabled = on;
                if (on)
                {
                    _focus.DofBlurAmount = 0.085f * look.FocusBlur * close;
                    _focus.DofBlurFarDistance = distance * 1.9f;
                    _focus.DofBlurFarTransition = distance * 2.6f;
                    _focus.DofBlurNearDistance = distance * 0.5f;
                    _focus.DofBlurNearTransition = distance * 0.3f;
                }
            }

            // Haze is set for a camera at battle distance. From high up the same haze has
            // several times as much air to work through and would wash the map out, so it
            // thins as the camera climbs. (Classic keeps the one value it always had.)
            if (look != Looks.Classic)
            {
                _terrain.Air.FogDensity = look.FogDensity * Mathf.Clamp(130f / distance, 0.28f, 1f);
            }

            if (look.Mist > 0f)
            {
                // The mist is worked out in a box in front of the lens. It has to reach the
                // ground the camera looks at, and thins as the camera climbs so that a high
                // view is not looking down through a kilometre of it.
                Environment air = _terrain.Air;
                float thin = 1f - Mathf.SmoothStep(60f, 260f, distance);
                air.VolumetricFogEnabled = thin > 0.02f;
                air.VolumetricFogLength = Mathf.Clamp(distance * 3.2f, 64f, 520f);
                air.VolumetricFogDensity = look.Mist * thin * Mathf.Clamp(40f / distance, 0.12f, 1f);
            }
        }
    }

    /// <summary>
    /// The colour grade: a cube of colours the engine looks every finished pixel up in
    /// (what a film colourist calls a LUT), worked out from a look's few numbers. It runs
    /// after the light has been squeezed onto the screen's range, on colours as the eye
    /// sees them.
    /// </summary>
    public static class ColorGrade
    {
        private const int Size = 32;

        public static ImageTexture3D Build(Look look)
        {
            var slices = new Godot.Collections.Array<Image>();
            for (int b = 0; b < Size; b++)
            {
                Image slice = Image.CreateEmpty(Size, Size, false, Image.Format.Rgb8);
                for (int g = 0; g < Size; g++)
                {
                    for (int r = 0; r < Size; r++)
                    {
                        slice.SetPixel(r, g, Grade(look, r / (Size - 1f), g / (Size - 1f), b / (Size - 1f)));
                    }
                }
                slices.Add(slice);
            }
            ImageTexture3D cube = new ImageTexture3D();
            cube.Create(Image.Format.Rgb8, Size, Size, Size, false, slices);
            return cube;
        }

        private static Color Grade(Look look, float r, float g, float b)
        {
            float light = 0.2126f * r + 0.7152f * g + 0.0722f * b;

            // Saturation, which the reds may escape: blood and a red banner stay red
            // while the grass and the sky go grey.
            float saturation = look.Saturation;
            if (look.KeepReds > 0f)
            {
                float redness = Mathf.Clamp((r - Mathf.Max(g, b)) * 3.2f, 0f, 1f);
                saturation = Mathf.Lerp(saturation, Mathf.Max(saturation, 1.08f), redness * look.KeepReds);
            }
            r = light + (r - light) * saturation;
            g = light + (g - light) * saturation;
            b = light + (b - light) * saturation;

            // Contrast as a gentle S about middle grey, which keeps black black and white white.
            r = Curve(r, look.Contrast);
            g = Curve(g, look.Contrast);
            b = Curve(b, look.Contrast);

            // One colour pushed into the darks, another into the lights.
            float dark = (1f - light) * (1f - light), bright = light * light;
            float amount = look.TintStrength * 2f;
            r += ((look.ShadowTint.R - 0.5f) * dark + (look.HighlightTint.R - 0.5f) * bright) * amount;
            g += ((look.ShadowTint.G - 0.5f) * dark + (look.HighlightTint.G - 0.5f) * bright) * amount;
            b += ((look.ShadowTint.B - 0.5f) * dark + (look.HighlightTint.B - 0.5f) * bright) * amount;

            // Blacks lifted off the floor.
            r = look.Fade + r * (1f - look.Fade);
            g = look.Fade + g * (1f - look.Fade);
            b = look.Fade + b * (1f - look.Fade);
            return new Color(Mathf.Clamp(r, 0f, 1f), Mathf.Clamp(g, 0f, 1f), Mathf.Clamp(b, 0f, 1f));
        }

        private static float Curve(float x, float contrast)
        {
            x = Mathf.Clamp(x, 0f, 1f);
            if (Mathf.IsEqualApprox(contrast, 1f)) return x;
            // Two power curves meeting at middle grey.
            return x < 0.5f ? 0.5f * Mathf.Pow(2f * x, contrast) : 1f - 0.5f * Mathf.Pow(2f * (1f - x), contrast);
        }
    }

    /// <summary>Noise pictures that tile, for the ground's grain and the clouds' shadows.</summary>
    public static class LookNoise
    {
        public static NoiseTexture2D Tiling(float frequency, int octaves, bool asBumps)
        {
            return new NoiseTexture2D
            {
                Width = 512,
                Height = 512,
                Seamless = true,
                GenerateMipmaps = true,
                AsNormalMap = asBumps,
                BumpStrength = 5f,
                Noise = new FastNoiseLite
                {
                    NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex,
                    Seed = 1337,
                    Frequency = frequency,
                    FractalType = FastNoiseLite.FractalTypeEnum.Fbm,
                    FractalOctaves = octaves,
                },
            };
        }
    }
}
