using System;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// The settings panel, in the stone GUI (see <see cref="StoneTheme"/>). Edits a <see cref="GameSettings"/>, applies and saves
    /// every change at once, plays tactile UI SFX via <see cref="UiAudio"/>, and raises
    /// <see cref="Changed"/> so the rest of the view follows. The game is paused by Main while open.
    /// </summary>
    public partial class SettingsMenu : CanvasLayer
    {
        public event Action? Changed;
        public event Action? Closed;
        /// <summary>The player asked for a newly generated map for this many players.</summary>
        public event Action<int, MapStyle>? GenerateRequested;
        /// <summary>The player wants to leave the battle and go back to the main menu.</summary>
        public event Action? MainMenuRequested;

        private GameSettings _settings = null!;
        private UiAudio? _audio;
        private Control _root = null!;
        private CheckButton _fullscreen = null!, _vsync = null!, _help = null!, _deaths = null!;
        private CheckButton _shadows = null!, _antiAliasing = null!, _blood = null!, _heavyGore = null!;
        private OptionButton _maxFps = null!;
        private OptionButton _look = null!;
        private HSlider _panSpeed = null!, _music = null!;
        private Label _panValue = null!, _musicValue = null!;
        private Label _embeddedNote = null!;
        private Button _resume = null!;

        public bool IsOpen { get { return _root.Visible; } }

        public void Build(GameSettings settings, UiAudio? audio = null)
        {
            _settings = settings;
            _audio = audio;
            Layer = 10;

            _root = new Control { Name = "Root", Visible = false };
            StoneTheme.Dress(_root);
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(_root);

            // Dims the game and swallows clicks, so nothing behind the menu gets ordered about.
            ColorRect dim = new ColorRect { Color = new Color(0.03f, 0.02f, 0.02f, 0.62f), MouseFilter = Control.MouseFilterEnum.Stop };
            dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(dim);

            CenterContainer centre = new CenterContainer();
            centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(centre);

            // The title plaque hangs over the top edge of the frame, as in the pack's own menus.
            VBoxContainer frameStack = new VBoxContainer();
            frameStack.AddThemeConstantOverride("separation", -14);
            centre.AddChild(frameStack);

            PanelContainer plaque = new PanelContainer
            {
                ZIndex = 2,
                CustomMinimumSize = new Vector2(150, 32),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            };
            plaque.AddThemeStyleboxOverride("panel", StoneTheme.TitlePlaqueStyle());
            frameStack.AddChild(plaque);
            Label title = new Label { Text = "Settings", HorizontalAlignment = HorizontalAlignment.Center };
            title.AddThemeFontSizeOverride("font_size", StoneTheme.FontTitle);
            title.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            plaque.AddChild(title);

            PanelContainer panel = new PanelContainer { CustomMinimumSize = new Vector2(340, 0) };
            panel.AddThemeStyleboxOverride("panel", StoneTheme.PanelStyle(18f));
            frameStack.AddChild(panel);

            MarginContainer margin = new MarginContainer();
            margin.AddThemeConstantOverride("margin_left", 2);
            margin.AddThemeConstantOverride("margin_right", 2);
            margin.AddThemeConstantOverride("margin_top", 12);
            margin.AddThemeConstantOverride("margin_bottom", 0);
            panel.AddChild(margin);

            VBoxContainer column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 5);
            margin.AddChild(column);

            GridContainer grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 16);
            grid.AddThemeConstantOverride("v_separation", 3);
            column.AddChild(grid);

            _fullscreen = AddToggle(grid, "Fullscreen (F11)", on => { _settings.Fullscreen = on; });
            _vsync = AddToggle(grid, "VSync", on => { _settings.VSync = on; });

            grid.AddChild(RowLabel("Max FPS"));
            _maxFps = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd, CustomMinimumSize = new Vector2(104, 0) };
            foreach (int fps in GameSettings.FpsChoices) _maxFps.AddItem(fps == 0 ? "Unlimited" : fps.ToString());
            _maxFps.ItemSelected += index =>
            {
                _settings.MaxFps = GameSettings.FpsChoices[(int)index];
                Commit();
            };
            _audio?.WireOption(_maxFps);
            grid.AddChild(_maxFps);

            grid.AddChild(RowLabel("Look"));
            _look = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd, CustomMinimumSize = new Vector2(104, 0) };
            string looksHelp = "";
            foreach (Look look in Looks.All)
            {
                _look.AddItem(look.Title);
                looksHelp += (looksHelp.Length > 0 ? "\n" : "") + look.Title + ": " + look.Blurb;
            }
            _look.TooltipText = looksHelp;
            _look.ItemSelected += index =>
            {
                _settings.Look = Looks.All[(int)index].Name;
                Commit();
            };
            _audio?.WireOption(_look);
            grid.AddChild(_look);

            _shadows = AddToggle(grid, "Shadows", on => { _settings.Shadows = on; });
            _antiAliasing = AddToggle(grid, "Anti-aliasing", on => { _settings.AntiAliasing = on; });

            grid.AddChild(RowLabel("Camera pan speed"));
            HBoxContainer panRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
            panRow.AddThemeConstantOverride("separation", 6);
            _panSpeed = new HSlider
            {
                MinValue = 0.25, MaxValue = 3.0, Step = 0.25,
                CustomMinimumSize = new Vector2(120, 20),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            };
            _panValue = new Label { CustomMinimumSize = new Vector2(34, 0), HorizontalAlignment = HorizontalAlignment.Right };
            _panValue.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            _panSpeed.ValueChanged += value =>
            {
                _settings.PanSpeed = (float)value;
                _panValue.Text = value.ToString("0.00") + "x";
                Commit();
            };
            _audio?.WireSlider(_panSpeed);
            panRow.AddChild(_panSpeed);
            panRow.AddChild(_panValue);
            grid.AddChild(panRow);

            grid.AddChild(RowLabel("Music"));
            HBoxContainer musicRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
            musicRow.AddThemeConstantOverride("separation", 6);
            _music = new HSlider
            {
                MinValue = 0, MaxValue = 100, Step = 5,
                CustomMinimumSize = new Vector2(120, 20),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            };
            _musicValue = new Label { CustomMinimumSize = new Vector2(34, 0), HorizontalAlignment = HorizontalAlignment.Right };
            _musicValue.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            _music.ValueChanged += value =>
            {
                _settings.MusicVolume = (float)value / 100f;
                _musicValue.Text = value <= 0 ? "off" : value.ToString("0") + "%";
                Commit();
            };
            // (No tick sound on this one: it would play over the very thing being judged.)
            musicRow.AddChild(_music);
            musicRow.AddChild(_musicValue);
            grid.AddChild(musicRow);

            _help = AddToggle(grid, "Show controls", on => { _settings.ShowKeyHelp = on; });
            _deaths = AddToggle(grid, "Show the fallen", on => { _settings.ShowDeathMarks = on; });
            _blood = AddToggle(grid, "Blood and gore", on => { _settings.Blood = on; });
            _heavyGore = AddToggle(grid, "Heavy gore", on => { _settings.HeavyGore = on; });
            _heavyGore.TooltipText = "Heads and limbs come off, stumps bleed, and there is more blood all round.\nNeeds \"Blood and gore\" on.";

            _embeddedNote = new Label
            {
                Text = "Fullscreen does nothing while the game runs inside the editor's Game tab.\nTurn off \"Embed Game on Next Play\" there, or run the game on its own.",
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(300, 0),
                Visible = false,
            };
            _embeddedNote.AddThemeFontSizeOverride("font_size", StoneTheme.FontSmall);
            _embeddedNote.AddThemeColorOverride("font_color", new Color(1f, 0.8f, 0.4f));
            column.AddChild(_embeddedNote);

            column.AddChild(new HSeparator());

            // A new generated match: how many players, and go.
            HBoxContainer generate = new HBoxContainer();
            generate.AddThemeConstantOverride("separation", 8);
            column.AddChild(generate);
            generate.AddChild(RowLabel("New map"));
            OptionButton style = new OptionButton { CustomMinimumSize = new Vector2(104, 0), TooltipText = "Open country: scattered rock and woods.\nDeep forest: woods edge to edge, towns in clearings, narrow roads between them.\nThe grove: one great clearing in the woods, with a ring of trees round its middle." };
            style.AddItem("Open country");
            style.AddItem("Deep forest");
            style.AddItem("The grove");
            _audio?.WireOption(style);
            generate.AddChild(style);
            SpinBox players = new SpinBox
            {
                MinValue = MapGenerator.MinPlayers, MaxValue = MapGenerator.MaxPlayers, Step = 1, Value = 3,
                CustomMinimumSize = new Vector2(64, 0),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                TooltipText = "Players",
            };
            generate.AddChild(players);
            Button start = new Button { Text = "Generate" };
            StoneTheme.ApplyButtonTint(start, StoneTheme.ButtonTint.Blue);
            start.Pressed += () => GenerateRequested?.Invoke((int)players.Value, (MapStyle)Mathf.Clamp(style.Selected, 0, 2));
            _audio?.WireButton(start, confirm: true);
            generate.AddChild(start);

            column.AddChild(new HSeparator());

            HBoxContainer buttons = new HBoxContainer();
            buttons.AddThemeConstantOverride("separation", 8);
            column.AddChild(buttons);

            _resume = new Button { Text = "Resume", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            StoneTheme.ApplyButtonTint(_resume, StoneTheme.ButtonTint.Green);
            _resume.Pressed += Close;
            _audio?.WireButton(_resume);
            buttons.AddChild(_resume);

            Button mainMenu = new Button { Text = "Main menu", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            mainMenu.Pressed += () => MainMenuRequested?.Invoke();
            _audio?.WireButton(mainMenu);
            buttons.AddChild(mainMenu);

            Button quit = new Button { Text = "Quit game", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            StoneTheme.ApplyButtonTint(quit, StoneTheme.ButtonTint.Red);
            quit.Pressed += () => GetTree().Quit();
            _audio?.WireButton(quit);
            buttons.AddChild(quit);

            SyncFromSettings();
        }

        private static Label RowLabel(string text)
        {
            return new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        }

        private CheckButton AddToggle(GridContainer grid, string text, Action<bool> set)
        {
            grid.AddChild(RowLabel(text));
            // Not focusable, so no stray focus box round the switch; it is a mouse control.
            CheckButton toggle = new CheckButton { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd, FocusMode = Control.FocusModeEnum.None };
            toggle.Toggled += on =>
            {
                set(on);
                Commit();
            };
            _audio?.WireToggle(toggle);
            grid.AddChild(toggle);
            return toggle;
        }

        /// <summary>Apply, save and tell the rest of the view.</summary>
        private void Commit()
        {
            _settings.ApplyDisplay();
            _settings.Save();
            Changed?.Invoke();
        }

        /// <summary>Makes the controls show the current settings without firing their change handlers.</summary>
        public void SyncFromSettings()
        {
            _fullscreen.SetPressedNoSignal(_settings.Fullscreen);
            _vsync.SetPressedNoSignal(_settings.VSync);
            _help.SetPressedNoSignal(_settings.ShowKeyHelp);
            _deaths.SetPressedNoSignal(_settings.ShowDeathMarks);
            _blood.SetPressedNoSignal(_settings.Blood);
            _heavyGore.SetPressedNoSignal(_settings.HeavyGore);
            _shadows.SetPressedNoSignal(_settings.Shadows);
            _antiAliasing.SetPressedNoSignal(_settings.AntiAliasing);
            int index = Array.IndexOf(GameSettings.FpsChoices, _settings.MaxFps);
            _maxFps.Select(index < 0 ? 0 : index);
            _look.Select(Looks.IndexOf(_settings.Look));
            _panSpeed.SetValueNoSignal(_settings.PanSpeed);
            _panValue.Text = _settings.PanSpeed.ToString("0.00") + "x";
            int music = Mathf.RoundToInt(_settings.MusicVolume * 100f);
            _music.SetValueNoSignal(music);
            _musicValue.Text = music <= 0 ? "off" : music + "%";
            _embeddedNote.Visible = GameSettings.WindowIsEmbedded;
        }

        public void Open()
        {
            SyncFromSettings();
            _root.Visible = true;
            _audio?.PlayMenuOpen();
            _resume.GrabFocus();
        }

        public void Close()
        {
            if (!_root.Visible) return;
            _root.Visible = false;
            _audio?.PlayMenuClose();
            Closed?.Invoke();
        }
    }
}
