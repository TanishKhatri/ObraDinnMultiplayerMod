using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using ObraDinnMP.BookSync;
using ObraDinnMP.Net;

namespace ObraDinnMP.Patches
{
    [HarmonyPatch]
    public static class SaveSyncPatches
    {
        private static readonly FieldInfo SaveDataField = AccessTools.Field(typeof(SaveData), "data");
        private static readonly MethodInfo SetDataMethod = AccessTools.Method(typeof(SaveData), "SetData", new[] { typeof(SaveData.Data) });

        public static SaveData.Data GetRawSaveData()
        {
            if (SaveData.it == null) return null;
            return SaveDataField.GetValue(SaveData.it) as SaveData.Data;
        }

        public static void SetRawSaveData(SaveData.Data data)
        {
            if (SaveData.it == null || data == null) return;
            SetDataMethod.Invoke(SaveData.it, new object[] { data });
        }

        // --- Client Save Isolation: Never read/write Client's local disk saves ---

        [HarmonyPatch(typeof(SaveData), nameof(SaveData.Save))]
        [HarmonyPrefix]
        private static bool BlockClientSaveToDisk()
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient) return false;
            return true;
        }

        [HarmonyPatch(typeof(Game), nameof(Game.SaveActive))]
        [HarmonyPrefix]
        private static bool BlockClientGameSaveActive()
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient) return false;
            return true;
        }

        [HarmonyPatch(typeof(SaveData), nameof(SaveData.Load))]
        [HarmonyPrefix]
        private static bool BlockClientLoadFromDisk(ref bool __result)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient && !net.IsApplyingRemoteSave)
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(SaveData), nameof(SaveData.MakeBackup))]
        [HarmonyPrefix]
        private static bool BlockClientBackup()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient;
        }

        [HarmonyPatch(typeof(SaveData), nameof(SaveData.Copy))]
        [HarmonyPrefix]
        private static bool BlockClientCopy()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient;
        }

        [HarmonyPatch(typeof(SaveData), nameof(SaveData.Delete))]
        [HarmonyPrefix]
        private static bool BlockClientDelete()
        {
            var net = NetworkManager.Instance;
            return net == null || !net.IsClient;
        }

        [HarmonyPatch(typeof(ProfilesMenu), "ExecuteContinue")]
        [HarmonyPrefix]
        private static bool BlockClientProfileContinue()
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient)
            {
                UI.LobbyOverlay.Instance?.ShowToast("Connected as Client — Host controls the save file.");
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(ProfilesMenu), "ExecuteOp")]
        [HarmonyPrefix]
        private static bool BlockClientProfileOp()
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient)
            {
                UI.LobbyOverlay.Instance?.ShowToast("Connected as Client — disconnect to edit local saves.");
                return false;
            }
            return true;
        }

        // --- Host Broadcasts ---

        [HarmonyPatch(typeof(Game), nameof(Game.LoadSave))]
        [HarmonyPostfix]
        private static void OnHostLoadSave()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost) return;
            BroadcastFullSnapshot();
        }

        [HarmonyPatch(typeof(SaveData), nameof(SaveData.Reset))]
        [HarmonyPostfix]
        private static void OnHostResetSave()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteSave) return;
            net.ClearWorldState();
            BroadcastFullSnapshot();
        }

        [HarmonyPatch(typeof(SaveData), nameof(SaveData.GiveInventory))]
        [HarmonyPostfix]
        private static void OnHostGiveInventory(string inventoryId)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteSave) return;
            net.Broadcast(PacketType.DeltaInventory, w => w.WriteSafeString(inventoryId));
        }

        [HarmonyPatch(typeof(Game), nameof(Game.RevealNewBookPages))]
        [HarmonyPostfix]
        private static void OnHostRevealNewBookPages(string momentId)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost) return;
            BroadcastMomentData(momentId);
        }

        [HarmonyPatch(typeof(Game), nameof(Game.RevealCompleteChapter))]
        [HarmonyPostfix]
        private static void OnHostRevealCompleteChapter(string disasterId)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost) return;
            var raw = GetRawSaveData();
            if (raw?.disasters == null) return;
            var d = raw.disasters.Find(x => x.id == disasterId);
            if (d != null)
            {
                net.Broadcast(PacketType.DeltaDisaster, w => w.WriteDisasterData(d));
            }
        }

        [HarmonyPatch(typeof(MomentLogic), "AddVisitCountToSaveData")]
        [HarmonyPostfix]
        private static void OnHostMomentVisitAdded(MomentLogic __instance)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || string.IsNullOrEmpty(__instance.id)) return;
            BroadcastMomentData(__instance.id);
        }

        public static void BroadcastFullSnapshot()
        {
            var net = NetworkManager.Instance;
            var data = GetRawSaveData();
            if (net == null || !net.IsHost || data == null) return;
            net.Broadcast(PacketType.FullSaveSnapshot, w => w.WriteSaveData(data));
        }

        public static void BroadcastMomentData(string momentId)
        {
            var net = NetworkManager.Instance;
            var raw = GetRawSaveData();
            if (net == null || !net.IsHost || raw?.moments == null) return;
            var m = raw.moments.Find(x => x.id == momentId);
            if (m != null)
            {
                net.Broadcast(PacketType.DeltaMoment, w => w.WriteMomentData(m));
            }
        }

        // --- Client Handlers ---

        public static void ApplyFullSnapshot(BinaryReader r)
        {
            var net = NetworkManager.Instance;
            var data = r.ReadSaveData();
            if (data == null || SaveData.it == null) return;

            net.IsApplyingRemoteSave = true;
            try
            {
                ClientScratchpad.SetHostFaces(data.faces);
                // Re-apply any local scratchpad drafts on top of unconfirmed faces
                ClientScratchpad.OverlayDraftsOnto(data.faces);
                SetRawSaveData(data);
                if (Book.active != null && Book.active.gameObject.activeInHierarchy)
                {
                    Book.active.RefreshAll();
                }
            }
            finally
            {
                net.IsApplyingRemoteSave = false;
            }
        }

        public static void ApplyDeltaInventory(BinaryReader r)
        {
            string inventoryId = r.ReadSafeString();
            if (string.IsNullOrEmpty(inventoryId) || SaveData.it == null) return;
            var net = NetworkManager.Instance;
            net.IsApplyingRemoteSave = true;
            try
            {
                if (!SaveData.it.HaveInventory(inventoryId))
                {
                    SaveData.it.GiveInventory(inventoryId);
                }
            }
            finally
            {
                net.IsApplyingRemoteSave = false;
            }
        }

        public static void ApplyDeltaMoment(BinaryReader r)
        {
            var incoming = r.ReadMomentData();
            var raw = GetRawSaveData();
            if (raw == null || incoming == null) return;

            var existing = raw.moments.Find(x => x.id == incoming.id);
            if (existing == null)
            {
                raw.moments.Add(incoming);
            }
            else
            {
                existing.visitCount = incoming.visitCount;
                existing.unlocked = incoming.unlocked;
                existing.revealedGhosts = incoming.revealedGhosts;
                existing.revealedPageInBook = incoming.revealedPageInBook;
            }

            if (Book.active != null && Book.active.gameObject.activeInHierarchy)
            {
                Book.active.RefreshAll();
            }
        }

        public static void ApplyDeltaDisaster(BinaryReader r)
        {
            var incoming = r.ReadDisasterData();
            var raw = GetRawSaveData();
            if (raw == null || incoming == null) return;

            var existing = raw.disasters.Find(x => x.id == incoming.id);
            if (existing == null)
            {
                raw.disasters.Add(incoming);
            }
            else
            {
                existing.revealedChartInBook = incoming.revealedChartInBook;
                existing.revealedDisappearancesInBook = incoming.revealedDisappearancesInBook;
            }

            if (Book.active != null && Book.active.gameObject.activeInHierarchy)
            {
                Book.active.RefreshAll();
            }
        }
    }
}
