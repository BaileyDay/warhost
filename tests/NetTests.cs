using System;
using System.Collections.Generic;
using System.Threading;
using Warhost.Net;
using Warhost.Sim;
using Xunit;

namespace Warhost.Tests
{
    /// <summary>
    /// Online play, without a network: a relay server and several games in one process,
    /// each game with a simulation of its own, joined by loopback links. What must hold is
    /// what players need: every game computes the same state, a game that goes wrong is
    /// caught, and a player who drops can come back or is counted out.
    /// </summary>
    public class NetTests
    {
        private const ulong Game = 0xC0FFEE;

        /// <summary>One player's game: a connection, and once the match starts a simulation fed only by the server's turns.</summary>
        private sealed class Player
        {
            public NetClient Client;
            public LoopbackLink Link;
            public Simulation? Sim;
            public AiDirector? Ai;
            public readonly Dictionary<int, ulong> Hashes = new Dictionary<int, ulong>();
            private readonly SimConfig _config = TestData.Config();

            public Player(RelayServer server, Func<long> clock, string name, ulong game = Game)
            {
                Link = new LoopbackLink(server, clock);
                Client = new NetClient(Link, name, game);
            }

            /// <summary>What the game does every frame.</summary>
            public void Pump(long now)
            {
                Client.Update(now);
                if (Client.TakeMatchStart())
                {
                    Assert.True(MapGenerator.TryParseDescriptor(Client.Recipe, out MapGenOptions options));
                    ScenarioDef def = MapGenerator.Generate(options, _config);
                    Sim = new Simulation(_config, def);
                    Ai = AiDirector.ForSides(def, Client.HumanSides, (AiLevel)Client.AiLevel);
                    Hashes.Clear();
                }
                if (Sim == null || Client.Phase != ClientPhase.Match) return;
                Assert.True(Client.FeedOrders(Sim));
                while (Sim.CurrentTick < Client.SettledTick)
                {
                    Ai!.BeforeTick(Sim);
                    Sim.Tick();
                    if (Sim.LastHashTick == Sim.CurrentTick) Hashes[Sim.CurrentTick] = Sim.LastHash;
                    Client.ReportHash(Sim);
                }
            }

            /// <summary>Rows of this player's own living soldiers, up to a number.</summary>
            public int[] MySoldiers(int most)
            {
                return SoldiersOf(Client.MySlot, most);
            }

            public int[] SoldiersOf(int side, int most)
            {
                List<int> rows = new List<int>();
                for (int i = 0; i < Sim!.HighWater && rows.Count < most; i++)
                {
                    if (Sim.Alive[i] && Sim.Team[i] == side && !Sim.EnRoute[i]) rows.Add(i);
                }
                return rows.ToArray();
            }
        }

        /// <summary>A server, a clock the test turns by hand, and the players round it.</summary>
        private sealed class Table
        {
            public readonly RelayServer Server;
            public readonly List<Player> Players = new List<Player>();
            public readonly List<string> Log = new List<string>();
            public long Now = 1000;

            public Table(int awayBudgetMillis = 5000)
            {
                Server = new RelayServer(new RelayOptions { StartDelayMillis = 0, AwayBudgetMillis = awayBudgetMillis, Log = Log.Add });
            }

            public Player Sit(string name, string room = "oak", ulong game = Game)
            {
                Player p = new Player(Server, () => Now, name, game);
                p.Client.Join(room);
                Players.Add(p);
                Step();
                return p;
            }

            /// <summary>One turn's worth of time: the server's clock, then every game's frame.</summary>
            public void Step(int turns = 1)
            {
                for (int t = 0; t < turns; t++)
                {
                    Now += 50;
                    Server.Update(Now);
                    for (int p = 0; p < Players.Count; p++) Players[p].Pump(Now);
                }
            }

            public void Start(string recipe)
            {
                Players[0].Client.Start(recipe);
                Step();
                foreach (Player p in Players) Assert.NotNull(p.Sim);
            }
        }

        private static void AssertSameHashes(Player a, Player b, int atLeast)
        {
            int compared = 0;
            foreach (KeyValuePair<int, ulong> pair in a.Hashes)
            {
                if (!b.Hashes.TryGetValue(pair.Key, out ulong other)) continue;
                Assert.True(pair.Value == other, "the two games differ at tick " + pair.Key);
                compared++;
            }
            Assert.True(compared >= atLeast, "only " + compared + " hashes to compare, wanted " + atLeast);
        }

