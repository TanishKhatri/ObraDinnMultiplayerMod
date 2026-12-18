using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using ObraDinnMP.Net;

namespace ObraDinnMP.Patches
{
    [HarmonyPatch]
    public static class WorldInteractPatches
    {
        private static readonly System.Reflection.FieldInfo PropUsedField = AccessTools.Field(typeof(Prop), "used");
        private static bool _hasPendingSpawn;
        private static Vector3 _pendingSpawnPos;
        private static Quaternion _pendingSpawnLook;

        private static readonly List<string> _pendingProps = new List<string>();
        private static readonly List<string> _pendingQuests = new List<string>();

        static WorldInteractPatches()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        public static void SchedulePostSceneSpawn(Vector3 footPos, Quaternion look)
        {
            if (footPos == Vector3.zero) return;
            _hasPendingSpawn = true;
            _pendingSpawnPos = footPos;
            _pendingSpawnLook = look;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsClient) return;

            if (_hasPendingSpawn && Player.instance != null && scene.name != "Title" && scene.name != "Book")
            {
                _hasPendingSpawn = false;
                Player.instance.MoveToFootPos(_pendingSpawnPos);
                Player.instance.look = _pendingSpawnLook;
            }

            if (_pendingProps.Count > 0 || _pendingQuests.Count > 0)
            {
                ApplyPendingWorldState();
            }
        }

        // --- Client Interaction Blocking ---

