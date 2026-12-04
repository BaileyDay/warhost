using System;
using System.Globalization;
using System.Threading;
using Warhost.Net;

namespace Warhost.Server
{
    /// <summary>
    /// The dedicated server. Run it on a machine players can reach, open its port, and
    /// give them the address: in the game, "Play online".
    ///
    ///   Warhost.Server                     listen on the usual port (7420)
    ///   Warhost.Server --port 9000         listen somewhere else
    ///   Warhost.Server --wait-seconds 60   how long a match waits for a player whose connection dropped
    ///
    /// It keeps nothing on disk and needs none of the game's files. Stop it with Ctrl+C;
    /// matches in progress end when it stops.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            int port = Protocol.DefaultPort;
            RelayOptions options = new RelayOptions { Log = Log };
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--help" || a == "-h")
                {
                    Console.WriteLine("Warhost dedicated server (protocol " + Protocol.Version + ")");
                    Console.WriteLine("  --port N           port to listen on (default " + Protocol.DefaultPort + ")");
                    Console.WriteLine("  --wait-seconds N   how long a match waits for a player who lost their connection (default 90)");
                    Console.WriteLine("  --start-seconds N  pause between Start and the first turn (default 3)");
                    return 0;
                }
                if (i + 1 >= args.Length || !int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value))
                {
                    Console.Error.WriteLine("Expected a whole number after " + a + ". Try --help.");
                    return 2;
                }
                i++;
                if (a == "--port" && value > 0 && value < 65536) port = value;
                else if (a == "--wait-seconds" && value <= 3600) options.AwayBudgetMillis = value * 1000;
                else if (a == "--start-seconds" && value <= 60) options.StartDelayMillis = value * 1000;
                else
                {
                    Console.Error.WriteLine("Unknown or out-of-range option " + a + " " + value + ". Try --help.");
                    return 2;
                }
            }

            RelayServer server = new RelayServer(options);
            TcpRelayHost host;
            try
            {
                host = new TcpRelayHost(server, port);
            }
            catch (System.Net.Sockets.SocketException e)
            {
                Console.Error.WriteLine("Cannot listen on port " + port + ": " + e.Message);
                return 1;
            }

            using CancellationTokenSource stop = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;        // finish the loop and close the sockets, then exit
                stop.Cancel();
            };
            AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.Cancel();

            Log("Warhost server listening on port " + host.Port + " (protocol " + Protocol.Version + "). Ctrl+C stops it.");

            // The serving loop, with a line now and then saying how busy it is.
            int lastRooms = -1, lastPlayers = -1;
            long nextReport = 0;
            while (!stop.IsCancellationRequested)
            {
                host.Step(2000);
                long now = host.Now;
                if (now < nextReport) continue;
                nextReport = now + 60000;
                if (server.RoomCount == lastRooms && server.SessionCount == lastPlayers) continue;
                lastRooms = server.RoomCount;
                lastPlayers = server.SessionCount;
                Log(lastPlayers + " connected, " + lastRooms + " room" + (lastRooms == 1 ? "" : "s"));
            }
            Log("Stopping.");
            return 0;
        }

        private static void Log(string line)
        {
            Console.WriteLine(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "Z  " + line);
        }
    }
}
