using Godot;
using Warhost.Net;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Online play: the part of Main that talks to the dedicated server.
    ///
    /// The rule that keeps every player's game identical: in an online match this game
    /// never puts an order into its own simulation. Orders go to the server
    /// (<see cref="Send"/>), which sends every player's orders back to everyone in turns,
    /// each with the tick it runs on, and the simulation runs a tick only once that
    /// tick's turn has arrived. Nothing here may pause, speed up, restart or otherwise
    /// touch the simulation on its own: see <see cref="IsOfflineOnlyKey"/>.
    /// </summary>
    public partial class Main
    {
        /// <summary>Turns kept in hand so there is always one ready to run: smooth play for a tenth of a second's delay.</summary>
        private const int OnlineCushion = 2;
        /// <summary>This far behind (two seconds), stop playing at speed and run flat out until level again.</summary>
        private const int CatchUpFrom = 40;
        private const double CatchUpBudgetMs = 18.0;
        private const double ReconnectForSeconds = 85.0;

        private OnlineMenu _online = null!;
        /// <summary>The connection, from "Join" until the player leaves online play or it is lost.</summary>
        private NetClient? _net;
        /// <summary>The match on screen is an online one.</summary>
        private bool _netMatch;
        private bool _netStarting;
        private int _netSlot;
        /// <summary>The online match cannot go on: out of step, or the connection is gone for good. Says why.</summary>
        private bool _netStopped;
        private string _netStatus = "";
        private int _netBehind, _netMost, _netCatchUpTotal;
        private double _netPace = 1.0, _netStarved;
        private bool _netCatchingUp;
        private readonly System.Diagnostics.Stopwatch _netFrame = new System.Diagnostics.Stopwatch();

        // To get back into a match after the connection drops.
        private string _netName = "", _netServer = "", _netRoom = "";
        private bool _netReconnecting;
        private double _netRetryIn, _netRetryLeft;
        private ulong _netSeatKey;

        // For testing from the command line: see OnlineFromArguments.
        private bool _anyBuild, _netLog;
        private int _autoStartAt, _autoSides, _breakAtTick;

        /// <summary>The side the person at this machine plays. The computer, or other people, play the rest.</summary>
        private int HumanTeam { get { return _netMatch ? _netSlot : 0; } }

        private void BuildOnline()
        {
            _online = new OnlineMenu { Name = "OnlineMenu" };
            AddChild(_online);
            _online.Build(_uiAudio);
            _online.JoinRequested += Connect;
            _online.BackRequested += () =>
            {
                CloseConnection();
                _online.Close();
                _mainMenu.SetShown(true);
            };
            _online.OptionsChanged += (sides, style, ai) => _net?.SetOptions(sides, style, ai);
            _online.PeopleChanged += people => _net?.SetPeople(people);
            _online.StartRequested += StartRoomMatch;
            _mainMenu.OnlineRequested += () =>
            {
                _mainMenu.SetShown(false);
                _online.OpenConnect();
            };
        }

        /// <summary>
        /// `-- --connect=ADDRESS --room=CODE --name=NAME` goes straight to a room.
        /// For testing: `--auto-start=N` has the host start once N players are in,
        /// `--sides=N` sets how many sides, `--any-build` lets games built separately
        /// from the same source meet (they must still have the same data files),
        /// `--online-log` prints the state hash now and then, `--online-shot=FILE`
        /// saves a picture of the online screen and quits, and `--online-break=TICK` puts
        /// this game out of step with the others at that tick on purpose, to see it caught.
        /// </summary>
        private void OnlineFromArguments()
        {
            string address = "", room = "test", name = "Player";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--connect=")) address = argument.Substring("--connect=".Length);
                if (argument.StartsWith("--room=")) room = argument.Substring("--room=".Length);
                if (argument.StartsWith("--name=")) name = argument.Substring("--name=".Length);
                if (argument.StartsWith("--auto-start=")) int.TryParse(argument.Substring("--auto-start=".Length), out _autoStartAt);
                if (argument.StartsWith("--sides=")) int.TryParse(argument.Substring("--sides=".Length), out _autoSides);
                if (argument == "--any-build") _anyBuild = true;
                if (argument == "--online-log") _netLog = true;
                if (argument.StartsWith("--online-break=")) int.TryParse(argument.Substring("--online-break=".Length), out _breakAtTick);
                if (argument.StartsWith("--online-shot=")) OnlineShot(argument.Substring("--online-shot=".Length));
            }
            if (address.Length == 0) return;
            _mainMenu.SetShown(false);
            _online.Remember(name, address, room);
            _online.OpenConnect();
            Connect(name, address, room);
        }

        /// <summary>
        /// For looking at the online screens: `-- --online-shot=FILE` saves a picture of
        /// whatever is up four seconds in (the connect screen, or with `--connect` the
        /// room) and quits.
        /// </summary>
        private async void OnlineShot(string file)
        {
            _mainMenu.SetShown(false);
            _online.OpenConnect();
            await ToSignal(GetTree().CreateTimer(4.0), SceneTreeTimer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(file);
            GD.Print("Online screen saved: ", file);
            GetTree().Quit();
        }

        /// <summary>
        /// What must be the same on every machine in a match: the simulation's code (this
        /// build of it) and the tunables. Players whose number differs are kept apart by
        /// the server, because their games would not agree.
        /// </summary>
        private ulong GameId()
        {
            string build = _anyBuild ? "any" : typeof(Simulation).Assembly.ManifestModule.ModuleVersionId.ToString();
            return Replay.Fingerprint(build, _simJson, _unitsJson);
        }

        private void Connect(string name, string server, string room)
        {
            CloseConnection();
            _netName = name;
            _netServer = server;
            _netRoom = room;
            ParseAddress(server, out string host, out int port);
            _net = new NetClient(new TcpLink(host, port), name, GameId());
            _net.Join(room);
        }

        /// <summary>"example.com", "example.com:9000", "10.0.0.5", "[::1]:9000".</summary>
        private static void ParseAddress(string text, out string host, out int port)
        {
            host = text.Trim();
            port = Protocol.DefaultPort;
            if (host.StartsWith("["))
            {
                int close = host.IndexOf(']');
                if (close < 0) return;
                string rest = host.Substring(close + 1);
                host = host.Substring(1, close - 1);
                if (rest.StartsWith(":") && int.TryParse(rest.Substring(1), out int given) && given > 0 && given < 65536) port = given;
                return;
            }
            int colon = host.LastIndexOf(':');
            // More than one colon and no brackets is a bare IPv6 address, not a port.
            if (colon > 0 && host.IndexOf(':') == colon && int.TryParse(host.Substring(colon + 1), out int asked) && asked > 0 && asked < 65536)
            {
                port = asked;
                host = host.Substring(0, colon);
            }
        }

        /// <summary>Hangs up. In a match that gives it up: the server tells the others this side has resigned.</summary>
        private void CloseConnection()
        {
            _net?.Close();
            _net = null;
            _netReconnecting = false;
        }

        /// <summary>Called when any match that is not the online one is loaded: the online one is over for this player.</summary>
        private void LeaveOnlineMatch()
        {
            if (!_netMatch) return;
            CloseConnection();
            _netMatch = false;
            _netStopped = false;
            _netStatus = "";
            _netCatchingUp = false;
        }

        public override void _ExitTree()
        {
            // Quitting the game: tell the server now, or the others would be kept waiting for us.
            _net?.Close();
            _net = null;
        }

        // ---- every frame ----------------------------------------------------------------------------

        private void UpdateOnline(double delta)
        {
            if (_net == null)
            {
                if (!_netReconnecting) return;
                _netRetryLeft -= delta;
                _netRetryIn -= delta;
                if (_netRetryLeft <= 0)
                {
                    _netReconnecting = false;
                    _netStopped = true;
                    _netStatus = "The connection to the server was lost and could not be made again.";
                }
                else if (_netRetryIn <= 0)
                {
                    _netRetryIn = 3.0;
                    ParseAddress(_netServer, out string host, out int port);
                    _net = new NetClient(new TcpLink(host, port), _netName, GameId());
                    _net.Join(_netRoom, _netSeatKey);
                }
                return;
            }

            _net.Update((long)Time.GetTicksMsec());
            while (_net.TakeNotice(out string news)) Notice(news);

            if (_net.Phase == ClientPhase.Closed)
            {
                string problem = _net.Problem;
                bool refused = _net.Refused;
                _net = null;
                if (!_netMatch)
                {
                    // Still on the way in, or in the room: back to the connect screen, saying why.
                    _mainMenu.SetShown(false);
                    _online.OpenConnect(problem);
                }
                else if (_netStopped || _sim.Winner >= 0)
                {
                    _netReconnecting = false;       // nothing left to come back to
                }
                else if (refused)
                {
                    _netReconnecting = false;
                    _netStopped = true;
                    _netStatus = problem;
                }
                else if (!_netReconnecting)
                {
                    // The line dropped in mid-match. The server holds our seat for a while: try for it.
                    _netReconnecting = true;
                    _netRetryLeft = ReconnectForSeconds;
                    _netRetryIn = 1.0;
                }
                return;
            }

            if (_net.TakeMatchStart())
            {
                StartOnlineMatch();
                return;
            }

            if (_net.Phase == ClientPhase.Lobby)
            {
                _online.ShowRoom(_net);
                if (_autoStartAt > 0 && _net.IsHost)
                {
                    int sides = _autoSides > 0 ? _autoSides : Mathf.Max(2, _autoStartAt);
                    if (_net.Sides != sides) _net.SetOptions(sides, _net.Style, _net.Ai);
                    else if (_net.Members.Count >= _autoStartAt)
                    {
                        _autoStartAt = 0;
                        StartRoomMatch();
                    }
                }
            }

            if (_netMatch && !_netStopped && _net.DesyncTick >= 0) OutOfStep(_net.DesyncTick);
        }

        /// <summary>The host starts the match: the map's recipe is made here, from what the room shows, and the server passes it to everyone.</summary>
        private void StartRoomMatch()
        {
            if (_net == null || _net.Phase != ClientPhase.Lobby || !_net.IsHost) return;
            string[] factions = new string[_net.Sides];
            for (int side = 0; side < factions.Length; side++)
            {
                int people = side < _net.Members.Count ? _net.Members[side].People : OnlineMenu.ComputerPeople(side);
                factions[side] = OnlineMenu.People[people % OnlineMenu.People.Length];
            }
            MapGenOptions recipe = new MapGenOptions
            {
                Players = Mathf.Clamp(_net.Sides, MapGenerator.MinPlayers, MapGenerator.MaxPlayers),
                Style = (MapStyle)Mathf.Clamp(_net.Style, 0, 2),
                Factions = factions,
                Seed = (((ulong)GD.Randi() << 16) ^ GD.Randi()) | 1UL,
            };
            _net.Start(MapGenerator.Describe(recipe));
        }

        private void StartOnlineMatch()
        {
            NetClient net = _net!;
            if (!MapGenerator.TryParseDescriptor(net.Recipe, out MapGenOptions recipe))
            {
                CloseConnection();
                _mainMenu.SetShown(false);
                _online.OpenConnect("The host's map could not be made by this copy of the game.");
                return;
            }
            bool rejoining = net.Rejoining;
            // Everyone must run the same rules: whatever was flipped for a test goes back.
            _config.FormationStyle = _styleInFiles;
            _aiLevel = (AiLevel)Mathf.Clamp(net.AiLevel, 0, 2);
            _generatePlayers = recipe.Players;
            _generateStyle = recipe.Style;
            _generateFactions = recipe.Factions;
            _netSlot = net.MySlot;
            _netSeatKey = net.SeatKey;
            _netStopped = false;
            _netReconnecting = false;
            _netStatus = "";
            _netStarved = 0;
            _netCatchingUp = rejoining;
            _netCatchUpTotal = 0;

            _online.Close();
            _mainMenu.SetShown(true);
            if (_mainMenu.IsOpen) LeaveMainMenu();
            _netStarting = true;
            LoadScenario(_scenarioIndex, null, recipe);
            _speed = 1;
            _paused = false;

            if (rejoining)
            {
                Notice("Back in the match. Catching up...");
                return;
            }
            var names = new System.Text.StringBuilder("Online match.  You lead the ").Append(_teamLabel[_netSlot]).Append('.');
            for (int slot = 0; slot < net.PlayerNames.Count; slot++)
            {
                if (slot != _netSlot) names.Append("  ").Append(net.PlayerNames[slot]).Append(": ").Append(_teamLabel[slot]).Append('.');
            }
            Notice(names.ToString());
        }

        /// <summary>
        /// Before the frame's ticks in an online match: hands the simulation the orders
        /// that have arrived and works out how many ticks may run (<see cref="_netMost"/>)
        /// and how fast (<see cref="_netPace"/>). False while there is nothing to run.
        /// </summary>
        private bool OnlineReady(double delta, double tickSeconds)
        {
            _netMost = 0;
            _netPace = 1.0;
            if (_net == null || _netStopped || _net.Phase != ClientPhase.Match) return false;
            if (!_net.FeedOrders(_sim))
            {
                _netStopped = true;
                _netStatus = _net.Problem;
                return false;
            }

            int behind = _net.SettledTick - _sim.CurrentTick;
            _netBehind = behind;
            if (behind <= 0)
            {
                // No turn in hand. For a moment that is ordinary jitter and the picture
                // keeps moving; longer, and the game is really waiting.
                _netStarved += delta;
                _netCatchingUp = false;
                return _netStarved < 0.3;
            }
            _netStarved = 0;

            if (behind > CatchUpFrom && !_netCatchingUp)
            {
                _netCatchingUp = true;
                _netCatchUpTotal = 0;
            }
            else if (behind <= OnlineCushion + 1)
            {
                _netCatchingUp = false;
            }
            if (_netCatchingUp && _netCatchUpTotal < _net.SettledTick) _netCatchUpTotal = _net.SettledTick;

            _netMost = behind;
            if (_netCatchingUp)
            {
                // Flat out: as many ticks as fit in the frame's time.
                _accumulator = behind * tickSeconds;
                _netPace = 0.0;
                _netFrame.Restart();
            }
            else
            {
                // Lean toward keeping the cushion: a little slow when short of turns, a little fast when over.
                _netPace = Mathf.Clamp(1.0 + 0.08 * (behind - OnlineCushion), 0.9, 2.0);
            }
            return true;
        }

        /// <summary>In a catch-up, whether the frame still has time for another tick.</summary>
        private bool OnlineFrameHasTime()
        {
            return !_netCatchingUp || _netFrame.Elapsed.TotalMilliseconds < CatchUpBudgetMs;
        }

        /// <summary>After each tick of an online match.</summary>
        private void OnlineAfterTick()
        {
            _net?.ReportHash(_sim);
            if (_breakAtTick > 0 && _sim.CurrentTick == _breakAtTick)
            {
                // An order only this game has: from here its match is not the others' match.
                var rows = new System.Collections.Generic.List<int>();
                for (int i = 0; i < _sim.HighWater && rows.Count < 60; i++)
                {
                    if (_sim.Alive[i] && _sim.Team[i] == _netSlot) rows.Add(i);
                }
                float middle = _sim.Map.Width * _sim.Map.CellSizeUnits * 0.5f;
                _sim.Enqueue(Command.ToSoldiers(_sim.CurrentTick + 1, (byte)_netSlot, 999999, CommandType.Move, rows.ToArray(),
                    FixView.ToFix(middle), FixView.ToFix(middle)));
                GD.Print("online  side ", _netSlot, "  deliberately out of step from tick ", _sim.CurrentTick + 1);
            }
            if (_netLog && _sim.LastHashTick == _sim.CurrentTick && _sim.CurrentTick % 100 == 0)
            {
                GD.Print("online  side ", _netSlot, "  tick ", _sim.CurrentTick, "  hash ", _sim.LastHash.ToString("X16"),
                    "  alive ", _sim.TotalAlive, "  winner ", _sim.Winner);
            }
        }

        /// <summary>The server found this game and another disagreeing. Nothing can put that right: stop, and keep the evidence.</summary>
        private void OutOfStep(int tick)
        {
            _netStopped = true;
            string file = ReplayFolder + "/out_of_step_tick" + tick + "_side" + _netSlot + ".json";
            string saved = "";
            if (_generated != null)
            {
                Replay replay = _recorder.Finish(_sim, MapGenerator.Describe(_generated), _dataFingerprint);
                DirAccess.MakeDirRecursiveAbsolute(ReplayFolder);
                using FileAccess? output = FileAccess.Open(file, FileAccess.ModeFlags.Write);
                if (output != null)
                {
                    output.StoreString(replay.ToJson());
                    saved = "\nA recording was saved: " + ProjectSettings.GlobalizePath(file);
                }
            }
            _netStatus = "The players' games fell out of step at tick " + tick + ", so the match cannot go on." + saved;
            GD.PrintErr("Online match out of step at tick ", tick, ". ", saved);
            CloseConnection();
        }

        /// <summary>The line for the top of the screen in an online match, or "" when all is well.</summary>
        private string OnlineStatus()
        {
            if (_netStopped) return _netStatus;
            if (_netReconnecting) return "Connection lost. Trying to get back in... (" + Mathf.CeilToInt(_netRetryLeft) + " s)";
            if (_net == null) return "";
            string waiting = _net.WaitingFor;
            if (waiting.Length > 0) return "Waiting for " + waiting + " to come back (" + _net.WaitSecondsLeft + " s)";
            if (_netCatchingUp && _netCatchUpTotal > 0) return "Catching up... " + (int)(100L * _sim.CurrentTick / _netCatchUpTotal) + "%";
            if (_sim.CurrentTick == 0 && _netBehind <= 0) return "The battle is about to begin";
            if (_netStarved > 1.0) return "Waiting for the server...";
            return "";
        }

        private void AppendOnlineReadOut(System.Text.StringBuilder text)
        {
            if (!_netMatch) return;
            text.Append("\nONLINE  room ").Append(_net != null ? _net.RoomCode : _netRoom).Append("   side ").Append(_netSlot)
                .Append("   ping ").Append(_net != null ? _net.PingMillis : -1).Append(" ms   turns in hand ").Append(_netBehind)
                .Append("   pace ").Append(_netPace.ToString("F2"));
            if (_netStopped) text.Append("   STOPPED");
        }

        /// <summary>
        /// Keys that pause, change speed, restart, load another battle or change sides.
        /// Each would change this game's simulation alone, so none works in an online match.
        /// </summary>
        private static bool IsOfflineOnlyKey(Key key)
        {
            switch (key)
            {
                case Key.Space: case Key.Bracketleft: case Key.Bracketright:
                case Key.R: case Key.G: case Key.F: case Key.K: case Key.Tab:
                case Key.F1: case Key.F2: case Key.F3: case Key.F4: case Key.F5: case Key.F6: case Key.F7: case Key.F8:
                case Key.F10: case Key.F12:
                    return true;
                default:
                    return false;
            }
        }
    }
}