        [HarmonyPatch(typeof(Propmaster), nameof(Propmaster.StartSequence))]
        [HarmonyPrefix]
        private static bool PrePropmasterStartSequence(Prop prop_)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWorld) return false;
            return true;
        }

        [HarmonyPatch(typeof(Hand), nameof(Hand.StartUsing))]
        [HarmonyPrefix]
        private static bool PreHandStartUsing(Prop prop)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWorld) return false;
            return true;
        }

        [HarmonyPatch(typeof(Hand), "GetBestNearbyPropScore")]
        [HarmonyPrefix]
        private static bool PreHandBestNearbyProp(ref PropScore score)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWorld)
            {
                score = default(PropScore);
                return false;
            }
            return true;
        }

        // --- Host Prop & Quest Broadcasts ---

        [HarmonyPatch(typeof(Propmaster), nameof(Propmaster.StartSequence))]
        [HarmonyPostfix]
        private static void PostPropmasterStartSequence(Prop prop_)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWorld || prop_ == null) return;
            BroadcastProp(prop_);
        }

        [HarmonyPatch(typeof(Prop), nameof(Prop.SetUsed))]
        [HarmonyPostfix]
        private static void PostPropSetUsed(Prop __instance)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWorld || __instance == null) return;
            BroadcastProp(__instance);
        }

        [HarmonyPatch(typeof(QuestAtom), nameof(QuestAtom.ApplyActions))]
        [HarmonyPostfix]
        private static void PostQuestAtomApply(QuestAtom __instance, Quest quest)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWorld || __instance == null || quest == null) return;

            string key = $"{quest.id}|{__instance.guid}";
            net.RecordTriggeredQuest(key);
            net.Broadcast(PacketType.QuestSync, w =>
            {
                w.WriteSafeString(quest.id);
                w.WriteSafeString(__instance.guid);
            });
        }

        private static void BroadcastProp(Prop prop)
        {
            string scene = SceneAndWatchPatches.GetActiveSceneName() ?? prop.gameObject.scene.name;
            string path = GetHierarchyPath(prop.transform);
            string key = $"{scene}|{path}";

            var net = NetworkManager.Instance;
            net.RecordUsedProp(key);
            net.Broadcast(PacketType.PropInteract, w => w.WriteSafeString(key));
        }

        // --- Client Application ---

        public static void ApplyRemoteProp(BinaryReader r)
        {
            string key = r.ReadSafeString();
            if (string.IsNullOrEmpty(key)) return;
            if (!TryApplyPropKey(key))
            {
                if (!_pendingProps.Contains(key)) _pendingProps.Add(key);
            }
        }

        public static void ApplyRemoteQuest(BinaryReader r)
        {
            string questId = r.ReadSafeString();
            string atomGuid = r.ReadSafeString();
            if (string.IsNullOrEmpty(questId) || string.IsNullOrEmpty(atomGuid)) return;
            string key = $"{questId}|{atomGuid}";
            if (!TryApplyQuestKey(questId, atomGuid))
            {
                if (!_pendingQuests.Contains(key)) _pendingQuests.Add(key);
            }
        }

        public static void ApplyWorldStateSnapshot(BinaryReader r)
        {
            _pendingProps.Clear();
            _pendingQuests.Clear();

            int propCount = r.ReadInt32();
            for (int i = 0; i < propCount; i++)
            {
                string key = r.ReadSafeString();
                if (!string.IsNullOrEmpty(key)) _pendingProps.Add(key);
            }

            int questCount = r.ReadInt32();
            for (int i = 0; i < questCount; i++)
            {
                string key = r.ReadSafeString();
                if (!string.IsNullOrEmpty(key)) _pendingQuests.Add(key);
            }

            ApplyPendingWorldState();
        }

        private static void ApplyPendingWorldState()
        {
            for (int i = _pendingProps.Count - 1; i >= 0; i--)
            {
                if (TryApplyPropKey(_pendingProps[i]))
                    _pendingProps.RemoveAt(i);
            }

            for (int i = _pendingQuests.Count - 1; i >= 0; i--)
            {
                var parts = _pendingQuests[i].Split('|');
                if (parts.Length == 2 && TryApplyQuestKey(parts[0], parts[1]))
                    _pendingQuests.RemoveAt(i);
            }
        }

        private static bool TryApplyPropKey(string key)
        {
            int sep = key.IndexOf('|');
            if (sep <= 0) return false;
            string targetScene = key.Substring(0, sep);
            string targetPath = key.Substring(sep + 1);

            string currentScene = SceneAndWatchPatches.GetActiveSceneName() ?? "";
            if (!string.IsNullOrEmpty(targetScene) && targetScene != currentScene) return false;

            var props = Object.FindObjectsOfType<Prop>();
            foreach (var p in props)
            {
                if (p == null) continue;
                if (GetHierarchyPath(p.transform) == targetPath)
                {
                    var net = NetworkManager.Instance;
                    net.IsApplyingRemoteWorld = true;
                    try
                    {
                        if (p.animator != null && p.useInfo != null && !string.IsNullOrEmpty(p.useInfo.boolParameterName))
                        {
                            p.animator.SetBool(p.useInfo.boolParameterName, true);
                        }
                        if (!(bool)PropUsedField.GetValue(p))
                        {
                            p.SetUsed();
                        }
                    }
                    finally
                    {
                        net.IsApplyingRemoteWorld = false;
                    }
                    return true;
                }
            }
            return false;
        }

        private static bool TryApplyQuestKey(string questId, string atomGuid)
        {
            var quests = Object.FindObjectsOfType<Quest>();
            foreach (var q in quests)
            {
                if (q == null || q.id != questId) continue;
                var atom = q.FindAtom(atomGuid);
                if (atom != null)
                {
                    var net = NetworkManager.Instance;
                    net.IsApplyingRemoteWorld = true;
                    try
                    {
                        atom.ApplyActions(q, false);
                    }
                    finally
                    {
                        net.IsApplyingRemoteWorld = false;
                    }
                    return true;
                }
            }
            return false;
        }

        private static string GetHierarchyPath(Transform t)
        {
            var sb = new StringBuilder(t.name);
            while (t.parent != null)
            {
                t = t.parent;
                sb.Insert(0, t.name + "/");
            }
            return sb.ToString();
        }
    }
}
