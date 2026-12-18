using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.SceneManagement;
using ObraDinnMP.BookSync;
using ObraDinnMP.Patches;
using ObraDinnMP.World;

namespace ObraDinnMP.Net
{
    public sealed class PeerInfo
    {
        public byte PeerId;
        public string Name;
        public string SceneName = "";
        public Vector3 FootPos;
        public Quaternion Look = Quaternion.identity;
        public bool InBook;
        public float LastUpdateTime;
    }

    public class NetworkManager : MonoBehaviour
    {
        public static NetworkManager Instance { get; private set; }

        private INetTransport _transport;
        private readonly Dictionary<byte, PeerInfo> _peers = new Dictionary<byte, PeerInfo>();
        private readonly List<string> _usedProps = new List<string>();
        private readonly List<string> _triggeredQuests = new List<string>();

        private float _transformSendTimer;
        private const float TransformSendInterval = 0.05f; // 20 Hz

        public SessionRole Role { get; private set; } = SessionRole.None;
        public byte LocalPeerId { get; private set; }
        public string StatusText { get; private set; } = "Offline (Singleplayer)";
        public string LastError { get; private set; } = "";
        public bool IsConnected => Role == SessionRole.Host || (Role == SessionRole.Client && _transport != null && _transport.IsRunning && LocalPeerId != 255);
        public bool IsHost => Role == SessionRole.Host;
        public bool IsClient => Role == SessionRole.Client;

        // Re-entrancy guards so remote updates don't echo back or get blocked by Client prefixes
        public bool IsApplyingRemoteScene { get; set; }
        public bool IsApplyingRemoteWatch { get; set; }
        public bool IsApplyingRemoteWorld { get; set; }
        public bool IsApplyingRemoteSave { get; set; }
        public bool IsApplyingRemoteBook { get; set; }

