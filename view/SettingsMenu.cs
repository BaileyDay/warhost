using System;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// The settings panel. Edits a <see cref="GameSettings"/>, applies and saves every
    /// change at once, and raises <see cref="Changed"/> so the rest of the view can
    /// follow. The game is paused by Main while this is open.
    /// </summary>
    public partial class SettingsMenu : CanvasLayer
    {
        public event Action? Changed;
        public event Action? Closed;
        /// <summary>The player asked for a newly generated map for this many players.</summary>
        public event Action<int>? GenerateRequested;

        private GameSettings _settings = null!;
        private Control _root = null!;
        private CheckButton _fullscreen = null!, _vsync = null!, _debug = null!, _help = null!, _deaths = null!;
        private CheckButton _shadows = null!, _antiAliasing = null!, _blood = null!;
        private OptionButton _maxFps = null!;
        private HSlider _panSpeed = null!;
        private Label _panValue = null!;
        private Label _embeddedNote = null!;
        private Button _resume = null!;

        public bool IsOpen { get { return _root.Visible; } }

        public void Build(GameSettings settings)
        {
            _settings = settings;
            Layer = 10;

            _root = new Control { Name = "Root", Visible = false };
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(_root);

            // Dims the game and swallows clicks, so nothing behind the menu gets ordered about.
            ColorRect dim = new ColorRect { Color = new Color(0f, 0f, 0f, 0.5f), MouseFilter = Control.MouseFilterEnum.Stop };
            dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(dim);

            CenterContainer centre = new CenterContainer();
            centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(centre);

            PanelContainer panel = new PanelContainer { CustomMinimumSize = new Vector2(420, 0) };
            centre.AddChild(panel);

            MarginContainer margin = new MarginContainer();
            foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
                margin.AddThemeConstantOverride(side, 20);
            panel.AddChild(margin);

            VBoxContainer column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 12);
            margin.AddChild(column);

            Label title = new Label { Text = "Settings" };
            title.AddThemeFontSizeOverride("font_size", 22);
            column.AddChild(title);
            column.AddChild(new HSeparator());

            GridContainer grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 24);
            grid.AddThemeConstantOverride("v_separation", 10);
            column.AddChild(grid);

            _fullscreen = AddToggle(grid, "Fullscreen (F11)", on => { _settings.Fullscreen = on; });
            _vsync = AddToggle(grid, "VSync", on => { _settings.VSync = on; });

            grid.AddChild(RowLabel("Max FPS"));
            _maxFps = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
            foreach (int fps in GameSettings.FpsChoices) _maxFps.AddItem(fps == 0 ? "Unlimited" : fps.ToString());
            _maxFps.ItemSelected += index =>
            {
                _settings.MaxFps = GameSettings.FpsChoices[(int)index];
                Commit();
            };
            grid.AddChild(_maxFps);

            _shadows = AddToggle(grid, "Shadows", on => { _settings.Shadows = on; });
            _antiAliasing = AddToggle(grid, "Anti-aliasing", on => { _settings.AntiAliasing = on; });

            grid.AddChild(RowLabel("Camera pan speed"));
            HBoxContainer panRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
            _panSpeed = new HSlider { MinValue = 0.25, MaxValue = 3.0, Step = 0.25, CustomMinimumSize = new Vector2(150, 0) };
            _panValue = new Label { CustomMinimumSize = new Vector2(44, 0), HorizontalAlignment = HorizontalAlignment.Right };
            _panSpeed.ValueChanged += value =>
            {
                _settings.PanSpeed = (float)value;
                _panValue.Text = value.ToString("0.00") + "x";
                Commit();
            };
            panRow.AddChild(_panSpeed);
            panRow.AddChild(_panValue);
            grid.AddChild(panRow);

            _debug = AddToggle(grid, "Show debug overlay", on => { _settings.ShowDebugOverlay = on; });
            _help = AddToggle(grid, "Show key help", on => { _settings.ShowKeyHelp = on; });
            _deaths = AddToggle(grid, "Show the fallen", on => { _settings.ShowDeathMarks = on; });
            _blood = AddToggle(grid, "Blood", on => { _settings.Blood = on; });

            _embeddedNote = new Label
            {
                Text = "Fullscreen does nothing while the game runs inside the editor's Game tab.\nTurn off \"Embed Game on Next Play\" there, or run the game on its own.",
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(380, 0),
                Visible = false,
            };
            _embeddedNote.AddThemeFontSizeOverride("font_size", 12);
            _embeddedNote.AddThemeColorOverride("font_color", new Color(1f, 0.8f, 0.4f));
            column.AddChild(_embeddedNote);

            column.AddChild(new HSeparator());

            // A new generated match: how many players, and go.
            HBoxContainer generate = new HBoxContainer();
            generate.AddThemeConstantOverride("separation", 12);
            column.AddChild(generate);
            generate.AddChild(RowLabel("Generated map, players"));
            SpinBox players = new SpinBox
            {
                MinValue = MapGenerator.MinPlayers, MaxValue = MapGenerator.MaxPlayers, Step = 1, Value = 3,
                CustomMinimumSize = new Vector2(90, 0),
            };
            generate.AddChild(players);
            Button start = new Button { Text = "Generate  (G)" };
            start.Pressed += () => GenerateRequested?.Invoke((int)players.Value);
            generate.AddChild(start);

            column.AddChild(new HSeparator());

            HBoxContainer buttons = new HBoxContainer();
            buttons.AddThemeConstantOverride("separation", 12);
            column.AddChild(buttons);

            _resume = new Button { Text = "Resume (Esc)", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _resume.Pressed += Close;
            buttons.AddChild(_resume);

            Button quit = new Button { Text = "Quit game", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            quit.Pressed += () => GetTree().Quit();
            buttons.AddChild(quit);

            SyncFromSettings();
        }

        private static Label RowLabel(string text)
        {
            return new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        }

        private CheckButton AddToggle(GridContainer grid, string text, Action<bool> set)
        {
            grid.AddChild(RowLabel(text));
            CheckButton toggle = new CheckButton { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
            toggle.Toggled += on =>
            {
                set(on);
                Commit();
            };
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
            _debug.SetPressedNoSignal(_settings.ShowDebugOverlay);
            _help.SetPressedNoSignal(_settings.ShowKeyHelp);
            _deaths.SetPressedNoSignal(_settings.ShowDeathMarks);
            _blood.SetPressedNoSignal(_settings.Blood);
            _shadows.SetPressedNoSignal(_settings.Shadows);
            _antiAliasing.SetPressedNoSignal(_settings.AntiAliasing);
            int index = Array.IndexOf(GameSettings.FpsChoices, _settings.MaxFps);
            _maxFps.Select(index < 0 ? 0 : index);
            _panSpeed.SetValueNoSignal(_settings.PanSpeed);
            _panValue.Text = _settings.PanSpeed.ToString("0.00") + "x";
            _embeddedNote.Visible = GameSettings.WindowIsEmbedded;
        }

        public void Open()
        {
            SyncFromSettings();
            _root.Visible = true;
            _resume.GrabFocus();
        }

        public void Close()
        {
            if (!_root.Visible) return;
            _root.Visible = false;
            Closed?.Invoke();
        }
    }
}
