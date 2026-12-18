using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ObraDinnMP.Net
{
    public static class PacketSerializer
    {
        public static void WriteSafeString(this BinaryWriter w, string value)
        {
            if (value == null)
            {
                w.Write(false);
            }
            else
            {
                w.Write(true);
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                w.Write(bytes.Length);
                w.Write(bytes);
            }
        }

        public static string ReadSafeString(this BinaryReader r)
        {
            if (!r.ReadBoolean()) return null;
            int len = r.ReadInt32();
            if (len < 0 || len > 1024 * 1024) return string.Empty;
            byte[] bytes = r.ReadBytes(len);
            return Encoding.UTF8.GetString(bytes);
        }

        public static void WriteVector3(this BinaryWriter w, Vector3 v)
        {
            w.Write(v.x);
            w.Write(v.y);
            w.Write(v.z);
        }

        public static Vector3 ReadVector3(this BinaryReader r)
        {
            return new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        }

        public static void WriteQuaternion(this BinaryWriter w, Quaternion q)
        {
            w.Write(q.x);
            w.Write(q.y);
            w.Write(q.z);
            w.Write(q.w);
        }

        public static Quaternion ReadQuaternion(this BinaryReader r)
        {
            return new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        }

        public static void WriteSaveData(this BinaryWriter w, SaveData.Data data)
        {
            if (data == null)
            {
                w.Write(false);
                return;
            }
            w.Write(true);

            var g = data.general ?? new SaveData.GeneralData();
            w.WriteSafeString(g.gameVersion);
            w.Write(g.era);
            w.Write(g.playTime);
            w.WriteSafeString(g.lastVisitedMomentId);
            w.Write(g.lastVisitedMomentExitPlayTime);
            w.Write(g.exploringPlayerSpotValid);
            w.WriteQuaternion(g.exploringPlayerSpotLook);
            w.WriteVector3(g.exploringPlayerSpotFootPos);
            w.WriteSafeString(g.momentPlayerSpotId);
            w.WriteQuaternion(g.momentPlayerSpotLook);
            w.WriteVector3(g.momentPlayerSpotFootPos);
            w.WriteSafeString(g.bookPageId);
            w.Write(g.bookVisitedLastPage);
            w.WriteSafeString(g.bookBookmarkedCrewId);
            w.Write(g.officePawReady);
            w.Write(g.officePackageReady);
            w.Write(g.officeHaveRevealedBook);
            w.Write(g.officeEndedOnce);
            w.Write(g.helpedZoom);
            w.Write(g.helpedZoomBook);
            w.Write(g.helpedWatchBook);
            w.Write(g.helpedStartHunt);
            w.Write(g.helpedBookUsage);
            w.Write(g.helpedBookFaceBlur);
            w.Write(g.helpedBookFaceClear);
            w.Write(g.helpedBookFatesCheck);
            w.Write(g.helpedBookDifficulty);
            w.Write(g.helpedBookBookmarks);
            w.Write(g.playerFemale);

            var inv = data.inventory ?? new List<string>();
            w.Write(inv.Count);
            foreach (var item in inv) w.WriteSafeString(item);

            var moments = data.moments ?? new List<SaveData.MomentData>();
            w.Write(moments.Count);
            foreach (var m in moments) w.WriteMomentData(m);

            var disasters = data.disasters ?? new List<SaveData.DisasterData>();
            w.Write(disasters.Count);
            foreach (var d in disasters) w.WriteDisasterData(d);

            var faces = data.faces ?? new List<SaveData.FaceData>();
            w.Write(faces.Count);
            foreach (var f in faces) w.WriteFaceData(f);

            var stats = data.stats ?? new List<SaveData.StatData>();
            w.Write(stats.Count);
            foreach (var s in stats)
            {
                w.WriteSafeString(s.id);
                w.Write(s.val);
            }
        }

        public static SaveData.Data ReadSaveData(this BinaryReader r)
        {
            if (!r.ReadBoolean()) return null;

            var data = new SaveData.Data();
            var g = new SaveData.GeneralData
            {
                gameVersion = r.ReadSafeString(),
                era = r.ReadInt32(),
                playTime = r.ReadSingle(),
                lastVisitedMomentId = r.ReadSafeString(),
                lastVisitedMomentExitPlayTime = r.ReadSingle(),
                exploringPlayerSpotValid = r.ReadBoolean(),
                exploringPlayerSpotLook = r.ReadQuaternion(),
                exploringPlayerSpotFootPos = r.ReadVector3(),
                momentPlayerSpotId = r.ReadSafeString(),
                momentPlayerSpotLook = r.ReadQuaternion(),
                momentPlayerSpotFootPos = r.ReadVector3(),
                bookPageId = r.ReadSafeString(),
                bookVisitedLastPage = r.ReadBoolean(),
                bookBookmarkedCrewId = r.ReadSafeString(),
                officePawReady = r.ReadBoolean(),
                officePackageReady = r.ReadBoolean(),
                officeHaveRevealedBook = r.ReadBoolean(),
                officeEndedOnce = r.ReadBoolean(),
                helpedZoom = r.ReadBoolean(),
                helpedZoomBook = r.ReadBoolean(),
                helpedWatchBook = r.ReadBoolean(),
                helpedStartHunt = r.ReadBoolean(),
                helpedBookUsage = r.ReadBoolean(),
                helpedBookFaceBlur = r.ReadBoolean(),
                helpedBookFaceClear = r.ReadBoolean(),
                helpedBookFatesCheck = r.ReadBoolean(),
                helpedBookDifficulty = r.ReadBoolean(),
                helpedBookBookmarks = r.ReadBoolean(),
                playerFemale = r.ReadBoolean()
            };
            data.general = g;

            int invCount = r.ReadInt32();
            data.inventory = new List<string>(invCount);
            for (int i = 0; i < invCount; i++) data.inventory.Add(r.ReadSafeString());

            int mCount = r.ReadInt32();
            data.moments = new List<SaveData.MomentData>(mCount);
            for (int i = 0; i < mCount; i++) data.moments.Add(r.ReadMomentData());

            int dCount = r.ReadInt32();
            data.disasters = new List<SaveData.DisasterData>(dCount);
            for (int i = 0; i < dCount; i++) data.disasters.Add(r.ReadDisasterData());

            int fCount = r.ReadInt32();
            data.faces = new List<SaveData.FaceData>(fCount);
            for (int i = 0; i < fCount; i++) data.faces.Add(r.ReadFaceData());

            int sCount = r.ReadInt32();
            data.stats = new List<SaveData.StatData>(sCount);
            for (int i = 0; i < sCount; i++)
            {
                var st = new SaveData.StatData(r.ReadSafeString());
                st.val = r.ReadInt32();
                data.stats.Add(st);
            }

            return data;
        }

        public static void WriteMomentData(this BinaryWriter w, SaveData.MomentData m)
        {
            w.WriteSafeString(m.id);
            w.Write(m.visitCount);
            w.Write(m.unlocked);
            w.Write(m.revealedGhosts);
            w.Write(m.revealedPageInBook);
        }

        public static SaveData.MomentData ReadMomentData(this BinaryReader r)
        {
            return new SaveData.MomentData(r.ReadSafeString())
            {
                visitCount = r.ReadInt32(),
                unlocked = r.ReadBoolean(),
                revealedGhosts = r.ReadBoolean(),
                revealedPageInBook = r.ReadBoolean()
            };
        }

        public static void WriteDisasterData(this BinaryWriter w, SaveData.DisasterData d)
        {
            w.WriteSafeString(d.id);
            w.Write(d.revealedChartInBook);
            w.Write(d.revealedDisappearancesInBook);
        }

        public static SaveData.DisasterData ReadDisasterData(this BinaryReader r)
        {
            return new SaveData.DisasterData(r.ReadSafeString())
            {
                revealedChartInBook = r.ReadBoolean(),
                revealedDisappearancesInBook = r.ReadBoolean()
            };
        }

        public static void WriteFaceData(this BinaryWriter w, SaveData.FaceData f)
        {
            w.WriteSafeString(f.id);
            w.WriteSafeString(f.nameId);
            w.WriteSafeString(f.fateId);
            w.Write(f.markedCorrect);
            w.Write(f.clueWarning);
        }

        public static SaveData.FaceData ReadFaceData(this BinaryReader r)
        {
            return new SaveData.FaceData(r.ReadSafeString())
            {
                nameId = r.ReadSafeString(),
                fateId = r.ReadSafeString(),
                markedCorrect = r.ReadBoolean(),
                clueWarning = r.ReadInt32()
            };
        }
    }
}
