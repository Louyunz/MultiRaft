using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.Factory;
using UnityEngine;

namespace MultiRaftCore.Persistence
{
    /// <summary>
    /// Reads/writes &lt;sanitizedWorldName&gt;.multiraft sidecar files alongside vanilla Raft saves
    /// (both *-Latest backup directory and world root directory).
    /// </summary>
    public static class SidecarStorage
    {
        public static void SaveCurrentWorld()
        {
            try
            {
                string safeName = GetSafeWorldName(SaveAndLoad.CurrentGameFileName);
                string worldDir = GetWorldDirectory(safeName);
                if (string.IsNullOrEmpty(worldDir))
                {
                    return;
                }

                SidecarWorldData data = new SidecarWorldData();
                List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
                for (int i = 0; i < guests.Count; i++)
                {
                    ShipInstance s = guests[i];
                    Vector3 pos = s.Position;
                    data.Ships.Add(new SidecarShipRecord
                    {
                        ShipId = s.ShipId,
                        OwnerSteamId = s.OwnerSteamId,
                        FactionId = s.FactionId,
                        PosX = pos.x,
                        PosY = pos.y,
                        PosZ = pos.z,
                        RotY = s.RotationY,
                        Anchored = s.IsAnchored
                    });
                }

                List<KeyValuePair<uint, ushort>> guestBlocks = ShipRegistry.SnapshotGuestBlocks();
                for (int i = 0; i < guestBlocks.Count; i++)
                {
                    data.GuestBlocks.Add(new SidecarBlockRecord
                    {
                        BlockObjectIndex = guestBlocks[i].Key,
                        ShipId = guestBlocks[i].Value
                    });
                }

                List<KeyValuePair<ulong, ushort>> guestPlayers = ShipRegistry.SnapshotGuestPlayers();
                for (int i = 0; i < guestPlayers.Count; i++)
                {
                    data.Players.Add(new SidecarPlayerRecord
                    {
                        SteamId = guestPlayers[i].Key,
                        ShipId = guestPlayers[i].Value
                    });
                }

                List<ShipInstance> allShips = ShipRegistry.GetAllShipsSnapshot();
                for (int i = 0; i < allShips.Count; i++)
                {
                    ShipInstance s = allShips[i];
                    if (s == null) continue;
                    if (!string.IsNullOrEmpty(s.BlueprintId) || !string.IsNullOrEmpty(s.ShipName))
                    {
                        data.Beacons.Add(new SidecarBeaconRecord
                        {
                            ShipId = s.ShipId,
                            BlueprintId = s.BlueprintId,
                            ShipName = s.ShipName
                        });
                    }
                }

                string fileName = safeName + ".multiraft";
                string text = SidecarSerializer.Serialize(data);

                string latestDir = FindLatestBackupDirectory(worldDir);
                if (!string.IsNullOrEmpty(latestDir) && Directory.Exists(latestDir))
                {
                    File.WriteAllText(Path.Combine(latestDir, fileName), text, Encoding.UTF8);
                }
                if (Directory.Exists(worldDir))
                {
                    File.WriteAllText(Path.Combine(worldDir, fileName), text, Encoding.UTF8);
                }

                ModLog.Info($"[Sidecar] Saved {data.Ships.Count} guest ships, {data.GuestBlocks.Count} guest blocks for world '{safeName}'.");

                if (Raft_Network.IsHost && (MultiRaftConfig.AutoSaveBeaconShips == null || MultiRaftConfig.AutoSaveBeaconShips.Value))
                {
                    CrossWorldTransferService.AutoSaveLocalBeaconShips();
                }
            }
            catch (Exception ex)
            {
                ModLog.Warning("[Sidecar] Failed to save sidecar: " + ex);
            }
        }

