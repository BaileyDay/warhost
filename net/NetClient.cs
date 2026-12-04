using System;
using System.Collections.Generic;
using Warhost.Sim;

namespace Warhost.Net
{
    /// <summary>The game's end of a connection. Nothing in it blocks.</summary>
    public interface IClientLink
    {
        /// <summary>False once the connection has failed or been closed. <see cref="Failure"/> says why, if it failed.</summary>
        bool IsOpen { get; }
        string Failure { get; }
        /// <summary>Queues bytes to send. May be called before the connection is up: they go when it is.</summary>
        void Send(byte[] data, int offset, int count);
        /// <summary>Whatever has arrived, up to the buffer's length. 0 if nothing has.</summary>
        int Receive(byte[] buffer);
        void Close();
    }

    public enum ClientPhase
    {
        /// <summary>Reaching the server.</summary>
        Connecting,
        /// <summary>The server knows us. Not in a room yet.</summary>
        Connected,
        /// <summary>In a room, before the match.</summary>
        Lobby,
        Match,
        /// <summary>Over: refused, lost, or closed by us. <see cref="NetClient.Problem"/> says which.</summary>
        Closed,
    }

    public struct RoomMember
    {
        public string Name;
        /// <summary>Which people they have picked, as the game numbers them.</summary>
        public byte People;
    }

    /// <summary>
    /// The game's side of online play. Call <see cref="Update"/> every frame; read what
    /// it has learned from the properties.
    ///
    /// In a match the rule is short. Orders the player gives go to the server with
    /// <see cref="SendOrder"/> and are NOT put into the simulation. Every order, the
    /// player's own included, comes back in a turn with the tick it runs on. Before
    /// running ticks call <see cref="FeedOrders"/>; run a tick only while the simulation
    /// is behind <see cref="SettledTick"/>; after each tick call <see cref="ReportHash"/>.
    /// </summary>
    public sealed class NetClient
    {
        private const int PingEveryMillis = 1000;
        private const int ServerSilentMillis = 15000;

        private readonly IClientLink _link;
        private readonly FrameReader _frames = new FrameReader(Protocol.MaxServerFrame);
        private readonly ByteWriter _out = new ByteWriter(256);
        private readonly byte[] _buffer = new byte[64 * 1024];
        private readonly List<Command> _incoming = new List<Command>();
        private readonly List<RoomMember> _members = new List<RoomMember>();
        private readonly Queue<string> _notices = new Queue<string>();
        private long _now, _nextPing, _heardAt = -1;
        private bool _matchStartPending;
        private string[] _playerNames = Array.Empty<string>();
        private bool[] _away = Array.Empty<bool>(), _left = Array.Empty<bool>();
        private long _awayUntil;

        public NetClient(IClientLink link, string name, ulong gameId)
        {
            _link = link;
            Name = name;
            _out.BeginFrame(Msg.Hello);
            _out.U16(Protocol.Version);
            _out.U64(gameId);
            _out.String(Shorten(name, Protocol.MaxNameBytes));
            _out.EndFrame();
            Flush();
        }

        public string Name { get; private set; }
        public ClientPhase Phase { get; private set; } = ClientPhase.Connecting;
        /// <summary>Why the connection ended, in words fit to show the player. Empty while it is up.</summary>
        public string Problem { get; private set; } = "";
        /// <summary>The server turned this game away (and <see cref="Problem"/> is its reason): trying again will not help.</summary>
        public bool Refused { get; private set; }
        /// <summary>Round trip to the server in milliseconds, or -1 before the first answer.</summary>
        public int PingMillis { get; private set; } = -1;

        // ---- the room ---------------------------------------------------------------------------

        public string RoomCode { get; private set; } = "";
        public int Sides { get; private set; } = 2;
        public int Style { get; private set; }
        public int Ai { get; private set; }
        /// <summary>This player's place in the room, which is the side they will play. 0 is the host.</summary>
        public int MySlot { get; private set; }
        public bool IsHost { get { return MySlot == 0; } }
        public IReadOnlyList<RoomMember> Members { get { return _members; } }
        /// <summary>Goes up every time the room changes, so a screen showing it knows to redraw.</summary>
        public int RoomVersion { get; private set; }

