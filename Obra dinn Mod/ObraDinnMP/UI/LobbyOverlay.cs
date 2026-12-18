using System;
using UnityEngine;
using ObraDinnMP.BookSync;
using ObraDinnMP.Net;

namespace ObraDinnMP.UI
{
    public class LobbyOverlay : MonoBehaviour
    {
        public static LobbyOverlay Instance { get; private set; }

        public bool IsOpen { get; private set; } = true;

        private string _hostIpInput;
        private string _portInput;
        private string _nameInput;
        private string _toastText = "";
        private float _toastUntil;
        private Rect _windowRect = new Rect(20, 20, 360, 355);

        private void Awake()
        {
            Instance = this;
            _hostIpInput = Plugin.LastHostIp.Value;
            _portInput = Plugin.DefaultPort.Value.ToString();
            _nameInput = Plugin.PlayerName.Value;
        }

        public void SetOpen(bool open)
        {
            IsOpen = open;
        }

        public void ShowToast(string msg, float duration = 3.5f)
        {
            _toastText = msg;
            _toastUntil = Time.unscaledTime + duration;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9))
            {
                IsOpen = !IsOpen;
            }

            if (IsOpen)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void OnGUI()
        {
            GUI.depth = -100;
            var net = NetworkManager.Instance;
            if (net == null) return;

            // Toast notification
            if (!string.IsNullOrEmpty(_toastText) && Time.unscaledTime < _toastUntil)
            {
                var toastRect = new Rect(Screen.width * 0.5f - 190f, 18f, 380f, 32f);
                GUI.Box(toastRect, _toastText);
            }

            // Compact corner badge when collapsed
            if (!IsOpen)
            {
                string badge = net.Role == SessionRole.None
                    ? "ObraDinnMP [F9: Multiplayer]"
                    : (net.IsHost ? $"HOST ({net.PeerCount + 1} players) [F9]" : $"CLIENT ({net.PeerCount + 1} players) [F9]");

                if (net.IsClient && ClientScratchpad.DraftCount > 0)
                    badge += $" | Drafts: {ClientScratchpad.DraftCount} [F7 Reset]";

                GUI.Box(new Rect(12, 12, 310, 26), badge);
                return;
            }

            _windowRect = GUI.Window(90421, _windowRect, DrawWindow, $"ObraDinn Multiplayer v{Plugin.PluginVersion} [F9]");
        }

        private void DrawWindow(int id)
        {
            var net = NetworkManager.Instance;
            GUILayout.BeginVertical();

            GUILayout.Label($"Status: {net.StatusText}");
            if (!string.IsNullOrEmpty(net.LastError))
            {
                GUI.color = Color.red;
                GUILayout.Label($"Error: {net.LastError}");
                GUI.color = Color.white;
            }

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Name:", GUILayout.Width(65));
            _nameInput = GUILayout.TextField(_nameInput, 20);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Port:", GUILayout.Width(65));
            _portInput = GUILayout.TextField(_portInput, 6);
            GUILayout.EndHorizontal();

            if (net.Role == SessionRole.None)
            {
                GUILayout.Space(6);
                if (GUILayout.Button("Start Hosting (Use My Save)"))
                {
                    ApplyInputs(out int port);
                    net.StartHost(port);
                }

                GUILayout.Space(8);
                GUILayout.Label("Join Host (IP or Tunnel e.g. Playit / Tailscale):");
                _hostIpInput = GUILayout.TextField(_hostIpInput, 64);

                if (GUILayout.Button("Join Session (Read-Only Guest)"))
                {
                    ApplyInputs(out int port);
                    net.JoinSession(_hostIpInput.Trim(), port);
                }

                GUILayout.Space(6);
                GUI.color = new Color(0.85f, 0.85f, 0.85f);
                GUILayout.Label($"Your LAN IP: {NetworkManager.GetLocalIPv4()}");
                GUILayout.Label("No port-forward? Use Playit.gg (TCP tunnel) or Tailscale/ZeroTier.", GUILayout.ExpandWidth(true));
                GUI.color = Color.white;
            }
            else
            {
                GUILayout.Space(6);
                if (net.IsHost)
                {
                    GUILayout.Label($"LAN IP: {NetworkManager.GetLocalIPv4()}:{_portInput}");
                    GUILayout.Label("Load or Continue your save normally to begin.");
                }
                else
                {
                    GUILayout.Label("Book: Read-Only + Local Scratchpad");
                    GUILayout.Label($"Local Drafts: {ClientScratchpad.DraftCount}  (F7: Clear Drafts)");
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Snap to Host (F8)")) net.SnapToHost();
                    if (GUILayout.Button("Clear Drafts (F7)")) ClientScratchpad.ResetToHost();
                    GUILayout.EndHorizontal();
                }

                GUILayout.Space(6);
                GUILayout.Label($"Connected Players ({net.PeerCount + 1}):");
                GUILayout.Label($"  • {Plugin.PlayerName.Value} (You - {(net.IsHost ? "Host" : "Client")})");
                foreach (var p in net.Peers)
                {
                    string role = p.PeerId == 0 ? "Host" : "Client";
                    GUILayout.Label($"  • {p.Name} ({role})");
                }

                GUILayout.Space(6);
                if (GUILayout.Button("Disconnect"))
                {
                    net.Disconnect();
                }
            }

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Plugin.ShowAvatars.Value ? "Avatars: ON (F10)" : "Avatars: OFF (F10)"))
            {
                bool v = !Plugin.ShowAvatars.Value;
                Plugin.ShowAvatars.Value = v;
                Plugin.ShowNametags.Value = v;
            }
            if (GUILayout.Button("Hide Menu (F9)"))
            {
                IsOpen = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0, 0, 10000, 24));
        }

        private void ApplyInputs(out int port)
        {
            Plugin.PlayerName.Value = string.IsNullOrEmpty(_nameInput.Trim()) ? "Inspector" : _nameInput.Trim();
            Plugin.LastHostIp.Value = string.IsNullOrEmpty(_hostIpInput.Trim()) ? "127.0.0.1" : _hostIpInput.Trim();
            if (!int.TryParse(_portInput, out port) || port < 1 || port > 65535) port = 7777;
            Plugin.DefaultPort.Value = port;
            Plugin.Instance.Config.Save();
        }
    }
}
