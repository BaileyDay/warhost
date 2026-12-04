using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Warhost.Net
{
    /// <summary>Bytes waiting to go out on a socket that will not take them all at once.</summary>
    internal sealed class SendQueue
    {
        private byte[] _data = new byte[4096];
        private int _start, _end;

        public int Count { get { return _end - _start; } }

        public void Add(byte[] source, int offset, int count)
        {
            if (_start == _end) _start = _end = 0;
            if (_end + count > _data.Length)
            {
                int held = _end - _start;
                if (held + count > _data.Length)
                {
                    int size = _data.Length * 2;
                    while (size < held + count) size *= 2;
                    byte[] bigger = new byte[size];
                    Buffer.BlockCopy(_data, _start, bigger, 0, held);
                    _data = bigger;
                }
                else
                {
                    Buffer.BlockCopy(_data, _start, _data, 0, held);
                }
                _start = 0;
                _end = held;
            }
            Buffer.BlockCopy(source, offset, _data, _end, count);
            _end += count;
        }

        /// <summary>Sends as much as the socket will take now. False if the connection is broken.</summary>
        public bool Flush(Socket socket)
        {
            while (_start < _end)
            {
                int sent = socket.Send(_data, _start, _end - _start, SocketFlags.None, out SocketError error);
                if (error == SocketError.WouldBlock || error == SocketError.IOPending || error == SocketError.NoBufferSpaceAvailable) return true;
                if (error != SocketError.Success) return false;
                if (sent <= 0) return true;
                _start += sent;
            }
            return true;
        }
    }

    /// <summary>The game's connection to the server over TCP. Never blocks the frame it is called from.</summary>
    public sealed class TcpLink : IClientLink
    {
        private readonly Socket _socket;
        private readonly Task _connecting;
        private readonly SendQueue _out = new SendQueue();
        private bool _connected, _closed;

        public TcpLink(string host, int port)
        {
            _socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            _socket.NoDelay = true;         // orders are tiny and must not wait to be bundled
            Task connecting;
            try
            {
                connecting = _socket.ConnectAsync(host, port);
            }
            catch (Exception e) when (e is SocketException || e is ArgumentException || e is NotSupportedException)
            {
                connecting = Task.FromException(e);
            }
            _connecting = connecting;
        }

        public bool IsOpen { get { return !_closed; } }
        public string Failure { get; private set; } = "";

        private bool Ready()
        {
            if (_closed) return false;
            if (_connected) return true;
            if (!_connecting.IsCompleted) return false;
            if (_connecting.IsFaulted || _connecting.IsCanceled)
            {
                SocketException? socketError = _connecting.Exception?.GetBaseException() as SocketException;
                Break(socketError == null ? "Could not reach the server."
                    : socketError.SocketErrorCode == SocketError.ConnectionRefused ? "Nothing is answering at that address. Is the server running?"
                    : socketError.SocketErrorCode == SocketError.HostNotFound || socketError.SocketErrorCode == SocketError.TryAgain
                        || socketError.SocketErrorCode == SocketError.NoData ? "That server address could not be found."
                    : "Could not reach the server (" + socketError.SocketErrorCode + ").");
                return false;
            }
            _socket.Blocking = false;
            _connected = true;
            return true;
        }

        public void Send(byte[] data, int offset, int count)
        {
            if (_closed) return;
            _out.Add(data, offset, count);
            if (Ready() && !_out.Flush(_socket)) Break("The connection to the server was lost.");
        }

        public int Receive(byte[] buffer)
        {
            if (!Ready()) return 0;
            if (_out.Count > 0 && !_out.Flush(_socket))
            {
                Break("The connection to the server was lost.");
                return 0;
            }
            int got;
            SocketError error;
            try
            {
                got = _socket.Receive(buffer, 0, buffer.Length, SocketFlags.None, out error);
            }
            catch (ObjectDisposedException)
            {
                return 0;
            }
            if (error == SocketError.WouldBlock || error == SocketError.IOPending) return 0;
            if (error != SocketError.Success || got == 0)
            {
                // Zero bytes with no error is the other end hanging up.
                Break("The connection to the server was lost.");
                return 0;
            }
            return got;
        }

        private void Break(string why)
        {
            if (_closed) return;
            Failure = why;
            _closed = true;
            try { _socket.Close(); } catch (SocketException) { }
        }

        public void Close()
        {
            if (_closed) return;
            _closed = true;
            try
            {
                if (_connected)
                {
                    // Give the last words (a "leave") a moment to go, then hang up properly.
                    _socket.Blocking = true;
                    _socket.SendTimeout = 300;
                    _out.Flush(_socket);
                    _socket.Shutdown(SocketShutdown.Both);
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            try { _socket.Close(); } catch (SocketException) { }
        }
    }

    /// <summary>
    /// The dedicated server's sockets: listens, reads, writes, and drives a
    /// <see cref="RelayServer"/> from one thread. <see cref="Run"/> does not return
    /// until it is told to stop.
    /// </summary>
    public sealed class TcpRelayHost
    {
        private const int MaxQueuedBytes = 16 * 1024 * 1024;

        private sealed class Connection : IServerPeer
        {
            public Socket Socket = null!;
            public int Session;
            public readonly SendQueue Out = new SendQueue();
            public bool Broken;             // the socket failed: tell the server
            public bool Closing;            // the server hung up: send what is queued, then close
            public long CloseBy;

            public void Send(byte[] data, int offset, int count)
            {
                if (Broken || Closing) return;
                Out.Add(data, offset, count);
                // A game that has stopped reading must not be able to fill the server's memory.
                if (Out.Count > MaxQueuedBytes) Broken = true;
            }

            public void Close()
            {
                Closing = true;
            }
        }

        private readonly RelayServer _server;
        private readonly Socket _listener;
        private readonly List<Connection> _connections = new List<Connection>();
        private readonly List<Socket> _readable = new List<Socket>();
        private readonly Dictionary<Socket, Connection> _bySocket = new Dictionary<Socket, Connection>();
        private readonly byte[] _buffer = new byte[64 * 1024];
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public TcpRelayHost(RelayServer server, int port)
        {
            _server = server;
            // One socket for IPv4 and IPv6 both, where the machine allows it.
            Socket listener;
            try
            {
                listener = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
                listener.DualMode = true;
                listener.Bind(new IPEndPoint(IPAddress.IPv6Any, port));
            }
            catch (SocketException)
            {
                listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                listener.Bind(new IPEndPoint(IPAddress.Any, port));
            }
            listener.Listen(64);
            listener.Blocking = false;
            _listener = listener;
            Port = ((IPEndPoint)listener.LocalEndPoint!).Port;
        }

        /// <summary>The port it is listening on. Useful when it was asked for port 0, which means "any free one".</summary>
        public int Port { get; }

        public long Now { get { return _clock.ElapsedMilliseconds; } }

        /// <summary>Serves until <paramref name="stop"/> is cancelled.</summary>
        public void Run(CancellationToken stop)
        {
            while (!stop.IsCancellationRequested) Step(2000);
            for (int i = 0; i < _connections.Count; i++)
            {
                try { _connections[i].Socket.Close(); } catch (SocketException) { }
            }
            _listener.Close();
        }

        /// <summary>One pass: wait up to <paramref name="waitMicros"/> for something to read, then accept, read, think, write.</summary>
        public void Step(int waitMicros)
        {
            _readable.Clear();
            _readable.Add(_listener);
            for (int i = 0; i < _connections.Count; i++)
            {
                if (!_connections[i].Closing) _readable.Add(_connections[i].Socket);
            }
            try
            {
                Socket.Select(_readable, null, null, waitMicros);
            }
            catch (SocketException)
            {
                _readable.Clear();
            }
            catch (ObjectDisposedException)
            {
                _readable.Clear();
            }

            long now = Now;
            for (int i = 0; i < _readable.Count; i++)
            {
                Socket socket = _readable[i];
                if (socket == _listener) Accept(now);
                else if (_bySocket.TryGetValue(socket, out Connection? c)) Read(c, now);
            }

            _server.Update(now);

            for (int i = _connections.Count - 1; i >= 0; i--)
            {
                Connection c = _connections[i];
                if (!c.Broken && c.Out.Count > 0)
                {
                    bool ok;
                    try { ok = c.Out.Flush(c.Socket); }
                    catch (ObjectDisposedException) { ok = false; }
                    if (!ok) c.Broken = true;
                }
                if (c.Closing && c.CloseBy == 0) c.CloseBy = now + 2000;
                bool done = c.Broken || (c.Closing && (c.Out.Count == 0 || now > c.CloseBy));
                if (!done) continue;

                // If the server hung up it has already forgotten the session; then this does nothing.
                _server.Disconnect(c.Session, now);
                try
                {
                    if (!c.Broken) c.Socket.Shutdown(SocketShutdown.Both);
                }
                catch (SocketException) { }
                try { c.Socket.Close(); } catch (SocketException) { }
                _bySocket.Remove(c.Socket);
                _connections.RemoveAt(i);
            }
        }

        private void Accept(long now)
        {
            for (int n = 0; n < 16; n++)
            {
                Socket socket;
                try
                {
                    socket = _listener.Accept();
                }
                catch (SocketException)
                {
                    return;         // nobody else waiting
                }
                socket.Blocking = false;
                socket.NoDelay = true;
                Connection c = new Connection { Socket = socket };
                c.Session = _server.Connect(c, now);
                _connections.Add(c);
                _bySocket.Add(socket, c);
            }
        }

        private void Read(Connection c, long now)
        {
            for (int n = 0; n < 8 && !c.Broken && !c.Closing; n++)
            {
                int got;
                SocketError error;
                try
                {
                    got = c.Socket.Receive(_buffer, 0, _buffer.Length, SocketFlags.None, out error);
                }
                catch (ObjectDisposedException)
                {
                    c.Broken = true;
                    return;
                }
                if (error == SocketError.WouldBlock || error == SocketError.IOPending) return;
                if (error != SocketError.Success || got == 0)
                {
                    c.Broken = true;
                    return;
                }
                _server.Receive(c.Session, _buffer, 0, got, now);
                if (got < _buffer.Length) return;
            }
        }
    }

    /// <summary>
    /// A connection with no network in it: what the game sends reaches the server at
    /// once, and what the server sends waits to be read. For tests, and for nothing else.
    /// </summary>
    public sealed class LoopbackLink : IClientLink, IServerPeer
    {
        private readonly RelayServer _server;
        private readonly Func<long> _clock;
        private readonly Queue<byte[]> _toClient = new Queue<byte[]>();
        private int _session;
        private bool _closed;

        public LoopbackLink(RelayServer server, Func<long> clock)
        {
            _server = server;
            _clock = clock;
            _session = server.Connect(this, clock());
        }

        public bool IsOpen { get { return !_closed || _toClient.Count > 0; } }
        public string Failure { get { return ""; } }

        void IClientLink.Send(byte[] data, int offset, int count)
        {
            if (!_closed) _server.Receive(_session, data, offset, count, _clock());
        }

        public int Receive(byte[] buffer)
        {
            if (_toClient.Count == 0) return 0;
            byte[] next = _toClient.Peek();
            if (next.Length > buffer.Length) throw new InvalidOperationException("loopback message longer than the buffer");
            _toClient.Dequeue();
            Buffer.BlockCopy(next, 0, buffer, 0, next.Length);
            return next.Length;
        }

        /// <summary>The game hangs up, or the line is cut: the server sees a lost connection either way.</summary>
        void IClientLink.Close()
        {
            if (_closed) return;
            _closed = true;
            _toClient.Clear();
            _server.Disconnect(_session, _clock());
        }

        void IServerPeer.Send(byte[] data, int offset, int count)
        {
            if (_closed) return;
            // In pieces no bigger than a game's read buffer, as a real connection would.
            const int Piece = 16 * 1024;
            for (int at = 0; at < count; at += Piece)
            {
                int size = count - at < Piece ? count - at : Piece;
                byte[] copy = new byte[size];
                Buffer.BlockCopy(data, offset + at, copy, 0, size);
                _toClient.Enqueue(copy);
            }
        }

        void IServerPeer.Close()
        {
            _closed = true;         // what was already sent can still be read
        }
    }
}
