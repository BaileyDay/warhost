using Godot;

namespace Warhost.View
{
    /// <summary>
    /// The controls reminder in the bottom-left corner: each action shown the way games
    /// usually show it, as the key (a little stone key cap) or the mouse button (a little
    /// mouse with that button lit) followed by what it does. Only what a player needs
    /// while playing is here; the test and developer keys are listed in the developer
    /// read-out instead (the ` key).
    /// </summary>
    public static class KeyHints
    {
        private const float KeySize = 17f;

        public static Control Build()
        {
            PanelContainer panel = new PanelContainer { Name = "KeyHints", MouseFilter = Control.MouseFilterEnum.Ignore };
            StoneTheme.Dress(panel);
            // Just enough of a backing for the words to read over bright grass. No frame: it is a reminder, not a panel.
            panel.AddThemeStyleboxOverride("panel", StoneTheme.Flat(new Color(0.05f, 0.04f, 0.03f, 0.40f), new Color(0, 0, 0, 0), 0, 6, 9, 6, 11, 6));

            VBoxContainer rows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            rows.AddThemeConstantOverride("separation", 5);
            panel.AddChild(rows);

            HBoxContainer orders = Row(rows);
            Hint(orders, "Select", Mouse(MouseGlyph.Part.Left), Word("drag"));
            Hint(orders, "Whole group", Mouse(MouseGlyph.Part.Left), Word("x2"));
            Hint(orders, "Move", Mouse(MouseGlyph.Part.Right));
            Hint(orders, "Attack-move", Key("Ctrl"), Word("+"), Mouse(MouseGlyph.Part.Right));
            Hint(orders, "Hold", Key("H"));
            Hint(orders, "Aggressive", Key("G"));

            // Three short rows, not two long ones: the town panel sits to the right of this.
            HBoxContainer groups = Row(rows);
            Hint(groups, "Set group", Key("Ctrl"), Word("+"), Key("1-9"));
            Hint(groups, "Pick group", Key("1-9"));
            Hint(groups, "Then go", Key("Shift"), Word("+"), Mouse(MouseGlyph.Part.Right));
            Hint(groups, "Pause", Key("Space"));
            Hint(groups, "Speed", Key("["), Key("]"));
            Hint(groups, "Menu", Key("Esc"));

            HBoxContainer view = Row(rows);
            Hint(view, "Camera", Key("W"), Key("A"), Key("S"), Key("D"));
            Hint(view, "Turn", Key("Q"), Key("E"));
            Hint(view, "Zoom", Mouse(MouseGlyph.Part.Wheel));
            // As in any strategy game: pick the building, then right-click where its soldiers should go.
            Hint(view, "Rally point", Mouse(MouseGlyph.Part.Left), Word("building"), Mouse(MouseGlyph.Part.Right));
            Hint(view, "Demolish", Key("Del"));
            return panel;
        }

        private static HBoxContainer Row(Container parent)
        {
            HBoxContainer row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 14);
            parent.AddChild(row);
            return row;
        }

