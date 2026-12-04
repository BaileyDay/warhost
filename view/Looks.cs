using Godot;

namespace Warhost.View
{
    /// <summary>
    /// One way the game can look: where the sun stands and what colour it is, the air, the
    /// lens, how soldiers and ground take the light, and the colour grade on top. View
    /// only. Every number here is a choice made by eye against pictures (`--look-shots`);
    /// none of it reaches the sim.
    ///
    /// The defaults are the game as it looked before looks existed, which is "classic".
    /// </summary>
    public sealed class Look
    {
        public string Name = "classic";
        public string Title = "Classic";
        public string Blurb = "";

        // ---- the sun (or the moon) ----
        public float SunPitch = -46f, SunYaw = -38f;
        public Color SunColor = new Color(1f, 0.95f, 0.85f);
        public float SunEnergy = 1.35f;
        /// <summary>How wide the sun is in the sky, in degrees. 0 gives hard-edged shadows; more softens them with distance from what casts them.</summary>
        public float SunSize;

        // ---- the sky: it is almost never on screen, but it is where the light in the shade comes from ----
        public Color SkyTop = new Color(0.20f, 0.45f, 0.80f);
        public Color SkyHorizon = new Color(0.62f, 0.80f, 0.92f);
        public Color GroundBounce = new Color(0.20f, 0.30f, 0.16f);
        public float AmbientEnergy = 0.95f;

        // ---- the film ----
        public Environment.ToneMapper Tonemap = Environment.ToneMapper.Filmic;
        public float Exposure = 1f;
        public float White = 1f;

        // ---- the air ----
        public Color FogColor = new Color(0.66f, 0.80f, 0.90f);
        public float FogDensity = 0.0003f;
        /// <summary>How much the haze takes the sky's colour instead of its own.</summary>
        public float FogAerial;
        /// <summary>Haze glowing toward the sun.</summary>
        public float FogSunScatter;
        /// <summary>Lit mist with shafts of light through the trees. 0 is off. Costs the most of anything here.</summary>
        public float Mist;
        public Color MistColor = new Color(1f, 1f, 1f);

        // ---- shade in the creases ----
        /// <summary>Darkening where things meet (feet on the ground, walls on earth). 0 is off.</summary>
        public float Occlusion;
        public float OcclusionRadius = 1.2f;
        /// <summary>How much of that darkening also applies in direct sun, 0 to 1.</summary>
        public float OcclusionInSun;
        /// <summary>Light bounced between nearby surfaces. 0 is off.</summary>
        public float Bounce;

        // ---- bloom ----
        public float Glow;
        public float GlowBloom;
        public float GlowThreshold = 1f;

        // ---- the grade: applied to the finished picture ----
        public bool Graded;
        public float Saturation = 1f;
        public float Contrast = 1f;
        /// <summary>Colour pushed into the darks and into the lights (grey = none).</summary>
        public Color ShadowTint = new Color(0.5f, 0.5f, 0.5f);
        public Color HighlightTint = new Color(0.5f, 0.5f, 0.5f);
        public float TintStrength;
        /// <summary>0 to 1: how much blood red and team red escape the loss of saturation.</summary>
        public float KeepReds;
        /// <summary>Lifts the darkest darks off black, as old film does.</summary>
        public float Fade;

        // ---- soldiers and buildings ----
        public Color Rim = new Color(1f, 1f, 1f);
        /// <summary>A bright edge on the side of a body turned away from the camera but toward the light.</summary>
        public float RimStrength;
        /// <summary>Lets the light creep round into the shaded side: 0 is hard, 0.5 very soft.</summary>
        public float Wrap;
        /// <summary>Above 0, light falls in this many flat steps, as in a drawing.</summary>
        public float Bands;
        /// <summary>Iron and steel shine and glint.</summary>
        public float Gloss;
        /// <summary>Darkens legs and the foot of walls toward the ground.</summary>
        public float FootShade;
        /// <summary>How brightly windows and fires burn.</summary>
        public float Emission = 1f;

        // ---- the ground ----
        public Color GrassLight = new Color(0.40f, 0.60f, 0.17f);
        public Color GrassDark = new Color(0.24f, 0.45f, 0.13f);
        public Color DryGrass = new Color(0.55f, 0.60f, 0.20f);
        public Color Earth = new Color(0.42f, 0.34f, 0.22f);
        public Color ForestFloor = new Color(0.24f, 0.27f, 0.13f);
        public Color Scree = new Color(0.45f, 0.43f, 0.38f);
        /// <summary>Fine grain in the ground's colour: tufts, strokes, pebbles.</summary>
        public float GroundDetail;
        /// <summary>How much that grain catches the light as bumps.</summary>
        public float GroundRelief;
        /// <summary>Bands of brighter grass sweeping across the field with the wind.</summary>
        public float GrassSheen;

