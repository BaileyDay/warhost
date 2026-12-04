using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Warhost.Sim
{
    /// <summary>
    /// A recorded session: which scenario, every command the players gave, and the state
    /// hash at regular ticks. Because the sim is deterministic, that is enough to play
    /// the whole battle again, and the hashes prove the second run matched the first.
    /// </summary>
    public sealed class Replay
    {
        public const int FormatVersion = 1;

        /// <summary>Scenario file name without ".json".</summary>
        public string Scenario = "";
        /// <summary>
        /// Fingerprint of the tunables and scenario the recording was made with. A replay
        /// only reproduces against the same data, so this is checked before playing.
        /// </summary>
        public ulong DataFingerprint;
        /// <summary>How many ticks were recorded.</summary>
        public int Ticks;
        public Command[] Commands = Array.Empty<Command>();
        public int[] CheckTicks = Array.Empty<int>();
        public ulong[] CheckHashes = Array.Empty<ulong>();

        /// <summary>FNV-1a over the texts, each followed by a separator so they cannot run together.</summary>
        public static ulong Fingerprint(params string[] texts)
        {
            ulong h = 14695981039346656037UL;
            const ulong Prime = 1099511628211UL;
            foreach (string text in texts)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c == '\r') continue;            // the same file with Windows line endings is the same data
                    h = (h ^ (byte)c) * Prime;
                    h = (h ^ (byte)(c >> 8)) * Prime;
                }
                h = (h ^ 0xFF) * Prime;
            }
            return h;
        }

        /// <summary>Queues every recorded command into a freshly made simulation.</summary>
        public void QueueInto(Simulation sim)
        {
            for (int i = 0; i < Commands.Length; i++) sim.Enqueue(Commands[i]);
        }

        public string ToJson()
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("format", FormatVersion);
                w.WriteString("scenario", Scenario);
                w.WriteString("data", DataFingerprint.ToString("X16", CultureInfo.InvariantCulture));
                w.WriteNumber("ticks", Ticks);

                // One command per line would be nicer to read, but the writer indents
                // arrays of arrays one number per line. Commands are written as text rows.
                w.WriteStartArray("commands");
                for (int i = 0; i < Commands.Length; i++)
                {
                    Command c = Commands[i];
                    w.WriteStringValue(string.Join(" ", new[]
                    {
                        c.Tick.ToString(CultureInfo.InvariantCulture),
                        c.Player.ToString(CultureInfo.InvariantCulture),
                        c.Sequence.ToString(CultureInfo.InvariantCulture),
                        ((int)c.Type).ToString(CultureInfo.InvariantCulture),
                        c.Regiment.ToString(CultureInfo.InvariantCulture),
                        c.X.ToString(CultureInfo.InvariantCulture),
                        c.Y.ToString(CultureInfo.InvariantCulture),
                        ((int)c.Formation).ToString(CultureInfo.InvariantCulture),
                        // Soldiers picked by hand, as "12,13,40", or "-" for an order to a regiment.
                        c.Soldiers == null ? "-" : string.Join(",", c.Soldiers),
                        // "q" for an order given with "do this next", "-" for a plain one.
                        c.Queued ? "q" : "-",
                    }));
                }
                w.WriteEndArray();

                w.WriteStartArray("hashes");
                for (int i = 0; i < CheckTicks.Length; i++)
                {
                    w.WriteStringValue(CheckTicks[i].ToString(CultureInfo.InvariantCulture) + " "
                        + CheckHashes[i].ToString("X16", CultureInfo.InvariantCulture));
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        public static Replay FromJson(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            int format = root.GetProperty("format").GetInt32();
            if (format != FormatVersion) throw new FormatException("replay format " + format + " is not supported (expected " + FormatVersion + ")");

            Replay r = new Replay();
            r.Scenario = root.GetProperty("scenario").GetString() ?? "";
            r.DataFingerprint = ulong.Parse(root.GetProperty("data").GetString() ?? "0", NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            r.Ticks = root.GetProperty("ticks").GetInt32();

            JsonElement commands = root.GetProperty("commands");
            r.Commands = new Command[commands.GetArrayLength()];
            for (int i = 0; i < r.Commands.Length; i++)
            {
                string[] f = (commands[i].GetString() ?? "").Split(' ');
                if (f.Length < 8 || f.Length > 10) throw new FormatException("replay command " + i + " should have 8 to 10 fields");
                Command c = default;
                c.Tick = int.Parse(f[0], CultureInfo.InvariantCulture);
                c.Player = byte.Parse(f[1], CultureInfo.InvariantCulture);
                c.Sequence = int.Parse(f[2], CultureInfo.InvariantCulture);
                c.Type = (CommandType)int.Parse(f[3], CultureInfo.InvariantCulture);
                c.Regiment = short.Parse(f[4], CultureInfo.InvariantCulture);
                c.X = int.Parse(f[5], CultureInfo.InvariantCulture);
                c.Y = int.Parse(f[6], CultureInfo.InvariantCulture);
                c.Formation = (Formation)int.Parse(f[7], CultureInfo.InvariantCulture);
                c.Queued = f.Length == 10 && f[9] == "q";
                if (f.Length >= 9 && f[8] != "-")
                {
                    string[] picked = f[8].Length == 0 ? Array.Empty<string>() : f[8].Split(',');
                    c.Soldiers = new int[picked.Length];
                    for (int k = 0; k < picked.Length; k++) c.Soldiers[k] = int.Parse(picked[k], CultureInfo.InvariantCulture);
                }
                r.Commands[i] = c;
            }

            JsonElement hashes = root.GetProperty("hashes");
            r.CheckTicks = new int[hashes.GetArrayLength()];
            r.CheckHashes = new ulong[r.CheckTicks.Length];
            for (int i = 0; i < r.CheckTicks.Length; i++)
            {
                string[] f = (hashes[i].GetString() ?? "").Split(' ');
                if (f.Length != 2) throw new FormatException("replay hash " + i + " should have 2 fields");
                r.CheckTicks[i] = int.Parse(f[0], CultureInfo.InvariantCulture);
                r.CheckHashes[i] = ulong.Parse(f[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            return r;
        }
    }

    /// <summary>Collects the state hashes of a running simulation so the session can be saved as a replay.</summary>
    public sealed class ReplayRecorder
    {
        private readonly List<int> _ticks = new List<int>();
        private readonly List<ulong> _hashes = new List<ulong>();

        /// <summary>Call after every tick.</summary>
        public void AfterTick(Simulation sim)
        {
            if (sim.LastHashTick != sim.CurrentTick) return;
            _ticks.Add(sim.CurrentTick);
            _hashes.Add(sim.LastHash);
        }

        public Replay Finish(Simulation sim, string scenario, ulong dataFingerprint)
        {
            Replay r = new Replay();
            r.Scenario = scenario;
            r.DataFingerprint = dataFingerprint;
            r.Ticks = sim.CurrentTick;
            r.Commands = sim.CommandLog.ToArray();
            r.CheckTicks = _ticks.ToArray();
            r.CheckHashes = _hashes.ToArray();
            return r;
        }
    }

    /// <summary>Compares a simulation that is playing a replay against the hashes in the recording.</summary>
    public sealed class ReplayChecker
    {
        private readonly Replay _replay;
        private int _next;

        public ReplayChecker(Replay replay)
        {
            _replay = replay;
        }

        /// <summary>How many recorded hashes have been reached and matched.</summary>
        public int Matched { get; private set; }
        /// <summary>The first tick whose hash differed from the recording, or -1 if none has.</summary>
        public int FirstMismatchTick { get; private set; } = -1;
        public bool Diverged { get { return FirstMismatchTick >= 0; } }
        /// <summary>True once every recorded hash has been reached and matched.</summary>
        public bool Complete { get { return !Diverged && _next == _replay.CheckTicks.Length; } }

        /// <summary>Call after every tick.</summary>
        public void AfterTick(Simulation sim)
        {
            if (Diverged || _next >= _replay.CheckTicks.Length) return;
            if (sim.CurrentTick != _replay.CheckTicks[_next]) return;

            // Always compare a freshly computed hash: the sim's own schedule might differ.
            if (sim.ComputeHash() == _replay.CheckHashes[_next]) Matched++;
            else FirstMismatchTick = sim.CurrentTick;
            _next++;
        }
    }
}