        // ---- the wire -----------------------------------------------------------------------------

        [Fact]
        public void AnOrderSurvivesTheWire()
        {
            Command c = Command.ToSoldiers(0, 0, 0, CommandType.AttackMove, new[] { 0, 5, 127, 128, 19999, 70000 }, Fix.FromInt(-3), Fix.FromInt(900));
            c.Queued = true;
            c.Player = 6;
            c.Sequence = 1234567;

            ByteWriter w = new ByteWriter();
            CommandCodec.Write(w, c, stamped: true);
            ByteReader r = new ByteReader(w.Data, 0, w.Length);
            Command back = CommandCodec.Read(ref r, stamped: true);

            Assert.False(r.Failed);
            Assert.Equal(0, r.Remaining);
            Assert.Equal(c.Player, back.Player);
            Assert.Equal(c.Sequence, back.Sequence);
            Assert.Equal(c.Type, back.Type);
            Assert.Equal(c.Regiment, back.Regiment);
            Assert.Equal(c.X, back.X);
            Assert.Equal(c.Y, back.Y);
            Assert.True(back.Queued);
            Assert.Equal(c.Soldiers, back.Soldiers);

            // An order to a regiment, with no list.
            Command plain = Command.Move(0, 0, 0, 17, Fix.FromInt(40), Fix.FromInt(50), attack: false);
            w.Clear();
            CommandCodec.Write(w, plain, stamped: false);
            r = new ByteReader(w.Data, 0, w.Length);
            back = CommandCodec.Read(ref r, stamped: false);
            Assert.False(r.Failed);
            Assert.Null(back.Soldiers);
            Assert.Equal((short)17, back.Regiment);
        }

        [Fact]
        public void ACutOffOrALyingOrderIsRefusedNotRead()
        {
            Command c = Command.ToSoldiers(0, 0, 0, CommandType.Move, new[] { 1, 2, 3, 4, 5 }, Fix.Zero, Fix.Zero);
            ByteWriter w = new ByteWriter();
            CommandCodec.Write(w, c, stamped: false);

            for (int length = 0; length < w.Length; length++)
            {
                ByteReader cut = new ByteReader(w.Data, 0, length);
                CommandCodec.Read(ref cut, stamped: false);
                Assert.True(cut.Failed, "a message cut to " + length + " bytes was read as whole");
            }

            // A list that says it holds a billion soldiers must not be believed (or allocated).
            ByteWriter lie = new ByteWriter();
            lie.Byte((byte)CommandType.Move);
            lie.U16(0xFFFF);
            lie.I32(0);
            lie.I32(0);
            lie.Byte(0);
            lie.Byte(2);
            lie.VarUInt(1000000000);
            ByteReader liar = new ByteReader(lie.Data, 0, lie.Length);
            CommandCodec.Read(ref liar, stamped: false);
            Assert.True(liar.Failed);
        }

        [Fact]
        public void FramesComeBackWholeHoweverTheBytesArrive()
        {
            ByteWriter w = new ByteWriter();
            for (int i = 0; i < 50; i++)
            {
                w.BeginFrame(Msg.Hash);
                w.I32(i);
                w.U64((ulong)i * 977);
                w.EndFrame();
            }
            FrameReader frames = new FrameReader(1024);
            int seen = 0;
            for (int at = 0; at < w.Length; at += 7)
            {
                frames.Append(w.Data, at, Math.Min(7, w.Length - at));
                while (frames.TryRead(out Msg type, out ByteReader body))
                {
                    Assert.Equal(Msg.Hash, type);
                    Assert.Equal(seen, body.I32());
                    Assert.Equal((ulong)seen * 977, body.U64());
                    Assert.False(body.Failed);
                    seen++;
                }
            }
            Assert.Equal(50, seen);
            Assert.False(frames.Broken);

            FrameReader small = new FrameReader(8);
            small.Append(w.Data, 0, w.Length);       // each frame here is 13 bytes: over the limit
            Assert.False(small.TryRead(out _, out _));
            Assert.True(small.Broken);
        }

