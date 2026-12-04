using System.Collections.Generic;
using Godot;

namespace Warhost.View
{
    /// <summary>
    /// The game's GUI look, built from Layer Lab's "GUI - The Stone" pack. View only.
    ///
    /// The one thing to know about the pack: its pieces are drawn large (a button is
    /// 159 x 77 pixels) and their nine-slice margins take up nearly the whole picture, so a
    /// piece only looks right at its drawn size or a clean fraction of it. Squeeze a button
    /// to a third of its height while leaving the margins alone and the corners collapse
    /// into each other. So every piece here is shown at <see cref="Scale"/> of its drawn
    /// size, and its margins are scaled with it.
    ///
    /// The project's canvas is 1152 x 648 stretched to the window, so 0.3 puts the art at
    /// exactly one picture pixel per screen pixel on a 4K screen and half that at 1080p.
    /// The textures keep their full detail (with mipmaps) and are only told to report a
    /// smaller size, so nothing is blurred by scaling down and back up.
    /// </summary>
    public static class StoneTheme
    {
        public const string TexRoot = "res://assets/ui/stone/addons/layer_lab/gui_the_stone/textures/";
        private const string FontPath = "res://assets/fonts/UncialAntiqua.ttf";

        /// <summary>How large the pack's art is shown, as a fraction of its drawn size, in canvas units.</summary>
        public const float Scale = 0.3f;

        public const int FontSmall = 10, FontBody = 11, FontButton = 11, FontTitle = 15;

        public static readonly Color TextLight = new Color(0.95f, 0.91f, 0.82f);
        public static readonly Color TextGold = new Color(1.00f, 0.83f, 0.38f);
        public static readonly Color TextMuted = new Color(0.62f, 0.58f, 0.52f);
        public static readonly Color TextShadow = new Color(0.05f, 0.03f, 0.02f, 0.75f);
        private static readonly Color Inset = new Color(0.115f, 0.095f, 0.075f, 0.96f);
        private static readonly Color InsetEdge = new Color(0.40f, 0.34f, 0.26f);

        public enum ButtonTint { Stone, Green, Blue, Red }

        private static readonly Dictionary<string, Texture2D?> Cache = new Dictionary<string, Texture2D?>();
        private static Theme? _theme;
        private static Font? _font;

        public static Font? LoadFont()
        {
            if (_font == null && ResourceLoader.Exists(FontPath)) _font = GD.Load<Font>(FontPath);
            return _font;
        }

        // ---- textures ---------------------------------------------------------------------------

        private static Image? LoadImage(string file)
        {
            string path = TexRoot + file;
            if (!ResourceLoader.Exists(path)) return null;
            Image? image = GD.Load<Texture2D>(path)?.GetImage();
            if (image == null) return null;
            if (image.IsCompressed()) image.Decompress();
            if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
            return image;
        }

        /// <summary>Full-detail texture that reports itself as this many canvas units across and high.</summary>
        private static Texture2D Shown(Image image, float width, float height)
        {
            image.GenerateMipmaps();
            ImageTexture texture = ImageTexture.CreateFromImage(image);
            texture.SetSizeOverride(new Vector2I(Mathf.Max(1, Mathf.RoundToInt(width)), Mathf.Max(1, Mathf.RoundToInt(height))));
            return texture;
        }

        /// <summary>A pack texture shown at a fraction of its drawn size.</summary>
        public static Texture2D? Tex(string file, float scale = Scale)
        {
            string key = file + "@" + scale;
            if (Cache.TryGetValue(key, out Texture2D? cached)) return cached;
            Image? image = LoadImage(file);
            Texture2D? texture = image == null ? null : Shown(image, image.GetWidth() * scale, image.GetHeight() * scale);
            Cache[key] = texture;
            return texture;
        }

        /// <summary>A pack icon shown this many canvas units high.</summary>
        public static Texture2D? Icon(string file, float height)
        {
            string key = file + "#" + height;
            if (Cache.TryGetValue(key, out Texture2D? cached)) return cached;
            Image? image = LoadImage(file);
            Texture2D? texture = image == null ? null : Shown(image, height * image.GetWidth() / image.GetHeight(), height);
            Cache[key] = texture;
            return texture;
        }

