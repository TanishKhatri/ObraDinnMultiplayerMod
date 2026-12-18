using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using ObraDinnMP.BookSync;
using ObraDinnMP.Net;
using ObraDinnMP.UI;

namespace ObraDinnMP.Patches
{
    [HarmonyPatch]
    public static class BookSyncPatches
    {
        private static readonly FieldInfo FateEditorFaceDataField = AccessTools.Field(typeof(FateEditor), "faceData");

        // --- Client Guard: Never trigger official 3-fates validation on Clients ---

        [HarmonyPatch(typeof(FateEditor), "UpdateFateGuesses", new System.Type[0])]
        [HarmonyPrefix]
        private static bool BlockClientUpdateFateGuessesInstance(ref FateEditor.TakeOverResult __result)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient)
            {
                __result = FateEditor.TakeOverResult.None;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(FateEditor), nameof(FateEditor.UpdateFateGuesses), new[] { typeof(Book), typeof(string) })]
        [HarmonyPrefix]
        private static bool BlockClientUpdateFateGuessesStatic(ref FateEditor.TakeOverResult __result)
        {
            var net = NetworkManager.Instance;
            if (net != null && net.IsClient)
            {
                __result = FateEditor.TakeOverResult.None;
                return false;
            }
            return true;
        }

        // --- Host Deduction Broadcasts & Client Scratchpad Capture ---

        [HarmonyPatch(typeof(FateEditor), "ApplyFaceChosen")]
        [HarmonyPrefix]
        private static bool PreApplyFaceChosen(FateEditor __instance)
        {
            return CheckAllowClientEdit(__instance);
        }

        [HarmonyPatch(typeof(FateEditor), "ApplyFaceChosen")]
        [HarmonyPostfix]
        private static void PostApplyFaceChosen(FateEditor __instance)
        {
            OnFateEdited(__instance);
        }

        [HarmonyPatch(typeof(FateEditor), "OnListItemSelectedBody")]
        [HarmonyPrefix]
        private static bool PreBodySelected(FateEditor __instance)
        {
            return CheckAllowClientEdit(__instance);
        }

        [HarmonyPatch(typeof(FateEditor), "OnListItemSelectedBody")]
        [HarmonyPostfix]
        private static void PostBodySelected(FateEditor __instance)
        {
            OnFateEdited(__instance);
        }

        [HarmonyPatch(typeof(FateEditor), "OnListItemSelectedKiller")]
        [HarmonyPrefix]
        private static bool PreKillerSelected(FateEditor __instance)
        {
            return CheckAllowClientEdit(__instance);
        }

        [HarmonyPatch(typeof(FateEditor), "OnListItemSelectedKiller")]
        [HarmonyPostfix]
        private static void PostKillerSelected(FateEditor __instance)
        {
            OnFateEdited(__instance);
        }

        [HarmonyPatch(typeof(FateEditor), "OnListItemSelectSubject")]
        [HarmonyPrefix]
        private static bool PreSubjectSelected(FateEditor __instance)
        {
            return CheckAllowClientEdit(__instance);
        }

        [HarmonyPatch(typeof(FateEditor), "OnListItemSelectSubject")]
        [HarmonyPostfix]
        private static void PostSubjectSelected(FateEditor __instance)
        {
            OnFateEdited(__instance);
        }

        [HarmonyPatch(typeof(BookAction), "OnBookmarkEdited")]
        [HarmonyPrefix]
        private static bool PreBookmarkEdited()
        {
            // Bookmarks can be edited locally on client without affecting host, or allowed freely
            return true;
        }

        [HarmonyPatch(typeof(BookAction), "OnBookmarkEdited")]
        [HarmonyPostfix]
        private static void PostBookmarkEdited()
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost) return;
            var raw = SaveSyncPatches.GetRawSaveData();
            if (raw?.general != null)
            {
                net.Broadcast(PacketType.DeltaBookmark, w => w.WriteSafeString(raw.general.bookBookmarkedCrewId));
            }
        }

        [HarmonyPatch(typeof(Book), nameof(Book.RevealCorrectGuesses))]
        [HarmonyPostfix]
        private static void PostHostRevealCorrectGuesses(List<string> crewIds)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsHost || net.IsApplyingRemoteBook) return;

            BroadcastAllFaces();
            net.Broadcast(PacketType.CorrectFatesReveal, w =>
            {
                int count = crewIds != null ? crewIds.Count : 0;
                w.Write(count);
                if (crewIds != null)
                {
                    foreach (var cid in crewIds) w.WriteSafeString(cid);
                }
            });
        }

        private static bool CheckAllowClientEdit(FateEditor editor)
        {
            var net = NetworkManager.Instance;
            if (net == null || !net.IsClient) return true;

            if (!Plugin.EnableClientScratchpad.Value)
            {
                LobbyOverlay.Instance?.ShowToast("Book is Read-Only (Host marks deductions).");
                return false;
            }

            var fd = FateEditorFaceDataField.GetValue(editor) as SaveData.FaceData;
            if (fd != null && fd.markedCorrect)
            {
                LobbyOverlay.Instance?.ShowToast("Fate already confirmed by Host.");
                return false;
            }

            return true;
        }

        private static void OnFateEdited(FateEditor editor)
        {
            var net = NetworkManager.Instance;
            if (net == null) return;

            if (net.IsHost)
            {
                BroadcastAllFaces();
            }
            else if (net.IsClient)
            {
                var fd = FateEditorFaceDataField.GetValue(editor) as SaveData.FaceData;
                if (fd != null)
                {
                    ClientScratchpad.RecordClientDraft(fd);
                }
            }
        }

        private static void BroadcastAllFaces()
        {
            var net = NetworkManager.Instance;
            var raw = SaveSyncPatches.GetRawSaveData();
            if (net == null || !net.IsHost || raw?.faces == null) return;

            net.Broadcast(PacketType.DeltaFace, w =>
            {
                w.Write(raw.faces.Count);
                foreach (var f in raw.faces) w.WriteFaceData(f);
            });
        }

        // --- Client Handlers ---

        public static void ApplyFacesSnapshot(BinaryReader r)
        {
            int count = r.ReadInt32();
            var list = new List<SaveData.FaceData>(count);
            for (int i = 0; i < count; i++) list.Add(r.ReadFaceData());

            ClientScratchpad.ApplyHostFacesUpdate(list);

            if (Book.active != null && Book.active.gameObject.activeInHierarchy)
            {
                Book.active.RefreshAll();
            }
        }

        public static void ApplyDeltaBookmark(BinaryReader r)
        {
            string crewId = r.ReadSafeString();
            var raw = SaveSyncPatches.GetRawSaveData();
            if (raw?.general != null)
            {
                raw.general.bookBookmarkedCrewId = crewId;
            }
            if (Book.active != null && Book.active.gameObject.activeInHierarchy)
            {
                Book.active.RefreshAll();
            }
        }

        public static void ApplyCorrectFatesReveal(BinaryReader r)
        {
            int count = r.ReadInt32();
            var crewIds = new List<string>(count);
            for (int i = 0; i < count; i++) crewIds.Add(r.ReadSafeString());

            var net = NetworkManager.Instance;
            net.IsApplyingRemoteBook = true;
            try
            {
                if (Book.active != null && Book.active.gameObject.activeInHierarchy)
                {
                    Book.active.RefreshAll();
                    if (crewIds.Count > 0)
                    {
                        Book.active.RevealCorrectGuesses(crewIds);
                    }
                }
                LobbyOverlay.Instance?.ShowToast($"Host confirmed {crewIds.Count} fates!", 4.5f);
            }
            finally
            {
                net.IsApplyingRemoteBook = false;
            }
        }
    }
}
