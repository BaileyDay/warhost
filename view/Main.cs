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
        private LookLayer _looks = null!;
        // A look asked for on the command line (`--look=NAME`) or flipped to with L: it
        // stands in for the saved setting for this run only.
        private string _lookOverride = "";
        private string _lookInSettings = "";
        private bool _takingPictures;
        private SceneryLayer _scenery = null!;
        private SoldierLayer _soldiers = null!;
        private BloodLayer _blood = null!;
        private GoreLayer _gore = null!;
        private ArrowLayer _arrows = null!;
        private RagdollLayer _ragdolls = null!;
        private BuildingLayer _buildings = null!;
        private AiDirector? _ai;
        /// <summary>How well the computer's sides play. Chosen on the main menu, or with `-- --ai=hard`.</summary>
        private AiLevel _aiLevel = AiLevel.Medium;

        // The town panel: gold, and the few things a town can be told to do.
        private PanelContainer _townPanel = null!;
        private Label _factionLabel = null!, _goldLabel = null!, _incomeLabel = null!, _minesLabel = null!, _armyLabel = null!;
        private Label _barracksLabel = null!, _queueLabel = null!;
        private Label _foodLabel = null!;
        private bool _foodWasShort;         // the player has been told their army is as big as they can feed
        private static readonly Color FoodShort = new Color(1.00f, 0.52f, 0.40f);
        private Control _resourceRow = null!;
        private Control _bannerPanel = null!;
        private Label _banner = null!, _bannerNote = null!;
        private ActionButton _buildButton = null!, _buildRangeButton = null!, _buildStablesButton = null!, _buildFarmButton = null!;
        private ActionButton _trainButton = null!, _trainArchersButton = null!, _trainRidersButton = null!, _autoButton = null!;
        /// <summary>
        /// Buildings the player has clicked on, as in any strategy game: a right-click on the
        /// ground then sets their rally point. View only, like the soldiers that are picked.
        /// </summary>
        private readonly System.Collections.Generic.List<int> _pickedBuildings = new System.Collections.Generic.List<int>();
        private Label _townHint = null!;
        /// <summary>Under each train button: how many of that kind are being trained right now.</summary>
        /// <summary>The town button the pointer is on, if any: the line under the card describes it.</summary>
        private ActionButton? _hoverAction;
        /// <summary>The unit the town buttons' widths were last worked out for (-1: not yet).</summary>
        private int _townButtonsFor = -1;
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
            _looks = new LookLayer { Name = "Looks" };
            _looks.Bind(_terrain, _rig);
            AddChild(_looks);
            _soldiers.Ragdolls = _ragdolls;
            _ragdolls.Blood = _blood;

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
                if (_netMatch)
                {
                    // It would throw the online match away without a word.
                    Notice("You are in an online match. \"Main menu\" leaves it.");
                    return;
                }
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
            _mainMenu.StartRequested += (recipe, level) =>
            {
                _aiLevel = level;
                _generateStyle = recipe.Style;
                _generateFactions = recipe.Factions;
                LeaveMainMenu();
                StartGenerated(recipe.Players, recipe.Seed);
            };
            BuildOnline();
            ApplySettings();

            // The game opens on the main menu, with a battle running behind it.
            // (Unless it was started to take pictures: see TownShots.)
            string world = "", shots = "", cardShot = "", ragdollShots = "", battleShots = "", scenarioAsked = "", lookShots = "";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--look-shots=")) lookShots = argument.Substring("--look-shots=".Length);
                if (argument.StartsWith("--look="))
                {
                    _lookOverride = argument.Substring("--look=".Length);
                    ApplySettings();
                }
                if (argument.StartsWith("--world=")) world = argument.Substring("--world=".Length);
                if (argument.StartsWith("--town-shots=")) shots = argument.Substring("--town-shots=".Length);
                if (argument.StartsWith("--card-shot=")) cardShot = argument.Substring("--card-shot=".Length);
                if (argument.StartsWith("--ragdoll-shots=")) ragdollShots = argument.Substring("--ragdoll-shots=".Length);
                if (argument.StartsWith("--battle-shots=")) battleShots = argument.Substring("--battle-shots=".Length);
                if (argument.StartsWith("--scenario=")) scenarioAsked = argument.Substring("--scenario=".Length);
                if (argument.StartsWith("--ai=") && System.Enum.TryParse(argument.Substring("--ai=".Length), true, out AiLevel level)) _aiLevel = level;
            }
            if (battleShots.Length > 0 || (lookShots.Length > 0 && world.Length == 0))
            {
                // A scenario by name, or any scenario file by its path.
                int index = System.Array.IndexOf(ScenarioFiles, scenarioAsked);
                if (index < 0 && scenarioAsked.Contains('/')) _scenarioPath = scenarioAsked;
                _mainMenu.Close();
                LoadScenario(index < 0 ? 1 : index);
                if (lookShots.Length > 0) LookShots(lookShots, true);
                else BattleShots(battleShots);
                return;
            }
            if (world.Length > 0 && MapGenerator.TryParseDescriptor(world, out MapGenOptions asked))
            {
                _generateStyle = asked.Style;
                _generateFactions = asked.Factions;
                _mainMenu.Close();
                _music.PlayMatchMusic();
                StartGenerated(asked.Players, asked.Seed);
                if (lookShots.Length > 0) LookShots(lookShots, false);
                else if (shots.Length > 0) TownShots(shots);
                else if (cardShot.Length > 0) CardShot(cardShot);
                else if (ragdollShots.Length > 0) RagdollShots(ragdollShots);
                return;
            }
            ShowMainMenu();
            OnlineFromArguments();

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
            bool heavy = _settings.Blood && _settings.HeavyGore;
            _blood.Heavy = heavy;
            _gore.Heavy = heavy;
            _ragdolls.Heavy = heavy;
            _battleAudio.Gore = _settings.Blood;        // no blood to see, none to hear
            _gore.ShowSettled = _settings.ShowDeathMarks;
            // A look chosen in Settings puts an end to one that was only being tried out.
            if (_settings.Look != _lookInSettings)
            {
                if (_lookInSettings.Length > 0) _lookOverride = "";
                _lookInSettings = _settings.Look;
            }
            _looks.Apply(Looks.ByName(_lookOverride.Length > 0 ? _lookOverride : _settings.Look));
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

            // Three times over, so each lot uses bodies the lot before has finished with:
            // whole, then cut, then whole again out of bodies that were in pieces.
            int models = _soldiers.UnitMeshes.Length;
            for (int round = 0; round < 3; round++)
            {
                // Time all but stopped, so the first picture shows them as they stood.
                Engine.TimeScale = 0.001;
                _rig.Distance = 13f;
                for (int m = 0; m < models; m++)
                {
                    Vector3 feet = at + new Vector3((m - (models - 1) * 0.5f) * 1.9f, 0f, round * 2.5f);
                    // The second lot are each cut a different way (neck, an arm, a leg, the
                    // waist, head and arm, the other leg), to look at the cut faces and the
                    // stumps' blood; the third shows that a used body goes back together.
                    int[] cuts = { 1 << RagdollRig.Neck, 1 << RagdollRig.ShoulderA, 1 << RagdollRig.HipA, 1 << RagdollRig.Spine,
                        (1 << RagdollRig.Neck) | (1 << RagdollRig.ShoulderB), 1 << RagdollRig.HipB };
                    _ragdolls.TrySpawn(m, m % 3, feet, new Vector3(0.3f, 0f, -1f), new Vector3(0.35f, 0f, 1f), _rig.Focus, _rig.Distance, 0.5f * (m % 2), 0f, m,
                        greenBlood: m % 3 == 1, forceCuts: round == 1 ? cuts[m % cuts.Length] : 0);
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
                // And once from close to, at rest, where the cut faces and the blood can be seen.
                _rig.Distance = 15f;
                _rig.Focus = at + new Vector3(2.5f, 0f, -6f);     // they were knocked this way
                await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
                await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(folder.TrimEnd('/') + "/ragdolls_" + round + "_close.png");
                _rig.Focus = at;
            }
            GetTree().Quit();
        }

        // Set by --battle-shots with a scenario file that is not one of the game's own.
        private string? _scenarioPath;

        /// <summary>
        /// For looking at soldiers in a real fight (animation, hit flashes, the fallen):
        /// started with `-- --no-splash --battle-shots=FOLDER --scenario=NAME`, where NAME is
        /// one of the scenario files or the path of any scenario file, the game lets the
        /// battle run, keeps the camera on wherever blows are landing, and from the first
        /// blow saves a close pair of consecutive frames and a wider one every second and a
        /// half, twelve times, moving to another fight after each, then quits.
        /// </summary>
        private async void BattleShots(string folder)
        {
            _hud.Visible = false;
            _paused = false;
            _speed = 4;                 // hurry the march; back to 1 once they meet
            Vector3 fight = Vector3.Zero;
            bool met = false;
            int taken = 0;
            double sinceShot = 0;
            bool lookElsewhere = false;
            while (taken < 12)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (_sim.HitCount > 0)
                {
                    // Stay with the fight being watched: the middle of the blows near it. (The
                    // middle of all blows is the empty ground between two fights.)
                    Vector3 sum = Vector3.Zero;
                    int near = 0;
                    for (int h = 0; h < _sim.HitCount; h++)
                    {
                        Vector3 at = FixView.ToGround(_sim.HitX[h], _sim.HitY[h]);
                        if (met && at.DistanceTo(fight) > 10f) continue;
                        sum += at;
                        near++;
                    }
                    if (near > 0) fight = met ? fight.Lerp(sum / near, 0.05f) : sum / near;
                    else if (lookElsewhere) fight = FixView.ToGround(_sim.HitX[0], _sim.HitY[0]);
                    if (lookElsewhere)
                    {
                        // After each set of pictures, move to another fight so every unit gets seen.
                        int pick = (taken * 7919) % _sim.HitCount;
                        fight = FixView.ToGround(_sim.HitX[pick], _sim.HitY[pick]);
                        lookElsewhere = false;
                    }
                    met = true;
                    _speed = 1;
                }
                else if (!met)
                {
                    // Nobody has met yet: look at the middle of everyone.
                    Vector3 sum = Vector3.Zero;
                    int n = 0;
                    for (int i = 0; i < _sim.HighWater; i++)
                    {
                        if (!_sim.Alive[i]) continue;
                        sum += FixView.ToGround(_sim.PosX[i], _sim.PosY[i]);
                        n++;
                    }
                    if (n > 0) fight = sum / n;
                    if (_sim.CurrentTick > 20 * 120) met = true;     // two minutes and no blow: take them anyway
                }
                _rig.Focus = fight;
                if (!met) { _rig.Distance = 60f; continue; }

                sinceShot += GetProcessDeltaTime();
                if (sinceShot < 1.5) { _rig.Distance = 14f; continue; }
                sinceShot = 0;
                string stem = folder.TrimEnd('/') + "/battle_" + taken.ToString("00");
                for (int burst = 0; burst < 2; burst++)
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                    GetViewport().GetTexture().GetImage().SavePng(stem + "_close" + burst + ".png");
                }
                _rig.Distance = 42f;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(stem + "_wide.png");
                GD.Print("Saved ", stem);
                taken++;
                lookElsewhere = true;
            }
            GetTree().Quit();
        }

        /// <summary>
        /// For comparing the looks (view/Looks.cs) on the very same scene. Started with
        /// `-- --no-splash --look-shots=FOLDER --scenario=NAME`, the game lets that battle
        /// run until it is well joined, stops it, and photographs the same fight close, at
        /// battle distance and from high up under every look in turn. Started with
        /// `-- --world=generated:3:5:forest --look-shots=FOLDER` it photographs the first
        /// town and the country round it instead. Each picture is saved by itself, and
        /// each view also as one sheet with every look on it and its name. The time the
        /// graphics card took over each look's close view is printed. Then it quits.
        /// </summary>
        private async void LookShots(string folder, bool battle)
        {
            folder = folder.TrimEnd('/');
            _hud.Visible = false;
            _takingPictures = true;
            // In a window of a set size, so the pictures are the same whatever screen this
            // is run on (`--shot-size=WIDTHxHEIGHT`, 1920x1080 if not given), and only the
            // looks named (`--looks=summer,golden`), or all of them.
            Vector2I shotSize = new Vector2I(1920, 1080);
            string only = "";
            double drift = 0.0;     // `--drift=SECONDS`: also take the middle view again that much later
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--looks=")) only = "," + argument.Substring("--looks=".Length) + ",";
                if (argument.StartsWith("--drift=")) double.TryParse(argument.Substring("--drift=".Length), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out drift);
                if (!argument.StartsWith("--shot-size=")) continue;
                string[] parts = argument.Substring("--shot-size=".Length).Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0], out int sw) && int.TryParse(parts[1], out int sh)) shotSize = new Vector2I(sw, sh);
            }
            // (`--shot-size=full` fills the screen instead, which is how to time a look at
            // the screen's own size: a window cannot be made as large as the screen.)
            bool fullScreen = System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot-size=full") >= 0;
            DisplayServer.WindowSetMode(fullScreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
            if (!fullScreen) DisplayServer.WindowSetSize(shotSize);
            Look[] looks = System.Array.FindAll(Looks.All, l => only.Length == 0 || only.Contains("," + l.Name + ","));
            if (looks.Length == 0) looks = Looks.All;
            Vector3 focus = Vector3.Zero;
            if (battle)
            {
                _paused = false;
                _speed = 4;
                int firstBlow = -1;
                while (firstBlow < 0 || _sim.CurrentTick < firstBlow + 20 * 14)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    Vector3 sum = Vector3.Zero;
                    for (int h = 0; h < _sim.HitCount; h++) sum += FixView.ToGround(_sim.HitX[h], _sim.HitY[h]);
                    if (_sim.HitCount > 0)
                    {
                        if (firstBlow < 0) { firstBlow = _sim.CurrentTick; _speed = 1; }
                        focus = focus == Vector3.Zero ? sum / _sim.HitCount : focus.Lerp(sum / _sim.HitCount, 0.05f);
                    }
                    if (firstBlow < 0 && _sim.CurrentTick > 20 * 240) break;
                    _rig.Focus = focus;
                    _rig.Distance = 40f;
                }
                _paused = true;
            }
            else
            {
                _paused = true;
                TeamState info = _sim.TeamInfo(0);
                focus = FixView.ToGround(info.TownX, info.TownY);
            }

            float[] distances = battle ? new[] { 13f, 38f, 110f } : new[] { 34f, 105f, 380f };
            string[] views = battle ? new[] { "close", "battle", "high" } : new[] { "street", "town", "country" };
            Image[][] taken = new Image[views.Length][];
            for (int v = 0; v < views.Length; v++) taken[v] = new Image[looks.Length];
            Rid viewport = GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;

            for (int n = 0; n < looks.Length; n++)
            {
                Look look = looks[n];
                _lookOverride = look.Name;
                ApplySettings();
                _hud.Visible = false;
                for (int v = 0; v < views.Length; v++)
                {
                    _rig.Focus = focus;
                    _rig.Distance = distances[v];
                    // Long enough for the noise pictures to be made, the shaders built and
                    // the mist and the shade in the creases to settle.
                    await ToSignal(GetTree().CreateTimer(v == 0 ? 1.6 : 0.7), SceneTreeTimer.SignalName.Timeout);
                    if (v == 0)
                    {
                        double gpu = 0, cpu = 0;
                        const int Frames = 40;
                        for (int f = 0; f < Frames; f++)
                        {
                            await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                            gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
                            cpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport);
                        }
                        GD.Print("Look ", look.Name.PadRight(10), "  graphics card ", (gpu / Frames).ToString("0.00"), " ms a frame, render thread ",
                            (cpu / Frames).ToString("0.00"), " ms  (", DisplayServer.WindowGetSize(), ", ", _sim.AliveCount(0) + _sim.AliveCount(1), " soldiers, close view)");
                    }
                    await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                    Image picture = GetViewport().GetTexture().GetImage();
                    picture.SavePng(folder + "/" + views[v] + "_" + n + "_" + look.Name + ".png");
                    taken[v][n] = picture;
                    if (drift > 0.0 && v == 1)
                    {
                        // The same view again a while later. Nothing in it has moved but what
                        // drifts (cloud shadows, wind on the grass), so laying the two over
                        // each other shows how far that went in the time.
                        await ToSignal(GetTree().CreateTimer(drift), SceneTreeTimer.SignalName.Timeout);
                        await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                        GetViewport().GetTexture().GetImage().SavePng(folder + "/" + views[v] + "_" + n + "_" + look.Name + "_later.png");
                    }
                }
            }

            // One sheet per view: every look side by side, three to a row, in the order of
            // view/Looks.cs, each no more than 1280 across.
            for (int v = 0; v < views.Length; v++)
            {
                int columns = 3, rows = (looks.Length + columns - 1) / columns;
                int w = Mathf.Min(taken[v][0].GetWidth(), 1280), h = taken[v][0].GetHeight() * w / taken[v][0].GetWidth();
                Image sheet = Image.CreateEmpty(columns * w, rows * h, false, Image.Format.Rgb8);
                for (int n = 0; n < looks.Length; n++)
                {
                    Image small = (Image)taken[v][n].Duplicate();
                    small.Convert(Image.Format.Rgb8);
                    small.Resize(w, h, Image.Interpolation.Lanczos);
                    sheet.BlitRect(small, new Rect2I(0, 0, w, h), new Vector2I((n % columns) * w, (n / columns) * h));
                }
                sheet.SavePng(folder + "/sheet_" + views[v] + ".png");
                GD.Print("Saved ", folder, "/sheet_", views[v], ".png  (", string.Join(", ", System.Array.ConvertAll(looks, l => l.Title)), ")");
            }
            GetTree().Quit();
        }

        /// <summary>
        /// For checking how towns look without playing to them: started with
        /// `-- --world=generated:3:5:forest --town-shots=FOLDER`, the game looks at each
        /// side's town in turn and saves a picture of each into the folder; then it has
        /// every side build a farm, waits for them to go up, takes each town again with
        /// its farm (and one close picture of your own), and quits.
        /// </summary>
        private async void TownShots(string folder)
        {
            _hud.Visible = false;
            _paused = true;
            for (int round = 0; round < 2; round++)
            {
                for (int team = 0; team < _sim.TeamCount; team++)
                {
                    TeamState info = _sim.TeamInfo(team);
                    if (!info.HasTown) continue;
                    _rig.Focus = FixView.ToGround(info.TownX, info.TownY);
                    _rig.Distance = 105f;
                    await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
                    await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                    string file = folder.TrimEnd('/') + "/town_" + team + "_" + _config.Units[info.UnitType].Name + (round == 1 ? "_farm" : "") + ".png";
                    GetViewport().GetTexture().GetImage().SavePng(file);
                    GD.Print("Saved ", file);
                }
                if (round == 1) break;

                // A farm for every side, ordered the way a player orders one.
                int mine = _activeTeam;
                for (int team = 0; team < _sim.TeamCount; team++)
                {
                    if (!_sim.TeamInfo(team).HasTown) continue;
                    _activeTeam = team;
                    Send(Command.Build(0, 0, 0, BuildingKind.Farm));
                }
                _activeTeam = mine;
                int until = _sim.CurrentTick + _config.FarmBuildTicks + 10;
                _paused = false;
                _speed = 8;
                while (_sim.CurrentTick < until) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                _paused = true;
                _speed = 1;
            }

            // Your own farm from close by, with the labels on, to see what it is made of.
            _hud.Visible = true;
            if (MiddleOfFirst(_activeTeam, BuildingKind.Farm, out Vector3 farm))
            {
                _rig.Focus = farm;
                _rig.Distance = 34f;
                await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
                await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                string file = folder.TrimEnd('/') + "/farm_close.png";
                GetViewport().GetTexture().GetImage().SavePng(file);
                GD.Print("Saved ", file);
            }
            GetTree().Quit();
        }

        /// <summary>Where on the ground a side's first building of a kind stands. False if it has none.</summary>
        private bool MiddleOfFirst(int team, BuildingKind kind, out Vector3 middle)
        {
            float cell = _sim.Map.CellSizeUnits;
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team != team || b.Kind != kind || !b.Alive) continue;
                middle = new Vector3((b.CellX + b.CellW / 2f) * cell, 0f, (b.CellY + b.CellH / 2f) * cell);
                return true;
            }
            middle = Vector3.Zero;
            return false;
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
            string land = _generateStyle == MapStyle.Forest ? "Deep forest" : _generateStyle == MapStyle.Grove ? "The grove" : "Open country";
            Notice(land + ", " + _generatePlayers + " players.  Seed " + seed);
            if (_showDebug) GD.Print("New " + (_generateStyle == MapStyle.Open ? "map" : land.ToLowerInvariant()) + " for " + _generatePlayers + " players, " + _sim.Map.Width * _sim.Map.CellSizeUnits + " m across (seed " + seed
                + "). G makes another. The kind of map and the number of players are set in Settings.");
        }

        /// <summary>Starts the current scenario again, generated or not.</summary>
        private void Restart()
        {
            LoadScenario(_scenarioIndex, null, _generated);
        }

        private void LoadScenario(int index, Replay? replay = null, MapGenOptions? generated = null)
        {
            // Only StartOnlineMatch loads an online match. Loading anything else leaves one.
            bool online = _netStarting;
            _netStarting = false;
            if (!online) LeaveOnlineMatch();
            _netMatch = online;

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
                scenarioJson = ReadText(_scenarioPath ?? "res://data/scenarios/" + ScenarioFiles[index] + ".json");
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
            // The battle behind the main menu is always two middling players: it is there to be watched.
            // Online, the computer plays every side no person has, on every player's machine alike.
            _ai = replay != null || scenario.Towns.Length == 0 ? null
                : _netMatch ? AiDirector.ForSides(scenario, _net!.HumanSides, _aiLevel)
                : new AiDirector(scenario, _backdrop ? -1 : HumanTeam, _backdrop ? AiLevel.Medium : _aiLevel);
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
                if (t >= _sim.TeamCount) continue;      // the goblins of a camp: on the map, but not one of the sides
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
            _pickedBuildings.Clear();
            _groupOf = new byte[_sim.Capacity];
            _pickedCount = 0;
            _activeTeam = HumanTeam;
            _accumulator = 0;
            _tickSamples = 0;
            System.Array.Clear(_sequence, 0, _sequence.Length);
            // Scripted scenarios start paused so the setup can be seen first.
            _paused = scenario.Orders.Length > 0 && replay == null && !_netMatch;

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
            UpdateOnline(delta);
            // Offline the sim waits while the menu is open. Online it cannot wait for
            // anything: it runs whenever the server has sent the next turn.
            bool running = _netMatch ? OnlineReady(delta, tickSeconds) : !_paused && !_menu.IsOpen;
            if (running)
            {
                _accumulator += delta * (_netMatch ? _netPace : _speed);
                int ticks = 0;
                int most = _netMatch ? _netMost : MaxTicksPerFrame;
                while (_accumulator >= tickSeconds && ticks < most && (!_netMatch || OnlineFrameHasTime()))
                {
                    _ai?.BeforeTick(_sim);
                    _watch.Restart();
                    _sim.Tick();
                    _watch.Stop();
                    _tickMs[_tickSamples % _tickMs.Length] = _watch.Elapsed.TotalMilliseconds;
                    _tickSamples++;
                    ForgetTheDead();
                    _soldiers.CollectBlood(_sim);
                    _soldiers.CollectDeaths(_sim, _rig.Focus, _rig.Distance);
                    // Running flat out to catch an online match up, the fallen are kept but
                    // minutes of blood, arrows and noise are not all let off at once.
                    if (!_netCatchingUp)
                    {
                        if (!_backdrop) _music.ReportBlows(BlowsInvolving(HumanTeam));
                        _blood.Collect(_sim, _rig.Distance);
                        _gore.CollectDeaths(_sim, _rig.Distance, _soldiers);
                        _arrows.Collect(_sim);
                        AddCombatCameraShake();
                        _battleAudio.CollectCombat(_sim, _rig.Focus, _rig.Distance, _backdrop);
                    }
                    _recorder.AfterTick(_sim);
                    if (_netMatch) OnlineAfterTick();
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
            _arrows.SetPace(running ? _speed : 0f);     // magic hangs in the air while the game is stopped
            if (animDelta > 0.0)
            {
                _gore.Step((float)animDelta, _blood);
                _arrows.Step(_sim, (float)animDelta);
                _battleAudio.Advance((float)animDelta);     // arrows are heard landing as they are seen to
            }

            // A picked building that has fallen, or is no longer yours to command, is let go.
            for (int n = _pickedBuildings.Count - 1; n >= 0; n--)
            {
                int id = _pickedBuildings[n];
                if (id >= _sim.Buildings.Length || !_sim.Buildings[id].Alive || _sim.Buildings[id].Team != _activeTeam) _pickedBuildings.RemoveAt(n);
            }
            _regimentLayer.PickedBuildings = _pickedBuildings;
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
            if (_ai != null && _ai.Count > 0) text.Append("   computer: ").Append(_ai.Level.ToString().ToLowerInvariant());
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
            AppendOnlineReadOut(text);
            text.Append("\n\nTest keys (only while this read-out shows):  F1-F8, F12 scenario   R restart   G new map   K archer demo   Tab switch side   F formation style   F10 play replay   L next look")
                .Append("\nAlways:  F9 save replay   F11 fullscreen   PrtSc screenshot   ` this read-out");
            if (_overlay.Visible) _overlay.Text = text.ToString();

            // For the player: one or two short lines, only when there is something to say.
            string status = _paused ? "Paused" : _speed != 1 ? "Speed x" + _speed : "";
            if (_playing != null) status += (status.Length > 0 ? "   " : "") + "Replay";
            if (_netMatch) status = OnlineStatus();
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
            _pickedBuildings.Clear();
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
            if (_takingPictures) return;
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
            // While pictures are being taken for comparison nothing may move the camera.
            if (_takingPictures) return;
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
                if (hotkey.Keycode == Key.K && _showDebug && !_netMatch)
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
                        if (!button.Pressed) break;
                        // With a building picked and no soldiers, it is that building's rally point.
                        if (_pickedCount == 0 && _pickedBuildings.Count > 0) OrderRallyPoint(button.Position);
                        // Ctrl: attack-move. Shift: do it after what they are already doing.
                        else OrderMove(button.Position, button.CtrlPressed, button.ShiftPressed);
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
                // A playtester lost a match to a stray G. Keys that throw the match away or
                // hand you another side are for testing, and work only with the developer
                // read-out showing; a player starts again from the menu (Esc).
                if (_netMatch && IsOfflineOnlyKey(key.Keycode))
                {
                    Notice(key.Keycode == Key.Space || key.Keycode == Key.Bracketleft || key.Keycode == Key.Bracketright
                        ? "An online match cannot be paused or sped up."
                        : "That key is off in an online match.");
                    return;
                }
                if (!_showDebug && IsTestKey(key.Keycode))
                {
                    Notice("That is a test key. Test keys are off: the key left of 1 turns them on.");
                    return;
                }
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
                    case Key.Delete:
                    case Key.Backspace:
                        OrderDemolishBuildings();
                        break;
                    case Key.L:
                    {
                        // The next look, for comparing them on the same battle. Not saved:
                        // the one to keep is chosen in Settings.
                        if (!_showDebug) break;
                        Look next = Looks.All[(Looks.IndexOf(_looks.Current.Name) + 1) % Looks.All.Length];
                        _lookOverride = next.Name;
                        ApplySettings();
                        Notice("Look: " + next.Title + ".  " + next.Blurb);
                        break;
                    }
                    case Key.Tab:
                        _activeTeam = (_activeTeam + 1) % _sim.TeamCount;
                        ClearPicked();
                        break;
                    case Key.Space: _paused = !_paused; break;
                    case Key.R: Restart(); break;
                    case Key.G:
                        if (_pickedCount > 0) OrderGuard();
                        else if (_showDebug && _net == null) StartGenerated(_generatePlayers);
                        break;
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
                    case Key.N: OrderBuildArcheryRange(); break;
                    case Key.M: OrderBuildStables(); break;
                    case Key.C: OrderBuildFarm(); break;
                    case Key.T: OrderTrain(); break;
                    case Key.Y: OrderTrainArchers(); break;
                    case Key.U: OrderTrainRiders(); break;
                    case Key.V: OrderToggleAutoTrain(); break;
                    case Key.F9: SaveReplay(); break;
                    case Key.F10: PlayLastReplay(); break;
                }
            }
        }

        /// <summary>Keys that restart, replace the match or change sides: live only while the developer read-out shows.</summary>
        private static bool IsTestKey(Key key)
        {
            switch (key)
            {
                case Key.R: case Key.F: case Key.K: case Key.Tab:
                case Key.F1: case Key.F2: case Key.F3: case Key.F4: case Key.F5: case Key.F6: case Key.F7: case Key.F8:
                case Key.F10: case Key.F12:
                    return true;
                default:
                    return false;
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
            if (found < 0)
            {
                // No soldier there: a building, perhaps. Twice picks every one of that kind.
                int building = BuildingAt(screen);
                if (building < 0) return;
                if (!_pickedBuildings.Contains(building)) _pickedBuildings.Add(building);
                if (twice)
                {
                    var all = _sim.Buildings;
                    for (int id = 0; id < all.Length; id++)
                    {
                        if (all[id].Alive && all[id].Team == _activeTeam && all[id].Kind == all[building].Kind && !_pickedBuildings.Contains(id)) _pickedBuildings.Add(id);
                    }
                }
                return;
            }
            _pickedBuildings.Clear();           // soldiers and buildings are not picked together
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
            _foodLabel = ResourceBar(resources, "Icon_PictoIcon_Eat.png", StoneTheme.TextLight,
                "Food: what your army eats, of what your headquarters and farms can feed. A rider eats for two. Build farms to keep a bigger army.", 74);
            _minesLabel = ResourceBar(resources, "Icon_ItemIcon_Pickax.png", StoneTheme.TextLight, "Mines held, of all the mines on the map", 48);
            _armyLabel = ResourceBar(resources, "Icon_ItemIcon_Sword_A.png", StoneTheme.TextLight, "Soldiers alive", 40);
            _barracksLabel = ResourceBar(resources, "Icon_PictoIcon_Tent.png", StoneTheme.TextLight, "Barracks and archery ranges (and those still being built), and soldiers waiting to be trained", 36);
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

            // A command card, as strategy games have them: small square buttons with a
            // picture, the key on one corner and the price underneath (see ActionButton).
            // The owner asked for it after buttons that spelled everything out in words
            // grew to fill the lower third of the screen. Each column is one kind of
            // soldier: the top square trains it, the square under that builds the place
            // that trains it. What a square does is said in the line at the bottom while
            // the pointer is on it.
            //
            // Every square is the same stone (the owner: "why are soldiers blue and others
            // brown?"). The one colour is green, which means "this is on" and nothing else:
            // a playtester was thrown by a train button that was always green.
            GridContainer actions = new GridContainer { Columns = 5 };
            actions.AddThemeConstantOverride("h_separation", 5);
            actions.AddThemeConstantOverride("v_separation", 3);
            column.AddChild(actions);

            TownRow(actions, "Train");
            _trainButton = TownAction(actions, "T", "Icon_ItemIcon_Sword_A.png", OrderTrain, StoneTheme.ButtonTint.Stone, confirm: true);
            _trainArchersButton = TownAction(actions, "Y", "Icon_ItemIcon_Arrow.png", OrderTrainArchers, StoneTheme.ButtonTint.Stone, confirm: true);
            _trainRidersButton = TownAction(actions, "U", "Icon_PictoIcon_Helmet.png", OrderTrainRiders, StoneTheme.ButtonTint.Stone, confirm: true);
            _autoButton = TownAction(actions, "V", "Icon_PictoIcon_Reload.png", OrderToggleAutoTrain, StoneTheme.ButtonTint.Stone, confirm: false);

            TownRow(actions, "Build");
            _buildButton = TownAction(actions, "B", "Icon_PictoIcon_Tent.png", OrderBuildBarracks, StoneTheme.ButtonTint.Stone, confirm: true);
            _buildRangeButton = TownAction(actions, "N", "Icon_ItemIcon_Target.png", OrderBuildArcheryRange, StoneTheme.ButtonTint.Stone, confirm: true);
            _buildStablesButton = TownAction(actions, "M", "Icon_ItemIcon_Horseshoes.png", OrderBuildStables, StoneTheme.ButtonTint.Stone, confirm: true);
            // The fourth column is not a kind of soldier: a farm trains nobody, it feeds them.
            // The same picture as the food on the top row, so the one is seen to raise the other.
            _buildFarmButton = TownAction(actions, "C", "Icon_PictoIcon_Eat.png", OrderBuildFarm, StoneTheme.ButtonTint.Stone, confirm: true);

            // One line, two rows deep, that says what the square under the pointer does,
            // or else what is going on or what to do next. Its size is fixed, so the card
            // never changes shape as the words do.
            _townHint = new Label
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ClipText = true,
                MaxLinesVisible = 2,
                CustomMinimumSize = new Vector2(0, 33),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            _townHint.AddThemeFontSizeOverride("font_size", StoneTheme.FontSmall);
            _townHint.AddThemeConstantOverride("line_spacing", 0);
            column.AddChild(_townHint);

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

        /// <summary>A small heading across the town panel's three columns: "Train", "Build".</summary>
        private static void TownRow(GridContainer grid, string title)
        {
            Label heading = new Label { Text = title, VerticalAlignment = VerticalAlignment.Top, MouseFilter = Control.MouseFilterEnum.Ignore };
            heading.AddThemeFontSizeOverride("font_size", StoneTheme.FontSmall);
            heading.AddThemeColorOverride("font_color", StoneTheme.TextGold.Darkened(0.12f));
            // Level with the middle of the squares beside it, not with the prices under them.
            heading.CustomMinimumSize = new Vector2(0, ActionButton.Side);
            heading.VerticalAlignment = VerticalAlignment.Center;
            heading.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            grid.AddChild(heading);
        }

        /// <summary>
        /// Gives every town button the width of the widest thing it can ever say, so the
        /// panel does not shift as gold and batch sizes change (the owner saw it move).
        /// Done once per people, since the unit names are what differ.
        /// </summary>
        private void FixTownButtonWidths(string soldiers, string archers, string riders)
        {
            float soldiersWide = 0f, archersWide = 0f, ridersWide = 0f, costWide = 0f, riderCostWide = 0f;
            for (int n = 1; n <= TrainBatch; n++)
            {
                soldiersWide = Mathf.Max(soldiersWide, ActionButton.Measure("Train " + n + " " + soldiers));
                archersWide = Mathf.Max(archersWide, ActionButton.Measure("Train " + n + " " + archers));
                ridersWide = Mathf.Max(ridersWide, ActionButton.Measure("Train " + n + " " + riders));
                costWide = Mathf.Max(costWide, ActionButton.Measure((n * _config.SoldierCost).ToString()));
                riderCostWide = Mathf.Max(riderCostWide, ActionButton.Measure((n * _config.RiderCost).ToString()));
            }
            float buildCostWide = Mathf.Max(
                Mathf.Max(ActionButton.Measure(_config.BarracksCost.ToString()), ActionButton.Measure(_config.ArcheryRangeCost.ToString())),
                Mathf.Max(ActionButton.Measure(_config.StablesCost.ToString()), ActionButton.Measure(_config.FarmCost.ToString())));
            _trainButton.Reserve(soldiersWide, costWide);
            _trainArchersButton.Reserve(archersWide, costWide);
            _trainRidersButton.Reserve(ridersWide, riderCostWide);
            _autoButton.Reserve(Mathf.Max(ActionButton.Measure("Keep training: on"), ActionButton.Measure("Keep training: off")), 0f);
            _buildButton.Reserve(ActionButton.Measure("Barracks"), buildCostWide);
            _buildRangeButton.Reserve(ActionButton.Measure("Archery range"), buildCostWide);
            _buildStablesButton.Reserve(ActionButton.Measure("Stables"), buildCostWide);
            _buildFarmButton.Reserve(ActionButton.Measure("Farm"), buildCostWide);
        }

        /// <summary>Puts how many are in training on the corner of a train square.</summary>
        private static void ShowTraining(ActionButton button, int standing, int working, int queued, bool auto)
        {
            // With "keep training" on they are paid for one at a time, so a count of one would only flicker.
            bool counting = working > 0 && (queued > 1 || (queued == 1 && !auto));
            button.SetBadge(counting ? queued.ToString() : "");
        }

        private ActionButton TownAction(Container parent, string key, string icon, System.Action pressed, StoneTheme.ButtonTint tint, bool confirm, bool showCost = true)
        {
            ActionButton button = new ActionButton(key, icon, showCost);
            button.SetTint(tint);
            button.Pressed += pressed;
            button.MouseEntered += () => _hoverAction = button;
            button.MouseExited += () => { if (_hoverAction == button) _hoverAction = null; };
            _uiAudio.WireButton(button, confirm);
            parent.AddChild(button);
            return button;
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
            TownTally town = TallyTown(team);
            int mines = 0;
            foreach (CapturePoint point in _sim.CapturePoints) if (point.Owner == team) mines++;

            int gold = _sim.Gold(team);
            _factionLabel.Text = _teamLabel[team];
            Color teamCol = team < TeamColors.Body.Length ? TeamColors.Body[team].Lightened(0.35f) : StoneTheme.TextGold;
            _factionLabel.AddThemeColorOverride("font_color", teamCol);

            _goldLabel.Text = gold.ToString();
            _incomeLabel.Text = "+" + _sim.IncomePerSecond(team) + "/s";
            _minesLabel.Text = mines + " / " + _sim.CapturePoints.Length;
            int food = _sim.FoodCap(team), eaten = _sim.FoodUsed(team);
            bool foodShort = food > 0 && eaten >= food;
            _foodLabel.Text = eaten + " / " + food;
            _foodLabel.AddThemeColorOverride("font_color", foodShort ? FoodShort : StoneTheme.TextLight);
            // Said once each time it happens: with "keep training" on, nothing else shows why the barracks has stopped.
            if (foodShort && !_foodWasShort && team == HumanTeam && _playing == null && !_sim.IsDefeated(team) && _sim.Winner < 0)
                Notice("Your army is as big as you can feed. Build a farm to train more.");
            _foodWasShort = foodShort;
            _armyLabel.Text = _sim.AliveCount(team).ToString();
            _barracksLabel.Text = town.Working + (town.Standing > town.Working ? " (+" + (town.Standing - town.Working) + ")" : "");
            _queueLabel.Text = town.Queued > 0 ? town.Queued + " queued" : "";

            bool canAct = !_sim.IsDefeated(team) && _sim.Winner < 0 && _playing == null;
            string noSoldiers = WhyNoTraining(team, town, BuildingKind.Barracks, gold);
            string noArchers = WhyNoTraining(team, town, BuildingKind.ArcheryRange, gold);
            string noRiders = WhyNoTraining(team, town, BuildingKind.Stables, gold);
            string noBarracks = WhyNoBuilding(team, gold, BuildingKind.Barracks);
            string noRange = WhyNoBuilding(team, gold, BuildingKind.ArcheryRange);
            string noStables = WhyNoBuilding(team, gold, BuildingKind.Stables);
            string noFarm = WhyNoBuilding(team, gold, BuildingKind.Farm);

            // The train buttons say what a press will really get: a full batch, or as many
            // as there is gold and food for (the sim trains what can be paid for and fed, and no more).
            int unit = _sim.TeamInfo(team).UnitType;
            int batch = TrainCount(team, BuildingKind.Barracks, gold, _config.SoldierCost);
            int archerBatch = TrainCount(team, BuildingKind.ArcheryRange, gold, _config.SoldierCost);
            int riderBatch = TrainCount(team, BuildingKind.Stables, gold, _config.RiderCost);
            string soldiers = _config.Units[unit].Title;
            string archers = _config.Units[_config.FindArcherFor(unit)].Title;
            string riders = _config.Units[_config.FindRiderFor(unit)].Title;
            string each = "Each costs " + _config.SoldierCost + " gold. They come out one at a time and form up outside the town.";
            string eachRider = "Each costs " + _config.RiderCost + " gold and eats for two. Fast, tough mounted shock troops.";
            if (unit != _townButtonsFor)
            {
                _townButtonsFor = unit;
                FixTownButtonWidths(soldiers, archers, riders);
            }
            _trainButton.Say("Train " + batch + " " + soldiers, batch * _config.SoldierCost);
            _trainButton.Allow(canAct && noSoldiers.Length == 0, noSoldiers.Length > 0 ? noSoldiers
                : "Train " + batch + " " + soldiers + " at your barracks. They fight hand to hand. " + each);
            _trainArchersButton.Say("Train " + archerBatch + " " + archers, archerBatch * _config.SoldierCost);
            _trainArchersButton.Allow(canAct && noArchers.Length == 0, noArchers.Length > 0 ? noArchers
                : "Train " + archerBatch + " " + archers + " at your archery range. They fight from a distance. " + each);
            _trainRidersButton.Say("Train " + riderBatch + " " + riders, riderBatch * _config.RiderCost);
            _trainRidersButton.Allow(canAct && noRiders.Length == 0, noRiders.Length > 0 ? noRiders
                : "Train " + riderBatch + " " + riders + " at your stables. " + eachRider);

            ShowTraining(_trainButton, town.Barracks, town.BarracksWorking, town.QueuedSoldiers, town.Auto);
            ShowTraining(_trainArchersButton, town.Ranges, town.RangesWorking, town.QueuedArchers, town.Auto);
            ShowTraining(_trainRidersButton, town.Stables, town.StablesWorking, town.QueuedRiders, town.Auto);

            _autoButton.Say("Keep training: " + (town.Auto ? "on" : "off"));
            _autoButton.Allow(canAct && town.Standing > 0, town.Standing == 0 ? "Build a barracks, archery range, or stables first."
                : town.Auto ? "On: every training building trains whenever there is gold. Press to stop."
                : "Off. Switch it on and every barracks, archery range, and stables trains whenever there is gold.");
            if (town.Auto != _autoButtonStyledOn)
            {
                _autoButtonStyledOn = town.Auto;
                _autoButton.SetTint(town.Auto ? StoneTheme.ButtonTint.Green : StoneTheme.ButtonTint.Stone);
            }

            _buildButton.Say("Build a barracks", _config.BarracksCost);
            _buildButton.Allow(canAct && noBarracks.Length == 0, noBarracks.Length > 0 ? noBarracks
                : "Build a barracks on the next free plot in your town. " + soldiers + " are trained there. More barracks train them faster.");
            _buildRangeButton.Say("Build an archery range", _config.ArcheryRangeCost);
            _buildRangeButton.Allow(canAct && noRange.Length == 0, noRange.Length > 0 ? noRange
                : "Build an archery range on the next free plot in your town. " + archers + " are trained there, and nowhere else.");
            _buildStablesButton.Say("Build a stables", _config.StablesCost);
            _buildStablesButton.Allow(canAct && noStables.Length == 0, noStables.Length > 0 ? noStables
                : "Build stables on the next free plot in your town. " + riders + " are trained there, and nowhere else.");
            _buildFarmButton.Say("Build a farm", _config.FarmCost);
            _buildFarmButton.Allow(canAct && noFarm.Length == 0, noFarm.Length > 0 ? noFarm
                : "Build a farm on the next free plot in your town. It feeds " + _config.FarmFood + " more soldiers, so you can keep a bigger army.");

            // The line under the buttons: what is stopping you, or else what is happening.
            string hint;
            bool warn = false;
            if (!canAct) hint = _playing != null ? "Watching a replay." : "";
            else if (_pickedBuildings.Count > 0 && _pickedCount == 0) hint = "Right-click the ground to set its rally point.";
            else if (town.Standing == 0) { hint = "Build a barracks first: soldiers are trained there."; warn = true; }
            else if (town.Working == 0) { hint = "Being built. You can train when it is finished."; warn = true; }
            else if (gold < _config.SoldierCost && town.Queued == 0) { hint = "Not enough gold to train."; warn = true; }
            else if (foodShort) { hint = "Your army is as big as you can feed. Build a farm."; warn = true; }
            else if (town.Queued > 0) hint = "Training " + town.Queued + ". They gather outside their building.";
            else if (town.Auto) hint = "Training as gold comes in.";
            else hint = "Click a building, then right-click the ground, to set its rally point.";
            // The pointer on a square: say what that square does (or why it cannot be pressed).
            if (_hoverAction != null && _hoverAction.IsVisibleInTree())
            {
                hint = _hoverAction.Line;
                warn = _hoverAction.Disabled;
            }
            if (_townHint.Text != hint)
            {
                _townHint.Text = hint;
                _townHint.AddThemeColorOverride("font_color", warn ? StoneTheme.TextGold : StoneTheme.TextMuted.Lightened(0.3f));
            }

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

        /// <summary>What one side's town has to train with. Counted fresh each time: the panel and the orders both ask.</summary>
        private struct TownTally
        {
            /// <summary>Barracks, archery ranges, and stables standing, finished or not.</summary>
            public int Barracks, Ranges, Stables;
            /// <summary>Those of them that are finished and can train.</summary>
            public int BarracksWorking, RangesWorking, StablesWorking;
            /// <summary>Soldiers, archers, and riders paid for and not yet trained.</summary>
            public int QueuedSoldiers, QueuedArchers, QueuedRiders;
            /// <summary>"Keep training" is on somewhere; recruits are being sent to a group in the field.</summary>
            public bool Auto, Rallied;
            /// <summary>Recruits are being sent to a waypoint the player put on the map.</summary>
            public bool Waypoint;

            public int Standing { get { return Barracks + Ranges + Stables; } }
            public int Working { get { return BarracksWorking + RangesWorking + StablesWorking; } }
            public int Queued { get { return QueuedSoldiers + QueuedArchers + QueuedRiders; } }
        }

        private TownTally TallyTown(int team)
        {
            TownTally tally = default;
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team != team || !b.Trains || !b.Alive) continue;
                if (b.Kind == BuildingKind.ArcheryRange) { tally.Ranges++; tally.QueuedArchers += b.Waiting; if (b.Working) tally.RangesWorking++; }
                else if (b.Kind == BuildingKind.Stables) { tally.Stables++; tally.QueuedRiders += b.Waiting; if (b.Working) tally.StablesWorking++; }
                else { tally.Barracks++; tally.QueuedSoldiers += b.Waiting; if (b.Working) tally.BarracksWorking++; }
                tally.Auto |= b.AutoTrain;
                tally.Rallied |= b.Rally >= 0;
                tally.Waypoint |= b.Waypoint && b.Rally < 0;
            }
            return tally;
        }

        /// <summary>How many units one press of Train gets with this much gold: a batch, or what can be paid for and fed.</summary>
        private int TrainCount(int team, BuildingKind where, int gold, int unitCost)
        {
            int affordable = unitCost > 0 ? gold / unitCost : TrainBatch;
            int fed = FedCount(team, where);
            if (fed < affordable) affordable = fed;
            return affordable >= 1 && affordable < TrainBatch ? affordable : TrainBatch;
        }

        /// <summary>How many more of what a kind of building trains the side has food for.</summary>
        private int FedCount(int team, BuildingKind where)
        {
            int eats = _sim.FoodOf(where, team);
            return eats > 0 ? _sim.FoodFree(team) / eats : int.MaxValue;
        }

        private const string NoFood = "No food to spare: your army eats all that your headquarters and farms can feed. Build a farm.";

        /// <summary>
        /// Why units cannot be trained just now, in words for the player.
        /// Empty when they can.
        /// </summary>
        private string WhyNoTraining(int team, TownTally town, BuildingKind kind, int gold)
        {
            if (kind == BuildingKind.ArcheryRange)
            {
                if (town.Ranges == 0) return "Build an archery range first: archers are trained there.";
                if (town.RangesWorking == 0) return "Your archery range is still being built.";
                if (gold < _config.SoldierCost) return "Not enough gold to train an archer.";
                if (FedCount(team, kind) < 1) return NoFood;
                return "";
            }
            if (kind == BuildingKind.Stables)
            {
                if (town.Stables == 0) return "Build stables first: mounted riders are trained there.";
                if (town.StablesWorking == 0) return "Your stables are still being built.";
                if (gold < _config.RiderCost) return "Not enough gold to train a rider.";
                if (FedCount(team, kind) < 1) return NoFood;
                return "";
            }
            if (town.Barracks == 0) return "Build a barracks first: soldiers are trained there.";
            if (town.BarracksWorking == 0) return "Your barracks is still being built.";
            if (gold < _config.SoldierCost) return "Not enough gold to train a soldier.";
            if (FedCount(team, kind) < 1) return NoFood;
            return "";
        }

        /// <summary>Why a barracks, archery range, or stables cannot be built just now. Empty when it can.</summary>
        private string WhyNoBuilding(int team, int gold, BuildingKind kind)
        {
            int cost = kind == BuildingKind.ArcheryRange ? _config.ArcheryRangeCost
                : kind == BuildingKind.Stables ? _config.StablesCost
                : kind == BuildingKind.Farm ? _config.FarmCost
                : _config.BarracksCost;
            string label = kind == BuildingKind.ArcheryRange ? "An archery range"
                : kind == BuildingKind.Stables ? "Stables"
                : kind == BuildingKind.Farm ? "A farm"
                : "A barracks";
            if (_sim.FreePlots(team) == 0) return "There is no room left in the town to build.";
            if (gold < cost) return label + " costs " + cost + " gold. You have " + gold + ".";
            return "";
        }

        private void OrderBuildBarracks() { OrderBuilding(BuildingKind.Barracks); }

        private void OrderBuildArcheryRange() { OrderBuilding(BuildingKind.ArcheryRange); }

        private void OrderBuildStables() { OrderBuilding(BuildingKind.Stables); }

        private void OrderBuildFarm() { OrderBuilding(BuildingKind.Farm); }

        private void OrderBuilding(BuildingKind kind)
        {
            if (_playing != null || !_sim.TeamInfo(_activeTeam).HasTown) return;
            // Pressing the key when it cannot be done says why, where a dead button would say nothing.
            string why = WhyNoBuilding(_activeTeam, _sim.Gold(_activeTeam), kind);
            if (why.Length > 0) { Notice(why); return; }
            _battleAudio.PlayBuildBarracks();
            Send(Command.Build(0, 0, 0, kind));
        }

        private void OrderTrain() { OrderTraining(BuildingKind.Barracks); }

        private void OrderTrainArchers() { OrderTraining(BuildingKind.ArcheryRange); }

        private void OrderTrainRiders() { OrderTraining(BuildingKind.Stables); }

        /// <summary>
        /// Queues a batch of recruits at whichever of your matching buildings has the shortest queue.
        /// </summary>
        private void OrderTraining(BuildingKind where)
        {
            if (_playing != null || !_sim.TeamInfo(_activeTeam).HasTown) return;
            string why = WhyNoTraining(_activeTeam, TallyTown(_activeTeam), where, _sim.Gold(_activeTeam));
            if (why.Length > 0) { Notice(why); return; }

            // At a building of that kind the player has picked, if there is one; else
            // wherever the queue is shortest.
            int best = -1;
            var buildings = _sim.Buildings;
            foreach (int id in _pickedBuildings)
            {
                if (id >= buildings.Length || buildings[id].Team != _activeTeam || buildings[id].Kind != where || !buildings[id].Working) continue;
                if (best < 0 || buildings[id].Waiting < buildings[best].Waiting) best = id;
            }
            for (int id = 0; id < buildings.Length && best < 0; id++)
            {
                Building b = buildings[id];
                if (b.Team != _activeTeam || b.Kind != where || !b.Working) continue;
                int least = id;
                for (int other = id + 1; other < buildings.Length; other++)
                {
                    Building o = buildings[other];
                    if (o.Team == _activeTeam && o.Kind == where && o.Working && o.Waiting < buildings[least].Waiting) least = other;
                }
                best = least;
            }
            if (best < 0) return;
            CommandType cmd = where == BuildingKind.ArcheryRange ? CommandType.TrainArchers
                : where == BuildingKind.Stables ? CommandType.TrainRiders
                : CommandType.Train;
            Send(Command.ToBarracks(0, 0, 0, cmd, best, TrainBatch));
            _battleAudio.PlayTrain();
        }

        private void OrderToggleAutoTrain()
        {
            bool anyOn = false;
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                if (buildings[id].Team == _activeTeam && buildings[id].Trains && buildings[id].Alive) anyOn |= buildings[id].AutoTrain;
            }
            ToEveryBarracks(CommandType.AutoTrain, anyOn ? 0 : 1);
        }

        /// <summary>
        /// Right-click with buildings picked: their rally point. On the ground, new soldiers
        /// from those buildings walk there and gather; on one of the picked buildings
        /// itself, the rally point is cleared and they gather outside the door again.
        /// </summary>
        private void OrderRallyPoint(Vector2 screen)
        {
            if (_playing != null) return;
            int under = BuildingAt(screen);
            bool clear = under >= 0 && _pickedBuildings.Contains(under);
            if (!clear && !_rig.ScreenToGround(screen, out _)) return;         // clicked the sky
            _rig.ScreenToGround(screen, out Vector3 ground);
            var buildings = _sim.Buildings;
            int told = 0;
            foreach (int id in _pickedBuildings)
            {
                if (id >= buildings.Length || !buildings[id].Alive || buildings[id].Team != _activeTeam || !buildings[id].Trains) continue;
                // Ground X and Z are the sim's x and y.
                if (clear) Send(Command.ToBarracks(0, 0, 0, CommandType.Rally, id, -1));
                else Send(Command.RallyPoint(0, 0, 0, id, FixView.ToFix(ground.X), FixView.ToFix(ground.Z)));
                told++;
            }
            if (told == 0) return;
            _battleAudio.PlayOrderMove();
            Notice(clear ? "Rally point cleared: new soldiers gather outside the building." : "Rally point set: new soldiers will gather at the flag.");
        }

        /// <summary>
        /// The building of yours under a point on the screen, or -1. A ray from the camera
        /// against each building's box, since a click on a roof is a long way from the
        /// spot on the ground behind it.
        /// </summary>
        private int BuildingAt(Vector2 screen)
        {
            Camera3D camera = _rig.Camera;
            Vector3 from = camera.ProjectRayOrigin(screen), dir = camera.ProjectRayNormal(screen);
            float cell = _sim.Map.CellSizeUnits;
            var buildings = _sim.Buildings;
            int best = -1;
            float nearest = float.MaxValue;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (!b.Alive || b.Team != _activeTeam) continue;
                Vector3 low = new Vector3(b.CellX * cell, 0f, b.CellY * cell);
                Vector3 high = new Vector3((b.CellX + b.CellW) * cell, b.Kind == BuildingKind.Headquarters ? 9f : 6f, (b.CellY + b.CellH) * cell);
                float enter = 0f, leave = float.MaxValue;
                bool hit = true;
                for (int axis = 0; axis < 3 && hit; axis++)
                {
                    float o = from[axis], d = dir[axis];
                    if (Mathf.Abs(d) < 1e-6f) { hit = o >= low[axis] && o <= high[axis]; continue; }
                    float a = (low[axis] - o) / d, c = (high[axis] - o) / d;
                    if (a > c) { float swap = a; a = c; c = swap; }
                    if (a > enter) enter = a;
                    if (c < leave) leave = c;
                    hit = enter <= leave;
                }
                if (hit && enter < nearest) { nearest = enter; best = id; }
            }
            return best;
        }

        private void ToEveryBarracks(CommandType type, int value)
        {
            var buildings = _sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team == _activeTeam && b.Trains && b.Alive) Send(Command.ToBarracks(0, 0, 0, type, id, value));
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
            if (_netMatch)
            {
                // Online, an order goes to the server and nowhere else. It comes back in a
                // turn, to this game and the others alike, with the tick it runs on.
                if (!_netStopped) _net?.SendOrder(command);
                return;
            }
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
            if (_playing == null) _battleAudio.PlayOrderHold();
        }

        private void OrderGuard()
        {
            if (_pickedCount == 0) return;
            Send(Command.ToSoldiers(0, 0, 0, CommandType.Guard, PickedSoldiers(), Fix.Zero, Fix.Zero));
            if (_playing == null) _battleAudio.PlayOrderAttack();
            Notice("Aggressive stance: units will engage nearby enemies and return to post.");
        }

        private void OrderDemolishBuildings()
        {
            if (_playing != null || _pickedCount > 0 || _pickedBuildings.Count == 0) return;
            var buildings = _sim.Buildings;
            int demolished = 0;
            bool hadHq = false;
            foreach (int id in _pickedBuildings)
            {
                if (id < 0 || id >= buildings.Length || !buildings[id].Alive || buildings[id].Team != _activeTeam) continue;
                if (buildings[id].Kind == BuildingKind.Headquarters) { hadHq = true; continue; }
                Send(Command.Demolish(0, 0, 0, id));
                demolished++;
            }
            if (demolished > 0)
            {
                _pickedBuildings.Clear();
                Notice(demolished == 1 ? "Building demolished (50% gold refunded)." : demolished + " buildings demolished (50% gold refunded).");
            }
            else if (hadHq)
            {
                Notice("Your headquarters cannot be demolished.");
            }
        }
    }
}
