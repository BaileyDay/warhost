using Godot;

namespace Warhost.View
{
    /// <summary>
    /// A square town button, as on a strategy game's command card: a picture of what it
    /// does on a small stone square, its key on the corner, what it costs underneath with
    /// the same coin as the gold at the top of the screen, and (for a button that trains)
    /// how many are being trained as a number on the other corner.
    ///
    /// The owner asked for these after the first town buttons, which spelled everything
    /// out in words, grew to fill the lower third of the screen. The words have not gone:
    /// <see cref="Line"/> is shown under the card while the pointer is on the button, and
    /// the tooltip says the rest.
    ///
    /// The stone square is the pack's one square button, shown smaller all over (never
    /// squeezed one way), and coloured by tint. The button itself draws nothing: it is
    /// the square plus the strip under it, so a click on the price counts too.
    /// </summary>
    public partial class ActionButton : Button
    {
        public const float Side = 34f;
        private const float CostStrip = 12f;
        private const float KeySize = 11f;

        private readonly Panel _square;
        private readonly TextureRect _icon;
        private readonly Label _badge, _cost;
        private readonly Control? _costRow;
        private readonly string _key;

        private StoneTheme.ButtonTint _tint = StoneTheme.ButtonTint.Stone;
        private bool _inside, _down;
        private string _why = "";
        private int _shownCost = int.MinValue;

        /// <summary>What it does, in a few words: "Train 25 Peasants".</summary>
        public string Title { get; private set; } = "";

        public ActionButton() : this("", "", true) { }

        public ActionButton(string key, string iconFile = "", bool showCost = true)
        {
            _key = key;
            // Not focusable: Space must stay "pause", never "press the last button I clicked".
            FocusMode = FocusModeEnum.None;
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            SizeFlagsVertical = SizeFlags.ShrinkBegin;
            CustomMinimumSize = new Vector2(Side, showCost ? Side + CostStrip : Side);
            foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            {
                AddThemeStyleboxOverride(state, new StyleBoxEmpty());
            }

            _square = new Panel { Position = Vector2.Zero, Size = new Vector2(Side, Side), MouseFilter = MouseFilterEnum.Ignore };
            AddChild(_square);

            _icon = new TextureRect
            {
                Texture = iconFile.Length > 0 ? StoneTheme.Icon(iconFile, 19f) : null,
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                Size = new Vector2(Side, Side - 3f),            // the face of the stone, above its lip
                MouseFilter = MouseFilterEnum.Ignore,
            };
            _square.AddChild(_icon);

            if (key.Length > 0)
            {
                Control cap = KeyHints.Key(key, KeySize);
                cap.Position = new Vector2(-3f, -3f);
                _square.AddChild(cap);
            }

            _badge = new Label
            {
                Position = new Vector2(Side - 25f, -5f),
                Size = new Vector2(27f, 12f),
                HorizontalAlignment = HorizontalAlignment.Right,
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            _badge.AddThemeFontOverride("font", ThemeDB.FallbackFont);      // plain figures: they are tiny
            _badge.AddThemeFontSizeOverride("font_size", 10);
            _badge.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            _badge.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.05f, 0.04f));
            _badge.AddThemeConstantOverride("outline_size", 4);
            _square.AddChild(_badge);

            _cost = new Label { VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            _cost.AddThemeFontSizeOverride("font_size", 9);
            _cost.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            if (showCost)
            {
                HBoxContainer row = new HBoxContainer
                {
                    Position = new Vector2(-4f, Side),
                    Size = new Vector2(Side + 8f, CostStrip),
                    Alignment = BoxContainer.AlignmentMode.Center,
                    MouseFilter = MouseFilterEnum.Ignore,
                    Visible = false,
                };
                row.AddThemeConstantOverride("separation", 1);
                row.AddChild(new TextureRect
                {
                    Texture = StoneTheme.Icon("ResourceBar_Icon_Coin.png", 8f),
                    StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                    MouseFilter = MouseFilterEnum.Ignore,
                });
                row.AddChild(_cost);
                AddChild(row);
                _costRow = row;
            }

            MouseEntered += () => { _inside = true; Redraw(); };
            MouseExited += () => { _inside = false; Redraw(); };
            ButtonDown += () => { _down = true; Redraw(); };
            ButtonUp += () => { _down = false; Redraw(); };
            Redraw();
        }

