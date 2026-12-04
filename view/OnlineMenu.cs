using System;
using Godot;
using Warhost.Net;

namespace Warhost.View
{
    /// <summary>
    /// "Play online": first where to connect (your name, the server, a room), then the
    /// room itself, where everyone who typed the same room code gathers and the first one
    /// in (the host) chooses the land and starts the match.
    ///
    /// View only. It decides nothing: it raises events and Main talks to the server.
    /// It is opened over the main menu, which keeps its battle running behind.
    /// </summary>
    public partial class OnlineMenu : CanvasLayer
    {
        /// <summary>Name, server address, room code.</summary>
        public event Action<string, string, string>? JoinRequested;
        /// <summary>Back to the main menu, from either screen.</summary>
        public event Action? BackRequested;
        /// <summary>The host pressed Start.</summary>
        public event Action? StartRequested;
        /// <summary>The host changed a choice: sides, land, how well the computer plays.</summary>
        public event Action<int, int, int>? OptionsChanged;
        public event Action<int>? PeopleChanged;

        public static readonly string[] People = { "human", "orc", "elf" };
        private static readonly string[] PeopleNames = { "Humans", "Orcs", "Elves" };
        private const string SavedFile = "user://online.cfg";
        /// <summary>
        /// The studio's own server (a DigitalOcean droplet: see server/README.md), offered
        /// in the Server box until the player types another. Empty would leave the box blank.
        /// </summary>
        private const string DefaultServer = "134.209.217.159";

        private UiAudio? _audio;
        private Control _root = null!;
        private Label _heading = null!;

        // Where to connect.
        private Control _connect = null!;
        private LineEdit _name = null!, _server = null!, _room = null!;
        private Label _message = null!;
        private Button _join = null!;

        // The room.
        private Control _lobby = null!;
        private VBoxContainer _seats = null!;
        private OptionButton _people = null!, _land = null!, _opponents = null!;
        private SpinBox _sides = null!;
        private Button _start = null!;
        private Label _lobbyNote = null!;
        private bool _host;
        private int _shownVersion = -1;

        public bool IsOpen { get { return _root.Visible; } }

        public void Build(UiAudio? audio)
        {
            _audio = audio;
            Layer = 6;          // above the main menu, below the settings menu

            _root = new Control { Name = "Root", Visible = false };
            StoneTheme.Dress(_root);
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(_root);

            // Clicks must not reach the main menu underneath.
            ColorRect veil = new ColorRect { Color = new Color(0.03f, 0.03f, 0.02f, 0.25f), MouseFilter = Control.MouseFilterEnum.Stop };
            veil.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(veil);

            CenterContainer centre = new CenterContainer();
            centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(centre);

            VBoxContainer frame = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            frame.AddThemeConstantOverride("separation", -14);
            centre.AddChild(frame);

            PanelContainer plaque = new PanelContainer
            {
                ZIndex = 2,
                CustomMinimumSize = new Vector2(190, 32),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            };
            plaque.AddThemeStyleboxOverride("panel", StoneTheme.TitlePlaqueStyle());
            frame.AddChild(plaque);
            _heading = new Label { Text = "Play online", HorizontalAlignment = HorizontalAlignment.Center };
            _heading.AddThemeFontSizeOverride("font_size", StoneTheme.FontTitle);
            _heading.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            plaque.AddChild(_heading);

            PanelContainer panel = new PanelContainer { CustomMinimumSize = new Vector2(340, 0) };
            panel.AddThemeStyleboxOverride("panel", StoneTheme.PanelStyle(18f));
            frame.AddChild(panel);

            MarginContainer margin = new MarginContainer();
            margin.AddThemeConstantOverride("margin_left", 2);
            margin.AddThemeConstantOverride("margin_right", 2);
            margin.AddThemeConstantOverride("margin_top", 14);
            margin.AddThemeConstantOverride("margin_bottom", 0);
            panel.AddChild(margin);

            VBoxContainer both = new VBoxContainer();
            margin.AddChild(both);
            BuildConnect(both);
            BuildLobby(both);
        }

        private void BuildConnect(Container parent)
        {
            VBoxContainer column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 6);
            parent.AddChild(column);
            _connect = column;

            GridContainer grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 16);
            grid.AddThemeConstantOverride("v_separation", 5);
            column.AddChild(grid);

            grid.AddChild(RowLabel("Your name"));
            _name = Field("", 16, "What the other players will see.");
            grid.AddChild(_name);

            grid.AddChild(RowLabel("Server"));
            _server = Field("address", 80, "The address of the Warhost server, as whoever runs it gave it to you.\nA port can follow a colon (the usual one is " + Protocol.DefaultPort + ").");
            grid.AddChild(_server);

            grid.AddChild(RowLabel("Room"));
            _room = Field("a word you agree on", 16, "Everyone who types the same room meets in it. The first one in is the host.\nLetters and numbers only.\nTo come back to a match after losing your connection, use the same name and room.");
            _room.TextSubmitted += _ => Join();
            grid.AddChild(_room);