        public static void PrepareWorldRestore(RGD_Game game)
        {
            if (game == null || string.IsNullOrEmpty(game.name))
            {
                return;
            }

            try
            {
                string safeName = GetSafeWorldName(game.name);
                string sidecarPath = ResolveSidecarPathForLoad(safeName);
                if (string.IsNullOrEmpty(sidecarPath) || !File.Exists(sidecarPath))
                {
                    return;
                }

                string content = File.ReadAllText(sidecarPath, Encoding.UTF8);
                SidecarWorldData data = SidecarSerializer.Deserialize(content);

                for (int i = 0; i < data.GuestBlocks.Count; i++)
                {
                    ShipRegistry.RegisterBlockShip(data.GuestBlocks[i].BlockObjectIndex, data.GuestBlocks[i].ShipId);
                }
                for (int i = 0; i < data.Players.Count; i++)
                {
                    ShipRegistry.SetPlayerShip(data.Players[i].SteamId, data.Players[i].ShipId);
                }

                for (int i = 0; i < data.Ships.Count; i++)
                {
                    SidecarShipRecord sr = data.Ships[i];
                    ShipInstance ship = ShipFactory.CreateGuestShip(
                        sr.ShipId,
                        new Vector3(sr.PosX, sr.PosY, sr.PosZ),
                        sr.RotY,
                        sr.OwnerSteamId,
                        sr.FactionId,
                        spawnStarter4x4: false,
                        broadcastToNetwork: false);
                    if (ship != null)
                    {
                        ship.InitialAnchoredState = sr.Anchored;
                    }
                }

                for (int i = 0; i < data.Beacons.Count; i++)
                {
                    SidecarBeaconRecord br = data.Beacons[i];
                    ShipInstance ship = br.ShipId == 0 ? ShipRegistry.EnsureHostShip() : ShipRegistry.GetShip(br.ShipId);
                    if (ship != null)
                    {
                        ship.BlueprintId = br.BlueprintId;
                        ship.ShipName = br.ShipName;
                    }
                }

                ModLog.Info($"[Sidecar] Prepared restore for '{safeName}': {data.Ships.Count} guest ships, {data.GuestBlocks.Count} guest blocks.");
            }
            catch (Exception ex)
            {
                ModLog.Warning("[Sidecar] Failed to prepare restore: " + ex);
            }
        }

        public static void FinalizeWorldRestore()
        {
            List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
            for (int i = 0; i < guests.Count; i++)
            {
                ShipInstance ship = guests[i];
                using (ShipScope.Enter(ship))
                {
                    if (ship.RaftBounds != null)
                    {
                        ship.RaftBounds.Initialize();
                    }
                    if (ship.CollisionManager != null)
                    {
                        ship.CollisionManager.Initialize();
                    }
                }
            }
        }

        private static string GetSafeWorldName(string rawName)
        {
            if (string.IsNullOrEmpty(rawName))
            {
                return null;
            }
            return SaveAndLoad.SanitizeFileName(rawName.TrimEnd());
        }

        private static string GetWorldDirectory(string safeName)
        {
            if (string.IsNullOrEmpty(SaveAndLoad.WorldPath) || string.IsNullOrEmpty(safeName))
            {
                return null;
            }
            return Path.Combine(SaveAndLoad.WorldPath, safeName);
        }

        private static string FindLatestBackupDirectory(string worldDir)
        {
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir))
            {
                return null;
            }
            string[] dirs = Directory.GetDirectories(worldDir);
            string latest = null;
            DateTime latestWrite = DateTime.MinValue;
            for (int i = 0; i < dirs.Length; i++)
            {
                if (dirs[i].EndsWith("-Latest", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime wt = Directory.GetLastWriteTimeUtc(dirs[i]);
                    if (latest == null || wt > latestWrite)
                    {
                        latest = dirs[i];
                        latestWrite = wt;
                    }
                }
            }
            return latest;
        }

        private static string ResolveSidecarPathForLoad(string safeName)
        {
            string worldDir = GetWorldDirectory(safeName);
            if (string.IsNullOrEmpty(worldDir))
            {
                return null;
            }
            string fileName = safeName + ".multiraft";

            string latestDir = FindLatestBackupDirectory(worldDir);
            if (!string.IsNullOrEmpty(latestDir))
            {
                string inLatest = Path.Combine(latestDir, fileName);
                if (File.Exists(inLatest))
                {
                    return inLatest;
                }
            }

            string inRoot = Path.Combine(worldDir, fileName);
            return File.Exists(inRoot) ? inRoot : null;
        }
    }
}
