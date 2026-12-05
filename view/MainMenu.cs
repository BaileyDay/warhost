using System;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// The first thing the player sees: the game's name and the choices that make a new
    /// world (the land, how many players, which people you lead, how well the computer
    /// plays, and a seed if you want a particular one). Behind it Main keeps a battle running with the computer playing
    /// every side, so there is something to look at.
    ///
    /// View only. It decides nothing itself: it raises <see cref="StartRequested"/> with
    /// the recipe for the map and Main does the rest.
    /// </summary>
    public partial class MainMenu : CanvasLayer
    {
        /// <summary>The recipe for the map, and how well the computer's sides are to play on it.</summary>
        public event Action<MapGenOptions, AiLevel>? StartRequested;
        public event Action? SettingsRequested;
        /// <summary>"Play online" was pressed.</summary>
        public event Action? OnlineRequested;

        private static readonly string[] People = { "human", "orc", "elf" };
        private static readonly string[] PeopleNames = { "Humans", "Orcs", "Elves" };

        private UiAudio? _audio;
        private Control _root = null!;
        private Control _centre = null!;
        private OptionButton _land = null!, _people = null!, _opponents = null!;
        private SpinBox _players = null!;
        private LineEdit _seed = null!;
        private Button _begin = null!;

        public bool IsOpen { get { return _root.Visible; } }

        public void Build(UiAudio? audio)
        {
            _audio = audio;
            Layer = 5;          // above the game's HUD, below the settings menu

            _root = new Control { Name = "Root", Visible = false };
            StoneTheme.Dress(_root);
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(_root);

            // A light veil: the battle behind should still be seen, and clicks must not reach it.
            ColorRect veil = new ColorRect { Color = new Color(0.03f, 0.03f, 0.02f, 0.38f), MouseFilter = Control.MouseFilterEnum.Stop };
            veil.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(veil);

            CenterContainer centre = new CenterContainer();
            centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(centre);
            _centre = centre;

            string ver = ProjectSettings.GetSetting("application/config/version", "0.2.0").AsString();
            Label versionLabel = new Label
            {
                Text = "v" + ver,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            versionLabel.AddThemeFontSizeOverride("font_size", 12);
            versionLabel.AddThemeColorOverride("font_color", StoneTheme.TextMuted.Lightened(0.25f));
            versionLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.04f, 0.03f, 0.85f));
            versionLabel.AddThemeConstantOverride("outline_size", 3);
            versionLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight, Control.LayoutPresetMode.Minsize, 10);
            versionLabel.GrowHorizontal = Control.GrowDirection.Begin;
            versionLabel.GrowVertical = Control.GrowDirection.Begin;
            _root.AddChild(versionLabel);

            VBoxContainer stack = new VBoxContainer();
            stack.AddThemeConstantOverride("separation", 10);
            centre.AddChild(stack);

            // ---- the name ----
            Label name = new Label { Text = "Warhost", HorizontalAlignment = HorizontalAlignment.Center };
            name.AddThemeFontSizeOverride("font_size", 58);
            name.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            name.AddThemeColorOverride("font_outline_color", new Color(0.10f, 0.06f, 0.03f));
            name.AddThemeConstantOverride("outline_size", 10);
            name.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.6f));
            name.AddThemeConstantOverride("shadow_offset_y", 4);
            name.AddThemeConstantOverride("shadow_outline_size", 14);
            stack.AddChild(name);

            Label line = new Label { Text = "Raise a host. Hold the road. Break their keep.", HorizontalAlignment = HorizontalAlignment.Center };
            line.AddThemeFontSizeOverride("font_size", 13);
            stack.AddChild(line);
            stack.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });

            // ---- the new world ----
            VBoxContainer frame = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            frame.AddThemeConstantOverride("separation", -14);
            stack.AddChild(frame);

            PanelContainer plaque = new PanelContainer
            {
                ZIndex = 2,
                CustomMinimumSize = new Vector2(170, 32),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            };
            plaque.AddThemeStyleboxOverride("panel", StoneTheme.TitlePlaqueStyle());
            frame.AddChild(plaque);
            Label heading = new Label { Text = "New battle", HorizontalAlignment = HorizontalAlignment.Center };
            heading.AddThemeFontSizeOverride("font_size", StoneTheme.FontTitle);
            heading.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            plaque.AddChild(heading);

            PanelContainer panel = new PanelContainer { CustomMinimumSize = new Vector2(320, 0) };
            panel.AddThemeStyleboxOverride("panel", StoneTheme.PanelStyle(18f));
            frame.AddChild(panel);

            MarginContainer margin = new MarginContainer();
            margin.AddThemeConstantOverride("margin_left", 2);
            margin.AddThemeConstantOverride("margin_right", 2);
            margin.AddThemeConstantOverride("margin_top", 14);
            margin.AddThemeConstantOverride("margin_bottom", 0);
            panel.AddChild(margin);

            VBoxContainer column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 6);
            margin.AddChild(column);

            GridContainer grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 16);
            grid.AddThemeConstantOverride("v_separation", 5);
            column.AddChild(grid);

            grid.AddChild(RowLabel("The land"));
            _land = new OptionButton
            {
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(130, 0),
                TooltipText = "Open country: scattered rock and woods, room to manoeuvre.\nDeep forest: woods edge to edge, towns in clearings, narrow roads between them.\n"
                    + "The grove: one great clearing in the woods for everybody, with a ring of trees round its middle.",
            };
            _land.AddItem("Open country");
            _land.AddItem("Deep forest");
            _land.AddItem("The grove");
            _land.Select(1);
            _audio?.WireOption(_land);
            grid.AddChild(_land);

            grid.AddChild(RowLabel("Players"));
            _players = new SpinBox
            {
                MinValue = MapGenerator.MinPlayers, MaxValue = MapGenerator.MaxPlayers, Step = 1, Value = 3,
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(84, 0),
                TooltipText = "You and the computer's sides. More players, bigger map.",
            };
            grid.AddChild(_players);

            grid.AddChild(RowLabel("Your people"));
            _people = new OptionButton
            {
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(130, 0),
                TooltipText = "Humans: steady, best armoured.\nOrcs: strong and tough, slow to swing and slow on foot.\nElves: quick on foot and quick to strike, easily killed.",
            };
            foreach (string people in PeopleNames) _people.AddItem(people);
            _audio?.WireOption(_people);
            grid.AddChild(_people);

            grid.AddChild(RowLabel("Opponents"));
            _opponents = new OptionButton
            {
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(130, 0),
                TooltipText = "How well the computer plays. It never cheats: the same gold and soldiers as you at every level.\n"
                    + "Easy: slow, leaves you alone for five minutes, then comes at you a few at a time.\n"
                    + "Medium: takes mines, guards its town, gathers its army before it marches.\n"
                    + "Hard: quicker and greedier for mines, fields archers early, attacks only when it should win, and picks on the weakest.",
            };
            _opponents.AddItem("Easy");
            _opponents.AddItem("Medium");
            _opponents.AddItem("Hard");
            _opponents.Select(1);
            _audio?.WireOption(_opponents);
            grid.AddChild(_opponents);

            grid.AddChild(RowLabel("Seed"));
            _seed = new LineEdit
            {
                PlaceholderText = "any",
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(130, 0),
                MaxLength = 20,
                TooltipText = "Leave empty for a world nobody has seen. The same seed always makes the same world.",
            };
            _seed.TextSubmitted += _ => Begin();
            grid.AddChild(_seed);

            column.AddChild(new HSeparator());

            _begin = new Button { Text = "Begin", SizeFlagsHorizontal = Control.SizeFlags.Fill };
            StoneTheme.ApplyButtonTint(_begin, StoneTheme.ButtonTint.Green);
            // The one button that matters here: bigger lettering, and a firm dark edge so
            // light text reads on the bright green.
            _begin.AddThemeFontSizeOverride("font_size", 14);
            _begin.AddThemeColorOverride("font_color", Colors.White);
            _begin.AddThemeColorOverride("font_focus_color", Colors.White);
            _begin.AddThemeColorOverride("font_outline_color", new Color(0.16f, 0.22f, 0.03f, 0.95f));
            _begin.AddThemeConstantOverride("outline_size", 5);
            _begin.Pressed += Begin;
            _audio?.WireButton(_begin, confirm: true);
            column.AddChild(_begin);

            // ---- the rest ----
            HBoxContainer below = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            below.AddThemeConstantOverride("separation", 8);
            stack.AddChild(below);

            Button online = new Button { Text = "Play online", CustomMinimumSize = new Vector2(120, 0), TooltipText = "Play against other people, through a Warhost server." };
            online.Pressed += () => OnlineRequested?.Invoke();
            _audio?.WireButton(online);
            below.AddChild(online);

            Button settings = new Button { Text = "Settings", CustomMinimumSize = new Vector2(120, 0) };
            settings.Pressed += () => SettingsRequested?.Invoke();
            _audio?.WireButton(settings);
            below.AddChild(settings);

            Button quit = new Button { Text = "Quit", CustomMinimumSize = new Vector2(120, 0) };
            StoneTheme.ApplyButtonTint(quit, StoneTheme.ButtonTint.Red);
            quit.Pressed += () => GetTree().Quit();
            _audio?.WireButton(quit);
            below.AddChild(quit);
        }

        private static Label RowLabel(string text)
        {
            return new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        }

        private void Begin()
        {
            int mine = Mathf.Clamp(_people.Selected, 0, People.Length - 1);
            // The player is the first side. The other peoples follow in their usual order.
            string[] factions = new string[People.Length];
            factions[0] = People[mine];
            for (int i = 0, next = 1; i < People.Length; i++)
            {
                if (i != mine) factions[next++] = People[i];
            }

            StartRequested?.Invoke(new MapGenOptions
            {
                Players = (int)_players.Value,
                // The list is in the order of the styles' numbers.
                Style = (MapStyle)Mathf.Clamp(_land.Selected, 0, 2),
                Factions = factions,
                Seed = SeedFrom(_seed.Text),
            }, (AiLevel)Mathf.Clamp(_opponents.Selected, 0, 2));
        }

        /// <summary>A number is used as it is; anything else is turned into one, the same way every time; nothing means "surprise me".</summary>
        private static ulong SeedFrom(string text)
        {
            text = text.Trim();
            if (text.Length == 0) return (((ulong)GD.Randi() << 16) ^ GD.Randi()) | 1UL;
            if (ulong.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong number)) return number;
            ulong hash = 14695981039346656037UL;
            foreach (char c in text)
            {
                hash ^= c;
                hash *= 1099511628211UL;
            }
            return hash >> 16;      // short enough to read back off the screen
        }

        public void Open()
        {
            _root.Visible = true;
            _begin.GrabFocus();
        }

        public void Close()
        {
            _root.Visible = false;
            _centre.Visible = true;
        }

        /// <summary>
        /// Puts the menu's own panel away or back while it stays open: the online screens
        /// stand in its place, over the same battle.
        /// </summary>
        public void SetShown(bool shown)
        {
            _centre.Visible = shown;
            if (shown && _root.Visible) _begin.GrabFocus();
        }
    }
}
