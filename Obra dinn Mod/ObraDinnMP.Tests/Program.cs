using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using ObraDinnMP.Net;
using UnityEngine;

namespace ObraDinnMP.Tests
{
    internal static class Program
    {
        private static int Main()
        {
            TestSaveDataRoundTrip();
            TestTcpTransportLoopback();
            Console.WriteLine("ALL TESTS PASSED.");
            return 0;
        }

        private static void TestSaveDataRoundTrip()
        {
            var src = new SaveData.Data
            {
                general = new SaveData.GeneralData
                {
                    gameVersion = "1.0",
                    era = 2,
                    playTime = 123.45f,
                    lastVisitedMomentId = "c1m1",
                    exploringPlayerSpotValid = true,
                    exploringPlayerSpotFootPos = new Vector3(1.5f, 2.5f, -3.5f),
                    exploringPlayerSpotLook = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f),
                    bookPageId = "p05",
                    bookVisitedLastPage = true,
                    bookBookmarkedCrewId = "crew_01",
                    playerFemale = true
                },
                inventory = new List<string> { "watch", "book" },
                moments = new List<SaveData.MomentData>
                {
                    new SaveData.MomentData("c1m1") { visitCount = 2, unlocked = true, revealedGhosts = true, revealedPageInBook = true }
                },
                disasters = new List<SaveData.DisasterData>
                {
                    new SaveData.DisasterData("c1") { revealedChartInBook = true, revealedDisappearancesInBook = false }
                },
                faces = new List<SaveData.FaceData>
                {
                    new SaveData.FaceData("f1") { nameId = "crew_01", fateId = "shot_gun", markedCorrect = true, clueWarning = 1 }
                },
                stats = new List<SaveData.StatData>
                {
                    new SaveData.StatData("visits") { val = 7 }
                }
            };

            byte[] bytes;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.WriteSaveData(src);
                bytes = ms.ToArray();
            }

            SaveData.Data dst;
            using (var ms = new MemoryStream(bytes))
            using (var r = new BinaryReader(ms))
            {
                dst = r.ReadSaveData();
            }

            Assert(dst != null, "SaveData round-trip null");
            Assert(dst.general.era == 2, "era mismatch");
            Assert(dst.general.bookBookmarkedCrewId == "crew_01", "bookmark mismatch");
            Assert(Math.Abs(dst.general.exploringPlayerSpotFootPos.z - (-3.5f)) < 0.0001f, "vector3 mismatch");
            Assert(dst.inventory.Count == 2 && dst.inventory[1] == "book", "inventory mismatch");
            Assert(dst.moments.Count == 1 && dst.moments[0].unlocked, "moments mismatch");
            Assert(dst.disasters.Count == 1 && dst.disasters[0].revealedChartInBook, "disasters mismatch");
            Assert(dst.faces.Count == 1 && dst.faces[0].markedCorrect && dst.faces[0].fateId == "shot_gun", "faces mismatch");
            Assert(dst.stats.Count == 1 && dst.stats[0].val == 7, "stats mismatch");
            Console.WriteLine($"[PASS] TestSaveDataRoundTrip ({bytes.Length} bytes)");
        }

        private static void TestTcpTransportLoopback()
        {
            using (var host = new TcpTransport())
            using (var client = new TcpTransport())
            {
                int port = 17779;
                Assert(host.StartHost(port, out string err), $"Host start failed: {err}");
                client.Connect("127.0.0.1", port);

                byte assignedPeerId = 0;
                bool hostSawConnect = false;
                bool clientSawConnect = false;

                for (int i = 0; i < 50 && (!hostSawConnect || !clientSawConnect); i++)
                {
                    while (host.TryDequeueEvent(out var he))
                    {
                        if (he.Type == TransportEventType.Connected)
                        {
                            hostSawConnect = true;
                            assignedPeerId = he.PeerId;
                        }
                    }
                    while (client.TryDequeueEvent(out var ce))
                    {
                        if (ce.Type == TransportEventType.Connected)
                            clientSawConnect = true;
                    }
                    Thread.Sleep(20);
                }

                Assert(hostSawConnect && clientSawConnect, "Loopback handshake connect failed");

                byte[] ping = new byte[] { 10, 20, 30, 40 };
                client.SendToServer(ping);

                byte[] hostGot = null;
                for (int i = 0; i < 50 && hostGot == null; i++)
                {
                    while (host.TryDequeueEvent(out var he))
                    {
                        if (he.Type == TransportEventType.Data) hostGot = he.Payload;
                    }
                    Thread.Sleep(20);
                }
                Assert(hostGot != null && hostGot.Length == 4 && hostGot[3] == 40, "Host did not receive client payload");

                byte[] pong = new byte[] { 99, 88, 77 };
                host.SendToPeer(assignedPeerId, pong);

                byte[] clientGot = null;
                for (int i = 0; i < 50 && clientGot == null; i++)
                {
                    while (client.TryDequeueEvent(out var ce))
                    {
                        if (ce.Type == TransportEventType.Data) clientGot = ce.Payload;
                    }
                    Thread.Sleep(20);
                }
                Assert(clientGot != null && clientGot.Length == 3 && clientGot[0] == 99, "Client did not receive host payload");
                Console.WriteLine("[PASS] TestTcpTransportLoopback");
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("ASSERT FAILED: " + msg);
        }
    }
}