        // ---- the room -----------------------------------------------------------------------------

        [Fact]
        public void ARoomShowsEveryoneWhoIsInItAndWhatTheHostChose()
        {
            Table table = new Table();
            Player ann = table.Sit("Ann", "Oak");
            Player bo = table.Sit("Bo", " oak ");      // the same room: codes ignore case and spaces round them

            Assert.Equal(ClientPhase.Lobby, ann.Client.Phase);
            Assert.Equal("OAK", bo.Client.RoomCode);
            Assert.True(ann.Client.IsHost);
            Assert.False(bo.Client.IsHost);
            Assert.Equal(1, bo.Client.MySlot);
            Assert.Equal(2, ann.Client.Members.Count);
            Assert.Equal("Bo", ann.Client.Members[1].Name);

            ann.Client.SetOptions(sides: 4, style: 2, ai: 2);
            bo.Client.SetPeople(2);
            bo.Client.SetOptions(sides: 8, style: 0, ai: 0);        // not the host: ignored
            table.Step();
            Assert.Equal(4, bo.Client.Sides);
            Assert.Equal(2, bo.Client.Style);
            Assert.Equal(2, bo.Client.Ai);
            Assert.Equal(2, ann.Client.Members[1].People);

            // The host leaves: the next in line is host.
            ann.Client.Close();
            table.Players.Remove(ann);
            table.Step();
            Assert.True(bo.Client.IsHost);
            Assert.Single(bo.Client.Members);

            bo.Client.Close();
            table.Step();
            Assert.Equal(0, table.Server.RoomCount);
            Assert.Equal(0, table.Server.SessionCount);
        }

        [Fact]
        public void TheServerTurnsAwayAFullRoomAnotherBuildAndABadCode()
        {
            Table table = new Table();
            table.Sit("Ann");
            table.Sit("Bo");           // a new room holds two until the host says more

            Player third = table.Sit("Cy");
            Assert.Equal(ClientPhase.Closed, third.Client.Phase);
            Assert.Contains("full", third.Client.Problem);

            Player other = table.Sit("Di", "oak", game: Game + 1);
            Assert.Equal(ClientPhase.Closed, other.Client.Phase);
            Assert.Contains("different build", other.Client.Problem);

            Player odd = table.Sit("Ed", "no such room!");
            Assert.Equal(ClientPhase.Closed, odd.Client.Phase);
            Assert.Contains("room code", other.Client.Problem + odd.Client.Problem);

            // Two people with one name are told apart.
            Table second = new Table();
            second.Sit("Sam");
            Player twin = second.Sit("sam");
            Assert.Equal("sam 2", twin.Client.Name);
        }

        // ---- a match ------------------------------------------------------------------------------

        [Fact]
        public void TwoPlayersAndAComputerSide_EveryGameComputesTheSameMatch()
        {
            Table table = new Table();
            Player ann = table.Sit("Ann");
            Player bo = table.Sit("Bo");
            ann.Client.SetOptions(sides: 3, style: 0, ai: 1);
            table.Start("generated:3:77");

            Assert.Equal(0, ann.Client.MySlot);
            Assert.Equal(1, bo.Client.MySlot);
            Assert.Equal(3, ann.Client.HumanSides);            // sides 0 and 1 are people
            Assert.Equal(1, ann.Ai!.Count);                    // side 2 is the computer's, on every game
            Assert.Equal(2, ann.Ai.Player(0).Team);

            for (int turn = 0; turn < 1200; turn++)
            {
                // Both give orders now and then, as people would: marching, building, training.
                if (turn % 90 == 10)
                {
                    ann.Client.SendOrder(Command.ToSoldiers(0, 0, 0, CommandType.AttackMove, ann.MySoldiers(80), Fix.FromInt(500), Fix.FromInt(500)));
                    bo.Client.SendOrder(Command.ToSoldiers(0, 0, 0, CommandType.Move, bo.MySoldiers(60), Fix.FromInt(480 + turn / 10), Fix.FromInt(520)));
                }
                if (turn == 200) ann.Client.SendOrder(Command.Build(0, 0, 0, BuildingKind.Barracks));
                if (turn == 300) bo.Client.SendOrder(Command.Build(0, 0, 0, BuildingKind.ArcheryRange));
                table.Step();
            }

            int end = ann.Sim!.CurrentTick;
            Assert.True(end >= 1200);
            Assert.Equal(end, bo.Sim!.CurrentTick);
            AssertSameHashes(ann, bo, atLeast: 120);
            Assert.Equal(ann.Sim.ComputeHash(), bo.Sim.ComputeHash());
            Assert.Equal(-1, ann.Client.DesyncTick);
            Assert.Equal(-1, bo.Client.DesyncTick);

            // The orders really ran, on both, as the side that gave them.
            int fromAnn = 0, fromBo = 0;
            foreach (Command c in ann.Sim.CommandLog)
            {
                if (c.Sequence >= 1000000) continue;        // the computer's own
                if (c.Player == 0) fromAnn++;
                if (c.Player == 1) fromBo++;
            }
            Assert.True(fromAnn >= 10 && fromBo >= 10, "orders seen: " + fromAnn + " and " + fromBo);

            // And a recording of one game plays back to the same end, with no network and no computer player.
            Replay replay = new ReplayRecorder().Finish(ann.Sim, "generated:3:77", 0);
            SimConfig config = TestData.Config();
            Assert.True(MapGenerator.TryParseDescriptor("generated:3:77", out MapGenOptions options));
            Simulation again = new Simulation(config, MapGenerator.Generate(options, config));
            replay.QueueInto(again);
            TestData.Run(again, end);
            Assert.Equal(ann.Sim.ComputeHash(), again.ComputeHash());
        }

