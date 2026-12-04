using System;
using System.Collections.Generic;
using Warhost.Sim;

namespace Warhost.Net
{
    /// <summary>The server's end of one connection. Send must copy what it is given: the buffer is reused.</summary>
    public interface IServerPeer
    {
        void Send(byte[] data, int offset, int count);
        /// <summary>Hang up, after delivering anything already sent if that can be done.</summary>
        void Close();
    }

    public sealed class RelayOptions
    {
        /// <summary>Length of a turn. One turn is one tick of the game: 50 ms for its 20 ticks a second.</summary>
        public int TurnMillis = 50;
        /// <summary>Pause between the host pressing Start and the first turn, so every game has its map up.</summary>
        public int StartDelayMillis = 3000;
        /// <summary>How long, in all, a match will stand still waiting for one player whose connection has dropped.</summary>
        public int AwayBudgetMillis = 90000;
        /// <summary>A connection that has not said hello by then is dropped.</summary>
        public int HelloMillis = 10000;
        /// <summary>A connection not heard from for this long is taken for dead. Games ping every second.</summary>
        public int SilenceMillis = 15000;
        public int MaxSessions = 2000;
        public int MaxRooms = 500;
        public Action<string>? Log;
    }

    /// <summary>
    /// The dedicated server's whole job, with no sockets and no clock of its own in it, so
    /// it can be driven by the real network or by a test.
    ///
    /// It keeps rooms. In a room's lobby it passes round who is there and what the host
    /// has chosen. Once the host starts the match it is a metronome: twenty times a second
    /// it gathers the orders that have arrived, stamps each with the tick it will run on,
    /// who gave it and a sequence number, and sends the bundle (a turn) to every game.
    /// Each game runs a tick only when it holds that tick's turn, so they all apply the
    /// same orders on the same ticks.
    ///
    /// It never runs the simulation. It compares the hashes the games report with each
    /// other and tells them when two differ. It keeps every turn that had orders in it,
    /// which is all a game needs to come back into a match after losing its connection:
    /// it plays the match again from the start, quickly, and is where everyone else is.
    /// </summary>
    public sealed class RelayServer
    {
        private const int MaxOrderBytesPerTurn = 256 * 1024;

        private sealed class Session
        {
            public int Id;
            public IServerPeer Peer = null!;
            public FrameReader Frames = null!;
            public bool Greeted, Gone;
            public string Name = "";
            public ulong GameId;
            public Room? Room;
            public Member? Member;
            public long ConnectedAt, HeardAt;
            public int OrdersThisTurn, OrderBytesThisTurn;
        }

        private sealed class Member
        {
            public string Name = "";
            public byte People;
            public Session? Session;        // null in a match: connection lost, or gone for good
            public long AwaySince;
            public long AwayUsed;
            public bool Left, Resigned;
            /// <summary>
            /// Given to this player's game when the match starts. A game that shows it may
            /// take the seat back even while the server still thinks the old connection is
            /// alive (a dead line can take a while to be noticed).
            /// </summary>
            public ulong Key;
        }

        private sealed class Room
        {
            public string Code = "";
            public ulong GameId;
            public byte Sides = 2, Style = 1, Ai = 1;
            public readonly List<Member> Members = new List<Member>();
            public bool InMatch;
            public string Recipe = "";
            public int Tick;
            public long NextTurnAt;
            public int Sequence;
            public readonly List<Command> Pending = new List<Command>();
            public readonly ByteWriter Log = new ByteWriter(1024);
            public readonly Dictionary<int, ulong> Hashes = new Dictionary<int, ulong>();
            public int DesyncTick = -1;
        }

        private readonly RelayOptions _options;
        private readonly Dictionary<int, Session> _sessions = new Dictionary<int, Session>();
        private readonly Dictionary<string, Room> _rooms = new Dictionary<string, Room>(StringComparer.Ordinal);
        private readonly List<Session> _sessionScratch = new List<Session>();
        private readonly List<Room> _roomScratch = new List<Room>();
        private readonly ByteWriter _out = new ByteWriter(1024);
        private int _nextSession = 1;
        private long _nextSweep;

        public RelayServer(RelayOptions? options = null)
        {
            _options = options ?? new RelayOptions();
        }

