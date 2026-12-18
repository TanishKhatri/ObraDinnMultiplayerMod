using System.Collections.Generic;
using UnityEngine;
using ObraDinnMP.Net;
using ObraDinnMP.Patches;

namespace ObraDinnMP.World
{
    public class RemotePlayerManager : MonoBehaviour
    {
        public static RemotePlayerManager Instance { get; private set; }

        private sealed class AvatarObj
        {
            public GameObject Root;
            public Transform Head;
            public Vector3 TargetPos;
            public Quaternion TargetLook;
            public string Name;
            public bool InBook;
            public bool Visible;
        }

        private readonly Dictionary<byte, AvatarObj> _avatars = new Dictionary<byte, AvatarObj>();
        private GUIStyle _tagStyle;

        private void Awake()
        {
            Instance = this;
        }

        public void ClearAll()
        {
            foreach (var kv in _avatars)
            {
                if (kv.Value.Root != null) Destroy(kv.Value.Root);
            }
            _avatars.Clear();
        }

        private void Update()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsConnected)
            {
                if (_avatars.Count > 0) ClearAll();
                return;
            }

            string currentScene = SceneAndWatchPatches.GetActiveSceneName() ?? "";
            var activeIds = new HashSet<byte>();

            foreach (var peer in net.Peers)
            {
                activeIds.Add(peer.PeerId);
                if (!_avatars.TryGetValue(peer.PeerId, out var av) || av.Root == null)
                {
                    av = CreateAvatar(peer.Name);
                    _avatars[peer.PeerId] = av;
                }

                av.Name = peer.Name;
                av.InBook = peer.InBook;

                bool sameScene = !string.IsNullOrEmpty(currentScene)
                    && currentScene != "Title"
                    && peer.SceneName == currentScene
                    && peer.LastUpdateTime > 0f;

                av.Visible = sameScene && Plugin.ShowAvatars.Value;
                if (av.Root.activeSelf != av.Visible)
                {
                    av.Root.SetActive(av.Visible);
                }

                if (sameScene)
                {
                    av.TargetPos = peer.FootPos;
                    av.TargetLook = peer.Look;
                    av.Root.transform.position = Vector3.Lerp(av.Root.transform.position, av.TargetPos, Time.deltaTime * 15f);

                    Vector3 euler = av.TargetLook.eulerAngles;
                    av.Root.transform.rotation = Quaternion.Slerp(av.Root.transform.rotation, Quaternion.Euler(0f, euler.y, 0f), Time.deltaTime * 15f);
                    if (av.Head != null)
                    {
                        av.Head.localRotation = Quaternion.Slerp(av.Head.localRotation, Quaternion.Euler(euler.x, 0f, 0f), Time.deltaTime * 15f);
                    }
                }
            }

            var toRemove = new List<byte>();
            foreach (var key in _avatars.Keys)
            {
                if (!activeIds.Contains(key)) toRemove.Add(key);
            }
            foreach (var k in toRemove)
            {
                if (_avatars[k].Root != null) Destroy(_avatars[k].Root);
                _avatars.Remove(k);
            }
        }

        private AvatarObj CreateAvatar(string name)
        {
            var root = new GameObject($"ObraDinnMP_Avatar_{name}");
            DontDestroyOnLoad(root);

            // Torso (non-colliding capsule)
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.85f, 0f);
            body.transform.localScale = new Vector3(0.45f, 0.65f, 0.45f);
            ApplyMat(body, new Color(0.75f, 0.75f, 0.75f));

            // Head
            var headPivot = new GameObject("HeadPivot");
            headPivot.transform.SetParent(root.transform, false);
            headPivot.transform.localPosition = new Vector3(0f, 1.55f, 0f);

            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(head.GetComponent<Collider>());
            head.transform.SetParent(headPivot.transform, false);
            head.transform.localScale = new Vector3(0.32f, 0.34f, 0.32f);
            ApplyMat(head, new Color(0.95f, 0.95f, 0.95f));

            // Forward look visor/indicator so teammates can tell where someone is looking
            var visor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(visor.GetComponent<Collider>());
            visor.transform.SetParent(headPivot.transform, false);
            visor.transform.localPosition = new Vector3(0f, 0.02f, 0.16f);
            visor.transform.localScale = new Vector3(0.22f, 0.07f, 0.16f);
            ApplyMat(visor, new Color(0.1f, 0.1f, 0.1f));

            root.SetActive(false);
            return new AvatarObj
            {
                Root = root,
                Head = headPivot.transform,
                Name = name
            };
        }

        private static void ApplyMat(GameObject go, Color c)
        {
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                var shader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
                if (shader != null)
                {
                    r.material = new Material(shader) { color = c };
                }
            }
        }

        private void OnGUI()
        {
            if (!Plugin.ShowNametags.Value) return;
            var net = NetworkManager.Instance;
            if (net == null || !net.IsConnected) return;
            if (Book.active != null && Book.active.gameObject.activeInHierarchy) return;

            var cam = Player.instance != null ? Player.instance.mainCamera : Camera.main;
            if (cam == null) return;

            if (_tagStyle == null)
            {
                _tagStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 13,
                    fontStyle = FontStyle.Bold
                };
                _tagStyle.normal.textColor = Color.white;
            }

            foreach (var av in _avatars.Values)
            {
                if (!av.Visible || av.Root == null) continue;
                Vector3 worldPos = av.Root.transform.position + new Vector3(0f, 2.05f, 0f);
                Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
                if (screenPos.z <= 0.1f) continue;

                float guiY = Screen.height - screenPos.y;
                string label = av.InBook ? $"{av.Name} [Book]" : av.Name;
                Vector2 size = _tagStyle.CalcSize(new GUIContent(label));
                var rect = new Rect(screenPos.x - size.x * 0.5f - 6f, guiY - size.y - 4f, size.x + 12f, size.y + 4f);
                GUI.Box(rect, label, _tagStyle);
            }
        }
    }
}