        /// <summary>
        /// A nine-slice box from a pack texture. The margins are given in the picture's own
        /// pixels (as the pack's scenes list them) and scaled with it; the padding is in
        /// canvas units.
        /// </summary>
        public static StyleBox Slice(string file, int left, int top, int right, int bottom,
            float padLeft, float padTop, float padRight, float padBottom, float scale = Scale, Color? tint = null)
        {
            Texture2D? texture = Tex(file, scale);
            if (texture == null) return Flat(Inset, InsetEdge, 1, 4, padLeft, padTop, padRight, padBottom);

            // The size the texture reports was rounded to whole units: use the real ratio.
            Image? source = LoadImage(file);
            float sx = scale, sy = scale;
            if (source != null)
            {
                sx = (float)texture.GetWidth() / source.GetWidth();
                sy = (float)texture.GetHeight() / source.GetHeight();
            }
            StyleBoxTexture box = new StyleBoxTexture
            {
                Texture = texture,
                TextureMarginLeft = left * sx,
                TextureMarginTop = top * sy,
                TextureMarginRight = right * sx,
                TextureMarginBottom = bottom * sy,
                ContentMarginLeft = padLeft,
                ContentMarginTop = padTop,
                ContentMarginRight = padRight,
                ContentMarginBottom = padBottom,
            };
            if (tint.HasValue) box.ModulateColor = tint.Value;
            return box;
        }

        public static StyleBoxFlat Flat(Color fill, Color edge, int border, int radius,
            float padLeft, float padTop, float padRight, float padBottom)
        {
            StyleBoxFlat box = new StyleBoxFlat
            {
                BgColor = fill,
                BorderColor = edge,
                ContentMarginLeft = padLeft,
                ContentMarginTop = padTop,
                ContentMarginRight = padRight,
                ContentMarginBottom = padBottom,
                AntiAliasing = true,
            };
            box.SetBorderWidthAll(border);
            box.SetCornerRadiusAll(radius);
            return box;
        }

        // ---- the pieces -------------------------------------------------------------------------

        /// <summary>The big carved frame: menus and the command panel.</summary>
        public static StyleBox PanelStyle(float pad = 15f, float scale = Scale)
        {
            return Slice("Popup_Bg.png", 166, 150, 163, 150, pad, pad, pad, pad, scale);
        }

        /// <summary>The wooden plaque a menu's title sits on. Fixed height, any width.</summary>
        public static StyleBox TitlePlaqueStyle()
        {
            return Slice("Popup_Title_Center.png", 125, 0, 112, 0, 40, 5, 40, 11);
        }

        /// <summary>The dark stone bar a number sits in on the resource row. Fixed height, any width.</summary>
        public static StyleBox ResourceBarStyle()
        {
            return Slice("ResourceBar_Bg01.png", 104, 0, 110, 0, 25, 3, 13, 5, 0.27f);
        }

        /// <summary>A quiet dark backing for small print (key help, notes): no stone, so it does not shout.</summary>
        public static StyleBox QuietStyle()
        {
            return Flat(new Color(0.07f, 0.06f, 0.05f, 0.62f), new Color(0.40f, 0.34f, 0.26f, 0.55f), 1, 4, 8, 5, 8, 5);
        }

        private static string ButtonFile(ButtonTint tint)
        {
            switch (tint)
            {
                case ButtonTint.Green: return "Button01_Green.png";
                case ButtonTint.Blue: return "Button01_Blue.png";
                case ButtonTint.Red: return "Button01_Red.png";
                default: return "Button01_Brown.png";
            }
        }

        // The pack's button: a face with a darker lip along the bottom. Text sits on the
        // face, so there is more padding below than above; pressed, it drops onto the lip.
        private static StyleBox ButtonBox(string file, Color tint, float drop)
        {
            return Slice(file, 72, 29, 85, 46, 11, 3.5f + drop, 11, 8f - drop, Scale, tint);
        }

        private static void SetButtonBoxes(System.Action<string, StyleBox> set, ButtonTint tint)
        {
            string file = ButtonFile(tint);
            set("normal", ButtonBox(file, Colors.White, 0f));
            set("hover", ButtonBox(file, new Color(1.13f, 1.11f, 1.06f), 0f));
            set("pressed", ButtonBox(file, new Color(0.80f, 0.78f, 0.76f), 1.5f));
            set("hover_pressed", ButtonBox(file, new Color(0.86f, 0.84f, 0.82f), 1.5f));
            set("disabled", ButtonBox("Button01_Brown.png", new Color(0.50f, 0.49f, 0.48f, 0.80f), 0f));
            set("focus", new StyleBoxEmpty());
        }

        /// <summary>Gives one button a coloured face. Used for the few that need to stand out.</summary>
        public static void ApplyButtonTint(Button button, ButtonTint tint)
        {
            SetButtonBoxes((name, box) => button.AddThemeStyleboxOverride(name, box), tint);
        }