        public int SessionCount { get { return _sessions.Count; } }
        public int RoomCount { get { return _rooms.Count; } }

        /// <summary>The tick a room's match has reached, or -1 if there is no such room or it is still in its lobby.</summary>
        public int MatchTick(string code)
        {
            return _rooms.TryGetValue(NormalizeCode(code), out Room? room) && room.InMatch ? room.Tick : -1;
        }

        // ---- connections ------------------------------------------------------------------------

        /// <summary>A new connection. Returns its number, or -1 if the server is full (it has been told and closed).</summary>
        public int Connect(IServerPeer peer, long now)
        {
            if (_sessions.Count >= _options.MaxSessions)
            {
                SendRefused(peer, "The server is full. Try again in a little while.");
                peer.Close();
                return -1;
            }
            Session s = new Session
            {
                Id = _nextSession++,
                Peer = peer,
                Frames = new FrameReader(Protocol.MaxClientFrame),
                ConnectedAt = now,
                HeardAt = now,
            };
            _sessions.Add(s.Id, s);
            return s.Id;
        }

        /// <summary>Bytes arrived on a connection, in whatever pieces the network delivered them.</summary>
        public void Receive(int session, byte[] data, int offset, int count, long now)
        {
            if (!_sessions.TryGetValue(session, out Session? s)) return;
            s.HeardAt = now;
            s.Frames.Append(data, offset, count);
            while (!s.Gone && s.Frames.TryRead(out Msg type, out ByteReader body))
            {
                Handle(s, type, ref body, now);
            }
            if (!s.Gone && s.Frames.Broken) Kick(s, now, "sent a frame that is too long");
        }

        /// <summary>The connection is gone (the network's doing, not the server's).</summary>
        public void Disconnect(int session, long now)
        {
            if (_sessions.TryGetValue(session, out Session? s)) Drop(s, now);
        }

        // ---- messages from a game ---------------------------------------------------------------