            _message = new Label
            {
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(300, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Visible = false,
            };
            _message.AddThemeFontSizeOverride("font_size", 11);
            _message.AddThemeColorOverride("font_color", StoneTheme.TextGold);
            column.AddChild(_message);

            column.AddChild(new HSeparator());

            _join = new Button { Text = "Join", SizeFlagsHorizontal = Control.SizeFlags.Fill };
            StoneTheme.ApplyButtonTint(_join, StoneTheme.ButtonTint.Green);
            MakeBold(_join);
            _join.Pressed += Join;
            _audio?.WireButton(_join, confirm: true);
            column.AddChild(_join);

            Button back = new Button { Text = "Back", SizeFlagsHorizontal = Control.SizeFlags.Fill };
            back.Pressed += () => BackRequested?.Invoke();
            _audio?.WireButton(back);
            column.AddChild(back);
        }

        private void BuildLobby(Container parent)
        {
            VBoxContainer column = new VBoxContainer { Visible = false };
            column.AddThemeConstantOverride("separation", 6);
            parent.AddChild(column);
            _lobby = column;

            _seats = new VBoxContainer();
            _seats.AddThemeConstantOverride("separation", 2);
            column.AddChild(_seats);

            column.AddChild(new HSeparator());

            GridContainer grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 16);
            grid.AddThemeConstantOverride("v_separation", 5);
            column.AddChild(grid);

            grid.AddChild(RowLabel("Your people"));
            _people = new OptionButton
            {
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(130, 0),
                TooltipText = "Humans: steady, best armoured.\nOrcs: strong and tough, slow to swing and slow on foot.\nElves: quick on foot and quick to strike, easily killed.",
            };
            foreach (string people in PeopleNames) _people.AddItem(people);
            _people.ItemSelected += index => PeopleChanged?.Invoke((int)index);
            _audio?.WireOption(_people);
            grid.AddChild(_people);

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
            _land.ItemSelected += _ => RaiseOptions();
            _audio?.WireOption(_land);
            grid.AddChild(_land);

            grid.AddChild(RowLabel("Sides"));
            _sides = new SpinBox
            {
                MinValue = 2, MaxValue = Protocol.MaxPlayers, Step = 1, Value = 2,
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(84, 0),
                TooltipText = "How many sides are on the map. The computer plays every side no person has taken.\nMore sides, bigger map.",
            };
            _sides.ValueChanged += _ => RaiseOptions();
            grid.AddChild(_sides);

            grid.AddChild(RowLabel("Computer sides"));
            _opponents = new OptionButton
            {
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(130, 0),
                TooltipText = "How well the computer plays any side it has. It never cheats.",
            };
            _opponents.AddItem("Easy");
            _opponents.AddItem("Medium");
            _opponents.AddItem("Hard");
            _opponents.ItemSelected += _ => RaiseOptions();
            _audio?.WireOption(_opponents);
            grid.AddChild(_opponents);

