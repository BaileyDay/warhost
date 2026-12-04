using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// The card for whatever soldiers are picked: who they are, how many, how hurt, and
    /// the five numbers their kind fights with. Bottom left, above the controls
    /// reminder, only while something is picked. Every figure has a fixed width, so the card does not twitch as numbers
    /// change. View only.
    /// </summary>
    public partial class UnitCard : PanelContainer
    {
        private TextureRect _crest = null!;
        private Label _name = null!, _people = null!, _count = null!, _health = null!;
        private ProgressBar _bar = null!;
        private readonly Label[] _figures = new Label[5];
        private string _shownKey = "";

        // What each of the five numbers is, in the order shown.
        private static readonly string[] StatIcons =
        {
            "Icon_PictoIcon_Heart.png", "Icon_StatsIcon_Attack_White.png", "Icon_StatsIcon_Defense_White.png",
            "Icon_PictoIcon_Stopwatch.png", "Icon_PictoIcon_Speedmeter.png",
        };
        private static readonly string[] StatTips =
        {
            "Health: how much damage one soldier takes before falling",
            "Attack: damage of one blow, before the target's defense",
            "Defense: taken off every blow that lands on them",
            "Attack speed: blows a second",
            "Speed: metres a second on foot",
        };

        public void Build()
        {
            Name = "UnitCard";
            Visible = false;
            StoneTheme.Dress(this);
            AddThemeStyleboxOverride("panel", StoneTheme.PanelStyle(13f));

            VBoxContainer column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 5);
            AddChild(column);

            // ---- who, how many, how hurt ----
            HBoxContainer top = new HBoxContainer();
            top.AddThemeConstantOverride("separation", 8);
            column.AddChild(top);

            // The crest: the pack's dark badge with a helm on it in the side's colour.
            PanelContainer badge = new PanelContainer { CustomMinimumSize = new Vector2(34, 36), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            badge.AddThemeStyleboxOverride("panel", new StyleBoxTexture { Texture = StoneTheme.Tex("ItemFrama01_Brown.png", 34f / 132f) });
            top.AddChild(badge);
            _crest = new TextureRect
            {
                Texture = StoneTheme.Icon("Icon_PictoIcon_Helmet.png", 19f),
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            badge.AddChild(_crest);

            VBoxContainer who = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            who.AddThemeConstantOverride("separation", 3);
            top.AddChild(who);

            HBoxContainer title = new HBoxContainer();
            who.AddChild(title);
            title.AddThemeConstantOverride("separation", 6);
            // What they are ("Peasants"), then whose ("Humans") smaller beside it.
            _name = new Label();
            _name.AddThemeFontSizeOverride("font_size", 14);
            _name.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            title.AddChild(_name);
            _people = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Bottom, CustomMinimumSize = new Vector2(46, 0) };
            _people.AddThemeFontSizeOverride("font_size", StoneTheme.FontSmall);
            _people.AddThemeColorOverride("font_color", StoneTheme.TextMuted.Lightened(0.3f));
            title.AddChild(_people);
            _count = new Label { HorizontalAlignment = HorizontalAlignment.Right, CustomMinimumSize = new Vector2(122, 0), ClipText = true };
            _count.AddThemeFontSizeOverride("font_size", 12);
            title.AddChild(_count);

            HBoxContainer hurt = new HBoxContainer();
            hurt.AddThemeConstantOverride("separation", 6);
            who.AddChild(hurt);
            _bar = new ProgressBar
            {
                MinValue = 0, MaxValue = 100, Value = 100, ShowPercentage = false,
                CustomMinimumSize = new Vector2(150, 10),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                TooltipText = "How much health the picked soldiers have left between them",
            };
            // The pack's bar: a dark groove (its white pill, tinted) and the green fill.
            _bar.AddThemeStyleboxOverride("background", StoneTheme.Slice("Slider_Border01_InnerBg.png", 22, 0, 21, 0, 0, 0, 0, 0, StoneTheme.Scale, new Color(0.10f, 0.085f, 0.07f)));
            _bar.AddThemeStyleboxOverride("fill", StoneTheme.Slice("Slider_Border01_Fill_Green.png", 19, 0, 18, 0, 0, 0, 0, 0));
            hurt.AddChild(_bar);
            _health = new Label { HorizontalAlignment = HorizontalAlignment.Right, CustomMinimumSize = new Vector2(34, 0) };
            _health.AddThemeFontSizeOverride("font_size", StoneTheme.FontSmall);
            hurt.AddChild(_health);

            column.AddChild(new HSeparator());

            // ---- the five numbers ----
            HBoxContainer stats = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
            stats.AddThemeConstantOverride("separation", 10);
            column.AddChild(stats);
            for (int i = 0; i < _figures.Length; i++)
            {
                HBoxContainer stat = new HBoxContainer { TooltipText = StatTips[i], MouseFilter = MouseFilterEnum.Stop };
                stat.AddThemeConstantOverride("separation", 3);
                stats.AddChild(stat);
                stat.AddChild(new TextureRect
                {
                    Texture = StoneTheme.Icon(StatIcons[i], 13f),
                    StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                    Modulate = StoneTheme.TextGold,
                    MouseFilter = MouseFilterEnum.Ignore,
                });
                _figures[i] = new Label { CustomMinimumSize = new Vector2(i == 3 ? 32 : 26, 0), ClipText = true, MouseFilter = MouseFilterEnum.Ignore };
                _figures[i].AddThemeFontSizeOverride("font_size", 12);
                stat.AddChild(_figures[i]);
            }
        }

        /// <summary>Shows the card for this many picked soldiers of one kind. <paramref name="health"/> is 0 to 1.</summary>
        public void Show(UnitStats unit, Color side, int count, int groups, int kinds, float health, int tickRate)
        {
            Visible = true;
            int percent = Mathf.Clamp(Mathf.RoundToInt(health * 100f), 0, 100);
            _bar.Value = percent;
            _health.Text = percent + "%";
            _count.Text = count + (groups > 1 ? " in " + groups + " groups" : count == 1 ? " soldier" : " soldiers");

            // The rest only changes when a different kind or side is picked.
            string key = unit.Name + side + kinds;
            if (key == _shownKey) return;
            _shownKey = key;
            _name.Text = unit.Title;
            // More than one kind picked: the card describes the kind there is most of.
            _people.Text = unit.Faction + (kinds > 1 ? "  + " + (kinds - 1) + (kinds == 2 ? " other kind" : " other kinds") : "");
            _crest.Modulate = side.Lightened(0.25f);
            _figures[0].Text = unit.MaxHp.ToString();
            _figures[1].Text = unit.Attack.ToString();
            _figures[2].Text = unit.Defense.ToString();
            _figures[3].Text = ((float)tickRate / unit.CooldownTicks).ToString("0.0") + "/s";
            _figures[4].Text = (FixView.ToFloat(unit.SpeedPerTick) * tickRate).ToString("0.0");
        }

        public void Clear()
        {
            Visible = false;
        }
    }
}