        private void Handle(Session s, Msg type, ref ByteReader body, long now)
        {
            if (type == Msg.Hello)
            {
                ushort version = body.U16();
                ulong gameId = body.U64();
                string name = body.String(Protocol.MaxNameBytes);
                if (body.Failed) { Kick(s, now, "sent a hello that cannot be read"); return; }
                if (s.Greeted) return;
                if (version != Protocol.Version)
                {
                    Refuse(s, now, version < Protocol.Version
                        ? "This copy of the game is older than the server. Get the newest build and try again."
                        : "This copy of the game is newer than the server. The server needs updating.");
                    return;
                }
                s.Greeted = true;
                s.GameId = gameId;
                s.Name = CleanName(name);
                _out.Clear();
                _out.BeginFrame(Msg.Welcome);
                _out.U16(Protocol.Version);
                _out.EndFrame();
                Send(s);
                return;
            }
            if (!s.Greeted) { Kick(s, now, "spoke before saying hello"); return; }

            switch (type)
            {
                case Msg.Join:
                {
                    string code = body.String(Protocol.MaxRoomBytes);
                    ulong key = body.U64();
                    if (body.Failed) { Kick(s, now, "sent a join that cannot be read"); return; }
                    Join(s, code, key, now);
                    break;
                }
                case Msg.Options:
                {
                    byte sides = body.Byte(), style = body.Byte(), ai = body.Byte();
                    if (body.Failed) { Kick(s, now, "sent options that cannot be read"); return; }
                    Room? room = s.Room;
                    if (room == null || room.InMatch || room.Members[0].Session != s) break;       // only the host, only in the lobby
                    if (sides < 2) sides = 2;
                    if (sides > Protocol.MaxPlayers) sides = Protocol.MaxPlayers;
                    if (sides < room.Members.Count) sides = (byte)room.Members.Count;
                    room.Sides = sides;
                    room.Style = style;
                    room.Ai = ai;
                    SendRoom(room);
                    break;
                }
                case Msg.People:
                {
                    byte people = body.Byte();
                    if (body.Failed) { Kick(s, now, "sent a choice that cannot be read"); return; }
                    if (s.Room == null || s.Room.InMatch || s.Member == null) break;
                    s.Member.People = people;
                    SendRoom(s.Room);
                    break;
                }
                case Msg.Start:
                {
                    string recipe = body.String(Protocol.MaxRecipeBytes);
                    if (body.Failed) { Kick(s, now, "sent a start that cannot be read"); return; }
                    Room? room = s.Room;
                    if (room == null || room.InMatch || room.Members[0].Session != s || recipe.Length == 0) break;
                    StartMatch(room, recipe, now);
                    break;
                }
                case Msg.Order:
                {
                    int size = body.Remaining;
                    Command c = CommandCodec.Read(ref body, stamped: false);
                    if (body.Failed) { Kick(s, now, "sent an order that cannot be read"); return; }
                    Room? room = s.Room;
                    Member? member = s.Member;
                    if (room == null || member == null || !room.InMatch || member.Left) break;
                    // Somebody holding a key down, or a game gone wrong, must not flood the others.
                    if (s.OrdersThisTurn >= Protocol.MaxOrdersPerTurn || s.OrderBytesThisTurn + size > MaxOrderBytesPerTurn) break;
                    s.OrdersThisTurn++;
                    s.OrderBytesThisTurn += size;
                    // Who gave it comes from the connection, never from what the game says.
                    c.Player = (byte)room.Members.IndexOf(member);
                    c.Sequence = room.Sequence++;
                    room.Pending.Add(c);
                    if (c.Type == CommandType.Resign) member.Resigned = true;
                    break;
                }
                case Msg.Hash:
                {
                    int tick = body.I32();
                    ulong hash = body.U64();
                    if (body.Failed) { Kick(s, now, "sent a hash that cannot be read"); return; }
                    Room? room = s.Room;
                    if (room == null || !room.InMatch || tick <= 0 || tick > room.Tick) break;
                    if (!room.Hashes.TryGetValue(tick, out ulong first))
                    {
                        room.Hashes.Add(tick, hash);
                    }
                    else if (first != hash && room.DesyncTick < 0)
                    {
                        room.DesyncTick = tick;
                        Log("room " + room.Code + ": games disagree at tick " + tick + " (" + s.Name + " reported "
                            + hash.ToString("X16") + ", the first report was " + first.ToString("X16") + ")");
                        _out.Clear();
                        _out.BeginFrame(Msg.Desync);
                        _out.I32(tick);
                        _out.EndFrame();
                        Broadcast(room);
                    }
                    break;
                }
                case Msg.Ping:
                {
                    uint stamp = body.U32();
                    if (body.Failed) { Kick(s, now, "sent a ping that cannot be read"); return; }
                    _out.Clear();
                    _out.BeginFrame(Msg.Pong);
                    _out.U32(stamp);
                    _out.EndFrame();
                    Send(s);
                    break;
                }
                case Msg.Leave:
                    LeaveRoom(s, now, lostConnection: false);
                    break;
                default:
                    Kick(s, now, "sent a message of a kind the server does not know (" + (int)type + ")");
                    break;
            }
        }