            _lobbyNote = new Label
            {
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(300, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            _lobbyNote.AddThemeFontSizeOverride("font_size", 11);
            _lobbyNote.AddThemeColorOverride("font_color", StoneTheme.TextMuted.Lightened(0.3f));
            column.AddChild(_lobbyNote);

            column.AddChild(new HSeparator());

            _start = new Button { Text = "Start the match", SizeFlagsHorizontal = Control.SizeFlags.Fill };
            StoneTheme.ApplyButtonTint(_start, StoneTheme.ButtonTint.Green);
            MakeBold(_start);
            _start.Pressed += () => StartRequested?.Invoke();
            _audio?.WireButton(_start, confirm: true);
            column.AddChild(_start);

            Button leave = new Button { Text = "Leave the room", SizeFlagsHorizontal = Control.SizeFlags.Fill };
            leave.Pressed += () => BackRequested?.Invoke();
            _audio?.WireButton(leave);
            column.AddChild(leave);
        }

        private static void MakeBold(Button button)
        {
            // Light text on bright green needs bigger lettering and a firm dark edge.
            button.AddThemeFontSizeOverride("font_size", 14);
            button.AddThemeColorOverride("font_color", Colors.White);
            button.AddThemeColorOverride("font_focus_color", Colors.White);
            button.AddThemeColorOverride("font_outline_color", new Color(0.16f, 0.22f, 0.03f, 0.95f));
            button.AddThemeConstantOverride("outline_size", 5);
        }

        private static Label RowLabel(string text)
        {
            return new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        }

        private static LineEdit Field(string placeholder, int maxLength, string tooltip)
        {
            return new LineEdit
            {
                PlaceholderText = placeholder,
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new Vector2(170, 0),
                MaxLength = maxLength,
                TooltipText = tooltip,
            };
        }

        // ---- where to connect ---------------------------------------------------------------------

        /// <summary>Shows the connect screen, with a line saying what went wrong last time if anything did.</summary>
        public void OpenConnect(string problem = "")
        {
            if (!_root.Visible)
            {
                ConfigFile saved = new ConfigFile();
                if (saved.Load(SavedFile) == Error.Ok)
                {
                    _name.Text = (string)saved.GetValue("online", "name", "");
                    _server.Text = (string)saved.GetValue("online", "server", "");
                    _room.Text = (string)saved.GetValue("online", "room", "");
                }
                if (_server.Text.Length == 0) _server.Text = DefaultServer;
            }
            _root.Visible = true;
            _connect.Visible = true;
            _lobby.Visible = false;
            _heading.Text = "Play online";
            _join.Disabled = false;
            _join.Text = "Join";
            _message.Text = problem;
            _message.Visible = problem.Length > 0;
            _shownVersion = -1;
            if (_name.Text.Length == 0) _name.GrabFocus();
            else if (_server.Text.Length == 0) _server.GrabFocus();
            else if (_room.Text.Length == 0) _room.GrabFocus();
            else _join.GrabFocus();
        }

        /// <summary>Fills the fields without showing anything: for a game started with `--connect`.</summary>
        public void Remember(string name, string server, string room)
        {
            _name.Text = name;
            _server.Text = server;
            _room.Text = room;
        }

        private void Join()
        {
            string name = _name.Text.Trim(), server = _server.Text.Trim(), room = _room.Text.Trim();
            string missing = name.Length == 0 ? "Give yourself a name." : server.Length == 0 ? "Type the server's address." : "";
            if (missing.Length == 0 && RelayServer.NormalizeCode(room).Length == 0) missing = "A room is 1 to 16 letters or numbers, no spaces.";
            if (missing.Length > 0)
            {
                _message.Text = missing;
                _message.Visible = true;
                return;
            }

            ConfigFile saved = new ConfigFile();
            saved.SetValue("online", "name", name);
            saved.SetValue("online", "server", server);
            saved.SetValue("online", "room", room);
            saved.Save(SavedFile);

            _join.Disabled = true;
            _join.Text = "Connecting...";
            _message.Visible = false;
            JoinRequested?.Invoke(name, server, room);
        }

        // ---- the room -----------------------------------------------------------------------------

        /// <summary>Shows the room as the server last described it. Call every frame while in one: it redraws only on a change.</summary>
        public void ShowRoom(NetClient net)
        {
            if (_lobby.Visible && net.RoomVersion == _shownVersion) return;
            _shownVersion = net.RoomVersion;
            _root.Visible = true;
            _connect.Visible = false;
            _lobby.Visible = true;
            _heading.Text = "Room " + net.RoomCode;
            _host = net.IsHost;

            foreach (Node old in _seats.GetChildren()) old.QueueFree();
            for (int side = 0; side < net.Sides; side++)
            {
                HBoxContainer row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 8);
                ColorRect colour = new ColorRect
                {
                    Color = TeamColors.Body[side],
                    CustomMinimumSize = new Vector2(10, 10),
                    SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                };
                row.AddChild(colour);
                Label who = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                Label what = new Label { HorizontalAlignment = HorizontalAlignment.Right };
                if (side < net.Members.Count)
                {
                    RoomMember member = net.Members[side];
                    who.Text = member.Name + (side == net.MySlot ? "  (you)" : "") + (side == 0 ? "  host" : "");
                    what.Text = PeopleNames[member.People % PeopleNames.Length];
                    if (side == net.MySlot) who.AddThemeColorOverride("font_color", StoneTheme.TextGold);
                }
                else
                {
                    who.Text = "Computer";
                    what.Text = PeopleNames[ComputerPeople(side) % PeopleNames.Length];
                    who.AddThemeColorOverride("font_color", StoneTheme.TextMuted);
                    what.AddThemeColorOverride("font_color", StoneTheme.TextMuted);
                }
                row.AddChild(who);
                row.AddChild(what);
                _seats.AddChild(row);
            }

            if (net.MySlot < net.Members.Count) _people.Select(net.Members[net.MySlot].People % PeopleNames.Length);
            _land.Select(Mathf.Clamp(net.Style, 0, 2));
            _opponents.Select(Mathf.Clamp(net.Ai, 0, 2));
            _sides.MinValue = Mathf.Max(2, net.Members.Count);
            _sides.SetValueNoSignal(net.Sides);
            _land.Disabled = !_host;
            _opponents.Disabled = !_host;
            _sides.Editable = _host;
            _start.Visible = _host;

            int computers = net.Sides - net.Members.Count;
            _lobbyNote.Text = _host
                ? (computers > 0
                    ? "Start when everyone is here. The computer plays the " + (computers == 1 ? "side" : computers + " sides") + " nobody has taken; fewer sides leaves it out."
                    : "Everyone has a side. Start when you are ready.")
                : "Waiting for " + (net.Members.Count > 0 ? net.Members[0].Name : "the host") + " to start the match.";
        }

        /// <summary>Which people the computer leads on a side nobody took: they go round in the usual order.</summary>
        public static int ComputerPeople(int side)
        {
            return side % People.Length;
        }

        private void RaiseOptions()
        {
            if (!_host) return;
            OptionsChanged?.Invoke((int)_sides.Value, Mathf.Clamp(_land.Selected, 0, 2), Mathf.Clamp(_opponents.Selected, 0, 2));
        }

        public void Close()
        {
            _root.Visible = false;
            _shownVersion = -1;
        }
    }
}