        // ---- the match --------------------------------------------------------------------------

        public string Recipe { get; private set; } = "";
        public int AiLevel { get; private set; }
        /// <summary>One bit per side played by a person (bit 0 is side 0). The computer plays the rest.</summary>
        public int HumanSides { get; private set; }
        /// <summary>True when this game is coming back into a match already under way.</summary>
        public bool Rejoining { get; private set; }
        public int TurnMillis { get; private set; } = 50;
        /// <summary>
        /// Proof that this game holds its seat in the match. Give it to <see cref="Join"/>
        /// on a new connection to take the seat back after the old connection has died.
        /// </summary>
        public ulong SeatKey { get; private set; }
        /// <summary>Every tick up to and including this one is settled: all its orders have arrived.</summary>
        public int SettledTick { get; private set; }
        /// <summary>The tick at which the server found two games disagreeing, or -1.</summary>
        public int DesyncTick { get; private set; } = -1;
        public IReadOnlyList<string> PlayerNames { get { return _playerNames; } }

        /// <summary>The name of a player the match is standing still for, or "" when it is running.</summary>
        public string WaitingFor
        {
            get
            {
                for (int i = 0; i < _away.Length; i++)
                {
                    if (_away[i] && !_left[i]) return _playerNames[i];
                }
                return "";
            }
        }

        /// <summary>Seconds the match will go on waiting for whoever is away.</summary>
        public int WaitSecondsLeft
        {
            get { return _awayUntil > _now ? (int)((_awayUntil - _now + 999) / 1000) : 0; }
        }

        public bool HasLeft(int slot)
        {
            return slot >= 0 && slot < _left.Length && _left[slot];
        }

        /// <summary>True once, when a match has just begun (or been rejoined): build the simulation from <see cref="Recipe"/>.</summary>
        public bool TakeMatchStart()
        {
            bool pending = _matchStartPending;
            _matchStartPending = false;
            return pending;
        }

        /// <summary>News for the player ("Sam lost their connection"), oldest first.</summary>
        public bool TakeNotice(out string notice)
        {
            if (_notices.Count > 0)
            {
                notice = _notices.Dequeue();
                return true;
            }
            notice = "";
            return false;
        }

        // ---- every frame ------------------------------------------------------------------------

        /// <summary>Reads whatever has arrived and keeps the connection alive. <paramref name="now"/> is any steady clock, in milliseconds.</summary>
        public void Update(long now)
        {
            _now = now;
            if (Phase == ClientPhase.Closed) return;
            if (_heardAt < 0) _heardAt = now;

            while (true)
            {
                int got = _link.Receive(_buffer);
                if (got <= 0) break;
                _heardAt = now;
                _frames.Append(_buffer, 0, got);
                while (Phase != ClientPhase.Closed && _frames.TryRead(out Msg type, out ByteReader body)) Handle(type, ref body);
                if (_frames.Broken) Fail("The server sent something this game could not read.");
                if (Phase == ClientPhase.Closed) return;
            }

            if (!_link.IsOpen)
            {
                Fail(_link.Failure.Length > 0 ? _link.Failure
                    : Phase == ClientPhase.Connecting ? "Could not reach the server." : "The connection to the server was lost.");
                return;
            }
            if (now - _heardAt > ServerSilentMillis)
            {
                Fail(Phase == ClientPhase.Connecting ? "The server did not answer." : "The server has stopped answering.");
                return;
            }
            if (now >= _nextPing && Phase != ClientPhase.Connecting)
            {
                _nextPing = now + PingEveryMillis;
                _out.BeginFrame(Msg.Ping);
                _out.U32((uint)now);
                _out.EndFrame();
                Flush();
            }
        }