        /// <summary>What the button does and costs. A cost below zero means it costs nothing and shows none.</summary>
        public void Say(string title, int cost = -1)
        {
            Title = title;
            if (cost == _shownCost) return;
            _shownCost = cost;
            _cost.Text = cost >= 0 ? cost.ToString() : "";
            if (_costRow != null) _costRow.Visible = cost >= 0;
        }

        /// <summary>Whether it can be pressed now, and what hovering over it explains (the reason, when it cannot).</summary>
        public void Allow(bool allowed, string tooltip)
        {
            _why = tooltip;
            TooltipText = tooltip;
            if (Disabled == !allowed) return;
            Disabled = !allowed;
            Redraw();
        }

        /// <summary>The colour of the stone. Green is kept for "this is on".</summary>
        public void SetTint(StoneTheme.ButtonTint tint)
        {
            if (tint == _tint) return;
            _tint = tint;
            Redraw();
        }

        /// <summary>The small number on the corner: how many are in training. Empty hides it.</summary>
        public void SetBadge(string text)
        {
            if (_badge.Text == text) return;
            _badge.Text = text;
            _badge.Visible = text.Length > 0;
        }

        /// <summary>
        /// One line for under the card while the pointer is on this button: what it does,
        /// what it costs and its key, or, when it cannot be pressed, why not.
        /// </summary>
        public string Line
        {
            get
            {
                if (Disabled && _why.Length > 0) return _why;
                string line = Title;
                if (_shownCost >= 0) line += ": " + _shownCost + " gold";
                if (_key.Length > 0) line += "  [" + _key + "]";
                return line;
            }
        }

        /// <summary>Kept so older callers still build: a square button is one size whatever it says.</summary>
        public void Reserve(float titleWidth, float costWidth) { }

        /// <summary>How wide a piece of button lettering is drawn.</summary>
        public static float Measure(string text)
        {
            Font font = StoneTheme.LoadFont() ?? ThemeDB.FallbackFont;
            return Mathf.Ceil(font.GetStringSize(text, HorizontalAlignment.Left, -1, StoneTheme.FontButton).X) + 1f;
        }

        private static Color TintOf(StoneTheme.ButtonTint tint)
        {
            switch (tint)
            {
                case StoneTheme.ButtonTint.Green: return new Color(0.70f, 1.28f, 0.42f);
                case StoneTheme.ButtonTint.Blue: return new Color(0.62f, 0.86f, 1.42f);
                case StoneTheme.ButtonTint.Red: return new Color(1.40f, 0.62f, 0.55f);
                default: return Colors.White;
            }
        }

        private void Redraw()
        {
            Color stone = TintOf(_tint);
            bool pressed = _down && _inside && !Disabled;
            if (Disabled) stone = new Color(0.66f, 0.65f, 0.64f, 0.92f);
            else if (pressed) stone = new Color(stone.R * 0.78f, stone.G * 0.78f, stone.B * 0.78f);
            else if (_inside) stone = new Color(stone.R * 1.15f, stone.G * 1.15f, stone.B * 1.13f);

            // The pack's own margins for this piece (see its scenes): only the corners are kept whole.
            _square.AddThemeStyleboxOverride("panel", StoneTheme.Slice("Button_Square01.png", 60, 60, 60, 66, 0, 0, 0, 0, Side / 156f, stone));
            _icon.Position = new Vector2(0f, pressed ? 1.5f : 0f);
            _icon.Modulate = Disabled ? new Color(1f, 1f, 1f, 0.55f) : Colors.White;
            if (_costRow != null) _costRow.Modulate = Disabled ? new Color(1f, 1f, 1f, 0.6f) : Colors.White;
        }
    }
}