        private void Join(Session s, string asked, ulong key, long now)
        {
            if (s.Room != null) LeaveRoom(s, now, lostConnection: false);

            string code = NormalizeCode(asked);
            if (code.Length == 0)
            {
                Refuse(s, now, "A room code is 1 to 16 letters or numbers.");
                return;
            }

            if (!_rooms.TryGetValue(code, out Room? room))
            {
                if (_rooms.Count >= _options.MaxRooms)
                {
                    Refuse(s, now, "The server has no room to spare just now. Try again in a little while.");
                    return;
                }
                room = new Room { Code = code, GameId = s.GameId };
                _rooms.Add(code, room);
                Log("room " + code + ": opened by " + s.Name);
            }
            else if (room.GameId != s.GameId)
            {
                Refuse(s, now, "The players in room " + code + " have a different build of the game from yours. Everybody needs the same one.");
                return;
            }

            if (room.InMatch)
            {
                // Coming back to a match: only into the seat this player left empty.
                Member? seat = null;
                for (int m = 0; m < room.Members.Count; m++)
                {
                    Member candidate = room.Members[m];
                    if (candidate.Left || !string.Equals(candidate.Name, s.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    // An empty seat goes to whoever has its player's name. One that still
                    // looks occupied, only to the game that holds its key.
                    if (candidate.Session == null || (key != 0 && key == candidate.Key)) seat = candidate;
                }
                if (seat == null)
                {
                    Refuse(s, now, "The match in room " + code + " has already begun.");
                    return;
                }
                if (seat.Session != null)
                {
                    // The same game on a new connection: the old one is dead and nobody has noticed yet.
                    Session old = seat.Session;
                    Drop(old, now);
                    old.Peer.Close();
                }
                seat.Session = s;
                seat.AwayUsed += now - seat.AwaySince;
                s.Room = room;
                s.Member = seat;
                int slot = room.Members.IndexOf(seat);
                Log("room " + code + ": " + s.Name + " is back, catching up to tick " + room.Tick);

                SendMatchStart(room, slot, rejoin: true);
                // Every turn that had an order in it, exactly as it was sent the first
                // time, and then word of how far the match has got.
                if (room.Log.Length > 0) s.Peer.Send(room.Log.Data, 0, room.Log.Length);
                if (room.Tick > 0)
                {
                    _out.Clear();
                    _out.BeginFrame(Msg.Turn);
                    _out.I32(room.Tick);
                    _out.VarUInt(0);
                    _out.EndFrame();
                    Send(s);
                }
                SendPlayer(room, slot, PlayerStatus.Back, 0);
                return;
            }

            if (room.Members.Count >= room.Sides)
            {
                // The first to arrive opens the room, so a room is never both new and full.
                Refuse(s, now, "Room " + code + " is full.");
                return;
            }
            Member joined = new Member { Name = UniqueName(room, s.Name), People = (byte)(room.Members.Count % 3), Session = s };
            s.Name = joined.Name;
            room.Members.Add(joined);
            s.Room = room;
            s.Member = joined;
            SendRoom(room);
        }

        private void StartMatch(Room room, string recipe, long now)
        {
            room.InMatch = true;
            room.Recipe = recipe;
            room.Tick = 0;
            room.NextTurnAt = now + _options.StartDelayMillis + _options.TurnMillis;
            for (int m = 0; m < room.Members.Count; m++) room.Members[m].Key = NewKey();
            Log("room " + room.Code + ": match started, " + room.Members.Count + " of " + room.Sides + " sides are people, " + recipe);
            for (int m = 0; m < room.Members.Count; m++) SendMatchStart(room, m, rejoin: false);
        }

        // ---- leaving ----------------------------------------------------------------------------

        private void Refuse(Session s, long now, string reason)
        {
            SendRefused(s.Peer, reason);
            Drop(s, now);
            s.Peer.Close();
        }

        private void Kick(Session s, long now, string why)
        {
            Log(Describe(s) + " " + why + ": dropped");
            SendRefused(s.Peer, "The server could not make sense of what the game sent.");
            Drop(s, now);
            s.Peer.Close();
        }

        /// <summary>Forgets a connection. In a lobby the player is simply gone; in a match their seat is kept for a while.</summary>
        private void Drop(Session s, long now)
        {
            if (s.Gone) return;
            LeaveRoom(s, now, lostConnection: true);
            s.Gone = true;
            _sessions.Remove(s.Id);
        }

        private void LeaveRoom(Session s, long now, bool lostConnection)
        {
            Room? room = s.Room;
            Member? member = s.Member;
            s.Room = null;
            s.Member = null;
            if (room == null || member == null) return;

            if (!room.InMatch)
            {
                room.Members.Remove(member);
                if (room.Members.Count == 0)
                {
                    _rooms.Remove(room.Code);
                    Log("room " + room.Code + ": closed, everyone left");
                }
                else
                {
                    SendRoom(room);         // whoever is now first is the host
                }
                return;
            }

            int slot = room.Members.IndexOf(member);
            member.Session = null;
            if (member.Left) return;
            if (lostConnection)
            {
                member.AwaySince = now;
                long wait = _options.AwayBudgetMillis - member.AwayUsed;
                Log("room " + room.Code + ": " + member.Name + " lost their connection at tick " + room.Tick);
                SendPlayer(room, slot, PlayerStatus.Away, wait < 0 ? 0 : (int)wait);
            }
            else
            {
                GoneForGood(room, slot);
            }
        }

        private void GoneForGood(Room room, int slot)
        {
            Member member = room.Members[slot];
            member.Left = true;
            if (!member.Resigned)
            {
                member.Resigned = true;
                Command resign = default;
                resign.Type = CommandType.Resign;
                resign.Player = (byte)slot;
                resign.Sequence = room.Sequence++;
                room.Pending.Add(resign);
            }
            Log("room " + room.Code + ": " + member.Name + " has left the match");
            SendPlayer(room, slot, PlayerStatus.Left, 0);
        }

        // ---- the clock --------------------------------------------------------------------------

        /// <summary>Call often (every few milliseconds) with the time now. Sends the turns that have come due.</summary>
        public void Update(long now)
        {
            if (now >= _nextSweep)
            {
                _nextSweep = now + 1000;
                _sessionScratch.Clear();
                foreach (KeyValuePair<int, Session> pair in _sessions) _sessionScratch.Add(pair.Value);
                for (int i = 0; i < _sessionScratch.Count; i++)
                {
                    Session s = _sessionScratch[i];
                    if (s.Gone) continue;
                    if (!s.Greeted && now - s.ConnectedAt > _options.HelloMillis) Kick(s, now, "never said hello");
                    else if (now - s.HeardAt > _options.SilenceMillis)
                    {
                        Log(Describe(s) + " has gone quiet: dropped");
                        Drop(s, now);
                        s.Peer.Close();
                    }
                }
            }

            _roomScratch.Clear();
            foreach (KeyValuePair<string, Room> pair in _rooms) _roomScratch.Add(pair.Value);
            for (int i = 0; i < _roomScratch.Count; i++)
            {
                Room room = _roomScratch[i];
                if (room.InMatch) UpdateMatch(room, now);
            }
        }

        private void UpdateMatch(Room room, long now)
        {
            int present = 0, awaited = 0;
            for (int m = 0; m < room.Members.Count; m++)
            {
                Member member = room.Members[m];
                if (member.Session != null) { present++; continue; }
                if (member.Left) continue;
                // Away. The match has waited long enough for this one: they are out.
                if (member.AwayUsed + (now - member.AwaySince) > _options.AwayBudgetMillis) GoneForGood(room, m);
                else awaited++;
            }

            if (present == 0 && awaited == 0)
            {
                _rooms.Remove(room.Code);
                Log("room " + room.Code + ": closed at tick " + room.Tick);
                return;
            }
            if (present == 0 || awaited > 0)
            {
                // Stand still while somebody is expected back. Nobody plays on without them.
                room.NextTurnAt = now + _options.TurnMillis;
                return;
            }

            int burst = 0;
            while (room.NextTurnAt <= now && burst < 4)
            {
                EmitTurn(room);
                room.NextTurnAt += _options.TurnMillis;
                burst++;
            }
            // After a stall, carry on from now. Running to make the time up would only
            // hand every game a lump of turns at once.
            if (room.NextTurnAt + 1000 < now) room.NextTurnAt = now + _options.TurnMillis;
        }

        private void EmitTurn(Room room)
        {
            room.Tick++;
            _out.Clear();
            _out.BeginFrame(Msg.Turn);
            _out.I32(room.Tick);
            _out.VarUInt((uint)room.Pending.Count);
            for (int i = 0; i < room.Pending.Count; i++) CommandCodec.Write(_out, room.Pending[i], stamped: true);
            _out.EndFrame();
            if (room.Pending.Count > 0) room.Log.Bytes(_out.Data, 0, _out.Length);
            room.Pending.Clear();
            for (int m = 0; m < room.Members.Count; m++)
            {
                Session? s = room.Members[m].Session;
                if (s == null) continue;
                s.OrdersThisTurn = 0;
                s.OrderBytesThisTurn = 0;
                s.Peer.Send(_out.Data, 0, _out.Length);
            }
        }

        // ---- messages to the games --------------------------------------------------------------

        private void Send(Session s)
        {
            s.Peer.Send(_out.Data, 0, _out.Length);
        }

        private void Broadcast(Room room)
        {
            for (int m = 0; m < room.Members.Count; m++)
            {
                Session? s = room.Members[m].Session;
                if (s != null) s.Peer.Send(_out.Data, 0, _out.Length);
            }
        }

        private void SendRefused(IServerPeer peer, string reason)
        {
            _out.Clear();
            _out.BeginFrame(Msg.Refused);
            _out.String(reason);
            _out.EndFrame();
            peer.Send(_out.Data, 0, _out.Length);
        }

        private void SendRoom(Room room)
        {
            for (int to = 0; to < room.Members.Count; to++)
            {
                Session? s = room.Members[to].Session;
                if (s == null) continue;
                _out.Clear();
                _out.BeginFrame(Msg.Room);
                _out.String(room.Code);
                _out.Byte(room.Sides);
                _out.Byte(room.Style);
                _out.Byte(room.Ai);
                _out.Byte((byte)to);
                _out.Byte((byte)room.Members.Count);
                for (int m = 0; m < room.Members.Count; m++)
                {
                    _out.String(room.Members[m].Name);
                    _out.Byte(room.Members[m].People);
                }
                _out.EndFrame();
                Send(s);
            }
        }

        private void SendMatchStart(Room room, int slot, bool rejoin)
        {
            Session? s = room.Members[slot].Session;
            if (s == null) return;
            _out.Clear();
            _out.BeginFrame(Msg.MatchStart);
            _out.String(room.Recipe);
            _out.Byte(room.Ai);
            _out.Byte((byte)slot);
            _out.Bool(rejoin);
            _out.I32(_options.TurnMillis);
            _out.U64(room.Members[slot].Key);
            _out.Byte((byte)room.Members.Count);
            for (int m = 0; m < room.Members.Count; m++)
            {
                _out.String(room.Members[m].Name);
                _out.Bool(room.Members[m].Left);
            }
            _out.EndFrame();
            Send(s);
        }

        private void SendPlayer(Room room, int slot, PlayerStatus status, int waitMillis)
        {
            _out.Clear();
            _out.BeginFrame(Msg.Player);
            _out.Byte((byte)slot);
            _out.Byte((byte)status);
            _out.I32(waitMillis);
            _out.EndFrame();
            Broadcast(room);
        }

        // ---- small things -----------------------------------------------------------------------

        private void Log(string line)
        {
            _options.Log?.Invoke(line);
        }

        private static string Describe(Session s)
        {
            return s.Greeted ? "player " + s.Name + (s.Room != null ? " in room " + s.Room.Code : "") : "connection " + s.Id;
        }

        /// <summary>Room codes are letters and digits, compared without regard to case. Anything else gives "".</summary>
        public static string NormalizeCode(string code)
        {
            code = code.Trim();
            if (code.Length == 0 || code.Length > 16) return "";
            char[] upper = new char[code.Length];
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c >= 'a' && c <= 'z') c = (char)(c - 'a' + 'A');
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return "";
                upper[i] = c;
            }
            return new string(upper);
        }

        /// <summary>A name fit to show to other people: no control characters, not empty, not long.</summary>
        public static string CleanName(string name)
        {
            System.Text.StringBuilder clean = new System.Text.StringBuilder(name.Length);
            for (int i = 0; i < name.Length && clean.Length < 16; i++)
            {
                char c = name[i];
                if (char.IsControl(c) || char.IsSurrogate(c)) continue;
                clean.Append(c);
            }
            string text = clean.ToString().Trim();
            return text.Length == 0 ? "Player" : text;
        }

        private static ulong NewKey()
        {
            Span<byte> bytes = stackalloc byte[8];
            System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
            ulong key = BitConverter.ToUInt64(bytes);
            return key == 0 ? 1 : key;
        }

        private static string UniqueName(Room room, string name)
        {
            string candidate = name;
            for (int n = 2; n < 100; n++)
            {
                bool taken = false;
                for (int m = 0; m < room.Members.Count; m++) taken |= string.Equals(room.Members[m].Name, candidate, StringComparison.OrdinalIgnoreCase);
                if (!taken) return candidate;
                candidate = name + " " + n;
            }
            return candidate;
        }
    }
}