        public IEnumerable<PeerInfo> Peers => _peers.Values;
        public int PeerCount => _peers.Count;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            if (Plugin.RunInBackground != null && Plugin.RunInBackground.Value)
            {
                Application.runInBackground = true;
            }
        }

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("ObraDinnMP_NetworkManager");
            DontDestroyOnLoad(go);
            go.AddComponent<NetworkManager>();
            go.AddComponent<UI.LobbyOverlay>();
            go.AddComponent<RemotePlayerManager>();
        }

        public void StartHost(int port)
        {
            Disconnect();
            _transport = new TcpTransport();
            if (_transport.StartHost(port, out string err))
            {
                Role = SessionRole.Host;
                LocalPeerId = 0;
                LastError = "";
                StatusText = $"Hosting on port {port}";
                Plugin.Log.LogInfo(StatusText);
            }
            else
            {
                _transport = null;
                Role = SessionRole.None;
                LastError = err ?? "Failed to bind port.";
                StatusText = "Host failed";
                Plugin.Log.LogError($"Host failed: {LastError}");
            }
        }

        public void JoinSession(string host, int port)
        {
            Disconnect();
            _transport = new TcpTransport();
            Role = SessionRole.Client;
            LocalPeerId = 255; // Assigned by HandshakeAck
            LastError = "";
            StatusText = $"Connecting to {host}:{port}...";
            Plugin.Log.LogInfo(StatusText);
            _transport.Connect(host, port);
        }

        public void Disconnect()
        {
            try { _transport?.Stop(); } catch { }
            _transport = null;
            Role = SessionRole.None;
            LocalPeerId = 0;
            _peers.Clear();
            _usedProps.Clear();
            _triggeredQuests.Clear();
            ClientScratchpad.Clear();
            RemotePlayerManager.Instance?.ClearAll();
            StatusText = "Offline (Singleplayer)";
        }

        private void OnDestroy()
        {
            Disconnect();
        }

        private void Update()
        {
            if (Plugin.RunInBackground != null && Application.runInBackground != Plugin.RunInBackground.Value)
            {
                Application.runInBackground = Plugin.RunInBackground.Value;
            }

            if (_transport != null)
            {
                while (_transport.TryDequeueEvent(out TransportEvent evt))
                {
                    HandleTransportEvent(evt);
                }
            }

            if (IsConnected && Time.unscaledTime - _transformSendTimer >= TransformSendInterval)
            {
                _transformSendTimer = Time.unscaledTime;
                SendLocalTransform();
            }

            // Global hotkeys (only when not typing in UI)
            if (IsClient && Input.GetKeyDown(KeyCode.F8))
            {
                SnapToHost();
            }
            if (IsClient && Input.GetKeyDown(KeyCode.F7))
            {
                ClientScratchpad.ResetToHost();
            }
            if (Input.GetKeyDown(KeyCode.F10))
            {
                bool next = !Plugin.ShowAvatars.Value;
                Plugin.ShowAvatars.Value = next;
                Plugin.ShowNametags.Value = next;
                UI.LobbyOverlay.Instance?.ShowToast(next ? "Teammate avatars & nametags: ON" : "Teammate avatars & nametags: OFF");
            }
        }

        private void HandleTransportEvent(TransportEvent evt)
        {
            switch (evt.Type)
            {
                case TransportEventType.Connected:
                    if (Role == SessionRole.Client)
                    {
                        StatusText = "Connected, handshaking...";
                        SendHandshakeReq();
                    }
                    else if (Role == SessionRole.Host)
                    {
                        Plugin.Log.LogInfo($"Peer {evt.PeerId} TCP connected; awaiting handshake.");
                    }
                    break;

                case TransportEventType.Disconnected:
                    if (Role == SessionRole.Client)
                    {
                        LastError = evt.Message ?? "Disconnected from host.";
                        Disconnect();
                        StatusText = "Disconnected";
                        UI.LobbyOverlay.Instance?.ShowToast("Disconnected from Host.");
                    }
                    else if (Role == SessionRole.Host)
                    {
                        if (_peers.TryGetValue(evt.PeerId, out var p))
                        {
                            UI.LobbyOverlay.Instance?.ShowToast($"{p.Name} left.");
                            _peers.Remove(evt.PeerId);
                            BroadcastPeerList();
                        }
                    }
                    break;

                case TransportEventType.Error:
                    LastError = evt.Message ?? "Network error.";
                    if (Role == SessionRole.Client)
                    {
                        Disconnect();
                        StatusText = "Connection failed";
                    }
                    Plugin.Log.LogWarning($"Network error: {LastError}");
                    break;

                case TransportEventType.Data:
                    HandlePacket(evt.PeerId, evt.Payload);
                    break;
            }
        }

        private void HandlePacket(byte senderPeerId, byte[] payload)
        {
            if (payload == null || payload.Length < 1) return;
            try
            {
                using (var ms = new MemoryStream(payload))
                using (var r = new BinaryReader(ms))
                {
                    var type = (PacketType)r.ReadByte();
                    switch (type)
                    {
                        case PacketType.HandshakeReq:
                            if (IsHost) HandleHandshakeReq(senderPeerId, r);
                            break;
                        case PacketType.HandshakeAck:
                            if (IsClient) HandleHandshakeAck(r);
                            break;
                        case PacketType.PeerList:
                            if (IsClient) HandlePeerList(r);
                            break;
                        case PacketType.FullSaveSnapshot:
                            if (IsClient) SaveSyncPatches.ApplyFullSnapshot(r);
                            break;
                        case PacketType.DeltaInventory:
                            if (IsClient) SaveSyncPatches.ApplyDeltaInventory(r);
                            break;
                        case PacketType.DeltaMoment:
                            if (IsClient) SaveSyncPatches.ApplyDeltaMoment(r);
                            break;
                        case PacketType.DeltaDisaster:
                            if (IsClient) SaveSyncPatches.ApplyDeltaDisaster(r);
                            break;
                        case PacketType.DeltaFace:
                            if (IsClient) BookSyncPatches.ApplyFacesSnapshot(r);
                            break;
                        case PacketType.DeltaBookmark:
                            if (IsClient) BookSyncPatches.ApplyDeltaBookmark(r);
                            break;
                        case PacketType.CorrectFatesReveal:
                            if (IsClient) BookSyncPatches.ApplyCorrectFatesReveal(r);
                            break;
                        case PacketType.SceneTransition:
                            if (IsClient) SceneAndWatchPatches.ApplyRemoteSceneTransition(r);
                            break;
                        case PacketType.WatchSequence:
                            if (IsClient) SceneAndWatchPatches.ApplyRemoteWatchSequence(r);
                            break;
                        case PacketType.PropInteract:
                            if (IsClient) WorldInteractPatches.ApplyRemoteProp(r);
                            break;
                        case PacketType.QuestSync:
                            if (IsClient) WorldInteractPatches.ApplyRemoteQuest(r);
                            break;
                        case PacketType.WorldStateSnapshot:
                            if (IsClient) WorldInteractPatches.ApplyWorldStateSnapshot(r);
                            break;
                        case PacketType.DialogSync:
                            if (IsClient) SceneAndWatchPatches.ApplyRemoteDialog(r);
                            break;
                        case PacketType.PlayerTransform:
                            HandlePlayerTransform(senderPeerId, r);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Error handling packet from peer {senderPeerId}: {ex}");
            }
        }

        private void SendHandshakeReq()
        {
            SendToServer(PacketType.HandshakeReq, w =>
            {
                w.WriteSafeString(Plugin.PluginVersion);
                w.WriteSafeString(Plugin.PlayerName.Value);
            });
        }

        private void HandleHandshakeReq(byte peerId, BinaryReader r)
        {
            string version = r.ReadSafeString();
            string name = r.ReadSafeString() ?? $"Guest {peerId}";
            if (version != Plugin.PluginVersion)
            {
                Plugin.Log.LogWarning($"Peer {peerId} ({name}) version mismatch: {version} vs {Plugin.PluginVersion}");
            }

            _peers[peerId] = new PeerInfo
            {
                PeerId = peerId,
                Name = name
            };

            UI.LobbyOverlay.Instance?.ShowToast($"{name} joined the ship!");
            Plugin.Log.LogInfo($"Peer {peerId} ({name}) joined.");

            // Send HandshakeAck
            SendToPeer(peerId, PacketType.HandshakeAck, w =>
            {
                w.Write(peerId);
                w.WriteSafeString(Plugin.PlayerName.Value);
            });

            // Broadcast updated peer list to everyone
            BroadcastPeerList();

            // Send current SaveData + WorldState + Active Scene if host is in-game
            var saveData = SaveSyncPatches.GetRawSaveData();
            if (saveData != null)
            {
                SendToPeer(peerId, PacketType.FullSaveSnapshot, w => w.WriteSaveData(saveData));
            }

            SendToPeer(peerId, PacketType.WorldStateSnapshot, w =>
            {
                w.Write(_usedProps.Count);
                foreach (var p in _usedProps) w.WriteSafeString(p);
                w.Write(_triggeredQuests.Count);
                foreach (var q in _triggeredQuests) w.WriteSafeString(q);
            });

            if (Game.instance != null)
            {
                var activeScene = SceneAndWatchPatches.GetActiveSceneName();
                if (!string.IsNullOrEmpty(activeScene) && activeScene != "Title")
                {
                    var kind = SceneAndWatchPatches.GetCurrentSceneKind(out string momentId);
                    Vector3 footPos = Player.instance != null ? Player.instance.footPos : Vector3.zero;
                    Quaternion look = Player.instance != null ? Player.instance.look : Quaternion.identity;
                    SendToPeer(peerId, PacketType.SceneTransition, w =>
                    {
                        w.Write((byte)kind);
                        w.WriteSafeString(momentId);
                        w.WriteVector3(footPos);
                        w.WriteQuaternion(look);
                    });
                }
            }
        }

        private void HandleHandshakeAck(BinaryReader r)
        {
            LocalPeerId = r.ReadByte();
            string hostName = r.ReadSafeString() ?? "Host";
            _peers[0] = new PeerInfo { PeerId = 0, Name = hostName };
            StatusText = $"Connected to {hostName}";
            UI.LobbyOverlay.Instance?.ShowToast($"Connected to {hostName}!");
            Plugin.Log.LogInfo($"Handshake complete. Assigned PeerId={LocalPeerId}, Host={hostName}");
        }

        private void BroadcastPeerList()
        {
            if (!IsHost) return;
            Broadcast(PacketType.PeerList, w =>
            {
                // Include Host (0) + all clients
                w.Write(1 + _peers.Count);
                w.Write((byte)0);
                w.WriteSafeString(Plugin.PlayerName.Value);
                foreach (var kv in _peers)
                {
                    w.Write(kv.Key);
                    w.WriteSafeString(kv.Value.Name);
                }
            });
        }

        private void HandlePeerList(BinaryReader r)
        {
            int count = r.ReadInt32();
            var keep = new HashSet<byte>();
            for (int i = 0; i < count; i++)
            {
                byte id = r.ReadByte();
                string name = r.ReadSafeString() ?? $"Player {id}";
                if (id == LocalPeerId) continue;
                keep.Add(id);
                if (!_peers.TryGetValue(id, out var info))
                {
                    info = new PeerInfo { PeerId = id };
                    _peers[id] = info;
                }
                info.Name = name;
            }

            var toRemove = new List<byte>();
            foreach (var key in _peers.Keys)
            {
                if (!keep.Contains(key)) toRemove.Add(key);
            }
            foreach (var k in toRemove) _peers.Remove(k);
        }

        private void SendLocalTransform()
        {
            if (Player.instance == null) return;
            string sceneName = SceneAndWatchPatches.GetActiveSceneName() ?? SceneManager.GetActiveScene().name;
            Vector3 foot = Player.instance.footPos;
            Quaternion look = Player.instance.look;
            bool inBook = Book.active != null && Book.active.gameObject.activeInHierarchy;

            byte[] payload = BuildPacket(PacketType.PlayerTransform, w =>
            {
                w.Write(LocalPeerId);
                w.WriteSafeString(sceneName);
                w.WriteVector3(foot);
                w.WriteQuaternion(look);
                w.Write(inBook);
            });

            if (IsHost) _transport.Broadcast(payload);
            else _transport.SendToServer(payload);
        }

        private void HandlePlayerTransform(byte senderPeerId, BinaryReader r)
        {
            byte peerId = r.ReadByte();
            string sceneName = r.ReadSafeString() ?? "";
            Vector3 foot = r.ReadVector3();
            Quaternion look = r.ReadQuaternion();
            bool inBook = r.ReadBoolean();

            // If Host received from Client, re-broadcast to all other Clients
            if (IsHost)
            {
                peerId = senderPeerId;
                byte[] relay = BuildPacket(PacketType.PlayerTransform, w =>
                {
                    w.Write(peerId);
                    w.WriteSafeString(sceneName);
                    w.WriteVector3(foot);
                    w.WriteQuaternion(look);
                    w.Write(inBook);
                });
                _transport.Broadcast(relay, excludePeerId: senderPeerId);
            }

            if (peerId == LocalPeerId) return;

            if (!_peers.TryGetValue(peerId, out var info))
            {
                info = new PeerInfo { PeerId = peerId, Name = $"Player {peerId}" };
                _peers[peerId] = info;
            }
            info.SceneName = sceneName;
            info.FootPos = foot;
            info.Look = look;
            info.InBook = inBook;
            info.LastUpdateTime = Time.unscaledTime;
        }

        public void SnapToHost()
        {
            if (!IsClient || Player.instance == null) return;
            if (_peers.TryGetValue(0, out var hostPeer))
            {
                string myScene = SceneAndWatchPatches.GetActiveSceneName() ?? "";
                if (!string.IsNullOrEmpty(hostPeer.SceneName) && hostPeer.SceneName == myScene && hostPeer.LastUpdateTime > 0f)
                {
                    Player.instance.MoveToFootPos(hostPeer.FootPos);
                    UI.LobbyOverlay.Instance?.ShowToast("Snapped to Host.");
                }
                else
                {
                    UI.LobbyOverlay.Instance?.ShowToast("Host is not in this scene yet.");
                }
            }
        }

        public void RecordUsedProp(string propKey)
        {
            if (!string.IsNullOrEmpty(propKey) && !_usedProps.Contains(propKey))
                _usedProps.Add(propKey);
        }

        public void RecordTriggeredQuest(string questKey)
        {
            if (!string.IsNullOrEmpty(questKey) && !_triggeredQuests.Contains(questKey))
                _triggeredQuests.Add(questKey);
        }

        public void ClearWorldState()
        {
            _usedProps.Clear();
            _triggeredQuests.Clear();
        }

        public void Broadcast(PacketType type, Action<BinaryWriter> writeBody)
        {
            if (!IsHost || _transport == null) return;
            _transport.Broadcast(BuildPacket(type, writeBody));
        }

        public void SendToPeer(byte peerId, PacketType type, Action<BinaryWriter> writeBody)
        {
            if (!IsHost || _transport == null) return;
            _transport.SendToPeer(peerId, BuildPacket(type, writeBody));
        }

        public void SendToServer(PacketType type, Action<BinaryWriter> writeBody)
        {
            if (!IsClient || _transport == null) return;
            _transport.SendToServer(BuildPacket(type, writeBody));
        }

        private static byte[] BuildPacket(PacketType type, Action<BinaryWriter> writeBody)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)type);
                writeBody?.Invoke(w);
                return ms.ToArray();
            }
        }

        public static string GetLocalIPv4()
        {
            try
            {
                string hostName = Dns.GetHostName();
                var entry = Dns.GetHostEntry(hostName);
                foreach (var ip in entry.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                        return ip.ToString();
                }
            }
            catch { }
            return "127.0.0.1";
        }
    }
}
