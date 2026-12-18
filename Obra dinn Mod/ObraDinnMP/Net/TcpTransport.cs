using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace ObraDinnMP.Net
{
    public sealed class TcpTransport : INetTransport
    {
        private const int MaxPacketSize = 4 * 1024 * 1024;

        private sealed class PeerConnection
        {
            public byte PeerId;
            public TcpClient Client;
            public NetworkStream Stream;
            public readonly object WriteLock = new object();
        }

        private readonly object _queueLock = new object();
        private readonly Queue<TransportEvent> _events = new Queue<TransportEvent>();
        private readonly object _peersLock = new object();
        private readonly Dictionary<byte, PeerConnection> _peers = new Dictionary<byte, PeerConnection>();

        private TcpListener _listener;
        private Thread _acceptThread;
        private PeerConnection _serverConn;
        private Thread _clientConnectThread;
        private volatile bool _running;
        private byte _nextPeerId = 1;

        public bool IsRunning => _running;

        public bool StartHost(int port, out string error)
        {
            Stop();
            try
            {
                _listener = new TcpListener(IPAddress.Any, port);
                _listener.Start();
                _running = true;
                _nextPeerId = 1;

                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "ObraDinnMP-Accept" };
                _acceptThread.Start();
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Stop();
                return false;
            }
        }

        public void Connect(string host, int port)
        {
            Stop();
            _running = true;
            _clientConnectThread = new Thread(() =>
            {
                try
                {
                    var client = new TcpClient();
                    client.NoDelay = true;
                    client.Connect(host, port);

                    if (!_running)
                    {
                        client.Close();
                        return;
                    }

                    var conn = new PeerConnection
                    {
                        PeerId = 0,
                        Client = client,
                        Stream = client.GetStream()
                    };
                    _serverConn = conn;
                    Enqueue(new TransportEvent { Type = TransportEventType.Connected, PeerId = 0 });

                    ReadLoop(conn, isHostReadingClient: false);
                }
                catch (Exception ex)
                {
                    if (_running)
                    {
                        Enqueue(new TransportEvent
                        {
                            Type = TransportEventType.Error,
                            PeerId = 0,
                            Message = $"Connection failed: {ex.Message}"
                        });
                    }
                    _running = false;
                }
            })
            { IsBackground = true, Name = "ObraDinnMP-ClientConnect" };
            _clientConnectThread.Start();
        }

        public void Stop()
        {
            _running = false;

            try { _listener?.Stop(); } catch { }
            _listener = null;

            if (_serverConn != null)
            {
                CloseConn(_serverConn);
                _serverConn = null;
            }

            lock (_peersLock)
            {
                foreach (var kv in _peers) CloseConn(kv.Value);
                _peers.Clear();
            }

            lock (_queueLock)
            {
                _events.Clear();
            }
        }

        public void SendToPeer(byte peerId, byte[] payload)
        {
            PeerConnection conn;
            lock (_peersLock)
            {
                if (!_peers.TryGetValue(peerId, out conn)) return;
            }
            SendFramed(conn, payload);
        }

        public void Broadcast(byte[] payload, byte excludePeerId = 255)
        {
            List<PeerConnection> targets;
            lock (_peersLock)
            {
                if (_peers.Count == 0) return;
                targets = new List<PeerConnection>(_peers.Count);
                foreach (var kv in _peers)
                {
                    if (kv.Key != excludePeerId) targets.Add(kv.Value);
                }
            }
            foreach (var conn in targets) SendFramed(conn, payload);
        }

        public void SendToServer(byte[] payload)
        {
            var conn = _serverConn;
            if (conn != null) SendFramed(conn, payload);
        }

        public bool TryDequeueEvent(out TransportEvent evt)
        {
            lock (_queueLock)
            {
                if (_events.Count > 0)
                {
                    evt = _events.Dequeue();
                    return true;
                }
            }
            evt = default(TransportEvent);
            return false;
        }

        private void AcceptLoop()
        {
            while (_running && _listener != null)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    client.NoDelay = true;

                    byte peerId = AllocatePeerId();
                    if (peerId == 0)
                    {
                        client.Close();
                        continue;
                    }

                    var conn = new PeerConnection
                    {
                        PeerId = peerId,
                        Client = client,
                        Stream = client.GetStream()
                    };

                    lock (_peersLock)
                    {
                        _peers[peerId] = conn;
                    }

                    Enqueue(new TransportEvent { Type = TransportEventType.Connected, PeerId = peerId });

                    var t = new Thread(() => ReadLoop(conn, isHostReadingClient: true))
                    {
                        IsBackground = true,
                        Name = $"ObraDinnMP-Peer-{peerId}"
                    };
                    t.Start();
                }
                catch (SocketException)
                {
                    if (!_running) break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_running)
                    {
                        Enqueue(new TransportEvent { Type = TransportEventType.Error, Message = ex.Message });
                    }
                }
            }
        }

        private byte AllocatePeerId()
        {
            lock (_peersLock)
            {
                for (int i = 0; i < 250; i++)
                {
                    byte candidate = _nextPeerId++;
                    if (_nextPeerId == 0 || _nextPeerId == 255) _nextPeerId = 1;
                    if (candidate != 0 && candidate != 255 && !_peers.ContainsKey(candidate))
                        return candidate;
                }
            }
            return 0;
        }

        private void ReadLoop(PeerConnection conn, bool isHostReadingClient)
        {
            byte[] lenBuf = new byte[4];
            try
            {
                while (_running)
                {
                    if (!ReadExact(conn.Stream, lenBuf, 4)) break;
                    int length = BitConverter.ToInt32(lenBuf, 0);
                    if (length <= 0 || length > MaxPacketSize) break;

                    byte[] payload = new byte[length];
                    if (!ReadExact(conn.Stream, payload, length)) break;

                    Enqueue(new TransportEvent
                    {
                        Type = TransportEventType.Data,
                        PeerId = conn.PeerId,
                        Payload = payload
                    });
                }
            }
            catch
            {
                // Socket closed or reset
            }
            finally
            {
                CloseConn(conn);
                if (isHostReadingClient)
                {
                    lock (_peersLock)
                    {
                        _peers.Remove(conn.PeerId);
                    }
                }
                else
                {
                    if (_serverConn == conn) _serverConn = null;
                    _running = false;
                }

                Enqueue(new TransportEvent
                {
                    Type = TransportEventType.Disconnected,
                    PeerId = conn.PeerId,
                    Message = "Disconnected"
                });
            }
        }

        private static bool ReadExact(NetworkStream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0) return false;
                offset += read;
            }
            return true;
        }

        private void SendFramed(PeerConnection conn, byte[] payload)
        {
            if (!_running || conn == null || payload == null || payload.Length == 0) return;
            try
            {
                byte[] lenPrefix = BitConverter.GetBytes(payload.Length);
                lock (conn.WriteLock)
                {
                    conn.Stream.Write(lenPrefix, 0, 4);
                    conn.Stream.Write(payload, 0, payload.Length);
                }
            }
            catch
            {
                CloseConn(conn);
            }
        }

        private static void CloseConn(PeerConnection conn)
        {
            try { conn.Stream?.Close(); } catch { }
            try { conn.Client?.Close(); } catch { }
        }

        private void Enqueue(TransportEvent evt)
        {
            lock (_queueLock)
            {
                _events.Enqueue(evt);
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