        [Fact]
        public void APlayerCannotGiveOrdersForAnotherSide()
        {
            Table table = new Table();
            Player ann = table.Sit("Ann");
            Player bo = table.Sit("Bo");
            table.Start("generated:2:5");
            table.Step(20);

            // Bo's game claims to be side 0 and names Ann's soldiers.
            int[] hers = bo.SoldiersOf(0, 50);
            Assert.NotEmpty(hers);
            Command forged = Command.ToSoldiers(0, 0, 0, CommandType.Move, hers, Fix.FromInt(100), Fix.FromInt(100));
            forged.Player = 0;
            bo.Client.SendOrder(forged);
            int regimentsBefore = ann.Sim!.RegimentCount;
            table.Step(40);

            // It arrived as Bo's, and so moved nobody.
            bool seen = false;
            foreach (Command c in ann.Sim.CommandLog)
            {
                if (c.Soldiers == null) continue;
                seen = true;
                Assert.Equal(1, c.Player);
            }
            Assert.True(seen);
            Assert.Equal(regimentsBefore, ann.Sim.RegimentCount);
            Assert.Equal(ann.Sim.ComputeHash(), bo.Sim!.ComputeHash());
        }

        [Fact]
        public void AGameThatGoesItsOwnWayIsCaught()
        {
            Table table = new Table();
            Player ann = table.Sit("Ann");
            Player bo = table.Sit("Bo");
            table.Start("generated:2:5");
            table.Step(30);
            Assert.Equal(-1, ann.Client.DesyncTick);

            // Bo's simulation is given an order nobody else has: from here it is a different match.
            bo.Sim!.Enqueue(Command.ToSoldiers(bo.Sim.CurrentTick + 1, 1, 999, CommandType.Move, bo.MySoldiers(100), Fix.FromInt(300), Fix.FromInt(300)));
            table.Step(60);

            Assert.True(ann.Client.DesyncTick > 30, "the server should have told both games");
            Assert.Equal(ann.Client.DesyncTick, bo.Client.DesyncTick);
            Assert.Contains(table.Log, line => line.Contains("disagree"));
        }