        private void Handle(Msg type, ref ByteReader body)
        {
            switch (type)
            {
                case Msg.Welcome:
                    body.U16();
                    if (Phase == ClientPhase.Connecting) Phase = ClientPhase.Connected;
                    break;
                case Msg.Refused:
                {
                    string reason = body.String(Protocol.MaxReasonBytes);
                    Refused = true;
                    Fail(body.Failed || reason.Length == 0 ? "The server turned this game away." : reason);
                    return;
                }
                case Msg.Room:
                {
                    string code = body.String(Protocol.MaxRoomBytes);
                    int sides = body.Byte(), style = body.Byte(), ai = body.Byte(), mine = body.Byte(), count = body.Byte();
                    List<RoomMember> members = new List<RoomMember>(count);
                    for (int i = 0; i < count && !body.Failed; i++)
                    {
                        members.Add(new RoomMember { Name = body.String(Protocol.MaxNameBytes), People = body.Byte() });
                    }
                    if (body.Failed) break;
                    RoomCode = code;
                    Sides = sides;
                    Style = style;
                    Ai = ai;
                    MySlot = mine;
                    _members.Clear();
                    _members.AddRange(members);
                    if (mine < members.Count) Name = members[mine].Name;
                    if (Phase != ClientPhase.Match) Phase = ClientPhase.Lobby;
                    RoomVersion++;
                    break;
                }
                case Msg.MatchStart:
                {
                    string recipe = body.String(Protocol.MaxRecipeBytes);
                    int ai = body.Byte(), mine = body.Byte();
                    bool rejoin = body.Bool();
                    int turnMillis = body.I32();
                    ulong key = body.U64();
                    int count = body.Byte();
                    string[] names = new string[count];
                    bool[] left = new bool[count];
                    for (int i = 0; i < count && !body.Failed; i++)
                    {
                        names[i] = body.String(Protocol.MaxNameBytes);
                        left[i] = body.Bool();
                    }
                    if (body.Failed) break;
                    Recipe = recipe;
                    AiLevel = ai;
                    MySlot = mine;
                    Rejoining = rejoin;
                    TurnMillis = turnMillis > 0 ? turnMillis : 50;
                    SeatKey = key;
                    _playerNames = names;
                    _left = left;
                    _away = new bool[count];
                    HumanSides = (1 << count) - 1;
                    SettledTick = 0;
                    DesyncTick = -1;
                    _incoming.Clear();
                    _matchStartPending = true;
                    Phase = ClientPhase.Match;
                    break;
                }
                case Msg.Turn:
                {
                    int tick = body.I32();
                    uint count = body.VarUInt();
                    if (body.Failed || tick <= SettledTick || count > (uint)body.Remaining)
                    {
                        Fail("The server sent a turn out of order.");
                        return;
                    }
                    for (uint i = 0; i < count; i++)
                    {
                        Command c = CommandCodec.Read(ref body, stamped: true);
                        if (body.Failed) break;
                        c.Tick = tick;
                        _incoming.Add(c);
                    }
                    if (body.Failed)
                    {
                        Fail("The server sent a turn this game could not read.");
                        return;
                    }
                    SettledTick = tick;
                    break;
                }
                case Msg.Desync:
                {
                    int tick = body.I32();
                    if (!body.Failed && DesyncTick < 0) DesyncTick = tick;
                    break;
                }
                case Msg.Pong:
                {
                    uint stamp = body.U32();
                    if (!body.Failed) PingMillis = (int)((uint)_now - stamp);
                    break;
                }
                case Msg.Player:
                {
                    int slot = body.Byte();
                    PlayerStatus status = (PlayerStatus)body.Byte();
                    int wait = body.I32();
                    if (body.Failed || slot >= _playerNames.Length) break;
                    string who = _playerNames[slot];
                    if (status == PlayerStatus.Away)
                    {
                        _away[slot] = true;
                        _awayUntil = _now + wait;
                        if (slot != MySlot) _notices.Enqueue(who + " lost their connection. Waiting for them to come back.");
                    }
                    else if (status == PlayerStatus.Back)
                    {
                        _away[slot] = false;
                        if (slot != MySlot) _notices.Enqueue(who + " is back.");
                    }
                    else
                    {
                        _away[slot] = false;
                        _left[slot] = true;
                        if (slot != MySlot) _notices.Enqueue(who + " has left the match.");
                    }
                    break;
                }
            }
        }

        // ---- in a match -------------------------------------------------------------------------