        /// <summary>One reminder: its keys or mouse pictures, then the word for what they do.</summary>
        private static void Hint(Container row, string does, params Control[] pictures)
        {
            HBoxContainer hint = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            hint.AddThemeConstantOverride("separation", 2);
            foreach (Control picture in pictures) hint.AddChild(picture);

            hint.AddChild(new Control { CustomMinimumSize = new Vector2(2, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
            Label label = new Label { Text = does, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            label.AddThemeFontSizeOverride("font_size", 11);
            hint.AddChild(label);
            row.AddChild(hint);
        }

        /// <summary>A key cap: the pack's square stone button, with the key's name in plain lettering.</summary>
        /// <remarks>Town buttons carry the same cap, a little smaller (see ActionButton).</remarks>
        public static Control Key(string name, float size = KeySize)
        {
            float shrink = size / KeySize;
            PanelContainer cap = new PanelContainer
            {
                CustomMinimumSize = new Vector2(size, size),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            cap.AddThemeStyleboxOverride("panel", StoneTheme.Slice("Button_Square01.png", 60, 60, 60, 66, 4.5f * shrink, 0.5f * shrink, 4.5f * shrink, 2.5f * shrink, size / 157f));

            // Plain upright letters, as printed on a key. The medieval face is hard to read this small.
            Label letter = new Label
            {
                Text = name,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            letter.AddThemeFontOverride("font", ThemeDB.FallbackFont);
            letter.AddThemeFontSizeOverride("font_size", size >= KeySize ? 9 : 8);
            letter.AddThemeColorOverride("font_color", new Color(0.98f, 0.96f, 0.90f));
            letter.AddThemeConstantOverride("shadow_outline_size", 1);
            cap.AddChild(letter);
            return cap;
        }

        private static Control Mouse(MouseGlyph.Part lit)
        {
            return new MouseGlyph { Lit = lit };
        }

        /// <summary>A small joining word between pictures: "drag", "+".</summary>
        private static Control Word(string text)
        {
            Label label = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            label.AddThemeFontSizeOverride("font_size", 10);
            label.AddThemeColorOverride("font_color", StoneTheme.TextMuted.Lightened(0.25f));
            return label;
        }
    }

    /// <summary>A little picture of a mouse with one part lit: the left button, the right button or the wheel.</summary>
    public partial class MouseGlyph : Control
    {
        public enum Part { Left, Right, Wheel }

        public Part Lit = Part.Left;

        private static readonly Color Body = new Color(0.86f, 0.83f, 0.76f);
        private static readonly Color Edge = new Color(0.16f, 0.13f, 0.10f);
        private static readonly Color Glow = new Color(1.00f, 0.72f, 0.20f);

        public MouseGlyph()
        {
            CustomMinimumSize = new Vector2(13, 18);
            SizeFlagsVertical = SizeFlags.ShrinkCenter;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            Vector2 size = Size;
            float w = size.X, h = size.Y;
            float split = h * 0.44f;            // where the buttons end and the palm begins

            // The whole mouse: a tall rounded shape with a dark edge.
            StyleBoxFlat body = new StyleBoxFlat { BgColor = Body, BorderColor = Edge, AntiAliasing = true };
            body.SetBorderWidthAll(1);
            body.CornerRadiusTopLeft = body.CornerRadiusTopRight = (int)(w * 0.48f);
            body.CornerRadiusBottomLeft = body.CornerRadiusBottomRight = (int)(w * 0.46f);
            DrawStyleBox(body, new Rect2(Vector2.Zero, size));

            // The lit button: the same curve as its corner of the mouse, in gold.
            if (Lit != Part.Wheel)
            {
                bool left = Lit == Part.Left;
                StyleBoxFlat button = new StyleBoxFlat { BgColor = Glow, AntiAliasing = true };
                if (left) button.CornerRadiusTopLeft = (int)(w * 0.42f);
                else button.CornerRadiusTopRight = (int)(w * 0.42f);
                float half = w * 0.5f;
                DrawStyleBox(button, new Rect2(left ? 1f : half, 1f, half - 1f, split - 1f));
            }

            // The lines between the buttons and under them.
            DrawLine(new Vector2(1f, split), new Vector2(w - 1f, split), Edge, 1f, true);
            DrawLine(new Vector2(w * 0.5f, 1f), new Vector2(w * 0.5f, split), Edge, 1f, true);

            // The wheel, gold when it is the wheel that is meant.
            float wheelW = w * 0.26f, wheelH = split * 0.62f;
            StyleBoxFlat wheel = new StyleBoxFlat { BgColor = Lit == Part.Wheel ? Glow : Edge, BorderColor = Edge, AntiAliasing = true };
            wheel.SetBorderWidthAll(Lit == Part.Wheel ? 1 : 0);
            wheel.SetCornerRadiusAll(2);
            DrawStyleBox(wheel, new Rect2((w - wheelW) * 0.5f, (split - wheelH) * 0.5f + 0.5f, wheelW, wheelH));
        }
    }
}