        [Fact]
        public void APlayerWhoDropsCanComeBackAndIsWhereEveryoneElseIs()
        {
            Table table = new Table(awayBudgetMillis: 60000);
            Player ann = table.Sit("Ann");
            Player bo = table.Sit("Bo");
            table.Start("generated:2:9");

            for (int turn = 0; turn < 400; turn++)
            {
                if (turn % 50 == 5)
                {
                    ann.Client.SendOrder(Command.ToSoldiers(0, 0, 0, CommandType.AttackMove, ann.MySoldiers(100), Fix.FromInt(480), Fix.FromInt(480)));
                    bo.Client.SendOrder(Command.ToSoldiers(0, 0, 0, CommandType.AttackMove, bo.MySoldiers(100), Fix.FromInt(480), Fix.FromInt(480)));
                }
                table.Step();
            }

            // Bo's line is cut. The match stands still for him; Ann is told.
            ((IClientLink)bo.Link).Close();
            table.Players.Remove(bo);
            table.Step(40);
            int heldAt = table.Server.MatchTick("oak");
            Assert.Equal(ann.Sim!.CurrentTick, heldAt);
            Assert.Equal("Bo", ann.Client.WaitingFor);
            table.Step(40);
            Assert.Equal(heldAt, table.Server.MatchTick("oak"));

            // He starts the game again and joins the same room under the same name.
            Player back = table.Sit("Bo");
            Assert.Equal(ClientPhase.Match, back.Client.Phase);
            Assert.True(back.Client.Rejoining);
            Assert.Equal(1, back.Client.MySlot);
            Assert.Equal("", ann.Client.WaitingFor);

            for (int turn = 0; turn < 200; turn++)
            {
                if (turn == 20) back.Client.SendOrder(Command.ToSoldiers(0, 0, 0, CommandType.Move, back.MySoldiers(50), Fix.FromInt(400), Fix.FromInt(500)));
                table.Step();
            }
            Assert.True(ann.Sim.CurrentTick > heldAt + 150);
            Assert.Equal(ann.Sim.CurrentTick, back.Sim!.CurrentTick);
            Assert.Equal(ann.Sim.ComputeHash(), back.Sim.ComputeHash());
            AssertSameHashes(ann, back, atLeast: 50);
            Assert.Equal(-1, ann.Client.DesyncTick);

            // A stranger cannot take a seat in a match that has begun.
            Player stranger = table.Sit("Mallory");
            Assert.Equal(ClientPhase.Closed, stranger.Client.Phase);
            Assert.Contains("already begun", stranger.Client.Problem);
        }

        [Fact]
        public void AGameCanTakeItsSeatBackBeforeTheServerNoticesTheOldLineIsDead()
        {
            Table table = new Table(awayBudgetMillis: 60000);
            Player ann = table.Sit("Ann");
            Player bo = table.Sit("Bo");
            table.Start("generated:2:9");
            table.Step(100);
            ulong key = bo.Client.SeatKey;
            Assert.NotEqual(0UL, key);
            Assert.NotEqual(key, ann.Client.SeatKey);

            // Bo's line has died, but as far as the server can tell he is still there.
            table.Players.Remove(bo);

            // Somebody using his name, without the key, does not get his seat.
            Player thief = new Player(table.Server, () => table.Now, "Bo");
            thief.Client.Join("oak");
            table.Players.Add(thief);
            table.Step();
            Assert.Equal(ClientPhase.Closed, thief.Client.Phase);
            table.Players.Remove(thief);

            // His own game, on a new connection, does.
            Player again = new Player(table.Server, () => table.Now, "Bo");
            again.Client.Join("oak", key);
            table.Players.Add(again);
            table.Step(100);
            Assert.Equal(ClientPhase.Match, again.Client.Phase);
            Assert.True(again.Client.Rejoining);
            Assert.Equal(key, again.Client.SeatKey);
            Assert.Equal(ann.Sim!.CurrentTick, again.Sim!.CurrentTick);
            Assert.Equal(ann.Sim.ComputeHash(), again.Sim.ComputeHash());
            Assert.Equal(2, table.Server.SessionCount);         // the dead connection was let go
        }