        // ---- over the whole world ----
        /// <summary>Shadows of clouds drifting over everything. 0 is off.</summary>
        public float CloudShadow;
        public Color CloudTint = new Color(0.55f, 0.62f, 0.78f);
        public float CloudSize = 260f;
        /// <summary>Metres a second. Keep it under 1: the owner called 7 "way too fast", and then 1.2 with the grass's wind bands at 3 to 5 "still way too fast".</summary>
        public float CloudSpeed = 0.45f;
        /// <summary>Drawn ink lines round whatever stands in front of something else. 0 is off.</summary>
        public float Outline;
        public Color Ink = new Color(0.10f, 0.08f, 0.12f);

        // ---- the lens ----
        public float Vignette;
        public float Grain;
        public float Sharpen;
        /// <summary>Soft focus in front of and behind what the camera looks at, when it is close. 0 is off.</summary>
        public float FocusBlur;
    }

    /// <summary>The looks on offer. The first is the one the game had before there were looks; High Summer is the default.</summary>
    public static class Looks
    {
        public static readonly Look[] All =
        {
            new Look
            {
                Name = "classic",
                Title = "Classic",
                Blurb = "The game as it was: flat bright light, no grade.",
            },

            // The safe choice: the same day, shot properly. Lower fill so shade is shade,
            // shade in the creases, iron that glints, grass with grain in it, clouds going over.
            new Look
            {
                Name = "summer",
                Title = "High Summer",
                Blurb = "A clear midday done properly: deep shade, glinting iron, cloud shadows.",
                SunPitch = -50f, SunYaw = -38f,
                SunColor = new Color(1f, 0.955f, 0.86f), SunEnergy = 2.0f, SunSize = 0.6f,
                SkyTop = new Color(0.16f, 0.36f, 0.82f), SkyHorizon = new Color(0.58f, 0.76f, 0.95f),
                GroundBounce = new Color(0.22f, 0.30f, 0.14f), AmbientEnergy = 0.95f,
                Tonemap = Environment.ToneMapper.Agx, Exposure = 1.38f, White = 6f,
                FogColor = new Color(0.62f, 0.78f, 0.95f), FogDensity = 0.00055f, FogAerial = 0.5f, FogSunScatter = 0.1f,
                Occlusion = 2.0f, OcclusionRadius = 1.3f, OcclusionInSun = 0.12f, Bounce = 0.7f,
                Glow = 0.35f, GlowBloom = 0.03f, GlowThreshold = 1.1f,
                Graded = true, Saturation = 1.16f, Contrast = 1.04f,
                ShadowTint = new Color(0.42f, 0.48f, 0.62f), HighlightTint = new Color(0.60f, 0.54f, 0.44f), TintStrength = 0.10f,
                Rim = new Color(1f, 0.97f, 0.90f), RimStrength = 0.7f, Wrap = 0.08f, Gloss = 1f, FootShade = 0.28f, Emission = 1.6f,
                GrassLight = new Color(0.39f, 0.52f, 0.19f), GrassDark = new Color(0.22f, 0.38f, 0.14f),
                DryGrass = new Color(0.54f, 0.53f, 0.24f), Earth = new Color(0.40f, 0.31f, 0.20f),
                ForestFloor = new Color(0.20f, 0.23f, 0.11f), Scree = new Color(0.46f, 0.44f, 0.40f),
                GroundDetail = 1f, GroundRelief = 0.55f, GrassSheen = 0.55f,
                CloudShadow = 0.40f, CloudTint = new Color(0.50f, 0.58f, 0.78f), CloudSize = 300f, CloudSpeed = 0.45f,
                Vignette = 0.16f, Sharpen = 0.25f, FocusBlur = 0.5f,
            },

            // The showpiece: an hour before sunset. Low amber key, violet fill, long shadows
            // off every soldier, mist that glows toward the sun.
            new Look
            {
                Name = "golden",
                Title = "Golden Hour",
                Blurb = "Low amber sun, long shadows, violet shade, glowing haze.",
                SunPitch = -19f, SunYaw = -58f,
                SunColor = new Color(1f, 0.82f, 0.58f), SunEnergy = 2.6f, SunSize = 1.0f,
                SkyTop = new Color(0.26f, 0.30f, 0.72f), SkyHorizon = new Color(0.95f, 0.62f, 0.50f),
                GroundBounce = new Color(0.30f, 0.24f, 0.14f), AmbientEnergy = 1.15f,
                Tonemap = Environment.ToneMapper.Agx, Exposure = 1.28f, White = 6f,
                FogColor = new Color(0.96f, 0.8f, 0.66f), FogDensity = 0.0005f, FogAerial = 0.25f, FogSunScatter = 0.35f,
                Mist = 0.003f, MistColor = new Color(1f, 0.86f, 0.70f),
                Occlusion = 2.0f, OcclusionRadius = 1.3f, OcclusionInSun = 0.15f, Bounce = 0.9f,
                Glow = 0.6f, GlowBloom = 0.08f, GlowThreshold = 1.0f,
                Graded = true, Saturation = 1.04f, Contrast = 1.10f,
                ShadowTint = new Color(0.40f, 0.42f, 0.66f), HighlightTint = new Color(0.68f, 0.54f, 0.36f), TintStrength = 0.20f,
                Rim = new Color(1f, 0.80f, 0.52f), RimStrength = 1.5f, Wrap = 0.12f, Gloss = 1f, FootShade = 0.25f, Emission = 3.0f,
                GrassLight = new Color(0.38f, 0.49f, 0.19f), GrassDark = new Color(0.21f, 0.35f, 0.14f),
                DryGrass = new Color(0.56f, 0.53f, 0.25f), Earth = new Color(0.42f, 0.31f, 0.20f),
                ForestFloor = new Color(0.21f, 0.23f, 0.11f), Scree = new Color(0.47f, 0.44f, 0.40f),
                GroundDetail = 1f, GroundRelief = 0.75f, GrassSheen = 0.7f,
                CloudShadow = 0.22f, CloudTint = new Color(0.52f, 0.48f, 0.72f), CloudSize = 340f, CloudSpeed = 0.35f,
                Vignette = 0.28f, Sharpen = 0.2f, FocusBlur = 0.7f,
            },

            // A picture book: light in flat steps, ink round every figure, clean bright
            // colour, lilac shade.
            new Look
            {
                Name = "storybook",
                Title = "Storybook",
                Blurb = "Drawn, not filmed: stepped light, ink outlines, lilac shade, bright colour.",
                SunPitch = -44f, SunYaw = -38f,
                SunColor = new Color(1f, 0.94f, 0.80f), SunEnergy = 1.9f, SunSize = 0.2f,
                SkyTop = new Color(0.46f, 0.40f, 0.86f), SkyHorizon = new Color(0.78f, 0.74f, 0.96f),
                GroundBounce = new Color(0.34f, 0.36f, 0.30f), AmbientEnergy = 0.95f,
                Tonemap = Environment.ToneMapper.Filmic, Exposure = 0.9f, White = 2.2f,
                FogColor = new Color(0.80f, 0.80f, 0.98f), FogDensity = 0.0007f, FogAerial = 0.3f,
                Occlusion = 1.4f, OcclusionRadius = 1.0f, OcclusionInSun = 0.3f,
                Glow = 0.45f, GlowBloom = 0.12f, GlowThreshold = 0.9f,
                Graded = true, Saturation = 1.16f, Contrast = 1.04f,
                ShadowTint = new Color(0.50f, 0.42f, 0.68f), HighlightTint = new Color(0.62f, 0.56f, 0.42f), TintStrength = 0.14f, Fade = 0.03f,
                Rim = new Color(1f, 1f, 0.94f), RimStrength = 1.3f, Wrap = 0.30f, Bands = 3f, Gloss = 0.35f, FootShade = 0.22f, Emission = 2.0f,
                GrassLight = new Color(0.46f, 0.62f, 0.24f), GrassDark = new Color(0.24f, 0.47f, 0.22f),
                DryGrass = new Color(0.62f, 0.66f, 0.28f), Earth = new Color(0.52f, 0.39f, 0.26f),
                ForestFloor = new Color(0.20f, 0.32f, 0.20f), Scree = new Color(0.52f, 0.50f, 0.52f),
                GroundDetail = 0.6f, GroundRelief = 0.2f, GrassSheen = 0.8f,
                CloudShadow = 0.38f, CloudTint = new Color(0.62f, 0.56f, 0.90f), CloudSize = 220f, CloudSpeed = 0.6f,
                Outline = 0.85f, Ink = new Color(0.13f, 0.08f, 0.18f),
                Vignette = 0.12f, FocusBlur = 0.35f,
            },

            // A war film: no sun, wet cold light, colour drained out of everything but the
            // blood and the banners, grain on the lens.
            new Look
            {
                Name = "ironsky",
                Title = "Iron Sky",
                Blurb = "Overcast and cold: drained colour, heavy air, only the reds left alive.",
                SunPitch = -58f, SunYaw = -30f,
                SunColor = new Color(0.86f, 0.92f, 1f), SunEnergy = 1.5f, SunSize = 1.5f,
                SkyTop = new Color(0.50f, 0.56f, 0.66f), SkyHorizon = new Color(0.66f, 0.70f, 0.76f),
                GroundBounce = new Color(0.20f, 0.22f, 0.20f), AmbientEnergy = 1.4f,
                Tonemap = Environment.ToneMapper.Agx, Exposure = 1.3f, White = 5f,
                FogColor = new Color(0.60f, 0.65f, 0.72f), FogDensity = 0.0009f, FogAerial = 0.2f,
                Mist = 0.0012f, MistColor = new Color(0.82f, 0.88f, 0.96f),
                Occlusion = 2.6f, OcclusionRadius = 1.6f, OcclusionInSun = 0.4f, Bounce = 0.4f,
                Glow = 0.25f, GlowBloom = 0.04f, GlowThreshold = 1.0f,
                Graded = true, Saturation = 0.66f, Contrast = 1.22f, KeepReds = 0.85f,
                ShadowTint = new Color(0.42f, 0.49f, 0.58f), HighlightTint = new Color(0.54f, 0.52f, 0.48f), TintStrength = 0.14f, Fade = 0f,
                Rim = new Color(0.80f, 0.90f, 1f), RimStrength = 0.9f, Wrap = 0.25f, Gloss = 1f, FootShade = 0.32f, Emission = 3.0f,
                GrassLight = new Color(0.34f, 0.43f, 0.2f), GrassDark = new Color(0.2f, 0.31f, 0.15f),
                DryGrass = new Color(0.44f, 0.42f, 0.22f), Earth = new Color(0.30f, 0.24f, 0.17f),
                ForestFloor = new Color(0.15f, 0.18f, 0.10f), Scree = new Color(0.36f, 0.36f, 0.36f),
                GroundDetail = 1f, GroundRelief = 0.8f, GrassSheen = 0.9f,
                Vignette = 0.38f, Grain = 0.05f, Sharpen = 0.3f, FocusBlur = 0.6f,
            },

            // Night, the way films shoot it: blue moonlight bright enough to read a
            // battle by, every window and fire burning warm against it.
            new Look
            {
                Name = "nightfall",
                Title = "Nightfall",
                Blurb = "Blue moonlight, warm windows and fires, silver edges on every soldier.",
                SunPitch = -40f, SunYaw = 34f,
                SunColor = new Color(0.56f, 0.70f, 1f), SunEnergy = 1.5f, SunSize = 0.8f,
                SkyTop = new Color(0.08f, 0.14f, 0.4f), SkyHorizon = new Color(0.16f, 0.24f, 0.46f),
                GroundBounce = new Color(0.05f, 0.08f, 0.12f), AmbientEnergy = 2.2f,
                Tonemap = Environment.ToneMapper.Agx, Exposure = 1.7f, White = 4f,
                FogColor = new Color(0.1f, 0.16f, 0.32f), FogDensity = 0.0010f, FogAerial = 0.2f, FogSunScatter = 0.15f,
                Occlusion = 2.2f, OcclusionRadius = 1.3f, OcclusionInSun = 0.2f,
                Glow = 0.9f, GlowBloom = 0.10f, GlowThreshold = 0.8f,
                Graded = true, Saturation = 0.92f, Contrast = 1.12f, KeepReds = 0.5f,
                ShadowTint = new Color(0.36f, 0.44f, 0.70f), HighlightTint = new Color(0.52f, 0.54f, 0.60f), TintStrength = 0.14f,
                Rim = new Color(0.72f, 0.84f, 1f), RimStrength = 2.4f, Wrap = 0.18f, Gloss = 1f, FootShade = 0.2f, Emission = 9f,
                GrassLight = new Color(0.34f, 0.44f, 0.26f), GrassDark = new Color(0.2f, 0.3f, 0.2f),
                DryGrass = new Color(0.44f, 0.46f, 0.3f), Earth = new Color(0.38f, 0.31f, 0.22f),
                ForestFloor = new Color(0.18f, 0.22f, 0.12f), Scree = new Color(0.44f, 0.44f, 0.44f),
                GroundDetail = 1f, GroundRelief = 0.6f, GrassSheen = 0.6f,
                CloudShadow = 0.30f, CloudTint = new Color(0.40f, 0.46f, 0.70f), CloudSize = 320f, CloudSpeed = 0.35f,
                Vignette = 0.34f, Sharpen = 0.2f, FocusBlur = 0.6f,
            },
        };

        public static Look Classic { get { return All[0]; } }

        /// <summary>The look the game wears unless the player has chosen another: High Summer, picked by the owner.</summary>
        public const string DefaultName = "summer";
        public static Look Default { get { return ByName(DefaultName); } }

        public static Look ByName(string name)
        {
            foreach (Look look in All)
            {
                if (look.Name == name) return look;
            }
            return name == DefaultName ? Classic : Default;
        }

        public static int IndexOf(string name)
        {
            for (int n = 0; n < All.Length; n++)
            {
                if (All[n].Name == name) return n;
            }
            return 0;
        }
    }
}
