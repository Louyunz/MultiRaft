using System;
using System.Collections.Generic;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.Networking;
using MultiRaftCore.Persistence;

namespace MultiRaftCore.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private sealed class FakeState
        {
            public string Name;
            public int MotorStrength;
            public List<string> Motors = new List<string>();
        }

        private sealed class FakeBackend : ShipScopeStack<FakeState>.IBackend
        {
            public FakeState Live = new FakeState { Name = "host", MotorStrength = 10 };
            public int ApplyCount;

            public FakeState CaptureGlobals()
            {
                return new FakeState
                {
                    Name = Live.Name,
                    MotorStrength = Live.MotorStrength,
                    Motors = new List<string>(Live.Motors)
                };
            }

            public void ApplyGlobals(FakeState state)
            {
                ApplyCount++;
                Live.Name = state.Name;
                Live.MotorStrength = state.MotorStrength;
                Live.Motors = new List<string>(state.Motors);
            }

            public void WriteBack(FakeState liveSnapshot, FakeState targetShipState)
            {
                targetShipState.Name = liveSnapshot.Name;
                targetShipState.MotorStrength = liveSnapshot.MotorStrength;
                targetShipState.Motors = new List<string>(liveSnapshot.Motors);
            }
        }

        private static void Main()
        {
            Run("ShipScopeStack_HostFastPath", TestScopeHostFastPath);
            Run("ShipScopeStack_EnterExitAndWriteBack", TestScopeEnterExitWriteBack);
            Run("ShipScopeStack_ReentrantAndNestedHost", TestScopeReentrantAndNestedHost);
            Run("ShipScopeStack_ExceptionSafety", TestScopeExceptionSafety);
            Run("ShipIndexMap_BlockAndPlayerIsolation", TestShipIndexMap);
            Run("SidecarSerializer_RoundTrip", TestSidecarRoundTrip);
            Run("MrNetCodec_ShipTableAndPoses", TestMrNetShipTableAndPoses);
            Run("MrNetCodec_IndexMapChunking", TestMrNetIndexMapChunking);
            Run("MrNetCodec_BlueprintChunkReassembly", TestMrNetBlueprintChunkReassembly);
            Run("ChunkDistanceMath_MinDistance", TestChunkDistanceMath);
            Run("ShipBlueprintCodec_RoundTripAndMetaOnly", TestShipBlueprintCodecRoundTrip);
            Run("SidecarSerializer_BeaconsRoundTrip", TestSidecarBeaconsRoundTrip);
            Run("MrNetCodec_EmptyShipTable", TestMrNetEmptyShipTable);
            Run("TcpServerListCodec_RoundTripAndValidation", TestTcpServerListCodec);
            Run("ShipSpawnPlacement_FootprintAndSpacing", TestShipSpawnPlacementFootprintAndSpacing);
            Run("ShipSpawnPlacement_AvoidsShipsAndObstructions", TestShipSpawnPlacementAvoidsShipsAndObstructions);
            Run("MrNetCodec_ShipTableMetaRoundTripAndLegacyCompat", TestMrNetShipTableMetaRoundTripAndLegacyCompat);

            Console.WriteLine($"Tests completed: {_passed} passed, {_failed} failed.");
            Environment.Exit(_failed == 0 ? 0 : 1);
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + ": " + ex.Message);
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static void TestScopeHostFastPath()
        {
            FakeBackend backend = new FakeBackend();
            ShipScopeStack<FakeState> stack = new ShipScopeStack<FakeState>(backend);
            FakeState host = new FakeState { Name = "host", MotorStrength = 10 };

            int tok = stack.Enter(0, host);
            Assert(tok == -1, "Host fast path should return -1");
            Assert(backend.ApplyCount == 0, "Host fast path should not swap globals");
            stack.Exit(tok);
            Assert(stack.FrameCount == 0, "Frame count should remain 0");
        }

        private static void TestScopeEnterExitWriteBack()
        {
            FakeBackend backend = new FakeBackend();
            ShipScopeStack<FakeState> stack = new ShipScopeStack<FakeState>(backend);
            FakeState ship1 = new FakeState { Name = "ship1", MotorStrength = 20 };

            int tok = stack.Enter(1, ship1);
            Assert(backend.Live.Name == "ship1", "Should apply ship1 state");
            backend.Live.MotorStrength = 55;
            backend.Live.Motors.Add("M1");
            stack.Exit(tok);

            Assert(backend.Live.Name == "host", "Should restore host name");
            Assert(backend.Live.MotorStrength == 10, "Should restore host strength");
            Assert(ship1.MotorStrength == 55, "Should write back mutated strength to ship1");
            Assert(ship1.Motors.Count == 1 && ship1.Motors[0] == "M1", "Should write back mutated motor list to ship1");
        }

        private static void TestScopeReentrantAndNestedHost()
        {
            FakeBackend backend = new FakeBackend();
            ShipScopeStack<FakeState> stack = new ShipScopeStack<FakeState>(backend);
            FakeState host = new FakeState { Name = "host", MotorStrength = 10 };
            FakeState ship1 = new FakeState { Name = "ship1", MotorStrength = 20 };
            FakeState ship2 = new FakeState { Name = "ship2", MotorStrength = 30 };

            int t1 = stack.Enter(1, ship1);
            int beforeReentrant = backend.ApplyCount;
            int t1b = stack.Enter(1, ship1);
            Assert(backend.ApplyCount == beforeReentrant, "Re-entering same ship must not re-apply globals");
            backend.Live.MotorStrength = 25;

            int t0 = stack.Enter(0, host);
            Assert(t0 >= 0, "Entering host while inside guest must push a frame");
            Assert(backend.Live.Name == "host", "Nested host enter should switch globals back to host");
            Assert(ship1.MotorStrength == 25, "Leaving ship1 into nested host must write back ship1");

            int t2 = stack.Enter(2, ship2);
            Assert(backend.Live.Name == "ship2", "Nested ship2 should apply");
            backend.Live.MotorStrength = 99;
            stack.Exit(t2);
            Assert(backend.Live.Name == "host", "Returning from ship2 should restore host");
            Assert(ship2.MotorStrength == 99, "ship2 mutation preserved");

            stack.Exit(t0);
            Assert(backend.Live.Name == "ship1", "Returning from nested host should restore ship1");
            Assert(backend.Live.MotorStrength == 25, "ship1 strength still 25");

            stack.Exit(t1b);
            Assert(stack.FrameCount == 1, "Re-entrant exit should keep outer frame active");
            stack.Exit(t1);
            Assert(stack.FrameCount == 0 && backend.Live.Name == "host", "Final exit restores host");
        }

        private static void TestScopeExceptionSafety()
        {
            FakeBackend backend = new FakeBackend();
            ShipScopeStack<FakeState> stack = new ShipScopeStack<FakeState>(backend);
            FakeState ship1 = new FakeState { Name = "ship1", MotorStrength = 42 };

            int tok = stack.Enter(1, ship1);
            try
            {
                backend.Live.MotorStrength = 77;
                throw new InvalidOperationException("boom");
            }
            catch (InvalidOperationException)
            {
            }
            finally
            {
                stack.Exit(tok);
            }

            Assert(backend.Live.Name == "host", "Host restored after exception");
            Assert(ship1.MotorStrength == 77, "ship1 write-back happened in finally");
            Assert(stack.FrameCount == 0, "Stack empty after finally");
        }

        private static void TestShipIndexMap()
        {
            ShipIndexMap map = new ShipIndexMap();
            map.SetBlockShip(101u, 1);
            map.SetBlockShip(102u, 2);
            map.SetBlockShip(103u, 0);
            Assert(map.GetBlockShip(101u) == 1, "101 -> ship 1");
            Assert(map.GetBlockShip(102u) == 2, "102 -> ship 2");
            Assert(map.GetBlockShip(103u) == 0, "103 -> host 0");
            Assert(map.GuestBlockCount == 2, "Only guest blocks stored");

            map.SetBlockShip(101u, 0);
            Assert(map.GuestBlockCount == 1, "Setting block back to 0 removes it");

            map.SetPlayerShip(76561198000000001uL, 2);
            Assert(map.GetPlayerShip(76561198000000001uL) == 2, "Player mapped to ship 2");
            Assert(map.GetPlayerShip(999uL) == 0, "Unknown player defaults to host 0");
        }

        private static void TestSidecarRoundTrip()
        {
            SidecarWorldData src = new SidecarWorldData();
            src.Ships.Add(new SidecarShipRecord
            {
                ShipId = 1, OwnerSteamId = 76561198012345678uL, FactionId = 2,
                PosX = 18.25f, PosY = 0f, PosZ = -42.5f, RotY = 135.75f, Anchored = true
            });
            src.GuestBlocks.Add(new SidecarBlockRecord { BlockObjectIndex = 500u, ShipId = 1 });
            src.GuestBlocks.Add(new SidecarBlockRecord { BlockObjectIndex = 501u, ShipId = 1 });
            src.Players.Add(new SidecarPlayerRecord { SteamId = 76561198012345678uL, ShipId = 1 });

            string text = SidecarSerializer.Serialize(src);
            SidecarWorldData dst = SidecarSerializer.Deserialize(text);

            Assert(dst.Version == 1, "Version matches");
            Assert(dst.Ships.Count == 1, "1 ship");
            Assert(dst.Ships[0].ShipId == 1 && dst.Ships[0].Anchored, "ShipId & anchored match");
            Assert(Math.Abs(dst.Ships[0].PosX - 18.25f) < 0.001f, "PosX matches");
            Assert(Math.Abs(dst.Ships[0].PosZ - (-42.5f)) < 0.001f, "PosZ matches");
            Assert(Math.Abs(dst.Ships[0].RotY - 135.75f) < 0.001f, "RotY matches");
            Assert(dst.Ships[0].OwnerSteamId == 76561198012345678uL, "OwnerSteamId matches");
            Assert(dst.GuestBlocks.Count == 2, "2 guest blocks");
            Assert(dst.Players.Count == 1 && dst.Players[0].ShipId == 1, "1 guest player");
        }

        private static void TestMrNetShipTableAndPoses()
        {
            List<MrNetCodec.ShipTableEntry> tbl = new List<MrNetCodec.ShipTableEntry>
            {
                new MrNetCodec.ShipTableEntry { ShipId = 1, OwnerSteamId = 42uL, FactionId = 1, PosX = 12.5f, PosY = 0f, PosZ = 34.25f, RotY = 90f, Anchored = false },
                new MrNetCodec.ShipTableEntry { ShipId = 2, OwnerSteamId = 99uL, FactionId = 2, PosX = -50f, PosY = 0f, PosZ = 8f, RotY = 270.5f, Anchored = true }
            };
            string pkt = MrNetCodec.EncodeShipTable(tbl);
            int first = pkt.IndexOf('|');
            int second = pkt.IndexOf('|', first + 1);
            List<MrNetCodec.ShipTableEntry> decoded;
            Assert(MrNetCodec.TryDecodeShipTable(pkt.Substring(second + 1), out decoded), "Decode ship table");
            Assert(decoded.Count == 2 && decoded[1].ShipId == 2 && decoded[1].Anchored, "Ship table entries match");

            List<MrNetCodec.ShipPoseEntry> poses = new List<MrNetCodec.ShipPoseEntry>
            {
                new MrNetCodec.ShipPoseEntry { ShipId = 1, X = 1.25f, Z = -2.5f, RotY = 45f, VelSqr = 3.2f }
            };
            string pp = MrNetCodec.EncodeShipPoses(poses);
            List<MrNetCodec.ShipPoseEntry> decPoses;
            Assert(MrNetCodec.TryDecodeShipPoses(pp.Substring("SHIP_POS|".Length), out decPoses), "Decode poses");
            Assert(decPoses.Count == 1 && Math.Abs(decPoses[0].VelSqr - 3.2f) < 0.01f, "Pose matches");
        }

        private static void TestMrNetIndexMapChunking()
        {
            List<KeyValuePair<uint, ushort>> pairs = new List<KeyValuePair<uint, ushort>>();
            for (uint i = 1; i <= 50; i++)
            {
                pairs.Add(new KeyValuePair<uint, ushort>(1000u + i, (ushort)(1 + (i % 3))));
            }
            List<string> chunks = MrNetCodec.EncodeIndexMapChunks(pairs, maxBodyChars: 64);
            Assert(chunks.Count > 1, "Should split into multiple chunks");

            List<KeyValuePair<uint, ushort>> restored = new List<KeyValuePair<uint, ushort>>();
            for (int i = 0; i < chunks.Count; i++)
            {
                string[] parts = chunks[i].Split('|');
                int idx, total;
                Assert(MrNetCodec.TryParseChunkHeader(parts[1], out idx, out total), "Valid chunk header");
                Assert(idx == i && total == chunks.Count, "Chunk index/total valid");
                List<KeyValuePair<uint, ushort>> partPairs;
                Assert(MrNetCodec.TryDecodeIndexMapChunk(parts[2], out partPairs), "Decode chunk");
                restored.AddRange(partPairs);
            }
            Assert(restored.Count == 50, "All 50 pairs reassembled");
            Assert(restored[49].Key == 1050u && restored[49].Value == pairs[49].Value, "Last pair matches");
        }

        private static void TestMrNetBlueprintChunkReassembly()
        {
            byte[] payload = new byte[20000];
            for (int i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)((i * 31 + 7) & 0xFF);
            }

            List<string> packets = MrNetCodec.EncodeBlueprintChunks("tx1", payload, MrNetCodec.BlueprintChunkBytes);
            Assert(packets.Count == 3, "20KB should split into 3 chunks of 8KB");

            MrNetCodec.ChunkReassembler reassembler = new MrNetCodec.ChunkReassembler();
            byte[] assembled = null;
            // Deliver out of order: 2, 0, 1
            int[] order = new[] { 2, 0, 1 };
            for (int k = 0; k < order.Length; k++)
            {
                string[] parts = packets[order[k]].Split('|');
                int idx, total;
                Assert(MrNetCodec.TryParseChunkHeader(parts[2], out idx, out total), "BP header valid");
                byte[] chunkBytes = Convert.FromBase64String(parts[3]);
                bool done = reassembler.AddChunk(parts[1], idx, total, chunkBytes, out assembled);
                Assert(done == (k == order.Length - 1), "Only complete on final chunk");
            }
            Assert(assembled != null && assembled.Length == payload.Length, "Assembled length matches");
            for (int i = 0; i < payload.Length; i++)
            {
                Assert(assembled[i] == payload[i], "Byte mismatch at " + i);
            }
        }

        private static void TestChunkDistanceMath()
        {
            List<ChunkDistanceMath.PointXZ> extras = new List<ChunkDistanceMath.PointXZ>
            {
                new ChunkDistanceMath.PointXZ(500f, 0f),
                new ChunkDistanceMath.PointXZ(-200f, 300f)
            };
            float d = ChunkDistanceMath.GetMinDistanceXZ(510f, 0f, 0f, 0f, extras);
            Assert(Math.Abs(d - 10f) < 0.001f, "Nearest ship should be 10m away");

            float dHost = ChunkDistanceMath.GetMinDistanceXZ(0f, 25f, 0f, 0f, extras);
            Assert(Math.Abs(dHost - 25f) < 0.001f, "Host should be nearest at 25m");
        }

        private static void TestShipBlueprintCodecRoundTrip()
        {
            byte[] fakeRgd = new byte[4096];
            for (int i = 0; i < fakeRgd.Length; i++)
            {
                fakeRgd[i] = (byte)((i * 17 + 3) & 0xFF);
            }
            ShipBlueprintData src = new ShipBlueprintData
            {
                Meta = new ShipBlueprintMeta
                {
                    BlueprintId = "bp_test_01",
                    ShipName = "苍穹号",
                    SourceWorldName = "MainWorld",
                    OwnerSteamId = 76561198011223344uL,
                    SavedUtcTicks = 638000000000000000L,
                    BlockCount = 42,
                    FoundationCount = 16,
                    StorageCount = 3,
                    HasPlanarBeacon = true
                },
                RgdPayload = fakeRgd,
                ModSnapshots = new Dictionary<string, string>
                {
                    { "industrialraft", "GRID|1|2\nMACHINE|99|OK" }
                }
            };

            byte[] encoded = ShipBlueprintCodec.Encode(src);
            Assert(encoded != null && encoded.Length > 12, "Encoded bytes non-empty");

            ShipBlueprintMeta meta;
            Assert(ShipBlueprintCodec.TryReadMeta(encoded, out meta), "TryReadMeta succeeds");
            Assert(meta.BlueprintId == "bp_test_01", "BlueprintId matches");
            Assert(meta.ShipName == "苍穹号", "ShipName UTF-8 matches");
            Assert(meta.SourceWorldName == "MainWorld", "SourceWorldName matches");
            Assert(meta.OwnerSteamId == 76561198011223344uL, "OwnerSteamId matches");
            Assert(meta.BlockCount == 42 && meta.FoundationCount == 16 && meta.StorageCount == 3, "Counts match");
            Assert(meta.HasPlanarBeacon, "HasPlanarBeacon matches");

            ShipBlueprintData dst;
            Assert(ShipBlueprintCodec.TryDecode(encoded, out dst), "TryDecode succeeds");
            Assert(dst.RgdPayload.Length == fakeRgd.Length, "RGD length matches");
            for (int i = 0; i < fakeRgd.Length; i++)
            {
                Assert(dst.RgdPayload[i] == fakeRgd[i], "RGD byte mismatch at " + i);
            }
            Assert(dst.ModSnapshots.ContainsKey("industrialraft") && dst.ModSnapshots["industrialraft"] == "GRID|1|2\nMACHINE|99|OK", "ModSnapshots match");

            // Invalid magic should fail cleanly
            byte[] bad = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
            ShipBlueprintMeta badMeta;
            Assert(!ShipBlueprintCodec.TryReadMeta(bad, out badMeta), "Bad magic rejected");
        }

        private static void TestSidecarBeaconsRoundTrip()
        {
            SidecarWorldData src = new SidecarWorldData();
            src.Beacons.Add(new SidecarBeaconRecord { ShipId = 0, BlueprintId = "host_bp", ShipName = "主舰|一号" });
            src.Beacons.Add(new SidecarBeaconRecord { ShipId = 2, BlueprintId = "guest_bp_2", ShipName = "远征舰" });

            string text = SidecarSerializer.Serialize(src);
            SidecarWorldData dst = SidecarSerializer.Deserialize(text);

            Assert(dst.Beacons.Count == 2, "2 beacons restored");
            Assert(dst.Beacons[0].ShipId == 0 && dst.Beacons[0].BlueprintId == "host_bp", "Host beacon restored");
            Assert(dst.Beacons[0].ShipName == "主舰_一号", "Pipe sanitized in ship name");
            Assert(dst.Beacons[1].ShipId == 2 && dst.Beacons[1].ShipName == "远征舰", "Guest beacon restored");
        }

        private static void TestMrNetEmptyShipTable()
        {
            string pkt = MrNetCodec.EncodeShipTable(new List<MrNetCodec.ShipTableEntry>());
            int first = pkt.IndexOf('|');
            int second = pkt.IndexOf('|', first + 1);
            List<MrNetCodec.ShipTableEntry> decoded;
            Assert(MrNetCodec.TryDecodeShipTable(pkt.Substring(second + 1), out decoded), "Empty ship table decodes as true");
            Assert(decoded != null && decoded.Count == 0, "Empty ship table has 0 entries");
            Assert(!MrNetCodec.TryDecodeShipTable(null, out decoded), "Null ship table body returns false");
        }

        private static void TestTcpServerListCodec()
        {
            List<TcpServerEntry> src = new List<TcpServerEntry>
            {
                new TcpServerEntry { Name = "主力服@1;2:3", Host = "www.lyzzz.site", Port = 27015 },
                new TcpServerEntry { Name = "", Host = "127.0.0.1", Port = 28000 }
            };
            string encoded = TcpServerListCodec.Serialize(src);
            List<TcpServerEntry> parsed = TcpServerListCodec.Parse(encoded + ";badentry:99999;noport;192.168.1.5:30000");

            Assert(parsed.Count == 3, "Should parse 3 valid entries and skip invalid ones");
            Assert(parsed[0].Host == "www.lyzzz.site" && parsed[0].Port == 27015, "First entry matches");
            Assert(parsed[0].Name.IndexOf('@') < 0 && parsed[0].Name.IndexOf(';') < 0, "Delimiters sanitized");
            Assert(parsed[1].Name == "127.0.0.1:28000" && parsed[1].Port == 28000, "Empty name defaults to host:port");
            Assert(parsed[2].Host == "192.168.1.5" && parsed[2].Port == 30000, "Bare host:port parsed");
        }

        private static void TestShipSpawnPlacementFootprintAndSpacing()
        {
            ShipSpawnPlacement.FootprintXZ emptyFp = ShipSpawnPlacement.ComputeBlueprintFootprint(null, null);
            Assert(emptyFp.HalfWidth == 3f && emptyFp.HalfLength == 3f, "Empty footprint defaults to 6x6");

            // 20m x 10m ship centered at (0,0) with block centers from -9.25..9.25 and -4.25..4.25
            List<float> xs = new List<float> { -9.25f, 9.25f };
            List<float> zs = new List<float> { -4.25f, 4.25f };
            ShipSpawnPlacement.FootprintXZ fp = ShipSpawnPlacement.ComputeBlueprintFootprint(xs, zs, 0.75f);
            Assert(Math.Abs(fp.HalfWidth - 10f) < 0.01f, "HalfWidth should be 10m");
            Assert(Math.Abs(fp.HalfLength - 5f) < 0.01f, "HalfLength should be 5m");
            float expectedR = (float)Math.Sqrt(10f * 10f + 5f * 5f);
            Assert(Math.Abs(fp.Radius - expectedR) < 0.01f, "Radius should match diagonal");

            float outX, outZ;
            bool ok = ShipSpawnPlacement.TryChooseSpawnPosition(
                0f, 0f, 1f, 0f, 0f, 1f,
                hostRadius: 6f, incomingRadius: fp.Radius,
                existingShips: new List<ShipSpawnPlacement.ExistingShipFootprint>
                {
                    new ShipSpawnPlacement.ExistingShipFootprint(0f, 0f, 6f)
                },
                minGapMeters: 8f, baseStepOffset: 18f,
                isWaterClear: null,
                out outX, out outZ);
            Assert(ok, "Should find valid spawn position");
            float minExpected = 6f + fp.Radius + 8f;
            Assert(Math.Abs(outX - minExpected) < 0.01f && Math.Abs(outZ) < 0.01f, "Starboard spacing must account for hull radii + gap");
        }

        private static void TestShipSpawnPlacementAvoidsShipsAndObstructions()
        {
            List<ShipSpawnPlacement.ExistingShipFootprint> existing = new List<ShipSpawnPlacement.ExistingShipFootprint>
            {
                new ShipSpawnPlacement.ExistingShipFootprint(0f, 0f, 5f),
                new ShipSpawnPlacement.ExistingShipFootprint(23f, 0f, 8f) // blocks starboard
            };

            float outX, outZ;
            // Also block port side (x < -15) as island obstruction -> should pick astern (-Z)
            bool ok = ShipSpawnPlacement.TryChooseSpawnPosition(
                0f, 0f, 1f, 0f, 0f, 1f,
                hostRadius: 5f, incomingRadius: 10f,
                existingShips: existing,
                minGapMeters: 8f, baseStepOffset: 18f,
                isWaterClear: (cx, cz, rad) => !(cx < -15f && Math.Abs(cz) < 10f),
                out outX, out outZ);
            Assert(ok, "Should pick clear astern water");
            Assert(Math.Abs(outX) < 0.01f && outZ <= -22.99f, "Should avoid occupied starboard and obstructed port");

            // When all water checks fail, still returns a ship-clear fallback
            bool fbOk = ShipSpawnPlacement.TryChooseSpawnPosition(
                0f, 0f, 1f, 0f, 0f, 1f,
                hostRadius: 5f, incomingRadius: 10f,
                existingShips: existing,
                minGapMeters: 8f, baseStepOffset: 18f,
                isWaterClear: (cx, cz, rad) => false,
                out outX, out outZ);
            Assert(fbOk, "Fallback returns first ship-clear spot");
            Assert(outX < -20f, "Fallback should pick ship-clear port side");
        }

        private static void TestMrNetShipTableMetaRoundTripAndLegacyCompat()
        {
            List<MrNetCodec.ShipTableEntry> src = new List<MrNetCodec.ShipTableEntry>
            {
                new MrNetCodec.ShipTableEntry
                {
                    ShipId = 3, OwnerSteamId = 12345uL, FactionId = 1,
                    PosX = 10f, PosY = 0f, PosZ = -5f, RotY = 180f, Anchored = true,
                    BlueprintId = "bp_a,b;c|d%e", ShipName = "远洋舰,1;2|3%4"
                }
            };
            string pkt = MrNetCodec.EncodeShipTable(src);
            int first = pkt.IndexOf('|');
            int second = pkt.IndexOf('|', first + 1);
            List<MrNetCodec.ShipTableEntry> dec;
            Assert(MrNetCodec.TryDecodeShipTable(pkt.Substring(second + 1), out dec), "Decode meta ship table");
            Assert(dec.Count == 1 && dec[0].BlueprintId == "bp_a,b;c|d%e", "BlueprintId escaped round-trip");
            Assert(dec[0].ShipName == "远洋舰,1;2|3%4", "ShipName escaped round-trip");

            // Legacy 8-field row remains valid
            List<MrNetCodec.ShipTableEntry> legacy;
            Assert(MrNetCodec.TryDecodeShipTable("2,999,1,1,2,3,45,0", out legacy), "Legacy 8-field decodes");
            Assert(legacy.Count == 1 && legacy[0].ShipId == 2 && legacy[0].BlueprintId == string.Empty && legacy[0].ShipName == string.Empty, "Legacy metadata defaults empty");
        }
    }
}