        /// <summary>
        /// Hands the simulation every order that has arrived. Call before running ticks.
        /// False means an order turned up for a tick the simulation has already run,
        /// which cannot happen unless something is badly wrong: the connection is closed.
        /// </summary>
        public bool FeedOrders(Simulation sim)
        {
            for (int i = 0; i < _incoming.Count; i++)
            {
                if (sim.TryEnqueue(_incoming[i])) continue;
                _incoming.Clear();
                Fail("An order arrived too late to run. This game is out of step with the others.");
                return false;
            }
            _incoming.Clear();
            return true;
        }

        /// <summary>Call after every tick. Sends the state hash on the ticks the simulation takes one.</summary>
        public void ReportHash(Simulation sim)
        {
            if (Phase != ClientPhase.Match || sim.LastHashTick != sim.CurrentTick) return;
            _out.BeginFrame(Msg.Hash);
            _out.I32(sim.CurrentTick);
            _out.U64(sim.LastHash);
            _out.EndFrame();
            Flush();
        }

        /// <summary>Sends one of the player's orders. Who gave it, its tick and its sequence number are the server's to fill in.</summary>
        public void SendOrder(in Command command)
        {
            if (Phase != ClientPhase.Match) return;
            _out.BeginFrame(Msg.Order);
            CommandCodec.Write(_out, command, stamped: false);
            _out.EndFrame();
            Flush();
        }

        /// <summary>Gives the match up. The side is defeated on every game at the same tick.</summary>
        public void Resign()
        {
            Command c = default;
            c.Type = CommandType.Resign;
            c.Regiment = -1;
            SendOrder(c);
        }

        // ---- in the lobby -----------------------------------------------------------------------

        /// <summary>
        /// Enters a room, making it if nobody has. If its match has begun, this is coming
        /// back: the seat is the one this player's name left, and <paramref name="seatKey"/>
        /// (from the connection that was lost) gets it even if the server has not yet
        /// noticed the old connection is dead.
        /// </summary>
        public void Join(string room, ulong seatKey = 0)
        {
            _out.BeginFrame(Msg.Join);
            _out.String(Shorten(room, Protocol.MaxRoomBytes));
            _out.U64(seatKey);
            _out.EndFrame();
            Flush();
        }

        /// <summary>The host's choices. Ignored by the server from anyone else.</summary>
        public void SetOptions(int sides, int style, int ai)
        {
            _out.BeginFrame(Msg.Options);
            _out.Byte((byte)sides);
            _out.Byte((byte)style);
            _out.Byte((byte)ai);
            _out.EndFrame();
            Flush();
        }

        public void SetPeople(int people)
        {
            _out.BeginFrame(Msg.People);
            _out.Byte((byte)people);
            _out.EndFrame();
            Flush();
        }

        /// <summary>The host starts the match on the map this recipe makes.</summary>
        public void Start(string recipe)
        {
            _out.BeginFrame(Msg.Start);
            _out.String(recipe);
            _out.EndFrame();
            Flush();
        }

        /// <summary>Leaves the room, giving up the match if one is going, and hangs up.</summary>
        public void Close()
        {
            if (Phase == ClientPhase.Closed) return;
            if (Phase == ClientPhase.Lobby || Phase == ClientPhase.Match)
            {
                _out.BeginFrame(Msg.Leave);
                _out.EndFrame();
                Flush();
            }
            Phase = ClientPhase.Closed;
            _link.Close();
        }

        // ---- small things -----------------------------------------------------------------------

        private void Flush()
        {
            if (_out.Length == 0) return;
            if (Phase != ClientPhase.Closed) _link.Send(_out.Data, 0, _out.Length);
            _out.Clear();
        }

        private void Fail(string why)
        {
            if (Phase == ClientPhase.Closed) return;
            Problem = why;
            Phase = ClientPhase.Closed;
            _link.Close();
        }

        private static string Shorten(string text, int maxBytes)
        {
            while (text.Length > 0 && System.Text.Encoding.UTF8.GetByteCount(text) > maxBytes) text = text.Substring(0, text.Length - 1);
            return text;
        }
    }
}
