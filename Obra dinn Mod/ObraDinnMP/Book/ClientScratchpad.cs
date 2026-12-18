using System.Collections.Generic;
using ObraDinnMP.Patches;
using ObraDinnMP.UI;

namespace ObraDinnMP.BookSync
{
    public static class ClientScratchpad
    {
        public sealed class FaceEntry
        {
            public string Id;
            public string NameId;
            public string FateId;
            public bool MarkedCorrect;
            public int ClueWarning;
        }

        private static readonly Dictionary<string, FaceEntry> _hostFaces = new Dictionary<string, FaceEntry>();
        private static readonly Dictionary<string, FaceEntry> _drafts = new Dictionary<string, FaceEntry>();

        public static int DraftCount => _drafts.Count;

        public static void Clear()
        {
            _hostFaces.Clear();
            _drafts.Clear();
        }

        public static void SetHostFaces(List<SaveData.FaceData> faces)
        {
            _hostFaces.Clear();
            if (faces == null) return;
            foreach (var f in faces)
            {
                if (f == null || string.IsNullOrEmpty(f.id)) continue;
                _hostFaces[f.id] = CloneEntry(f);
                if (f.markedCorrect && _drafts.ContainsKey(f.id))
                {
                    _drafts.Remove(f.id);
                }
            }
        }

        public static void RecordClientDraft(SaveData.FaceData f)
        {
            if (f == null || string.IsNullOrEmpty(f.id) || f.markedCorrect) return;
            _drafts[f.id] = CloneEntry(f);
        }

        public static bool HasDraft(string faceId)
        {
            return !string.IsNullOrEmpty(faceId) && _drafts.ContainsKey(faceId);
        }

        public static void OverlayDraftsOnto(List<SaveData.FaceData> faces)
        {
            if (faces == null) return;
            foreach (var f in faces)
            {
                if (f == null || f.markedCorrect) continue;
                if (_drafts.TryGetValue(f.id, out var draft))
                {
                    f.nameId = draft.NameId;
                    f.fateId = draft.FateId;
                }
            }
        }

        public static void ApplyHostFacesUpdate(List<SaveData.FaceData> incomingFaces)
        {
            var raw = SaveSyncPatches.GetRawSaveData();
            if (raw == null || incomingFaces == null) return;

            foreach (var inc in incomingFaces)
            {
                if (inc == null || string.IsNullOrEmpty(inc.id)) continue;
                _hostFaces[inc.id] = CloneEntry(inc);

                // If Host confirmed this fate, always wipe any conflicting local draft
                if (inc.markedCorrect && _drafts.ContainsKey(inc.id))
                {
                    _drafts.Remove(inc.id);
                }

                var local = raw.faces.Find(x => x.id == inc.id);
                if (local == null)
                {
                    local = new SaveData.FaceData(inc.id);
                    raw.faces.Add(local);
                }

                // Always apply if confirmed OR if client doesn't have an active draft on this face
                if (inc.markedCorrect || !_drafts.ContainsKey(inc.id))
                {
                    local.nameId = inc.nameId;
                    local.fateId = inc.fateId;
                    local.markedCorrect = inc.markedCorrect;
                    local.clueWarning = inc.clueWarning;
                }
            }
        }

        public static void ResetToHost()
        {
            _drafts.Clear();
            var raw = SaveSyncPatches.GetRawSaveData();
            if (raw != null)
            {
                foreach (var f in raw.faces)
                {
                    if (f == null) continue;
                    if (_hostFaces.TryGetValue(f.id, out var host))
                    {
                        f.nameId = host.NameId;
                        f.fateId = host.FateId;
                        f.markedCorrect = host.MarkedCorrect;
                        f.clueWarning = host.ClueWarning;
                    }
                    else
                    {
                        f.nameId = null;
                        f.fateId = null;
                        f.markedCorrect = false;
                    }
                }
            }

            if (Book.active != null && Book.active.gameObject.activeInHierarchy)
            {
                Book.active.RefreshAll();
            }

            LobbyOverlay.Instance?.ShowToast("Local scratchpad drafts cleared (synced to Host).");
        }

        private static FaceEntry CloneEntry(SaveData.FaceData f)
        {
            return new FaceEntry
            {
                Id = f.id,
                NameId = f.nameId,
                FateId = f.fateId,
                MarkedCorrect = f.markedCorrect,
                ClueWarning = f.clueWarning
            };
        }
    }
}
