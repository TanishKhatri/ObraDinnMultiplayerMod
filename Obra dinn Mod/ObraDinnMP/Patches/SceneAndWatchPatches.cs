using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using ObraDinnMP.Net;
using ObraDinnMP.UI;

namespace ObraDinnMP.Patches
{
    [HarmonyPatch]
    public static class SceneAndWatchPatches
    {
        private static readonly FieldInfo ActiveSceneNameField = AccessTools.Field(typeof(Game), "activeSceneName");
        private static readonly MethodInfo CloseAllPopupsMethod = AccessTools.Method(typeof(Book), "CloseAllPopupsInstantly", new[] { typeof(bool) });
        private static string _lastMomentId = "";

        private static void ForceCloseClientBook()
        {
            if (Game.instance != null && Book.active != null && Book.active.gameObject.activeInHierarchy)
            {
                CloseAllPopupsMethod?.Invoke(Book.active, new object[] { true });
                Game.instance.CloseBook();
            }
        }

        public static string GetActiveSceneName()
        {
            if (Game.instance == null) return SceneManager.GetActiveScene().name;
            return ActiveSceneNameField.GetValue(Game.instance) as string;
        }

        public static SceneKind GetCurrentSceneKind(out string momentId)
        {
            momentId = "";
            if (Game.instance == null) return SceneKind.Title;
            string scene = GetActiveSceneName() ?? "";
            if (scene == "Title") return SceneKind.Title;
            if (scene == "Intro") return SceneKind.Intro;
            if (scene == "Tally") return SceneKind.Tally;
            if (scene == "Credits") return SceneKind.Credits;
            if (Game.instance.mode == Game.Mode.InMoment)
            {
                var ml = UnityEngine.Object.FindObjectOfType<MomentLogic>();
                momentId = ml != null && !string.IsNullOrEmpty(ml.id) ? ml.id : _lastMomentId;
                return SceneKind.Moment;
            }
            if (scene.Contains("Starting") || scene.Contains("Ferry")) return SceneKind.StartingShip;
            return SceneKind.Exploring;
        }

        // --- Host Scene Broadcasts & Client Scene Locks ---