        [Fact]
        public void APlayerWhoStaysAwayTooLongHasResigned_AndOneWhoLeavesResignsAtOnce()
        {
            Table table = new Table(awayBudgetMillis: 2000);
            Player ann = table.Sit("Ann");
            Player bo = table.Sit("Bo");
            Player cy;
            ann.Client.SetOptions(sides: 3, style: 0, ai: 1);
            table.Step();
            cy = table.Sit("Cy");
            table.Start("generated:3:4");
            table.Step(30);
            Assert.Equal(0, ann.Ai!.Count);

            // Bo's line is cut and he does not return.
            ((IClientLink)bo.Link).Close();
            table.Players.Remove(bo);
            table.Step(30);
            Assert.False(ann.Sim!.IsDefeated(1));               // still being waited for
            table.Step(40);                                     // two seconds are up
            Assert.True(ann.Client.HasLeft(1));
            table.Step(5);
            Assert.True(ann.Sim.IsDefeated(1));
            Assert.True(cy.Sim!.IsDefeated(1));
            Assert.Equal(-1, ann.Sim.Winner);                   // two are still in it

            // Cy leaves by the menu: no waiting, and Ann has won.
            cy.Client.Close();
            table.Players.Remove(cy);
            table.Step(5);
            Assert.True(ann.Sim.IsDefeated(2));
            Assert.Equal(0, ann.Sim.Winner);
            Assert.Equal(-1, ann.Client.DesyncTick);

            // When the last one goes the room is cleared away.
            ann.Client.Close();
            table.Step(2);
            Assert.Equal(0, table.Server.RoomCount);
        }

        [Fact]
        public void OverRealSockets_TwoGamesStayInStep()
        {
            RelayServer server = new RelayServer(new RelayOptions { TurnMillis = 2, StartDelayMillis = 0 });
            TcpRelayHost host = new TcpRelayHost(server, 0);
            using CancellationTokenSource stop = new CancellationTokenSource();
            Thread thread = new Thread(() => host.Run(stop.Token)) { IsBackground = true };
            thread.Start();
            try
            {
                SimConfig config = TestData.Config();
                NetClient[] clients = new NetClient[2];
                Simulation?[] sims = new Simulation?[2];
                Dictionary<int, ulong>[] hashes = { new Dictionary<int, ulong>(), new Dictionary<int, ulong>() };
                for (int i = 0; i < 2; i++)
                {
                    clients[i] = new NetClient(new TcpLink("127.0.0.1", host.Port), i == 0 ? "Ann" : "Bo", Game);
                    clients[i].Join("tcp");
                }

                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                bool started = false, ordered = false;
                while (clock.ElapsedMilliseconds < 20000)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        NetClient c = clients[i];
                        c.Update(clock.ElapsedMilliseconds);
                        Assert.True(c.Phase != ClientPhase.Closed, "connection " + i + " closed: " + c.Problem);
                        if (c.TakeMatchStart())
                        {
                            Assert.True(MapGenerator.TryParseDescriptor(c.Recipe, out MapGenOptions options));
                            sims[i] = new Simulation(config, MapGenerator.Generate(options, config));
                        }
                        Simulation? sim = sims[i];
                        if (sim == null) continue;
                        Assert.True(c.FeedOrders(sim));
                        while (sim.CurrentTick < c.SettledTick && sim.CurrentTick < 400)
                        {
                            sim.Tick();
                            if (sim.LastHashTick == sim.CurrentTick) hashes[i][sim.CurrentTick] = sim.LastHash;
                            c.ReportHash(sim);
                        }
                    }
                    if (!started && clients[0].Phase == ClientPhase.Lobby && clients[0].Members.Count == 2 && clients[0].IsHost)
                    {
                        clients[0].Start("generated:2:31");
                        started = true;
                    }
                    if (!ordered && sims[1] != null && sims[1]!.CurrentTick >= 40)
                    {
                        List<int> rows = new List<int>();
                        for (int s = 0; s < sims[1]!.HighWater && rows.Count < 100; s++)
                        {
                            if (sims[1]!.Alive[s] && sims[1]!.Team[s] == clients[1].MySlot) rows.Add(s);
                        }
                        clients[1].SendOrder(Command.ToSoldiers(0, 0, 0, CommandType.AttackMove, rows.ToArray(), Fix.FromInt(480), Fix.FromInt(480)));
                        ordered = true;
                    }
                    if (sims[0] != null && sims[1] != null && sims[0]!.CurrentTick >= 400 && sims[1]!.CurrentTick >= 400) break;
                    Thread.Sleep(1);
                }

