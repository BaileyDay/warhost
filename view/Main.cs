using System.Diagnostics;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// The sandbox. Owns the simulation, steps it at a fixed 20 Hz, draws it, and turns
    /// mouse and keyboard input into Commands. This class never changes sim state
    /// directly: every order goes through <see cref="Simulation.Enqueue"/>.
    /// </summary>
    public partial class Main : Node3D
    {
        // F1 to F8 load the first eight. F12 loads benchmark_10k. K loads archers_demo.
        private static readonly string[] ScenarioFiles =
        {
            "war", "battlefield", "sandbox", "line_vs_column", "head_on", "flank", "chokepoint", "long_war", "benchmark_10k", "archers_demo",
        };
        /// <summary>In a match with towns, the side the person plays. The computer plays the rest.</summary>
        private const int HumanTeam = 0;
        private const int TrainBatch = 25;
        private const string ReplayFolder = "user://replays";
        private const string ReplayFile = ReplayFolder + "/last.json";
        private const int MaxTicksPerFrame = 8;

        private SimConfig _config = null!;
        private Simulation _sim = null!;
        private int _scenarioIndex;
        /// <summary>The recipe of the generated map being played, or null when the scenario came from a file.</summary>
        private MapGenOptions? _generated;
        private int _generatePlayers = 3;
        private MapStyle _generateStyle = MapStyle.Open;
        private string[] _generateFactions = { "human", "orc", "elf" };
        private MainMenu _mainMenu = null!;
        private CanvasLayer _hud = null!;
        /// <summary>The battle behind the main menu: the computer plays every side, and nobody is in command.</summary>
        private bool _backdrop;
        private string _scenarioDescription = "";
        private string[] _teamLabel = System.Array.Empty<string>();      // "Humans", "Orcs", ... per team

        // Replays. Every session is recorded as it goes; F9 writes it out, F10 plays the last one.
        private string _simJson = "", _unitsJson = "";
        private ulong _dataFingerprint;
        private FormationStyle _styleInFiles;
        private ReplayRecorder _recorder = new ReplayRecorder();
        private Replay? _playing;               // not null while a replay is being played back
        private ReplayChecker? _checker;
        private string _notice = "";            // one-line message shown in the overlay for a few seconds
        private double _noticeSeconds;

        private double _accumulator;
        private bool _paused;
        private int _speed = 1;

        private CameraRig _rig = null!;
        private TerrainLayer _terrain = null!;
        private SceneryLayer _scenery = null!;
        private SoldierLayer _soldiers = null!;
        private BloodLayer _blood = null!;
        private GoreLayer _gore = null!;
        private ArrowLayer _arrows = null!;
        private RagdollLayer _ragdolls = null!;
        private BuildingLayer _buildings = null!;
        private AiDirector? _ai;

        // The town panel: gold, and the few things a town can be told to do.
        private PanelContainer _townPanel = null!;
        private Label _factionLabel = null!, _goldLabel = null!, _incomeLabel = null!, _minesLabel = null!, _armyLabel = null!;
        private Label _barracksLabel = null!, _queueLabel = null!;
        private Control _resourceRow = null!;
        private Control _bannerPanel = null!;
        private Label _banner = null!, _bannerNote = null!;
        private Button _buildButton = null!, _trainButton = null!, _trainArchersButton = null!, _autoButton = null!, _rallyButton = null!, _homeButton = null!;
        private bool _autoButtonStyledOn;
        private RegimentOverlay _regimentLayer = null!;
        private Label _overlay = null!;
        /// <summary>The developer read-out. Off unless asked for with the ` key; never saved.</summary>
        private bool _showDebug;
        private Control _helpPanel = null!;
        private Label _status = null!;
        private UnitCard _unitCard = null!;
        private long _pickedHp;
        private int _pickedUnit = -1, _pickedGroups, _pickedKinds;
        private int[] _pickedByUnit = System.Array.Empty<int>();
        private GameSettings _settings = null!;
        private SettingsMenu _menu = null!;
        private UiAudio _uiAudio = null!;
        private MusicPlayer _music = null!;
        private BattleAudio _battleAudio = null!;

        // Input state.
        private int _activeTeam;
        // What is selected is soldiers, not regiments: any of yours, picked with the mouse.
        private bool[] _picked = System.Array.Empty<bool>();
        private int _pickedCount;
        /// <summary>Per regiment: every one of its soldiers is picked. Drives the outline and the route line.</summary>
        private bool[] _selected = System.Array.Empty<bool>();
        private int[] _pickedIn = System.Array.Empty<int>();
        /// <summary>Per soldier: the control group it was put in with Ctrl + a number, or 0.</summary>
        private byte[] _groupOf = System.Array.Empty<byte>();
        private int _lastGroupKey;
        private ulong _lastGroupKeyMs, _lastClickMs;
        private Vector2 _lastClickScreen;
        private readonly int[] _sequence = new int[Simulation.MaxTeams];
        private bool _leftDown, _dragging, _panning;
        private Vector2 _dragStartScreen;
        private Vector2 _mouseScreen;       // last position reported by a mouse event

        // Tick timing for the overlay.
        private readonly Stopwatch _watch = new Stopwatch();
        private readonly double[] _tickMs = new double[100];
        private int _tickSamples;

        public override void _Ready()
        {
            _simJson = ReadText("res://data/sim.json");
            _unitsJson = ReadText("res://data/units.json");
            _config = JsonLoader.LoadConfig(_simJson, _unitsJson);
            _styleInFiles = _config.FormationStyle;
            _settings = GameSettings.Load();
            _settings.ApplyDisplay();

            _terrain = new TerrainLayer { Name = "Terrain" };
            _scenery = new SceneryLayer { Name = "Scenery" };
            _soldiers = new SoldierLayer { Name = "Soldiers" };
            _blood = new BloodLayer { Name = "Blood" };
            _gore = new GoreLayer { Name = "Gore" };
            _arrows = new ArrowLayer { Name = "Arrows" };
            _ragdolls = new RagdollLayer { Name = "Ragdolls" };
            _buildings = new BuildingLayer { Name = "Buildings" };
            _rig = new CameraRig { Name = "CameraRig" };
            AddChild(_terrain);
            AddChild(_scenery);
            AddChild(_buildings);
            AddChild(_blood);
            AddChild(_gore);
            AddChild(_arrows);
            AddChild(_ragdolls);
            AddChild(_soldiers);
            AddChild(_rig);
            _soldiers.Ragdolls = _ragdolls;

            _uiAudio = new UiAudio { Name = "UiAudio" };
            AddChild(_uiAudio);
            _music = new MusicPlayer { Name = "MusicPlayer" };
            AddChild(_music);
            _battleAudio = new BattleAudio { Name = "BattleAudio" };
            AddChild(_battleAudio);

            CanvasLayer hud = new CanvasLayer { Name = "Hud" };
            AddChild(hud);
            _hud = hud;
            _regimentLayer = new RegimentOverlay { Name = "Regiments", MouseFilter = Control.MouseFilterEnum.Ignore };
            hud.AddChild(_regimentLayer);
            _regimentLayer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _regimentLayer.Camera = _rig.Camera;

            // Developer read-out: plain small print under the resource row, deliberately not stone.
            _overlay = MakeHudLabel(hud, new Vector2(12, 44));

            // Bottom left, stacked: the card for whoever is picked, and under it the
            // controls reminder (keys and mouse buttons as pictures). Either can be
            // hidden and the other settles to the corner.
            VBoxContainer corner = new VBoxContainer { Name = "BottomLeft", MouseFilter = Control.MouseFilterEnum.Ignore };
            corner.AddThemeConstantOverride("separation", 6);
            hud.AddChild(corner);
            corner.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft, Control.LayoutPresetMode.Minsize, 8);
            corner.GrowVertical = Control.GrowDirection.Begin;

            _unitCard = new UnitCard { SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
            _unitCard.Build();
            corner.AddChild(_unitCard);

            _helpPanel = KeyHints.Build();
            _helpPanel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            corner.AddChild(_helpPanel);

            // What the player needs telling, top centre: paused, running fast, "replay saved".
            _status = new Label { Name = "Status", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            StoneTheme.Dress(_status);
            _status.AddThemeFontSizeOverride("font_size", 13);
            _status.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            _status.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.05f, 0.04f, 0.9f));
            _status.AddThemeConstantOverride("outline_size", 4);
            hud.AddChild(_status);
            // Below the resource row, which a long line would otherwise run into.
            _status.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, 42);
            _status.GrowHorizontal = Control.GrowDirection.Both;

            // Not focusable, so Space and Enter keep meaning "pause", never "press this".
            Button settingsButton = StoneTheme.IconButton("Icon_PictoIcon_Setting1.png");
            settingsButton.TooltipText = "Settings (Esc)";
            StoneTheme.Dress(settingsButton);
            hud.AddChild(settingsButton);
            settingsButton.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight, Control.LayoutPresetMode.Minsize, 10);
            settingsButton.GrowHorizontal = Control.GrowDirection.Begin;
            settingsButton.Pressed += ToggleMenu;
            _uiAudio.WireButton(settingsButton);

            BuildTownPanel(hud);

            _menu = new SettingsMenu { Name = "SettingsMenu" };
            AddChild(_menu);
            _menu.Build(_settings, _uiAudio);
            _menu.Changed += ApplySettings;
            _menu.GenerateRequested += (players, style) =>
            {
                _menu.Close();
                _generateStyle = style;
                LeaveMainMenu();
                StartGenerated(players);
            };
            _menu.MainMenuRequested += () =>
            {
                _menu.Close();
                ShowMainMenu();
            };

            _mainMenu = new MainMenu { Name = "MainMenu" };
            AddChild(_mainMenu);
            _mainMenu.Build(_uiAudio);
            _mainMenu.SettingsRequested += ToggleMenu;
            _mainMenu.StartRequested += recipe =>
            {
                _generateStyle = recipe.Style;
                _generateFactions = recipe.Factions;
                LeaveMainMenu();
                StartGenerated(recipe.Players, recipe.Seed);
            };
            ApplySettings();

            // The game opens on the main menu, with a battle running behind it.
            // (Unless it was started to take pictures: see TownShots.)
            string world = "", shots = "", cardShot = "", ragdollShots = "";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--world=")) world = argument.Substring("--world=".Length);
                if (argument.StartsWith("--town-shots=")) shots = argument.Substring("--town-shots=".Length);
                if (argument.StartsWith("--card-shot=")) cardShot = argument.Substring("--card-shot=".Length);
                if (argument.StartsWith("--ragdoll-shots=")) ragdollShots = argument.Substring("--ragdoll-shots=".Length);
            }
            if (world.Length > 0 && MapGenerator.TryParseDescriptor(world, out MapGenOptions asked))
            {
                _generateStyle = asked.Style;
                _generateFactions = asked.Factions;
                _mainMenu.Close();
                _music.PlayMatchMusic();
                StartGenerated(asked.Players, asked.Seed);
                if (shots.Length > 0) TownShots(shots);
                else if (cardShot.Length > 0) CardShot(cardShot);
                else if (ragdollShots.Length > 0) RagdollShots(ragdollShots);
                return;
            }
            ShowMainMenu();

            // It arrives from the studio card, which ends on black: come up out of black to meet it.
            CanvasLayer curtainLayer = new CanvasLayer { Name = "Curtain", Layer = 50 };
            AddChild(curtainLayer);
            ColorRect curtain = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
            curtain.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            curtainLayer.AddChild(curtain);
            Tween rise = CreateTween();
            rise.TweenInterval(0.15);       // let the first frames settle after loading
            rise.TweenProperty(curtain, "color:a", 0.0f, 0.7f).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
            rise.Finished += curtainLayer.QueueFree;
        }

        /// <summary>Pushes the non-display settings into the view. Display ones apply themselves.</summary>
        private void ApplySettings()
        {
            _overlay.Visible = _showDebug;
            _helpPanel.Visible = _settings.ShowKeyHelp;
            _music.SetVolume(_settings.MusicVolume);
            _soldiers.ShowDeathMarks = _settings.ShowDeathMarks;
            _ragdolls.ShowDeathMarks = _settings.ShowDeathMarks;
            _blood.Enabled = _settings.Blood;
            _gore.Enabled = _settings.Blood;
            _gore.ShowSettled = _settings.ShowDeathMarks;
            _terrain.Sun.ShadowEnabled = _settings.Shadows;
            GetViewport().Msaa3D = _settings.AntiAliasing ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled;
        }

        private void AddCombatCameraShake()
        {
            if (!_settings.Blood || _rig.Distance > 180f) return;
            int nearby = 0;
            Vector3 focus = _rig.Focus;
            const float RadiusSq = 48f * 48f;

            var hx = _sim.HitX; var hy = _sim.HitY;
            for (int h = 0; h < _sim.HitCount; h++)
            {
                float dx = FixView.ToFloat(hx[h]) - focus.X;
                float dz = FixView.ToFloat(hy[h]) - focus.Z;
                if (dx * dx + dz * dz < RadiusSq) nearby++;
            }
            var dxSpan = _sim.DeathX; var dySpan = _sim.DeathY;
            for (int d = 0; d < _sim.DeathCount; d++)
            {
                float dx = FixView.ToFloat(dxSpan[d]) - focus.X;
                float dz = FixView.ToFloat(dySpan[d]) - focus.Z;
                if (dx * dx + dz * dz < RadiusSq) nearby += 4;
            }

            if (nearby < 6) return;
            float zoomScale = Mathf.Clamp(70f / _rig.Distance, 0.25f, 1.35f);
            float trauma = Mathf.Clamp((nearby - 5) * 0.0085f * zoomScale, 0f, 0.32f);
            _rig.AddTrauma(trauma);
        }

        private void ToggleMenu()
        {
            if (_menu.IsOpen)
            {
                _menu.Close();
                return;
            }
            // Drop any half-finished drag: the menu will swallow the mouse release.
            _leftDown = false;
            _dragging = false;
            _panning = false;
            _menu.Open();
        }

        private void ToggleFullscreen()
        {
            _settings.Fullscreen = !_settings.Fullscreen;
            _settings.ApplyDisplay();
            _settings.Save();
            _menu.SyncFromSettings();
        }

        private static Label MakeHudLabel(CanvasLayer hud, Vector2 position)
        {
            Label label = new Label { Position = position };
            label.AddThemeFontSizeOverride("font_size", 11);
            label.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.9f));
            label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.9f));
            label.AddThemeConstantOverride("shadow_offset_x", 1);
            label.AddThemeConstantOverride("shadow_offset_y", 1);
            label.MouseFilter = Control.MouseFilterEnum.Ignore;
            hud.AddChild(label);
            return label;
        }

        private static string ReadText(string path)
        {
            using FileAccess? file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file == null) throw new System.IO.FileNotFoundException("Cannot open " + path + ": " + FileAccess.GetOpenError());
            return file.GetAsText();
        }

        /// <summary>
        /// For checking the HUD with soldiers picked: started with
        /// `-- --world=generated:3:5 --card-shot=FILE`, the game picks every soldier of
        /// yours, saves a picture and quits.
        /// </summary>
        private async void CardShot(string file)
        {
            _paused = true;
            for (int i = 0; i < _sim.HighWater; i++) _picked[i] = _sim.Alive[i] && _sim.Team[i] == _activeTeam;
            await ToSignal(GetTree().CreateTimer(1.2), SceneTreeTimer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(file);
            GD.Print("Saved ", file);
            GetTree().Quit();
        }

        /// <summary>
        /// For checking the ragdolls without waiting for a battle: started with
        /// `-- --world=generated:3:5 --ragdoll-shots=FOLDER`, the game stands one ragdoll of
        /// every soldier model in a row on open ground, knocks them over, saves pictures
        /// from the first moment (still whole, to see the pieces line up) to at rest, and quits.
        /// </summary>
        private async void RagdollShots(string folder)
        {
            _hud.Visible = false;
            _paused = true;
            TeamState info = _sim.TeamInfo(_activeTeam);
            Vector3 town = FixView.ToGround(info.TownX, info.TownY);
            Vector3 middle = new Vector3(_sim.Map.Width * _sim.Map.CellSizeUnits * 0.5f, 0f, _sim.Map.Height * _sim.Map.CellSizeUnits * 0.5f);
            Vector3 at = town + (middle - town).Normalized() * 60f;
            _rig.Focus = at;
            _rig.Distance = 13f;
            await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);

            // Twice over, so the second lot use bodies the first lot have finished with.
            int models = _soldiers.UnitMeshes.Length;
            for (int round = 0; round < 2; round++)
            {
                // Time all but stopped, so the first picture shows them as they stood.
                Engine.TimeScale = 0.001;
                _rig.Distance = 13f;
                for (int m = 0; m < models; m++)
                {
                    Vector3 feet = at + new Vector3((m - (models - 1) * 0.5f) * 1.9f, 0f, round * 2.5f);
                    _ragdolls.TrySpawn(m, m % 3, feet, new Vector3(0.3f, 0f, -1f), new Vector3(0.35f, 0f, 1f), _rig.Focus, _rig.Distance, 0.5f * (m % 2), 0f, m);
                }
                float[] waits = { 0.3f, 0.35f, 0.35f, 0.6f, 4.5f };
                for (int shot = 0; shot < waits.Length; shot++)
                {
                    await ToSignal(GetTree().CreateTimer(waits[shot], true, false, true), SceneTreeTimer.SignalName.Timeout);
                    await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                    string file = folder.TrimEnd('/') + "/ragdolls_" + round + "_" + shot + ".png";
                    GetViewport().GetTexture().GetImage().SavePng(file);
                    GD.Print("Saved ", file);
                    Engine.TimeScale = 1.0;
                    if (shot == 0) _rig.Distance = 30f;
                }
            }
            GetTree().Quit();
        }

        /// <summary>
        /// For checking how towns look without playing to them: started with
        /// `-- --world=generated:3:5:forest --town-shots=FOLDER`, the game looks at each
        /// side's town in turn, saves a picture of each into the folder, and quits.
        /// </summary>
        private async void TownShots(string folder)
        {
            _hud.Visible = false;
            _paused = true;
            for (int team = 0; team < _sim.TeamCount; team++)
            {
                TeamState info = _sim.TeamInfo(team);
                if (!info.HasTown) continue;
                _rig.Focus = FixView.ToGround(info.TownX, info.TownY);
                _rig.Distance = 105f;
                await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
                await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                string file = folder.TrimEnd('/') + "/town_" + team + "_" + _config.Units[info.UnitType].Name + ".png";
                GetViewport().GetTexture().GetImage().SavePng(file);
                GD.Print("Saved ", file);
            }
            GetTree().Quit();
        }

        /// <summary>
        /// Opens the main menu over a battle of its own: a small forest map with the
        /// computer playing every side, the HUD put away and the camera turning slowly.
        /// </summary>
        private void ShowMainMenu()
        {
            _backdrop = true;
            _hud.Visible = false;
            ulong seed = (((ulong)GD.Randi() << 16) ^ GD.Randi()) | 1UL;
            LoadScenario(_scenarioIndex, null, new MapGenOptions { Players = 3, Seed = seed, Style = MapStyle.Forest });
            _speed = 1;
            _paused = false;
            _mainMenu.Open();
            _music.PlayMenuTheme();
        }

        private void LeaveMainMenu()
        {
            _backdrop = false;
            _hud.Visible = true;
            _mainMenu.Close();
            _music.PlayMatchMusic();
        }

        /// <summary>
        /// Starts a generated map for this many players: with the seed given, or with one
        /// nobody has seen before.
        /// </summary>
        private void StartGenerated(int players, ulong? chosenSeed = null)
        {
            _generatePlayers = Mathf.Clamp(players, MapGenerator.MinPlayers, MapGenerator.MaxPlayers);
            // Picking the seed is the one random thing here, and it is the view's to pick:
            // from then on the seed is the whole recipe, and it is what a replay stores.
            ulong seed = chosenSeed ?? (((ulong)GD.Randi() << 16) ^ GD.Randi());
            LoadScenario(_scenarioIndex, null,
                new MapGenOptions { Players = _generatePlayers, Seed = seed, Style = _generateStyle, Factions = _generateFactions });
            Notice((_generateStyle == MapStyle.Forest ? "Deep forest" : "Open country") + ", " + _generatePlayers + " players.  Seed " + seed);
            if (_showDebug) GD.Print("New " + (_generateStyle == MapStyle.Forest ? "deep forest" : "map") + " for " + _generatePlayers + " players, " + _sim.Map.Width * _sim.Map.CellSizeUnits + " m across (seed " + seed
                + "). G makes another. The kind of map and the number of players are set in Settings.");
        }

        /// <summary>Starts the current scenario again, generated or not.</summary>
        private void Restart()
        {
            LoadScenario(_scenarioIndex, null, _generated);
        }

        private void LoadScenario(int index, Replay? replay = null, MapGenOptions? generated = null)
        {
            _scenarioIndex = index;
            _generated = generated;
            string scenarioJson;
            ScenarioDef scenario;
            if (generated != null)
            {
                // A generated map has no file. Its name is its recipe, and stands in for the file's text.
                scenarioJson = MapGenerator.Describe(generated);
                scenario = MapGenerator.Generate(generated, _config);
            }
            else
            {
                scenarioJson = ReadText("res://data/scenarios/" + ScenarioFiles[index] + ".json");
                scenario = JsonLoader.LoadScenario(scenarioJson);
            }
            // Normally the same fingerprint the headless runner computes. If the formation
            // style has been flipped in the game (F), it no longer matches the files, and a
            // replay recorded now must not be mistaken for one made with them.
            _dataFingerprint = _config.FormationStyle == _styleInFiles
                ? Replay.Fingerprint(_simJson, _unitsJson, scenarioJson)
                : Replay.Fingerprint(_simJson, _unitsJson, scenarioJson, _config.FormationStyle.ToString());
            _scenarioDescription = scenario.Description;
            _sim = new Simulation(_config, scenario);
            // The computer plays every side marked for it except the person's. A replay
            // needs none: the computer's orders are already in the recording.
            _ai = replay == null && scenario.Towns.Length > 0 ? new AiDirector(scenario, _backdrop ? -1 : HumanTeam) : null;
            _recorder = new ReplayRecorder();
            _playing = replay;
            _checker = null;
            if (replay != null)
            {
                // Hand the simulation every recorded order up front. Each carries the tick it runs on.
                replay.QueueInto(_sim);
                _checker = new ReplayChecker(replay);
            }

            // Name each side after its faction when all its regiments are of one, else by colour.
            _teamLabel = new string[_sim.TeamCount];
            for (int t = 0; t < _sim.TeamCount; t++) _teamLabel[t] = TeamColors.Name[t];
            bool[] named = new bool[_sim.TeamCount];
            var starting = _sim.Regiments;
            for (int r = 0; r < starting.Length; r++)
            {
                int t = starting[r].Team;
                string faction = _config.Units[starting[r].UnitType].Faction;
                if (!named[t]) { _teamLabel[t] = faction; named[t] = true; }
                else if (_teamLabel[t] != faction) _teamLabel[t] = TeamColors.Name[t];
            }
            // With more players than factions, two sides share a name: tell them apart by colour.
            bool shared = false;
            for (int a = 0; a < _teamLabel.Length; a++)
            {
                for (int b = a + 1; b < _teamLabel.Length; b++) shared |= _teamLabel[a] == _teamLabel[b];
            }
            if (shared)
            {
                for (int t = 0; t < _teamLabel.Length; t++)
                {
                    if (_teamLabel[t] != TeamColors.Name[t]) _teamLabel[t] = TeamColors.Name[t] + " " + _teamLabel[t];
                }
            }

            _selected = new bool[_config.RegimentCapacity];
            _pickedIn = new int[_config.RegimentCapacity];
            _picked = new bool[_sim.Capacity];
            _groupOf = new byte[_sim.Capacity];
            _pickedCount = 0;
            _activeTeam = 0;
            _accumulator = 0;
            _tickSamples = 0;
            System.Array.Clear(_sequence, 0, _sequence.Length);
            // Scripted scenarios start paused so the setup can be seen first.
            _paused = scenario.Orders.Length > 0 && replay == null;

            _terrain.SetMap(_sim);
            _scenery.Build(_sim.Map);
            float mapWidth = _sim.Map.Width * _sim.Map.CellSizeUnits, mapHeight = _sim.Map.Height * _sim.Map.CellSizeUnits;
            _soldiers.Build(_sim.TeamCount, mapWidth, mapHeight);
            _blood.Build(mapWidth, mapHeight);
            _gore.Build(mapWidth, mapHeight);
            _arrows.Build(mapWidth, mapHeight);
            _ragdolls.Build(_soldiers.UnitMeshes, mapWidth, mapHeight);
            _buildings.Build(_sim);
            _battleAudio.Reset(_sim);
            _townPanel.Visible = _sim.TeamInfo(HumanTeam).HasTown;
            _resourceRow.Visible = _townPanel.Visible;
            _overlay.Position = new Vector2(12, _resourceRow.Visible ? 44 : 10);
            _regimentLayer.Sim = _sim;
            _regimentLayer.Selected = _selected;
            FrameCameraOnArmies();
        }

        private void FrameCameraOnArmies()
        {
            Vector3 min = new Vector3(float.MaxValue, 0f, float.MaxValue), max = new Vector3(float.MinValue, 0f, float.MinValue);
            // In a match, start looking at your own town. Otherwise, at everyone.
            TeamState mine = _sim.TeamInfo(HumanTeam);
            var regiments = _sim.Regiments;
            for (int r = 0; r < regiments.Length; r++)
            {
                if (!regiments[r].Alive || (mine.HasTown && regiments[r].Team != HumanTeam)) continue;
                min = min.Min(FixView.ToGround(regiments[r].MinX, regiments[r].MinY));
                max = max.Max(FixView.ToGround(regiments[r].MaxX, regiments[r].MaxY));
            }
            if (mine.HasTown)
            {
                Vector3 town = FixView.ToGround(mine.TownX, mine.TownY);
                min = min.Min(town - new Vector3(45f, 0f, 45f));
                max = max.Max(town + new Vector3(45f, 0f, 45f));
            }
            if (min.X > max.X)
            {
                min = Vector3.Zero;
                max = new Vector3(_sim.Map.Width * _sim.Map.CellSizeUnits, 0f, _sim.Map.Height * _sim.Map.CellSizeUnits);
            }
            Vector2 view = GetViewport().GetVisibleRect().Size;
            _rig.Frame(min, max, view.X / view.Y);
        }

        // ---- frame loop -------------------------------------------------------------------------

        public override void _Process(double delta)
        {
            double tickSeconds = 1.0 / _config.TickRate;
            bool running = !_paused && !_menu.IsOpen;       // the sim waits while the menu is open
            if (running)
            {
                _accumulator += delta * _speed;
                int ticks = 0;
                while (_accumulator >= tickSeconds && ticks < MaxTicksPerFrame)
                {
                    _ai?.BeforeTick(_sim);
                    _watch.Restart();
                    _sim.Tick();
                    _watch.Stop();
                    _tickMs[_tickSamples % _tickMs.Length] = _watch.Elapsed.TotalMilliseconds;
                    _tickSamples++;
                    ForgetTheDead();
                    if (!_backdrop) _music.ReportBlows(BlowsInvolving(HumanTeam));
                    _soldiers.CollectBlood(_sim);
                    _soldiers.CollectDeaths(_sim, _rig.Focus, _rig.Distance);
                    _blood.Collect(_sim, _rig.Distance);
                    _gore.CollectDeaths(_sim, _rig.Distance);
                    _arrows.Collect(_sim);
                    AddCombatCameraShake();
                    _battleAudio.CollectCombat(_sim, _rig.Focus, _rig.Distance, _backdrop);
                    _recorder.AfterTick(_sim);
                    if (_checker != null && _playing != null)
                    {
                        _checker.AfterTick(_sim);
                        if (_sim.CurrentTick >= _playing.Ticks || _checker.Diverged)
                        {
                            // End of the recording (or it has gone wrong): stop here so the result can be read.
                            _paused = true;
                            break;
                        }
                    }
                    _accumulator -= tickSeconds;
                    ticks++;
                }
                // If the machine cannot keep up, drop the backlog instead of spiralling.
                if (_accumulator > tickSeconds) _accumulator = tickSeconds;
            }

            if (_mainMenu.IsOpen) _rig.Yaw += 0.035f * (float)delta;        // a slow look round while the menu is up
            else if (!_menu.IsOpen) MoveCameraWithKeys((float)delta);
            _rig.Apply();
            // Shadows only need to reach as far as the camera can usefully see.
            _terrain.Sun.DirectionalShadowMaxDistance = Mathf.Clamp(_rig.Distance * 2.2f, 40f, 700f);

            float alpha = _paused ? 1f : (float)(_accumulator / tickSeconds);
            double animDelta = running ? delta * _speed : 0.0;
            _soldiers.Render(_sim, Mathf.Clamp(alpha, 0f, 1f), animDelta, _picked);
            if (animDelta > 0.0)
            {
                _gore.Step((float)animDelta, _blood);
                _arrows.Step(_sim, (float)animDelta);
            }

            _regimentLayer.DragActive = _dragging;
            if (_dragging) _regimentLayer.DragRect = DragRectScreen();
            _regimentLayer.QueueRedraw();

            _buildings.Refresh(_sim);
            TallySelection();
            UpdateTownPanel();
            _battleAudio.UpdateFrame(_sim, delta, running, _backdrop, _rig.Focus, _rig.Distance, HumanTeam);

            if (_noticeSeconds > 0) _noticeSeconds -= delta;
            UpdateOverlay();
        }

        private void UpdateOverlay()
        {
            double sum = 0, worst = 0;
            int n = _tickSamples < _tickMs.Length ? _tickSamples : _tickMs.Length;
            for (int i = 0; i < n; i++)
            {
                sum += _tickMs[i];
                if (_tickMs[i] > worst) worst = _tickMs[i];
            }
            double average = n > 0 ? sum / n : 0;

            int selectedCount;

            var text = new System.Text.StringBuilder(400);
            if (_generated != null) text.Append("Generated map  ").Append(_sim.ScenarioName).Append("  seed ").Append(_generated.Seed);
            else text.Append("F").Append(_scenarioIndex + 1).Append("  ").Append(_sim.ScenarioName);
            if (_paused) text.Append("   [PAUSED - Space to run]");
            if (_speed != 1) text.Append("   speed x").Append(_speed);
            text.Append('\n');
            text.Append("sim tick  ").Append(average.ToString("F2")).Append(" ms avg   ").Append(worst.ToString("F2"))
                .Append(" ms worst (last ").Append(n).Append(" ticks)   ").Append(Engine.GetFramesPerSecond().ToString("F0")).Append(" fps\n");
            text.Append("soldiers  ");
            for (int t = 0; t < _sim.TeamCount; t++) text.Append(_teamLabel[t]).Append(' ').Append(_sim.AliveCount(t)).Append("   ");
            text.Append("total ").Append(_sim.TotalAlive).Append("   fallen ").Append(_soldiers.BodyCount).Append('\n');
            text.Append("tick ").Append(_sim.CurrentTick).Append("   hash ").Append(_sim.LastHash.ToString("X16"))
                .Append(" @ tick ").Append(_sim.LastHashTick).Append('\n');
            selectedCount = _pickedCount;
            text.Append("commanding ").Append(_teamLabel[_activeTeam]).Append(" (").Append(TeamColors.Name[_activeTeam].ToLowerInvariant()).Append(")   selected ").Append(selectedCount).Append(" soldier");
            if (selectedCount != 1) text.Append('s');
            AppendSelectedStats(text);
            if (_scenarioDescription.Length > 0) text.Append('\n').Append(_scenarioDescription);
            if (_playing != null && _checker != null)
            {
                text.Append("\nREPLAY  tick ").Append(_sim.CurrentTick).Append(" of ").Append(_playing.Ticks).Append("   ");
                if (_checker.Diverged) text.Append("DIFFERS from the recording at tick ").Append(_checker.FirstMismatchTick);
                else text.Append(_checker.Matched).Append(" of ").Append(_playing.CheckTicks.Length).Append(" checks match the recording")
                    .Append(_checker.Complete ? ": identical" : "");
            }
            text.Append("\n\nTest keys:  F1-F8, F12 scenario   R restart   G new map   Tab switch side   F formation style   F9 save replay   F10 play replay   F11 fullscreen   PrtSc screenshot   ` this read-out");
            if (_overlay.Visible) _overlay.Text = text.ToString();

            // For the player: one or two short lines, only when there is something to say.
            string status = _paused ? "Paused" : _speed != 1 ? "Speed x" + _speed : "";
            if (_playing != null) status += (status.Length > 0 ? "   " : "") + "Replay";
            if (_noticeSeconds > 0) status += (status.Length > 0 ? "\n" : "") + _notice;
            if (_status.Text != status) _status.Text = status;
        }

        /// <summary>How many of this tick's blows were landed by, or on, one side's soldiers.</summary>
        private int BlowsInvolving(int side)
        {
            var attackers = _sim.HitAttacker; var victims = _sim.HitVictim; var team = _sim.Team;
            int count = 0;
            for (int h = 0; h < _sim.HitCount; h++)
            {
                int a = attackers[h], v = victims[h];
                if ((a >= 0 && a < team.Length && team[a] == side) || (v >= 0 && v < team.Length && team[v] == side)) count++;
            }
            return count;
        }

        /// <summary>
        /// A soldier who has died is no longer picked or in a control group. Called after
        /// every tick, before anything else looks at the tick's dead: the same row may be
        /// a new recruit a moment later.
        /// </summary>
        private void ForgetTheDead()
        {
            var rows = _sim.DeathIndex;
            for (int d = 0; d < _sim.DeathCount; d++)
            {
                int i = rows[d];
                if (i < 0 || i >= _picked.Length) continue;
                _picked[i] = false;
                _groupOf[i] = 0;
            }
        }

        /// <summary>Counts who is picked, and works out which regiments are picked whole.</summary>
        private void TallySelection()
        {
            System.Array.Clear(_pickedIn, 0, _pickedIn.Length);
            _pickedCount = 0;
            _pickedHp = 0;
            _pickedUnit = -1;
            _pickedGroups = 0;
            _pickedKinds = 0;
            if (_pickedByUnit.Length != _config.Units.Length) _pickedByUnit = new int[_config.Units.Length];
            System.Array.Clear(_pickedByUnit, 0, _pickedByUnit.Length);
            long maxHp = 0;
            var alive = _sim.Alive; var team = _sim.Team; var regiment = _sim.RegimentOf;
            var hp = _sim.Hp; var unitType = _sim.UnitType;
            for (int i = 0; i < _sim.HighWater; i++)
            {
                if (!_picked[i]) continue;
                if (!alive[i] || team[i] != _activeTeam) { _picked[i] = false; continue; }
                if (_pickedIn[regiment[i]]++ == 0) _pickedGroups++;
                _pickedCount++;
                _pickedHp += hp[i];
                int kind = unitType[i];
                if (kind < _pickedByUnit.Length)
                {
                    if (_pickedByUnit[kind]++ == 0) _pickedKinds++;
                    maxHp += _config.Units[kind].MaxHp;
                }
            }
            // The card describes the kind there is most of among those picked.
            for (int kind = 0; kind < _pickedByUnit.Length; kind++)
            {
                if (_pickedByUnit[kind] > 0 && (_pickedUnit < 0 || _pickedByUnit[kind] > _pickedByUnit[_pickedUnit])) _pickedUnit = kind;
            }

            // The card: what is picked, and how much health it has left of what it could have.
            if (_pickedCount > 0 && _pickedUnit >= 0 && _pickedUnit < _config.Units.Length)
            {
                UnitStats unit = _config.Units[_pickedUnit];
                float health = maxHp > 0 ? (float)_pickedHp / maxHp : 1f;
                _unitCard.Show(unit, TeamColors.Body[_activeTeam], _pickedCount, _pickedGroups, _pickedKinds, health, _config.TickRate);
            }
            else
            {
                _unitCard.Clear();
            }
            var regiments = _sim.Regiments;
            for (int r = 0; r < _selected.Length; r++)
            {
                _selected[r] = r < regiments.Length && regiments[r].Alive && _pickedIn[r] > 0
                    && _pickedIn[r] >= regiments[r].Count + regiments[r].EnRoute;
            }
        }

        private void ClearPicked()
        {
            System.Array.Clear(_picked, 0, _picked.Length);
        }

        /// <summary>The picked soldiers, as an order carries them.</summary>
        private int[] PickedSoldiers()
        {
            int[] list = new int[_pickedCount];
            int n = 0;
            var alive = _sim.Alive; var team = _sim.Team;
            for (int i = 0; i < _sim.HighWater && n < list.Length; i++)
            {
                if (_picked[i] && alive[i] && team[i] == _activeTeam) list[n++] = i;
            }
            if (n != list.Length) System.Array.Resize(ref list, n);
            return list;
        }

        /// <summary>Ctrl + number: the picked soldiers become that control group. They leave any other.</summary>
        private void SetControlGroup(int number)
        {
            if (_pickedCount == 0) return;
            for (int i = 0; i < _groupOf.Length; i++)
            {
                if (_groupOf[i] == number) _groupOf[i] = 0;
                if (i < _picked.Length && _picked[i]) _groupOf[i] = (byte)number;
            }
            Notice("Group " + number + ": " + _pickedCount + " soldiers");
        }

        /// <summary>A number: pick that control group. With Shift, add it to what is picked. Twice quickly, look at it.</summary>
        private void RecallControlGroup(int number, bool add)
        {
            ulong now = Time.GetTicksMsec();
            bool twice = number == _lastGroupKey && now - _lastGroupKeyMs < 400;
            _lastGroupKey = number;
            _lastGroupKeyMs = now;

            if (!add) ClearPicked();
            var alive = _sim.Alive; var team = _sim.Team;
            var posX = _sim.PosX; var posY = _sim.PosY;
            Vector3 sum = Vector3.Zero;
            int n = 0;
            for (int i = 0; i < _sim.HighWater; i++)
            {
                if (_groupOf[i] != number || !alive[i] || team[i] != _activeTeam) continue;
                _picked[i] = true;
                sum += FixView.ToGround(posX[i], posY[i]);
                n++;
            }
            if (twice && n > 0) _rig.Focus = sum / n;
        }

        /// <summary>The five stats of the first selected regiment's unit type.</summary>
        private void AppendSelectedStats(System.Text.StringBuilder text)
        {
            var regiments = _sim.Regiments;
            for (int r = 0; r < regiments.Length; r++)
            {
                if (_pickedIn[r] == 0 || !regiments[r].Alive) continue;
                UnitStats unit = _config.Units[regiments[r].UnitType];
                float swingsPerSecond = (float)_config.TickRate / unit.CooldownTicks;
                float speed = FixView.ToFloat(unit.SpeedPerTick) * _config.TickRate;
                text.Append('\n').Append(unit.Name)
                    .Append(":  health ").Append(unit.MaxHp)
                    .Append("   attack ").Append(unit.Attack)
                    .Append("   defense ").Append(unit.Defense)
                    .Append("   attack speed ").Append(swingsPerSecond.ToString("0.0")).Append("/s")
                    .Append("   speed ").Append(speed.ToString("0.0"));
                return;
            }
        }

        // ---- camera -----------------------------------------------------------------------------

        private void MoveCameraWithKeys(float delta)
        {
            float right = 0f, forward = 0f;
            // WASD or the arrow keys. (Attack-move is Ctrl + right-click, so A is free for this.)
            if (Input.IsKeyPressed(Key.Left) || Input.IsKeyPressed(Key.A)) right -= 1f;
            if (Input.IsKeyPressed(Key.Right) || Input.IsKeyPressed(Key.D)) right += 1f;
            if (Input.IsKeyPressed(Key.Up) || Input.IsKeyPressed(Key.W)) forward += 1f;
            if (Input.IsKeyPressed(Key.Down) || Input.IsKeyPressed(Key.S)) forward -= 1f;
            // Pan faster when zoomed out, so crossing the screen always takes about as long.
            float speed = _rig.Distance * 0.9f * _settings.PanSpeed * delta;
            if (right != 0f || forward != 0f) _rig.Pan(right * speed, forward * speed);

            if (Input.IsKeyPressed(Key.Q)) _rig.Yaw += 1.6f * delta;
            if (Input.IsKeyPressed(Key.E)) _rig.Yaw -= 1.6f * delta;
        }

        // ---- input ------------------------------------------------------------------------------

        public override void _UnhandledInput(InputEvent @event)
        {
            // These work whether or not the menu is open.
            if (@event is InputEventKey hotkey && hotkey.Pressed && !hotkey.Echo)
            {
                if (hotkey.Keycode == Key.Quoteleft)
                {
                    // The developer read-out: timings, hashes, and the test keys.
                    _showDebug = !_showDebug;
                    _overlay.Visible = _showDebug;
                    GetViewport().SetInputAsHandled();
                    return;
                }
                if (hotkey.Keycode == Key.Print)
                {
                    // Saves exactly what is on screen, menu and all, at full size.
                    string file = "user://screenshot_" + Time.GetDatetimeStringFromSystem().Replace(":", "-") + ".png";
                    GetViewport().GetTexture().GetImage().SavePng(file);
                    GD.Print("Screenshot saved: ", ProjectSettings.GlobalizePath(file));
                    GetViewport().SetInputAsHandled();
                    return;
                }
                if (hotkey.Keycode == Key.Escape)
                {
                    // On the main menu Esc only closes the settings, it never opens them over it.
                    if (!_mainMenu.IsOpen || _menu.IsOpen) ToggleMenu();
                    GetViewport().SetInputAsHandled();
                    return;
                }
                if (hotkey.Keycode == Key.F11 || (hotkey.Keycode == Key.Enter && hotkey.AltPressed))
                {
                    ToggleFullscreen();
                    GetViewport().SetInputAsHandled();
                    return;
                }
                if (hotkey.Keycode == Key.K)
                {
                    if (_mainMenu.IsOpen) LeaveMainMenu();
                    if (_menu.IsOpen) _menu.Close();
                    LoadScenario(ScenarioFiles.Length - 1);
                    _paused = false;
                    Notice("Archers & Spear-throwers Demo! Press R to replay, Space to pause.");
                    GetViewport().SetInputAsHandled();
                    return;
                }
            }
            if (_menu.IsOpen || _mainMenu.IsOpen) return;

            if (@event is InputEventMouse mouse) _mouseScreen = mouse.Position;

            if (@event is InputEventMouseButton button)
            {
                switch (button.ButtonIndex)
                {
                    case MouseButton.Left:
                        if (button.Pressed)
                        {
                            _leftDown = true;
                            _dragging = false;
                            _dragStartScreen = button.Position;
                        }
                        else if (_leftDown)
                        {
                            _leftDown = false;
                            if (_dragging) SelectInBox(DragRectScreen(), button.ShiftPressed);
                            else SelectAt(button.Position, button.ShiftPressed);
                            _dragging = false;
                        }
                        break;
                    case MouseButton.Right:
                        // Ctrl: attack-move. Shift: do it after what they are already doing.
                        if (button.Pressed) OrderMove(button.Position, button.CtrlPressed, button.ShiftPressed);
                        break;
                    case MouseButton.Middle:
                        _panning = button.Pressed;
                        break;
                    case MouseButton.WheelUp:
                        if (button.Pressed) _rig.ZoomAt(button.Position, 1f / 1.15f);
                        break;
                    case MouseButton.WheelDown:
                        if (button.Pressed) _rig.ZoomAt(button.Position, 1.15f);
                        break;
                }
            }
            else if (@event is InputEventMouseMotion motion)
            {
                if (_panning)
                {
                    // Drag the ground: it follows the cursor.
                    float scale = _rig.MetresPerPixel(GetViewport().GetVisibleRect().Size.Y);
                    float tilt = Mathf.Sin(Mathf.DegToRad(_rig.PitchDegrees));
                    _rig.Pan(-motion.Relative.X * scale, motion.Relative.Y * scale / tilt);
                }
                if (_leftDown && !_dragging && motion.Position.DistanceTo(_dragStartScreen) > 6f) _dragging = true;
            }
            else if (@event is InputEventKey key && key.Pressed && !key.Echo)
            {
                switch (key.Keycode)
                {
                    case Key.Key1: case Key.Key2: case Key.Key3: case Key.Key4: case Key.Key5:
                    case Key.Key6: case Key.Key7: case Key.Key8: case Key.Key9:
                    {
                        // Control groups, as in every strategy game: Ctrl + number sets, number recalls.
                        int number = (int)key.Keycode - (int)Key.Key0;
                        if (key.CtrlPressed) SetControlGroup(number);
                        else RecallControlGroup(number, key.ShiftPressed);
                        break;
                    }
                    case Key.H: OrderHold(); break;
                    case Key.Tab:
                        _activeTeam = (_activeTeam + 1) % _sim.TeamCount;
                        ClearPicked();
                        break;
                    case Key.Space: _paused = !_paused; break;
                    case Key.R: Restart(); break;
                    case Key.G: StartGenerated(_generatePlayers); break;
                    case Key.Bracketleft: if (_speed > 1) _speed /= 2; break;
                    case Key.Bracketright: if (_speed < 8) _speed *= 2; break;
                    case Key.F1: LoadScenario(0); break;
                    case Key.F2: LoadScenario(1); break;
                    case Key.F3: LoadScenario(2); break;
                    case Key.F4: LoadScenario(3); break;
                    case Key.F5: LoadScenario(4); break;
                    case Key.F6: LoadScenario(5); break;
                    case Key.F7: LoadScenario(6); break;
                    case Key.F8: LoadScenario(7); break;
                    case Key.F12: LoadScenario(ScenarioFiles.Length - 2); break;
                    case Key.F:
                        // Flip how formations behave and start the scenario again, to compare the two.
                        _config.FormationStyle = _config.FormationStyle == FormationStyle.Fluid ? FormationStyle.Slots : FormationStyle.Fluid;
                        Restart();
                        Notice("Formations: " + (_config.FormationStyle == FormationStyle.Fluid
                            ? "FLUID (soldiers flow inside an outline)" : "SLOTS (every soldier has an exact place)") + ". Press F to switch back.");
                        break;
                    case Key.B: OrderBuildBarracks(); break;
                    case Key.T: OrderTrain(); break;
                    case Key.Y: OrderTrainArchers(); break;
                    case Key.V: OrderToggleAutoTrain(); break;
                    case Key.F9: SaveReplay(); break;
                    case Key.F10: PlayLastReplay(); break;
                }
            }
        }

        private Rect2 DragRectScreen()
        {
            Vector2 min = _dragStartScreen.Min(_mouseScreen), max = _dragStartScreen.Max(_mouseScreen);
            return new Rect2(min, max - min);
        }

        /// <summary>Picks every one of your soldiers inside the box on screen.</summary>
        private void SelectInBox(Rect2 box, bool add)
        {
            if (!add) ClearPicked();
            Camera3D camera = _rig.Camera;
            var alive = _sim.Alive; var team = _sim.Team;
            var posX = _sim.PosX; var posY = _sim.PosY;
            for (int i = 0; i < _sim.HighWater; i++)
            {
                if (!alive[i] || team[i] != _activeTeam || _picked[i]) continue;
                Vector3 chest = FixView.ToGround(posX[i], posY[i], 0.8f);
                if (camera.IsPositionBehind(chest)) continue;
                if (box.HasPoint(camera.UnprojectPosition(chest))) _picked[i] = true;
            }
        }

        /// <summary>
        /// A click picks the one soldier of yours nearest the spot. A second click in the
        /// same place straight after picks everyone in that soldier's group.
        /// </summary>
        private void SelectAt(Vector2 screen, bool add)
        {
            ulong now = Time.GetTicksMsec();
            bool twice = now - _lastClickMs < 350 && screen.DistanceTo(_lastClickScreen) < 8f;
            _lastClickMs = now;
            _lastClickScreen = screen;

            if (!add) ClearPicked();
            if (!_rig.ScreenToGround(screen, out Vector3 ground)) return;

            float pick = Mathf.Max(1.5f, _rig.Distance * 0.02f);
            float best = pick * pick;
            int found = -1;
            var alive = _sim.Alive; var team = _sim.Team; var regiment = _sim.RegimentOf;
            var posX = _sim.PosX; var posY = _sim.PosY;
            for (int i = 0; i < _sim.HighWater; i++)
            {
                if (!alive[i] || team[i] != _activeTeam) continue;
                float d = ground.DistanceSquaredTo(FixView.ToGround(posX[i], posY[i]));
                if (d < best)
                {
                    best = d;
                    found = i;
                }
            }
            if (found < 0) return;
            _picked[found] = true;
            if (twice)
            {
                int group = regiment[found];
                for (int i = 0; i < _sim.HighWater; i++)
                {
                    if (alive[i] && team[i] == _activeTeam && regiment[i] == group) _picked[i] = true;
                }
            }
        }

        // ---- orders: the only place the view talks back to the sim ---------------------------------

        // ---- the town ---------------------------------------------------------------------------------

        private void BuildTownPanel(CanvasLayer hud)
        {
            // ---- top left: who you are and what you have ----
            HBoxContainer resources = new HBoxContainer { Name = "Resources", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
            resources.AddThemeConstantOverride("separation", 5);
            StoneTheme.Dress(resources);
            hud.AddChild(resources);
            resources.Position = new Vector2(10, 9);
            _resourceRow = resources;

            _factionLabel = new Label { VerticalAlignment = VerticalAlignment.Center, CustomMinimumSize = new Vector2(112, 0), ClipText = true };
            _factionLabel.AddThemeFontSizeOverride("font_size", 15);
            // The side's own colour over grass needs a firm dark edge to read.
            _factionLabel.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.05f, 0.04f, 0.85f));
            _factionLabel.AddThemeConstantOverride("outline_size", 4);
            resources.AddChild(_factionLabel);
            resources.AddChild(new Control { CustomMinimumSize = new Vector2(3, 0) });

            // Every figure has a fixed width, wide enough for the largest it can show, so
            // the row stands still while the numbers change.
            _goldLabel = ResourceBar(resources, "ResourceBar_Icon_Coin.png", StoneTheme.TextGold, "Gold, and what comes in each second", 46);
            _incomeLabel = ResourceNote(_goldLabel, StoneTheme.TextLight, 42);
            _minesLabel = ResourceBar(resources, "Icon_ItemIcon_Pickax.png", StoneTheme.TextLight, "Mines held, of all the mines on the map", 48);
            _armyLabel = ResourceBar(resources, "Icon_ItemIcon_Sword_A.png", StoneTheme.TextLight, "Soldiers alive", 40);
            _barracksLabel = ResourceBar(resources, "Icon_PictoIcon_Tent.png", StoneTheme.TextLight, "Barracks (and those still being built), and soldiers waiting to be trained", 36);
            _queueLabel = ResourceNote(_barracksLabel, StoneTheme.TextMuted, 66);

            // ---- bottom right: what the town can do ----
            _townPanel = new PanelContainer { Name = "Town", Visible = false };
            StoneTheme.Dress(_townPanel);
            _townPanel.AddThemeStyleboxOverride("panel", StoneTheme.PanelStyle(13f));
            hud.AddChild(_townPanel);
            _townPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight, Control.LayoutPresetMode.Minsize, 8);
            _townPanel.GrowHorizontal = Control.GrowDirection.Begin;
            _townPanel.GrowVertical = Control.GrowDirection.Begin;

            VBoxContainer column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 4);
            _townPanel.AddChild(column);

            Label heading = new Label { Text = "Town", HorizontalAlignment = HorizontalAlignment.Center };
            heading.AddThemeFontSizeOverride("font_size", 12);
            heading.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            column.AddChild(heading);

            HBoxContainer row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            column.AddChild(row);
            _buildButton = TownButton(row, OrderBuildBarracks, StoneTheme.ButtonTint.Stone, confirm: true);
            _trainButton = TownButton(row, OrderTrain, StoneTheme.ButtonTint.Green, confirm: true);
            _trainArchersButton = TownButton(row, OrderTrainArchers, StoneTheme.ButtonTint.Blue, confirm: true);
            _autoButton = TownButton(row, OrderToggleAutoTrain, StoneTheme.ButtonTint.Stone, confirm: false);

            HBoxContainer second = new HBoxContainer();
            second.AddThemeConstantOverride("separation", 4);
            column.AddChild(second);
            _rallyButton = TownButton(second, OrderRallyToSelected, StoneTheme.ButtonTint.Stone, confirm: false);
            _rallyButton.Text = "Send recruits to selection";
            _rallyButton.TooltipText = "New soldiers march to the selected regiment";
            _homeButton = TownButton(second, OrderRallyHome, StoneTheme.ButtonTint.Stone, confirm: false);
            _homeButton.Text = "Muster at home";
            _homeButton.TooltipText = "New soldiers form up in front of the town";

            // ---- top centre: how the match ended ----
            VBoxContainer banner = new VBoxContainer { Name = "Banner", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
            banner.AddThemeConstantOverride("separation", 4);
            StoneTheme.Dress(banner);
            hud.AddChild(banner);
            banner.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, 70);
            banner.GrowHorizontal = Control.GrowDirection.Both;
            _bannerPanel = banner;

            // Never narrower than the ribbon's two ends, or they would be squeezed into each other.
            PanelContainer ribbon = new PanelContainer
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
                CustomMinimumSize = new Vector2(200, 49),
            };
            ribbon.AddThemeStyleboxOverride("panel", StoneTheme.Slice("Title_Ribbon01_Brown.png", 163, 0, 354, 0, 62, 7, 62, 13, 0.36f));
            banner.AddChild(ribbon);
            _banner = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            _banner.AddThemeFontSizeOverride("font_size", 22);
            _banner.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            ribbon.AddChild(_banner);

            _bannerNote = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            _bannerNote.AddThemeFontSizeOverride("font_size", 14);
            banner.AddChild(_bannerNote);
        }

        /// <summary>One number on the resource row: a dark stone bar with an icon and a figure.</summary>
        private static Label ResourceBar(Container parent, string iconFile, Color textColor, string tooltip, float width)
        {
            PanelContainer bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 26), TooltipText = tooltip };
            bar.AddThemeStyleboxOverride("panel", StoneTheme.ResourceBarStyle());
            parent.AddChild(bar);

            HBoxContainer box = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            box.AddThemeConstantOverride("separation", 4);
            bar.AddChild(box);

            Texture2D? icon = StoneTheme.Icon(iconFile, 15f);
            if (icon != null)
            {
                box.AddChild(new TextureRect
                {
                    Texture = icon,
                    StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                });
            }

            Label label = FixedFigure(textColor, width);
            box.AddChild(label);
            return label;
        }

        /// <summary>A second figure in the same bar as another (income beside gold, the queue beside barracks).</summary>
        private static Label ResourceNote(Label beside, Color textColor, float width)
        {
            Label label = FixedFigure(textColor, width);
            beside.GetParent().AddChild(label);
            return label;
        }

        /// <summary>A label that keeps its width whatever it says, and cuts off anything longer.</summary>
        private static Label FixedFigure(Color textColor, float width)
        {
            Label label = new Label
            {
                VerticalAlignment = VerticalAlignment.Center,
                CustomMinimumSize = new Vector2(width, 0),
                ClipText = true,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", 12);
            label.AddThemeColorOverride("font_color", textColor);
            return label;
        }

        private Button TownButton(Container row, System.Action pressed, StoneTheme.ButtonTint tint, bool confirm)
        {
            // Not focusable: Space must stay "pause", never "press the last button I clicked".
            Button button = new Button { FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            if (tint != StoneTheme.ButtonTint.Stone) StoneTheme.ApplyButtonTint(button, tint);
            button.Pressed += pressed;
            _uiAudio.WireButton(button, confirm);
            row.AddChild(button);
            return button;
        }

        private void UpdateTownPanel()
        {
            TeamState home = _sim.TeamInfo(HumanTeam);
            if (!home.HasTown)
            {
                _bannerPanel.Visible = false;
                return;
            }

            // The panel always shows the side being commanded (Tab changes it).
            int team = _activeTeam;
            int barracks = 0, working = 0, queued = 0;
            bool auto = false;
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team != team || b.Kind != BuildingKind.Barracks || !b.Alive) continue;
                barracks++;
                if (b.Working) working++;
                queued += b.Queued + b.QueuedArchers;
                auto |= b.AutoTrain;
            }
            int mines = 0;
            foreach (CapturePoint point in _sim.CapturePoints) if (point.Owner == team) mines++;

            int gold = _sim.Gold(team);
            _factionLabel.Text = _teamLabel[team];
            Color teamCol = team < TeamColors.Body.Length ? TeamColors.Body[team].Lightened(0.35f) : StoneTheme.TextGold;
            _factionLabel.AddThemeColorOverride("font_color", teamCol);

            _goldLabel.Text = gold.ToString();
            _incomeLabel.Text = "+" + _sim.IncomePerSecond(team) + "/s";
            _minesLabel.Text = mines + " / " + _sim.CapturePoints.Length;
            _armyLabel.Text = _sim.AliveCount(team).ToString();
            _barracksLabel.Text = working + (barracks > working ? " (+" + (barracks - working) + ")" : "");
            _queueLabel.Text = queued > 0 ? queued + " queued" : "";

            bool canAct = !_sim.IsDefeated(team) && _sim.Winner < 0 && _playing == null;
            _buildButton.Text = "Barracks  " + _config.BarracksCost + "  [B]";
            _buildButton.Disabled = !canAct || gold < _config.BarracksCost || _sim.FreePlots(team) == 0;
            _trainButton.Text = "Train " + TrainBatch + "  " + (TrainBatch * _config.SoldierCost) + "  [T]";
            _trainButton.Disabled = !canAct || working == 0 || gold < _config.SoldierCost;
            _trainArchersButton.Text = "Archers " + TrainBatch + "  " + (TrainBatch * _config.SoldierCost) + "  [Y]";
            _trainArchersButton.Disabled = !canAct || working == 0 || gold < _config.SoldierCost;
            _autoButton.Text = "Keep training: " + (auto ? "on" : "off") + "  [V]";
            _autoButton.Disabled = !canAct || barracks == 0;
            if (auto != _autoButtonStyledOn)
            {
                _autoButtonStyledOn = auto;
                StoneTheme.ApplyButtonTint(_autoButton, auto ? StoneTheme.ButtonTint.Green : StoneTheme.ButtonTint.Stone);
            }

            bool anySelected = _pickedCount > 0;
            _rallyButton.Disabled = !canAct || barracks == 0 || !anySelected;
            _homeButton.Disabled = !canAct || barracks == 0;

            if (_sim.Winner >= 0)
            {
                bool won = _sim.Winner == HumanTeam;
                _banner.Text = won ? "Victory" : "Defeat";
                _bannerNote.Text = won ? "" : _teamLabel[_sim.Winner] + " win";
                _bannerNote.Visible = !won;
                _bannerPanel.Visible = true;
            }
            else if (_sim.IsDefeated(HumanTeam))
            {
                _banner.Text = "Defeat";
                _bannerNote.Text = "Your headquarters has fallen";
                _bannerNote.Visible = true;
                _bannerPanel.Visible = true;
            }
            else
            {
                _bannerPanel.Visible = false;
            }
        }

        private void OrderBuildBarracks()
        {
            if (!_sim.TeamInfo(_activeTeam).HasTown) return;
            if (_playing == null && _sim.Gold(_activeTeam) >= _config.BarracksCost && _sim.FreePlots(_activeTeam) > 0)
            {
                _battleAudio.PlayBuildBarracks();
            }
            Send(Command.Build(0, 0, 0, BuildingKind.Barracks));
        }

        /// <summary>Queues a batch at whichever of your barracks has the shortest queue.</summary>
        private void OrderTrain()
        {
            int best = -1;
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team != _activeTeam || b.Kind != BuildingKind.Barracks || !b.Working) continue;
                if (best < 0 || b.Queued + b.QueuedArchers < buildings[best].Queued + buildings[best].QueuedArchers) best = id;
            }
            if (best >= 0) Send(Command.ToBarracks(0, 0, 0, CommandType.Train, best, TrainBatch));
        }

        /// <summary>Queues a batch of ranged archers at whichever of your barracks has the shortest queue.</summary>
        private void OrderTrainArchers()
        {
            int best = -1;
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team != _activeTeam || b.Kind != BuildingKind.Barracks || !b.Working) continue;
                if (best < 0 || b.Queued + b.QueuedArchers < buildings[best].Queued + buildings[best].QueuedArchers) best = id;
            }
            if (best >= 0) Send(Command.ToBarracks(0, 0, 0, CommandType.TrainArchers, best, TrainBatch));
        }

        private void OrderToggleAutoTrain()
        {
            bool anyOn = false;
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                if (buildings[id].Team == _activeTeam && buildings[id].Kind == BuildingKind.Barracks && buildings[id].Alive) anyOn |= buildings[id].AutoTrain;
            }
            ToEveryBarracks(CommandType.AutoTrain, anyOn ? 0 : 1);
        }

        private void OrderRallyToSelected()
        {
            // Recruits go to the group most of the picked soldiers are in.
            int most = -1;
            for (int r = 0; r < _sim.RegimentCount; r++)
            {
                if (_pickedIn[r] > 0 && (most < 0 || _pickedIn[r] > _pickedIn[most])) most = r;
            }
            if (most >= 0) ToEveryBarracks(CommandType.Rally, most);
        }

        private void OrderRallyHome()
        {
            ToEveryBarracks(CommandType.Rally, -1);
        }

        private void ToEveryBarracks(CommandType type, int value)
        {
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team == _activeTeam && b.Kind == BuildingKind.Barracks && b.Alive) Send(Command.ToBarracks(0, 0, 0, type, id, value));
            }
        }

        private void Notice(string message)
        {
            _notice = message;
            _noticeSeconds = 6.0;
        }

        // ---- replays ----------------------------------------------------------------------------------

        private void SaveReplay()
        {
            if (_playing != null)
            {
                Notice("This is a replay already. Start a scenario (F1-F8) to record a new one.");
                return;
            }
            string name = _generated != null ? MapGenerator.Describe(_generated) : ScenarioFiles[_scenarioIndex];
            Replay replay = _recorder.Finish(_sim, name, _dataFingerprint);
            DirAccess.MakeDirRecursiveAbsolute(ReplayFolder);
            using FileAccess? file = FileAccess.Open(ReplayFile, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                Notice("Could not save the replay: " + FileAccess.GetOpenError());
                return;
            }
            file.StoreString(replay.ToJson());
            Notice("Replay saved: " + replay.Commands.Length + " orders over " + replay.Ticks + " ticks. F10 plays it back.   ("
                + ProjectSettings.GlobalizePath(ReplayFile) + ")");
        }

        private void PlayLastReplay()
        {
            if (!FileAccess.FileExists(ReplayFile))
            {
                Notice("No replay saved yet. Press F9 during a battle to save one.");
                return;
            }
            Replay replay;
            try
            {
                replay = Replay.FromJson(ReadText(ReplayFile));
            }
            catch (System.Exception e) when (e is System.FormatException || e is System.Text.Json.JsonException
                || e is System.Collections.Generic.KeyNotFoundException || e is System.InvalidOperationException)
            {
                Notice("The saved replay cannot be read: " + e.Message);
                return;
            }

            if (MapGenerator.TryParseDescriptor(replay.Scenario, out MapGenOptions recipe))
            {
                // A replay of a generated map: make the same map again from its recipe.
                LoadScenario(_scenarioIndex, replay, recipe);
                if (replay.DataFingerprint != _dataFingerprint)
                {
                    Notice("Warning: this replay was recorded with different tunables, so it will not match.");
                }
                return;
            }
            int index = System.Array.IndexOf(ScenarioFiles, replay.Scenario);
            if (index < 0)
            {
                Notice("The saved replay is for a scenario this build does not have: " + replay.Scenario);
                return;
            }
            LoadScenario(index, replay);
            if (replay.DataFingerprint != _dataFingerprint)
            {
                Notice("Warning: this replay was recorded with different tunables or scenario data, so it will not match.");
            }
        }

        private void Send(Command command)
        {
            if (_playing != null) return;       // a replay takes no new orders
            command.Tick = _sim.CurrentTick + 1;
            command.Player = (byte)_activeTeam;
            command.Sequence = _sequence[_activeTeam]++;
            _sim.Enqueue(command);
        }

        /// <summary>
        /// Sends the picked soldiers to a spot. Whatever groups they were in, they are one
        /// group from now on: the sim gathers them (see Simulation.Regroup).
        /// </summary>
        private void OrderMove(Vector2 screen, bool attack, bool queued = false)
        {
            if (!_rig.ScreenToGround(screen, out Vector3 ground)) return;      // clicked the sky
            if (_pickedCount == 0) return;
            // Ground X and Z are the sim's x and y.
            Command order = Command.ToSoldiers(0, 0, 0, attack ? CommandType.AttackMove : CommandType.Move, PickedSoldiers(),
                FixView.ToFix(ground.X), FixView.ToFix(ground.Z));
            order.Queued = queued;
            Send(order);
            if (_playing == null)
            {
                if (attack) _battleAudio.PlayOrderAttack();
                else _battleAudio.PlayOrderMove();
            }
        }

        private void OrderHold()
        {
            if (_pickedCount == 0) return;
            Send(Command.ToSoldiers(0, 0, 0, CommandType.Hold, PickedSoldiers(), Fix.Zero, Fix.Zero));
            if (_playing == null) _battleAudio.PlayFormationChange();
        }
    }
}