        /// <summary>A square stone button holding only an icon (the settings cog).</summary>
        public static Button IconButton(string iconFile, float size = 26f)
        {
            Button button = new Button
            {
                Icon = Icon(iconFile, size * 0.5f),
                IconAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = new Vector2(size, size),
                FocusMode = Control.FocusModeEnum.None,
            };
            float scale = size / 156f;
            Color[] tints = { Colors.White, new Color(1.15f, 1.13f, 1.08f), new Color(0.8f, 0.78f, 0.76f) };
            string[] states = { "normal", "hover", "pressed" };
            for (int i = 0; i < states.Length; i++)
            {
                button.AddThemeStyleboxOverride(states[i], Slice("Button_Square01.png", 60, 60, 60, 66, 2, 1, 2, 4, scale, tints[i]));
            }
            button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
            button.AddThemeColorOverride("icon_normal_color", TextLight);
            button.AddThemeColorOverride("icon_hover_color", Colors.White);
            button.AddThemeColorOverride("icon_pressed_color", TextGold);
            return button;
        }

        /// <summary>
        /// The on/off switch, as one picture per state: the pack's track with its knob on
        /// the left (a dull stone) or on the right (the green gem).
        /// </summary>
        private static Texture2D? SwitchIcon(bool on)
        {
            string key = "switch:" + on;
            if (Cache.TryGetValue(key, out Texture2D? cached)) return cached;

            Image? track = LoadImage("Toggle_Switch_Bg.png");
            Image? knob = LoadImage(on ? "Toggle_Switch_On.png" : "Toggle_Switch_Off.png");
            Texture2D? result = null;
            if (track != null && knob != null)
            {
                // Stretch the track sideways: its two rounded ends, and its middle column drawn out between them.
                const int Width = 126, CapLeft = 39, CapRight = 38;
                int height = track.GetHeight();
                Image picture = Image.CreateEmpty(Width, height, false, Image.Format.Rgba8);
                picture.BlitRect(track, new Rect2I(0, 0, CapLeft, height), Vector2I.Zero);
                picture.BlitRect(track, new Rect2I(track.GetWidth() - CapRight, 0, CapRight, height), new Vector2I(Width - CapRight, 0));
                Image middle = track.GetRegion(new Rect2I(CapLeft - 1, 0, 1, height));
                middle.Resize(Width - CapLeft - CapRight, height, Image.Interpolation.Nearest);
                picture.BlitRect(middle, new Rect2I(0, 0, middle.GetWidth(), height), new Vector2I(CapLeft, 0));

                // The track is drawn white so it can be coloured: dark when off, deep green when on.
                Color tint = on ? new Color(0.13f, 0.34f, 0.26f, 1f) : new Color(0.13f, 0.11f, 0.09f, 1f);
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < Width; x++)
                    {
                        Color c = picture.GetPixel(x, y);
                        if (c.A > 0f) picture.SetPixel(x, y, new Color(c.R * tint.R, c.G * tint.G, c.B * tint.B, Mathf.Min(1f, c.A * 1.6f)));
                    }
                }