                Assert.True(sims[0] != null && sims[1] != null, "the match never started");
                Assert.Equal(400, sims[0]!.CurrentTick);
                Assert.Equal(400, sims[1]!.CurrentTick);
                Assert.Equal(sims[0]!.ComputeHash(), sims[1]!.ComputeHash());
                Assert.Equal(40, hashes[0].Count);
                foreach (KeyValuePair<int, ulong> pair in hashes[0]) Assert.Equal(pair.Value, hashes[1][pair.Key]);
                bool moved = false;
                foreach (Command c in sims[0]!.CommandLog) moved |= c.Soldiers != null && c.Player == 1;
                Assert.True(moved, "the order given over the socket never reached the other game");
                Assert.Equal(-1, clients[0].DesyncTick);
                Assert.True(clients[0].PingMillis >= 0);
                clients[0].Close();
                clients[1].Close();
            }
            finally
            {
                stop.Cancel();
                thread.Join(2000);
            }
        }

        // ---- what the simulation needed for it ---------------------------------------------------

        [Fact]
        public void NobodyCanGiveOrdersAsTheGoblins()
        {
            SimConfig config = TestData.Config();
            Assert.True(MapGenerator.TryParseDescriptor("generated:2:5", out MapGenOptions options));
            Simulation sim = new Simulation(config, MapGenerator.Generate(options, config));
            TestData.Run(sim, 5);

            int goblins = -1;
            for (int r = 0; r < sim.RegimentCount; r++)
            {
                if (sim.Regiments[r].Alive && sim.Regiments[r].Team == Simulation.CreepTeam) { goblins = r; break; }
            }
            if (goblins < 0) return;            // this map has no camp: nothing to forge

            Regiment before = sim.Regiments[goblins];
            sim.Enqueue(Command.Move(sim.CurrentTick + 1, Simulation.CreepTeam, 0, goblins, Fix.FromInt(10), Fix.FromInt(10), attack: false));
            sim.Tick();
            Assert.Equal(before.GoalX, sim.Regiments[goblins].GoalX);
            Assert.Equal(before.GoalY, sim.Regiments[goblins].GoalY);
        }

        [Fact]
        public void ResigningDefeatsTheSide_AndTheLastOneStandingWins()
        {
            SimConfig config = TestData.Config();
            Assert.True(MapGenerator.TryParseDescriptor("generated:3:5", out MapGenOptions options));
            Simulation sim = new Simulation(config, MapGenerator.Generate(options, config));

            Command resign = default;
            resign.Type = CommandType.Resign;
            resign.Tick = 3;
            resign.Player = 1;
            sim.Enqueue(resign);
            TestData.Run(sim, 2);
            Assert.False(sim.IsDefeated(1));
            sim.Tick();
            Assert.True(sim.IsDefeated(1));
            Assert.Equal(-1, sim.Winner);

            resign.Tick = 5;
            resign.Player = 2;
            sim.Enqueue(resign);
            TestData.Run(sim, 2);
            Assert.True(sim.IsDefeated(2));
            Assert.Equal(0, sim.Winner);
        }

        [Fact]
        public void ALateOrderIsRefusedByTheStrictQueue()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(20, 200, 300));
            TestData.Run(sim, 10);
            Assert.False(sim.TryEnqueue(Command.Hold(10, 0, 0, 0)));        // tick 10 has run
            Assert.False(sim.TryEnqueue(Command.Hold(3, 0, 1, 0)));
            Assert.Equal(0, sim.CommandLog.Length);
            Assert.True(sim.TryEnqueue(Command.Hold(11, 0, 2, 0)));
            Assert.Equal(1, sim.CommandLog.Length);
            Assert.Equal(11, sim.CommandLog[0].Tick);
        }

        [Fact]
        public void TheDirectorLeavesEverySidePlayedByAPersonAlone()
        {
            SimConfig config = TestData.Config();
            Assert.True(MapGenerator.TryParseDescriptor("generated:4:5", out MapGenOptions options));
            ScenarioDef def = MapGenerator.Generate(options, config);

            AiDirector two = AiDirector.ForSides(def, 0b0101, AiLevel.Hard);     // sides 0 and 2 are people
            Assert.Equal(2, two.Count);
            Assert.Equal(1, two.Player(0).Team);
            Assert.Equal(3, two.Player(1).Team);
            Assert.Equal(AiLevel.Hard, two.Player(0).Level);
            Assert.Equal(0, AiDirector.ForSides(def, 0b1111).Count);
            Assert.Equal(4, AiDirector.ForSides(def, 0).Count);
        }
    }
}