        [HarmonyPatch(typeof(Game), nameof(Game.LoadMomentScene))]
        [HarmonyPrefix]
        private static bool PreLoadMomentScene(string momentId)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteScene)
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadMomentScene))]
        [HarmonyPostfix]
        private static void PostLoadMomentScene(string momentId)
        {
            _lastMomentId = momentId;
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            BroadcastScene(SceneKind.Moment, momentId);
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadExploringScene))]
        [HarmonyPrefix]
        private static bool PreLoadExploringScene()
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteScene)
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadExploringScene))]
        [HarmonyPostfix]
        private static void PostLoadExploringScene()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            // Send latest SaveData too (in case a moment was unlocked or visited)
            SaveSyncPatches.BroadcastFullSnapshot();
            BroadcastScene(SceneKind.Exploring, "");
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadStartingShip))]
        [HarmonyPrefix]
        private static bool PreLoadStartingShip()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient || net.IsApplyingRemoteScene;
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadStartingShip))]
        [HarmonyPostfix]
        private static void PostLoadStartingShip()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            BroadcastScene(SceneKind.StartingShip, "");
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadIntro))]
        [HarmonyPrefix]
        private static bool PreLoadIntro()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient || net.IsApplyingRemoteScene;
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadIntro))]
        [HarmonyPostfix]
        private static void PostLoadIntro()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            BroadcastScene(SceneKind.Intro, "");
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadTally))]
        [HarmonyPrefix]
        private static bool PreLoadTally()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient || net.IsApplyingRemoteScene;
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadTally))]
        [HarmonyPostfix]
        private static void PostLoadTally()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            BroadcastScene(SceneKind.Tally, "");
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadCredits))]
        [HarmonyPrefix]
        private static bool PreLoadCredits()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient || net.IsApplyingRemoteScene;
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadCredits))]
        [HarmonyPostfix]
        private static void PostLoadCredits()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            BroadcastScene(SceneKind.Credits, "");
        }

        [HarmonyPatch(typeof(Game), nameof(Game.LoadTitle))]
        [HarmonyPostfix]
        private static void PostLoadTitle()
        {
            var net = NetworkManager.Instance;
            if (net == null) return;
            if (net.IsHost && !net.IsApplyingRemoteScene)
            {
                BroadcastScene(SceneKind.Title, "");
            }
            else if (net.IsClient && !net.IsApplyingRemoteScene)
            {
                // If Client manually quit to title via Pause Menu, disconnect cleanly
                net.Disconnect();
            }
        }

        private static void BroadcastScene(SceneKind kind, string momentId)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost) return;
            Vector3 foot = Player.instance != null ? Player.instance.footPos : Vector3.zero;
            Quaternion look = Player.instance != null ? Player.instance.look : Quaternion.identity;
            net.Broadcast(PacketType.SceneTransition, w =>
            {
                w.Write((byte)kind);
                w.WriteSafeString(momentId ?? "");
                w.WriteVector3(foot);
                w.WriteQuaternion(look);
            });
        }

        // --- Stopwatch (MomentLogic & OfficeLogic) Sync + Client Locks ---

        [HarmonyPatch(typeof(ExitPortal), "get_outsideT")]
        [HarmonyPrefix]
        private static bool BlockClientExitPortalOutsideT(ref float __result)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteScene)
            {
                __result = 0f;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(CorpseBoxFinder), nameof(CorpseBoxFinder.Search))]
        [HarmonyPrefix]
        private static bool BlockClientCorpseSearch(ref bool __result)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient)
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(DeskBoxFinder), nameof(DeskBoxFinder.Search))]
        [HarmonyPrefix]
        private static bool BlockClientDeskSearch(ref bool __result)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient)
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(EnderClick), nameof(EnderClick.Charge))]
        [HarmonyPrefix]
        private static bool BlockClientEnderCharge()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient;
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartEnterMoment))]
        [HarmonyPrefix]
        private static bool PreMomentStartEnter(string enterMomentId_, bool fast)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWatch) return false;
            return true;
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartEnterMoment))]
        [HarmonyPostfix]
        private static void PostMomentStartEnter(string enterMomentId_, bool fast)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWatch) return;
            BroadcastWatch(WatchAction.StartEnterMoment, enterMomentId_, fast);
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.CancelEnterMoment))]
        [HarmonyPrefix]
        private static bool PreMomentCancelEnter()
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWatch) return false;
            return true;
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.CancelEnterMoment))]
        [HarmonyPostfix]
        private static void PostMomentCancelEnter()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWatch) return;
            BroadcastWatch(WatchAction.CancelEnterMoment, "", false);
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartHunt))]
        [HarmonyPrefix]
        private static bool PreMomentStartHunt()
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWatch) return false;
            return true;
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartHunt))]
        [HarmonyPostfix]
        private static void PostMomentStartHunt()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWatch) return;
            BroadcastWatch(WatchAction.StartHunt, "", false);
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartInception))]
        [HarmonyPrefix]
        private static bool PreMomentStartInception(CorpseBox corpseBox)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWatch) return false;
            return true;
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartInception))]
        [HarmonyPostfix]
        private static void PostMomentStartInception(CorpseBox corpseBox)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWatch) return;
            BroadcastWatch(WatchAction.StartInception, corpseBox != null ? corpseBox.visitMomentId : "", false);
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartPullCorpse))]
        [HarmonyPrefix]
        private static bool PreMomentStartPullCorpse(CorpseBox corpseBox)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWatch) return false;
            return true;
        }

        [HarmonyPatch(typeof(MomentLogic), nameof(MomentLogic.StartPullCorpse))]
        [HarmonyPostfix]
        private static void PostMomentStartPullCorpse(CorpseBox corpseBox)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWatch) return;
            BroadcastWatch(WatchAction.StartPullCorpse, corpseBox != null ? corpseBox.visitMomentId : "", false);
        }

        [HarmonyPatch(typeof(OfficeLogic), nameof(OfficeLogic.StartEnterMoment))]
        [HarmonyPrefix]
        private static bool PreOfficeStartEnter(string enterMomentId_, bool fast)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWatch) return false;
            return true;
        }

        [HarmonyPatch(typeof(OfficeLogic), nameof(OfficeLogic.StartEnterMoment))]
        [HarmonyPostfix]
        private static void PostOfficeStartEnter(string enterMomentId_, bool fast)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteWatch) return;
            BroadcastWatch(WatchAction.StartEnterMoment, enterMomentId_, fast);
        }

        // Prevent Client WatchHand from charging/opening via local player input
        [HarmonyPatch(typeof(WatchHand), "Update")]
        [HarmonyPrefix]
        private static bool PreWatchHandUpdate(WatchHand __instance)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteWatch)
            {
                if (__instance.visible) __instance.Hide();
                return false;
            }
            return true;
        }

        private static void BroadcastWatch(WatchAction action, string targetId, bool fast)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost) return;
            net.Broadcast(PacketType.WatchSequence, w =>
            {
                w.Write((byte)action);
                w.WriteSafeString(targetId ?? "");
                w.Write(fast);
            });
        }

        // --- Dialog Sync ---

        [HarmonyPatch(typeof(Dialog), nameof(Dialog.Play))]
        [HarmonyPostfix]
        private static void PostDialogPlay(Dialog __instance, string dialogId)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            // Only sync fullscreen/story dialogs on Game.instance.dialog (moment dialogs auto-play on LoadMomentScene)
            if (Game.instance != null && __instance == Game.instance.dialog)
            {
                net.Broadcast(PacketType.DialogSync, w =>
                {
                    w.Write((byte)1);
                    w.WriteSafeString(dialogId);
                    w.Write(false);
                });
            }
        }

        [HarmonyPatch(typeof(Dialog), nameof(Dialog.Stop))]
        [HarmonyPostfix]
        private static void PostDialogStop(Dialog __instance, bool quickFade)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteScene) return;
            if (Game.instance != null && __instance == Game.instance.dialog)
            {
                net.Broadcast(PacketType.DialogSync, w =>
                {
                    w.Write((byte)2);
                    w.WriteSafeString("");
                    w.Write(quickFade);
                });
            }
        }

        // --- Client Packet Execution ---

        public static void ApplyRemoteSceneTransition(BinaryReader r)
        {
            var kind = (SceneKind)r.ReadByte();
            string momentId = r.ReadSafeString() ?? "";
            Vector3 hostFoot = r.ReadVector3();
            Quaternion hostLook = r.ReadQuaternion();

            if (Game.instance == null) return;
            var net = NetworkManager.Instance;

            // If already in the requested moment, skip redundant reload
            if (kind == SceneKind.Moment && Game.IsInMoment(momentId))
            {
                return;
            }

            // Close book if client has it open so scene load doesn't break UI state
            ForceCloseClientBook();

            // Collapse MP overlay when entering play so player isn't stuck with blocked input
            if (kind != SceneKind.Title && LobbyOverlay.Instance != null && LobbyOverlay.Instance.IsOpen)
            {
                if (GetActiveSceneName() == "Title")
                {
                    LobbyOverlay.Instance.SetOpen(false);
                }
            }

            WorldInteractPatches.SchedulePostSceneSpawn(hostFoot, hostLook);

            net.IsApplyingRemoteScene = true;
            try
            {
                switch (kind)
                {
                    case SceneKind.Title:
                        Game.LoadTitle();
                        break;
                    case SceneKind.Intro:
                        Game.LoadIntro();
                        break;
                    case SceneKind.StartingShip:
                        Game.LoadStartingShip();
                        break;
                    case SceneKind.Exploring:
                        Game.LoadExploringScene();
                        break;
                    case SceneKind.Moment:
                        _lastMomentId = momentId;
                        Game.LoadMomentScene(momentId);
                        break;
                    case SceneKind.Tally:
                        Game.LoadTally();
                        break;
                    case SceneKind.Credits:
                        Game.LoadCredits();
                        break;
                }
            }
            finally
            {
                net.IsApplyingRemoteScene = false;
            }
        }

        public static void ApplyRemoteWatchSequence(BinaryReader r)
        {
            var action = (WatchAction)r.ReadByte();
            string targetId = r.ReadSafeString() ?? "";
            bool fast = r.ReadBoolean();

            var net = NetworkManager.Instance;
            ForceCloseClientBook();

            var ml = UnityEngine.Object.FindObjectOfType<MomentLogic>();
            var ol = UnityEngine.Object.FindObjectOfType<OfficeLogic>();

            net.IsApplyingRemoteWatch = true;
            try
            {
                if (ml != null)
                {
                    switch (action)
                    {
                        case WatchAction.StartEnterMoment:
                            ml.StartEnterMoment(targetId, fast);
                            break;
                        case WatchAction.CancelEnterMoment:
                            ml.CancelEnterMoment();
                            break;
                        case WatchAction.StartHunt:
                            ml.StartHunt();
                            break;
                        case WatchAction.StartInception:
                            var cbInc = FindCorpseBox(ml, targetId);
                            if (cbInc != null) ml.StartInception(cbInc);
                            break;
                        case WatchAction.StartPullCorpse:
                            var cbPull = FindCorpseBox(ml, targetId);
                            if (cbPull != null) ml.StartPullCorpse(cbPull);
                            break;
                    }
                }
                else if (ol != null && action == WatchAction.StartEnterMoment)
                {
                    ol.StartEnterMoment(targetId, fast);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"ApplyRemoteWatchSequence ({action}, {targetId}) error: {ex.Message}");
            }
            finally
            {
                net.IsApplyingRemoteWatch = false;
            }
        }

        private static CorpseBox FindCorpseBox(MomentLogic ml, string visitMomentId)
        {
            if (ml.allCorpseBoxes != null)
            {
                foreach (var cb in ml.allCorpseBoxes)
                {
                    if (cb != null && cb.visitMomentId == visitMomentId) return cb;
                }
            }
            foreach (var cb in UnityEngine.Object.FindObjectsOfType<CorpseBox>())
            {
                if (cb != null && cb.visitMomentId == visitMomentId) return cb;
            }
            return null;
        }

        public static void ApplyRemoteDialog(BinaryReader r)
        {
            byte action = r.ReadByte();
            string dialogId = r.ReadSafeString();
            bool quickFade = r.ReadBoolean();

            if (Game.instance == null || Game.instance.dialog == null) return;
            var net = NetworkManager.Instance;
            net.IsApplyingRemoteScene = true;
            try
            {
                if (action == 1 && !string.IsNullOrEmpty(dialogId))
                {
                    Game.instance.ShowDialog(dialogId, null);
                }
                else if (action == 2)
                {
                    Game.instance.dialog.Stop(quickFade);
                }
            }
            finally
            {
                net.IsApplyingRemoteScene = false;
            }
        }
    }
}