                int knobY = (height - knob.GetHeight()) / 2;
                int knobX = on ? Width - knob.GetWidth() - 6 : 6;
                picture.BlendRect(knob, new Rect2I(0, 0, knob.GetWidth(), knob.GetHeight()), new Vector2I(knobX, knobY));
                result = Shown(picture, Width * Scale, height * Scale);
            }
            Cache[key] = result;
            return result;
        }

        // ---- the theme --------------------------------------------------------------------------

        /// <summary>Applies the theme to a top-level piece of GUI and makes its art scale smoothly.</summary>
        public static void Dress(Control root)
        {
            root.Theme = BuildTheme();
            root.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }

        public static Theme BuildTheme()
        {
            if (_theme != null) return _theme;
            Theme theme = new Theme();
            Font? font = LoadFont();
            if (font != null) theme.DefaultFont = font;
            theme.DefaultFontSize = FontBody;

            theme.SetStylebox("panel", "PanelContainer", PanelStyle());

            // Text: a soft drop shadow, not a hard outline. An outline at this size clogs the letters.
            theme.SetColor("font_color", "Label", TextLight);
            theme.SetColor("font_shadow_color", "Label", TextShadow);
            theme.SetConstant("shadow_offset_x", "Label", 0);
            theme.SetConstant("shadow_offset_y", "Label", 1);
            theme.SetConstant("shadow_outline_size", "Label", 2);
            theme.SetConstant("outline_size", "Label", 0);

            foreach (string type in new[] { "Button", "OptionButton" })
            {
                SetButtonBoxes((name, box) => theme.SetStylebox(name, type, box), ButtonTint.Stone);
                theme.SetFontSize("font_size", type, FontButton);
                theme.SetColor("font_color", type, TextLight);
                theme.SetColor("font_hover_color", type, Colors.White);
                theme.SetColor("font_hover_pressed_color", type, TextGold);
                theme.SetColor("font_pressed_color", type, TextGold);
                theme.SetColor("font_focus_color", type, TextLight);
                theme.SetColor("font_disabled_color", type, TextMuted);
                theme.SetColor("font_outline_color", type, new Color(0.10f, 0.07f, 0.05f, 0.55f));
                theme.SetConstant("outline_size", type, 2);
                theme.SetConstant("h_separation", type, 4);
            }
            Texture2D? arrow = Icon("Icon_PictoIcon_ArrowDown.png", 7f);
            if (arrow != null) theme.SetIcon("arrow", "OptionButton", arrow);
            theme.SetConstant("arrow_margin", "OptionButton", 8);
            theme.SetColor("modulate_arrow_color", "OptionButton", TextLight);
            theme.SetConstant("modulate_arrow", "OptionButton", 1);

            // Drop-down lists.
            theme.SetStylebox("panel", "PopupMenu", Flat(Inset, InsetEdge, 1, 4, 5, 4, 5, 4));
            theme.SetStylebox("hover", "PopupMenu", Flat(new Color(0.36f, 0.27f, 0.17f), new Color(0, 0, 0, 0), 0, 3, 4, 2, 4, 2));
            theme.SetFontSize("font_size", "PopupMenu", FontBody);
            theme.SetColor("font_color", "PopupMenu", TextLight);
            theme.SetColor("font_hover_color", "PopupMenu", TextGold);
            theme.SetConstant("v_separation", "PopupMenu", 5);
            theme.SetConstant("item_start_padding", "PopupMenu", 6);
            theme.SetConstant("item_end_padding", "PopupMenu", 6);

            // On/off switches.
            Texture2D? on = SwitchIcon(true), off = SwitchIcon(false);
            if (on != null && off != null)
            {
                foreach (string name in new[] { "checked", "checked_disabled", "checked_mirrored", "checked_disabled_mirrored" }) theme.SetIcon(name, "CheckButton", on);
                foreach (string name in new[] { "unchecked", "unchecked_disabled", "unchecked_mirrored", "unchecked_disabled_mirrored" }) theme.SetIcon(name, "CheckButton", off);
            }
            foreach (string name in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" }) theme.SetStylebox(name, "CheckButton", new StyleBoxEmpty());

            // Sliders: a dark groove, the pack's orange fill, and its shield for a handle.
            theme.SetStylebox("slider", "HSlider", Slice("Slider_Basic02_Bg_Demo.png", 12, 11, 11, 11, 0, 3.5f, 0, 3.5f, Scale, new Color(0.11f, 0.09f, 0.07f, 1f)));
            theme.SetStylebox("grabber_area", "HSlider", Slice("Slider_Basic02_Fill_Orange.png", 15, 11, 14, 11, 0, 3.5f, 0, 3.5f));
            theme.SetStylebox("grabber_area_highlight", "HSlider", Slice("Slider_Basic02_Fill_Orange.png", 15, 11, 14, 11, 0, 3.5f, 0, 3.5f, Scale, new Color(1.12f, 1.10f, 1.04f)));
            Texture2D? handle = Tex("Slider_Basic02_Handle_Demo_on.png", 0.25f);
            if (handle != null)
            {
                theme.SetIcon("grabber", "HSlider", handle);
                theme.SetIcon("grabber_highlight", "HSlider", handle);
                theme.SetIcon("grabber_disabled", "HSlider", handle);
            }

            // Number and text boxes: a plain dark inset. The pack has nothing that suits a small box.
            theme.SetStylebox("normal", "LineEdit", Flat(Inset, InsetEdge, 1, 4, 7, 3, 7, 3));
            theme.SetStylebox("focus", "LineEdit", Flat(Inset, TextGold.Darkened(0.25f), 1, 4, 7, 3, 7, 3));
            theme.SetStylebox("read_only", "LineEdit", Flat(Inset, InsetEdge, 1, 4, 7, 3, 7, 3));
            theme.SetColor("font_color", "LineEdit", TextLight);
            theme.SetFontSize("font_size", "LineEdit", FontBody);

            theme.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = new Color(0.50f, 0.43f, 0.33f, 0.45f), Thickness = 1 });
            theme.SetConstant("separation", "HSeparator", 7);

            theme.SetStylebox("panel", "TooltipPanel", Flat(Inset, InsetEdge, 1, 4, 6, 3, 6, 3));
            theme.SetColor("font_color", "TooltipLabel", TextLight);
            theme.SetFontSize("font_size", "TooltipLabel", FontSmall);

            _theme = theme;
            return theme;
        }
    }
}
