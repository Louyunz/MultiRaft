using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Formatters.Binary;
using MultiRaftCore.Core;
using MultiRaftCore.Factory;
using MultiRaftCore.Items;
using MultiRaftCore.Networking;
using Steamworks;
using UnityEngine;

namespace MultiRaftCore.CrossWorld
{
    /// <summary>
    /// M4 Cross-World Ship Transfer Service:
    /// captures beacon-equipped ships into .mrship blueprints, summons them into other worlds
    /// (locally on host or via paced MRNET chunk upload from clients) using vanilla CreateBlock
    /// with fresh conflict-free ObjectIndex allocation, and brings ships home safely.
    /// </summary>
    public static class CrossWorldTransferService
    {
        private const int CreateBlockBatchSize = 200;
        private static bool _initialized;
        private static readonly Dictionary<ulong, float> _pendingDisconnectDespawns = new Dictionary<ulong, float>();

        public static string LastStatusMessage { get; internal set; } = "就绪";

        /// <summary>
        /// Extension hook for companion mods (e.g. IndustrialRaft) to attach ship-scoped snapshot text when exporting.
        /// </summary>
        public static event Action<ShipInstance, Dictionary<string, string>> OnExportShipSnapshot;

        /// <summary>
        /// Reflection-friendly export hook using only BCL + Unity types (zero hard dependency for companion mods).
        /// </summary>
        public static event Action<ushort, Transform, Dictionary<string, string>> OnExportShipSnapshotCompat;

        /// <summary>
        /// Extension hook for companion mods to restore ship-scoped snapshots using oldObjectIndex -> newObjectIndex remap.
        /// </summary>
        public static event Action<ShipInstance, IReadOnlyDictionary<uint, uint>, IReadOnlyDictionary<string, string>> OnImportShipSnapshot;

        /// <summary>
        /// Reflection-friendly import hook using only BCL + Unity types (zero hard dependency for companion mods).
        /// </summary>
        public static event Action<ushort, Transform, Dictionary<uint, uint>, Dictionary<string, string>> OnImportShipSnapshotCompat;

        /// <summary>
        /// Fired when local blueprint files on disk change (save/home-sync/delete) so UI can refresh.
        /// </summary>
        public static event Action OnBlueprintLibraryChanged;

        /// <summary>
        /// Fired on clients when a remote summon request succeeds with the spawned guest shipId.
        /// </summary>
        public static event Action<ushort, string> OnClientSummonSucceeded;

        /// <summary>
        /// Fired on clients when a remote summon request fails.
        /// </summary>
        public static event Action<string> OnClientSummonFailed;

        public static void Initialize()
        {
            if (_initialized)
            {
                return;
            }
            _initialized = true;
            MrNetTransport.OnBlueprintReceived += HandleBlueprintReceived;
            MrNetTransport.OnBlueprintResult += HandleBlueprintResult;
            MrNetTransport.OnHomeRequestReceived += HandleHomeRequestOnHost;
        }

        public static void ResetSession()
        {
            _pendingDisconnectDespawns.Clear();
        }

        public static void NotifyClientDisconnected(ulong userId)
        {
            if (!Raft_Network.IsHost || userId == 0uL)
            {
                return;
            }
            if (MultiRaftConfig.DespawnGuestShipsOnDisconnect != null && !MultiRaftConfig.DespawnGuestShipsOnDisconnect.Value)
            {
                return;
            }

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ulong hostId = net != null ? net.LocalSteamID.Id : 0uL;
            if (userId == hostId)
            {
                return;
            }

            List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
            bool ownsAny = false;
            for (int i = 0; i < guests.Count; i++)
            {
                if (guests[i] != null && guests[i].OwnerSteamId == userId)
                {
                    ownsAny = true;
                    break;
                }
            }
            if (!ownsAny)
            {
                return;
            }

            float grace = MultiRaftConfig.DisconnectDespawnGraceSeconds != null
                ? Mathf.Max(0f, MultiRaftConfig.DisconnectDespawnGraceSeconds.Value)
                : 15f;
            _pendingDisconnectDespawns[userId] = grace;
            ModLog.Info($"[CrossWorld] Client {userId} disconnected; scheduling guest ship despawn in {grace:F0}s.");
        }

        public static void NotifyClientConnected(ulong userId)
        {
            if (userId == 0uL)
            {
                return;
            }
            if (_pendingDisconnectDespawns.Remove(userId))
            {
                ModLog.Info($"[CrossWorld] Client {userId} reconnected; cancelled pending guest ship despawn.");
            }
        }

        public static void TickHostCleanup(float dt)
        {
            if (!Raft_Network.IsHost || Raft_Network.InMenuScene || _pendingDisconnectDespawns.Count == 0 || dt <= 0f)
            {
                return;
            }

            List<ulong> keys = new List<ulong>(_pendingDisconnectDespawns.Keys);
            List<ulong> expired = null;
            for (int i = 0; i < keys.Count; i++)
            {
                ulong uid = keys[i];
                float remaining = _pendingDisconnectDespawns[uid] - dt;
                if (remaining <= 0f)
                {
                    if (expired == null) expired = new List<ulong>();
                    expired.Add(uid);
                }
                else
                {
                    _pendingDisconnectDespawns[uid] = remaining;
                }
            }

            if (expired == null)
            {
                return;
            }

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            for (int i = 0; i < expired.Count; i++)
            {
                ulong uid = expired[i];
                _pendingDisconnectDespawns.Remove(uid);

                bool stillOnline = false;
                if (net != null && net.remoteUsers != null)
                {
                    foreach (KeyValuePair<Network_UserId, Network_Player> kv in net.remoteUsers)
                    {
                        if (kv.Key.Id == uid)
                        {
                            stillOnline = true;
                            break;
                        }
                    }
                }
                if (stillOnline)
                {
                    continue;
                }

                List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
                int removedCount = 0;
                for (int j = 0; j < guests.Count; j++)
                {
                    ShipInstance g = guests[j];
                    if (g != null && g.OwnerSteamId == uid)
                    {
                        ushort gid = g.ShipId;
                        ShipFactory.DestroyGuestShip(gid);
                        MrNetTransport.BroadcastShipDespawn(gid);
                        removedCount++;
                    }
                }
                if (removedCount > 0)
                {
                    ModLog.Info($"[CrossWorld] Auto-despawned {removedCount} abandoned guest ship(s) for offline client {uid}.");
                }
            }
        }

        public static void OnPlanarBeaconPlaced(ShipInstance ship)
        {
            if (ship == null)
            {
                return;
            }
            if (Raft_Network.IsHost)
            {
                string msg;
                if (SaveLocalShipBlueprint(ship.ShipId, ship.ShipName, out msg))
                {
                    LastStatusMessage = "位面信标已部署：" + msg;
                }
            }
            else
            {
                LastStatusMessage = $"位面信标已部署于船 #{ship.ShipId}，按 E 可打开跨世界船坞。";
            }
        }

        public static void AutoSaveLocalBeaconShips(bool onlyDirty = false)
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ulong localId = net != null ? net.LocalSteamID.Id : 0uL;

            List<ShipInstance> ships = ShipRegistry.GetAllShipsSnapshot();
            for (int i = 0; i < ships.Count; i++)
            {
                ShipInstance s = ships[i];
                if (s == null) continue;
                bool ownedByLocal = s.IsHostShip || s.OwnerSteamId == 0uL || s.OwnerSteamId == localId;
                if (!ownedByLocal) continue;
                if (onlyDirty && !s.IsBlueprintDirty) continue;
                if (!PlanarBeaconNode.HasBeaconOnShip(s.ShipId)) continue;

                string status;
                if (!SaveLocalShipBlueprint(s.ShipId, s.ShipName, out status))
                {
                    ModLog.Warning($"[CrossWorld] Auto-save skipped for ship #{s.ShipId}: {status}");
                }
            }
        }

        public static bool SaveLocalShipBlueprint(ushort shipId, string customName, out string statusMsg)
        {
            ShipInstance ship = ShipRegistry.GetShip(shipId);
            ShipBlueprintData bp;
            string err;
            if (!CaptureShipBlueprint(ship, customName, requireBeacon: true, out bp, out err))
            {
                statusMsg = err;
                LastStatusMessage = statusMsg;
                return false;
            }

            try
            {
                ShipBlueprintStorage.SaveBlueprint(bp);
                if (ship != null)
                {
                    ship.IsBlueprintDirty = false;
                }
                statusMsg = $"已保存船只档案「{bp.Meta.ShipName}」({bp.Meta.BlockCount} 方块)";
                LastStatusMessage = statusMsg;
                VoyageManager.NotifyShipSaved(bp.Meta.ShipName, false);
                OnBlueprintLibraryChanged?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                statusMsg = "保存蓝图失败：" + ex.Message;
                LastStatusMessage = statusMsg;
                ModLog.Warning("[CrossWorld] " + statusMsg);
                return false;
            }
        }

        public static bool CaptureShipBlueprint(
            ShipInstance ship,
            string customName,
            bool requireBeacon,
            out ShipBlueprintData blueprint,
            out string error)
        {
            blueprint = null;
            error = null;

            if (ship == null || ship.LockedPivot == null)
            {
                error = "未找到目标船只。";
                return false;
            }

            if (requireBeacon && !PlanarBeaconNode.HasBeaconOnShip(ship.ShipId))
            {
                error = "该船未放置位面信标，请先合成并放置位面信标。";
                return false;
            }

            if (string.IsNullOrEmpty(ship.BlueprintId))
            {
                ship.BlueprintId = ShipBlueprintCodec.SanitizeId(Guid.NewGuid().ToString("N").Substring(0, 12));
            }
            if (!string.IsNullOrEmpty(customName))
            {
                ship.ShipName = customName.Trim();
            }
            if (string.IsNullOrEmpty(ship.ShipName))
            {
                string worldFallback = string.IsNullOrEmpty(SaveAndLoad.CurrentGameFileName)
                    ? "Raft"
                    : SaveAndLoad.CurrentGameFileName.Trim();
                ship.ShipName = ship.IsHostShip ? $"{worldFallback}-主舰" : $"{worldFallback}-舰{ship.ShipId}";
            }

            List<RGD> collected = new List<RGD>();
            MonoBehaviour_ID[] behaviours = ship.LockedPivot.GetComponentsInChildren<MonoBehaviour_ID>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour_ID mb = behaviours[i];
                if (mb == null) continue;
                try
                {
                    RGD single = mb.Serialize_Save();
                    if (single != null)
                    {
                        collected.Add(single);
                        continue;
                    }
                    List<RGD> multi = mb.Serialize_SaveMultiple();
                    if (multi != null && multi.Count > 0)
                    {
                        collected.AddRange(multi);
                    }
                }
                catch (Exception ex)
                {
                    ModLog.Warning($"[CrossWorld] Serialize_Save failed on '{mb.name}': {ex.Message}");
                }
            }

            // Deduplicate RGD_Block by BlockObjectIndex, preferring more derived subclasses.
            Dictionary<uint, RGD_Block> blocksByObjIdx = new Dictionary<uint, RGD_Block>();
            List<RGD_TextWriterObject> textWriters = new List<RGD_TextWriterObject>();
            List<RGD_Block> zeroIndexBlocks = new List<RGD_Block>();

            for (int i = 0; i < collected.Count; i++)
            {
                RGD item = collected[i];
                if (item == null) continue;

                RGD_Block rb = item as RGD_Block;
                if (rb != null)
                {
                    RGD_AnchorStationary anchor = rb as RGD_AnchorStationary;
                    if (anchor != null)
                    {
                        anchor.anchorAtTop = true;
                        anchor.atBottom = false;
                    }

                    if (rb.BlockObjectIndex == 0u)
                    {
                        zeroIndexBlocks.Add(rb);
                        continue;
                    }

                    RGD_Block existing;
                    if (!blocksByObjIdx.TryGetValue(rb.BlockObjectIndex, out existing))
                    {
                        blocksByObjIdx[rb.BlockObjectIndex] = rb;
                    }
                    else if (IsMoreDerived(rb.GetType(), existing.GetType()))
                    {
                        blocksByObjIdx[rb.BlockObjectIndex] = rb;
                    }
                    continue;
                }

                RGD_TextWriterObject tw = item as RGD_TextWriterObject;
                if (tw != null)
                {
                    textWriters.Add(tw);
                }
            }

            List<RGD> finalRecords = new List<RGD>(blocksByObjIdx.Count + zeroIndexBlocks.Count + textWriters.Count);
            int foundationCount = 0;
            int storageCount = 0;

            foreach (KeyValuePair<uint, RGD_Block> kv in blocksByObjIdx)
            {
                RGD_Block b = kv.Value;
                finalRecords.Add(b);
                Item_Base itemDef = ItemManager.GetItemByIndex(b.BlockIndex);
                if (itemDef != null && itemDef.UniqueName != null && itemDef.UniqueName.Contains("Foundation"))
                {
                    foundationCount++;
                }
                if (b is RGD_Storage)
                {
                    storageCount++;
                }
            }
            for (int i = 0; i < zeroIndexBlocks.Count; i++)
            {
                RGD_Block b = zeroIndexBlocks[i];
                finalRecords.Add(b);
                Item_Base itemDef = ItemManager.GetItemByIndex(b.BlockIndex);
                if (itemDef != null && itemDef.UniqueName != null && itemDef.UniqueName.Contains("Foundation"))
                {
                    foundationCount++;
                }
                if (b is RGD_Storage)
                {
                    storageCount++;
                }
            }
            for (int i = 0; i < textWriters.Count; i++)
            {
                finalRecords.Add(textWriters[i]);
            }

            finalRecords = finalRecords.OrderBy(r => r.SortingOrder).ToList();

            byte[] rgdPayload;
            using (MemoryStream ms = new MemoryStream())
            {
                BinaryFormatter bf = new BinaryFormatter();
                bf.Serialize(ms, finalRecords);
                rgdPayload = ms.ToArray();
            }

            Dictionary<string, string> modSnapshots = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                OnExportShipSnapshot?.Invoke(ship, modSnapshots);
            }
            catch (Exception ex)
            {
                ModLog.Warning("[CrossWorld] OnExportShipSnapshot listener error: " + ex.Message);
            }
            try
            {
                OnExportShipSnapshotCompat?.Invoke(ship.ShipId, ship.LockedPivot, modSnapshots);
            }
            catch (Exception ex)
            {
                ModLog.Warning("[CrossWorld] OnExportShipSnapshotCompat listener error: " + ex.Message);
            }

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ulong ownerId = ship.OwnerSteamId != 0uL
                ? ship.OwnerSteamId
                : (net != null ? net.LocalSteamID.Id : 0uL);

            blueprint = new ShipBlueprintData
            {
                Meta = new ShipBlueprintMeta
                {
                    Version = ShipBlueprintCodec.CurrentVersion,
                    BlueprintId = ship.BlueprintId,
                    ShipName = ship.ShipName,
                    SourceWorldName = string.IsNullOrEmpty(SaveAndLoad.CurrentGameFileName) ? "Unknown" : SaveAndLoad.CurrentGameFileName.Trim(),
                    OwnerSteamId = ownerId,
                    SavedUtcTicks = DateTime.UtcNow.Ticks,
                    BlockCount = blocksByObjIdx.Count + zeroIndexBlocks.Count,
                    FoundationCount = foundationCount,
                    StorageCount = storageCount,
                    HasPlanarBeacon = PlanarBeaconNode.HasBeaconOnShip(ship.ShipId)
                },
                RgdPayload = rgdPayload,
                ModSnapshots = modSnapshots
            };

            return true;
        }

        public static bool SummonBlueprint(string blueprintId, bool replaceExistingOwnShip, out string statusMsg)
        {
            byte[] rawBytes;
            ShipBlueprintData data;
            if (!ShipBlueprintStorage.TryLoadBlueprint(blueprintId, out rawBytes, out data))
            {
                statusMsg = "读取本地船只档案失败。";
                LastStatusMessage = statusMsg;
                return false;
            }

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ulong localId = net != null ? net.LocalSteamID.Id : 0uL;

            if (Raft_Network.IsHost)
            {
                ushort spawnedId;
                bool ok = MaterializeBlueprintOnHost(rawBytes, localId, replaceExistingOwnShip, out spawnedId, out statusMsg);
                LastStatusMessage = statusMsg;
                return ok;
            }
            else
            {
                if (!Raft_Network.WorldHasBeenRecieved)
                {
                    statusMsg = "世界尚未加载完成，请稍后再试。";
                    LastStatusMessage = statusMsg;
                    return false;
                }
                string reqId = Guid.NewGuid().ToString("N").Substring(0, 8);
                string transferId = $"SUMMON:{reqId}:{(replaceExistingOwnShip ? 1 : 0)}";
                MrNetTransport.QueueBlueprintToHost(transferId, rawBytes);
                statusMsg = $"正在向房主上传船只「{data.Meta.ShipName}」({rawBytes.Length / 1024f:F1} KB)...";
                LastStatusMessage = statusMsg;
                return true;
            }
        }

        public static bool MaterializeBlueprintOnHost(
            byte[] rawBytes,
            ulong ownerSteamId,
            bool replaceExistingOwnShip,
            out ushort spawnedShipId,
            out string statusMsg)
        {
            spawnedShipId = 0;

            if (!Raft_Network.IsHost)
            {
                statusMsg = "仅房主可生成船只。";
                return false;
            }

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ulong hostId = net != null ? net.LocalSteamID.Id : 0uL;
            bool isClientImport = ownerSteamId != 0uL && ownerSteamId != hostId;

            if (isClientImport && MultiRaftConfig.AllowClientShipImport != null && !MultiRaftConfig.AllowClientShipImport.Value)
            {
                statusMsg = "房主已禁止客机跨世界导入船只。";
                return false;
            }

            ShipBlueprintData data;
            if (!ShipBlueprintCodec.TryDecode(rawBytes, out data))
            {
                statusMsg = "蓝图数据损坏或版本不兼容。";
                return false;
            }

            int maxBlocks = MultiRaftConfig.MaxBlueprintBlocks != null ? MultiRaftConfig.MaxBlueprintBlocks.Value : 1500;
            if (maxBlocks > 0 && data.Meta.BlockCount > maxBlocks)
            {
                statusMsg = $"船只方块数 ({data.Meta.BlockCount}) 超过房主上限 ({maxBlocks})。";
                return false;
            }

            List<ShipInstance> existingGuests = ShipRegistry.GetGuestShipsSnapshot();
            List<ShipInstance> ownedGuests = existingGuests.FindAll(s => s.OwnerSteamId == ownerSteamId && ownerSteamId != 0uL);
            int maxPerPlayer = MultiRaftConfig.MaxGuestShipsPerPlayer != null ? MultiRaftConfig.MaxGuestShipsPerPlayer.Value : 1;

            if (replaceExistingOwnShip && ownedGuests.Count > 0)
            {
                for (int i = 0; i < ownedGuests.Count; i++)
                {
                    ushort oldId = ownedGuests[i].ShipId;
                    ShipFactory.DestroyGuestShip(oldId);
                    MrNetTransport.BroadcastShipDespawn(oldId);
                }
                ownedGuests.Clear();
            }
            else if (maxPerPlayer > 0 && ownedGuests.Count >= maxPerPlayer)
            {
                statusMsg = $"每位玩家最多同时召唤 {maxPerPlayer} 艘客船（请先勾选“替换”或收回旧船）。";
                return false;
            }

            List<RGD> records;
            try
            {
                using (MemoryStream ms = new MemoryStream(data.RgdPayload, writable: false))
                {
                    BinaryFormatter bf = new BinaryFormatter();
                    records = bf.Deserialize(ms) as List<RGD>;
                }
            }
            catch (Exception ex)
            {
                statusMsg = "反序列化方块存档失败：" + ex.Message;
                return false;
            }

            if (records == null || records.Count == 0)
            {
                statusMsg = "蓝图中不包含任何方块。";
                return false;
            }

            Network_Player localPlayer = net != null ? net.GetLocalPlayer() : null;
            if (localPlayer == null || localPlayer.BlockCreator == null)
            {
                statusMsg = "BlockCreator 未就绪，无法重建船只。";
                return false;
            }

            ShipInstance hostShip = ShipRegistry.EnsureHostShip();
            Vector3 hostPos = hostShip != null ? hostShip.Position : Vector3.zero;
            Vector3 hostRight = hostShip != null && hostShip.Raft != null ? hostShip.Raft.transform.right : Vector3.right;
            Vector3 hostFwd = hostShip != null && hostShip.Raft != null ? hostShip.Raft.transform.forward : Vector3.forward;
            float hostRotY = hostShip != null ? hostShip.RotationY : 0f;
            float stepOffset = MultiRaftConfig.DefaultSpawnOffsetMeters != null ? MultiRaftConfig.DefaultSpawnOffsetMeters.Value : 18f;

            // Compute incoming blueprint XZ footprint from actual block extents.
            List<float> bpXs = new List<float>(records.Count);
            List<float> bpZs = new List<float>(records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                RGD_Block rb = records[i] as RGD_Block;
                if (rb != null)
                {
                    bpXs.Add(rb.LocalBlockPosition.x);
                    bpZs.Add(rb.LocalBlockPosition.z);
                }
            }
            ShipSpawnPlacement.FootprintXZ incomingFp = ShipSpawnPlacement.ComputeBlueprintFootprint(bpXs, bpZs);

            // Compute existing ships' bounding radii so wide hulls never overlap on spawn.
            List<ShipInstance> allShips = ShipRegistry.GetAllShipsSnapshot();
            List<ShipSpawnPlacement.ExistingShipFootprint> existingFootprints =
                new List<ShipSpawnPlacement.ExistingShipFootprint>(allShips.Count);
            float hostRadius = 4.5f;
            for (int i = 0; i < allShips.Count; i++)
            {
                ShipInstance es = allShips[i];
                if (es == null) continue;
                float r = EstimateShipRadiusXZ(es);
                if (es.IsHostShip)
                {
                    hostRadius = r;
                }
                Vector3 ep = es.Position;
                existingFootprints.Add(new ShipSpawnPlacement.ExistingShipFootprint(ep.x, ep.z, r));
            }

            float spawnX, spawnZ;
            int obsMask = LayerMasks.MASK_Obstruction.value;
            ShipSpawnPlacement.TryChooseSpawnPosition(
                hostPos.x, hostPos.z,
                hostRight.x, hostRight.z,
                hostFwd.x, hostFwd.z,
                hostRadius,
                incomingFp.Radius,
                existingFootprints,
                minGapMeters: 8.0f,
                baseStepOffset: stepOffset,
                isWaterClear: (cx, cz, rad) =>
                    !Physics.CheckSphere(new Vector3(cx, 1.0f, cz), Mathf.Min(rad, 45f), obsMask, QueryTriggerInteraction.Ignore),
                out spawnX,
                out spawnZ);
            Vector3 spawnPos = new Vector3(spawnX, hostPos.y, spawnZ);
            ModLog.Info($"[CrossWorld] Spawn placement for '{data.Meta.ShipName}': radius={incomingFp.Radius:F1}m, hostR={hostRadius:F1}m, pos=({spawnX:F1}, {spawnZ:F1}).");

            ushort newShipId = ShipRegistry.AllocateShipId();
            ShipInstance newShip = ShipFactory.CreateGuestShip(
                newShipId, spawnPos, hostRotY, ownerSteamId, factionId: 1,
                spawnStarter4x4: false, broadcastToNetwork: false);
            if (newShip == null)
            {
                statusMsg = "克隆客船物理实体失败。";
                return false;
            }

            newShip.BlueprintId = data.Meta.BlueprintId;
            newShip.ShipName = data.Meta.ShipName;

            Dictionary<uint, uint> oldToNew = new Dictionary<uint, uint>();
            List<Block> createdBlocks = new List<Block>();
            List<RGD_TextWriterObject> textWriters = new List<RGD_TextWriterObject>();
            BlockCreator bc = localPlayer.BlockCreator;

            int builtCount = 0;
            using (ShipScope.Enter(newShip))
            {
                ShipRegistry.PushPendingShipId(newShip.ShipId);
                try
                {
                    records = records.OrderBy(r => r != null ? (int)r.SortingOrder : int.MaxValue).ToList();
                    for (int i = 0; i < records.Count; i++)
                    {
                        RGD rec = records[i];
                        if (rec == null) continue;

                        RGD_TextWriterObject tw = rec as RGD_TextWriterObject;
                        if (tw != null)
                        {
                            textWriters.Add(tw);
                            continue;
                        }

                        RGD_Block rb = rec as RGD_Block;
                        if (rb == null) continue;

                        try
                        {
                            bool corrected = false;
                            int fixedIdx = OutdatedObjectFixer.GetFixedObjectUniqueIndex(rb.BlockIndex, ref corrected);
                            Item_Base itemDef = ItemManager.GetItemByIndex(fixedIdx);
                            if (itemDef == null)
                            {
                                continue;
                            }

                            Block created = bc.CreateBlock(
                                itemDef,
                                rb.LocalBlockPosition,
                                rb.LocalBlockRotation,
                                rb.DPSType,
                                -1,
                                replicating: true,
                                0u,
                                0u,
                                0u);
                            if (created == null)
                            {
                                continue;
                            }

                            if (rb.BlockObjectIndex != 0u)
                            {
                                oldToNew[rb.BlockObjectIndex] = created.ObjectIndex;
                            }
                            ShipRegistry.RegisterBlockShip(created.ObjectIndex, newShip.ShipId);
                            createdBlocks.Add(created);
                            builtCount++;

                            rb.RestoreBlock(created);
                            RestoreBlockSubclass(rb, created, localPlayer.PlantManager);
                        }
                        catch (Exception ex)
                        {
                            ModLog.Warning($"[CrossWorld] Failed restoring block idx={rb.BlockIndex}: {ex.Message}");
                        }
                    }

                    // Restore TextWriterObjects (signs/labels) using remapped ObjectIndex.
                    for (int i = 0; i < textWriters.Count; i++)
                    {
                        RGD_TextWriterObject tw = textWriters[i];
                        try
                        {
                            uint mappedIdx;
                            if (oldToNew.TryGetValue(tw.connectedObjectIndex, out mappedIdx))
                            {
                                tw.connectedObjectIndex = mappedIdx;
                                TextWriterObject target = NetworkIDManager.GetNetworkIDFromObjectIndex<TextWriterObject>(mappedIdx);
                                if (target != null)
                                {
                                    tw.RestoreTextWriterObject(target);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            ModLog.Warning($"[CrossWorld] Failed restoring TextWriterObject: {ex.Message}");
                        }
                    }

                    try
                    {
                        OnImportShipSnapshot?.Invoke(newShip, oldToNew, data.ModSnapshots);
                    }
                    catch (Exception ex)
                    {
                        ModLog.Warning("[CrossWorld] OnImportShipSnapshot listener error: " + ex.Message);
                    }
                    try
                    {
                        OnImportShipSnapshotCompat?.Invoke(newShip.ShipId, newShip.LockedPivot, oldToNew, data.ModSnapshots);
                    }
                    catch (Exception ex)
                    {
                        ModLog.Warning("[CrossWorld] OnImportShipSnapshotCompat listener error: " + ex.Message);
                    }

                    if (newShip.RaftBounds != null)
                    {
                        newShip.RaftBounds.Initialize();
                    }
                    if (newShip.CollisionManager != null)
                    {
                        newShip.CollisionManager.Initialize();
                    }
                    Physics.SyncTransforms();
                }
                finally
                {
                    ShipRegistry.PopPendingShipId();
                }
            }

            // Broadcast new ship & blocks to all connected clients.
            if (net != null && net.PlayerCount > 1)
            {
                MrNetTransport.BroadcastShipTable();
                MrNetTransport.BroadcastIndexMap();

                for (int offset = 0; offset < createdBlocks.Count; offset += CreateBlockBatchSize)
                {
                    int len = Math.Min(CreateBlockBatchSize, createdBlocks.Count - offset);
                    RGD_Block[] batch = new RGD_Block[len];
                    for (int j = 0; j < len; j++)
                    {
                        Block blk = createdBlocks[offset + j];
                        batch[j] = blk.GetBlockCreationData();
                        RGD_AnchorStationary anc = batch[j] as RGD_AnchorStationary;
                        if (anc != null)
                        {
                            anc.anchorAtTop = true;
                            anc.atBottom = false;
                        }
                    }
                    Message_BlockCreator_Create createMsg = new Message_BlockCreator_Create(Messages.BlockCreator_Create, bc, batch);
                    net.RPC(createMsg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                }

                Message_NetworkBehaviour endMsg = new Message_NetworkBehaviour(Messages.BlockCreator_CreateEndMessage, bc);
                net.RPC(endMsg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);

                // Sync storage chest contents for the newly reconstructed ship.
                if (localPlayer.StorageManager != null)
                {
                    Message_Storage_Create storageMsg = new Message_Storage_Create(Messages.StorageManager_Create, localPlayer.StorageManager);
                    storageMsg.rgdInventories.Clear();
                    for (int i = 0; i < createdBlocks.Count; i++)
                    {
                        Storage_Small st = createdBlocks[i] as Storage_Small;
                        if (st != null && st.IsValidSerialization())
                        {
                            Inventory inv = st.GetInventoryReference();
                            if (inv != null)
                            {
                                storageMsg.rgdInventories.Add(new RGD_Storage(RGDType.Block_Storage, st, st.ObjectIndex, inv, false));
                            }
                        }
                    }
                    if (storageMsg.rgdInventories.Count > 0)
                    {
                        net.RPC(storageMsg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                    }
                }
            }

            spawnedShipId = newShipId;
            statusMsg = $"已召唤船只「{newShip.ShipName}」为船 #{newShipId}（重建 {builtCount} 方块）";
            ModLog.Info("[CrossWorld] " + statusMsg);
            return true;
        }

        public static bool BringShipHome(ushort shipId, bool despawnAfterSave, out string statusMsg, bool silent = false)
        {
            bool readOnly = MultiRaftConfig.CompetitiveReadOnlyHome != null && MultiRaftConfig.CompetitiveReadOnlyHome.Value;
            if (Raft_Network.IsHost)
            {
                if (readOnly)
                {
                    if (despawnAfterSave && shipId != 0)
                    {
                        ShipFactory.DestroyGuestShip(shipId);
                        MrNetTransport.BroadcastShipDespawn(shipId);
                        statusMsg = $"竞技只读模式：已收回船 #{shipId}，未覆盖本地档案。";
                        if (!silent) LastStatusMessage = statusMsg;
                        return true;
                    }
                    statusMsg = "当前已开启“竞技只读”，不会覆盖本地档案。";
                    if (!silent) LastStatusMessage = statusMsg;
                    return false;
                }

                ShipInstance ship = ShipRegistry.GetShip(shipId);
                string okMsg;
                if (!SaveLocalShipBlueprint(shipId, ship != null ? ship.ShipName : null, out okMsg))
                {
                    statusMsg = okMsg;
                    return false;
                }

                if (despawnAfterSave && shipId != 0)
                {
                    ShipFactory.DestroyGuestShip(shipId);
                    MrNetTransport.BroadcastShipDespawn(shipId);
                    statusMsg = okMsg + $"，并已收回船 #{shipId}";
                }
                else
                {
                    statusMsg = okMsg;
                }
                if (!silent) LastStatusMessage = statusMsg;
                return true;
            }
            else
            {
                if (shipId == 0)
                {
                    statusMsg = "不能直接带走房主主舰；请在自己的客船上操作。";
                    if (!silent) LastStatusMessage = statusMsg;
                    return false;
                }
                if (readOnly && !despawnAfterSave)
                {
                    statusMsg = "当前已开启“竞技只读”，不会覆盖本地档案。";
                    if (!silent) LastStatusMessage = statusMsg;
                    return false;
                }
                MrNetTransport.SendHomeRequestToHost(shipId, despawnAfterSave, silent);
                statusMsg = despawnAfterSave
                    ? $"已请求房主将船 #{shipId} 回传本地并收回..."
                    : $"已请求房主将船 #{shipId} 回传保存至本地...";
                if (!silent) LastStatusMessage = statusMsg;
                return true;
            }
        }

        private static void HandleBlueprintReceived(Network_UserId remoteId, string transferId, byte[] payload)
        {
            if (string.IsNullOrEmpty(transferId) || payload == null)
            {
                return;
            }

            if (Raft_Network.IsHost && transferId.StartsWith("SUMMON:", StringComparison.Ordinal))
            {
                string[] parts = transferId.Split(':');
                string reqId = parts.Length >= 2 ? parts[1] : "0";
                bool replace = parts.Length >= 3 && parts[2] == "1";

                ushort spawnedId;
                string msg;
                bool ok = MaterializeBlueprintOnHost(payload, remoteId.Id, replace, out spawnedId, out msg);
                LastStatusMessage = msg;
                MrNetTransport.SendBlueprintResult(remoteId, reqId, ok, spawnedId, msg);
                return;
            }

            bool isHome = transferId.StartsWith("HOME:", StringComparison.Ordinal);
            bool isHomeSilent = transferId.StartsWith("HOME_SILENT:", StringComparison.Ordinal);
            if (!Raft_Network.IsHost && (isHome || isHomeSilent))
            {
                if (MultiRaftConfig.CompetitiveReadOnlyHome != null && MultiRaftConfig.CompetitiveReadOnlyHome.Value)
                {
                    if (!isHomeSilent)
                    {
                        LastStatusMessage = "竞技只读模式：已忽略回传蓝图，未覆盖本地档案。";
                    }
                    return;
                }
                string prefix = isHomeSilent ? "HOME_SILENT:" : "HOME:";
                string bpId = transferId.Substring(prefix.Length);
                try
                {
                    ShipBlueprintStorage.SaveRawBlueprint(bpId, payload);
                    ShipBlueprintMeta meta;
                    string name = ShipBlueprintCodec.TryReadMeta(payload, out meta) && !string.IsNullOrEmpty(meta.ShipName)
                        ? meta.ShipName
                        : bpId;
                    VoyageManager.NotifyShipSaved(name, isHomeSilent);
                    List<ShipInstance> localShips = ShipRegistry.GetAllShipsSnapshot();
                    for (int i = 0; i < localShips.Count; i++)
                    {
                        ShipInstance ls = localShips[i];
                        if (ls != null && (ls.BlueprintId == bpId || ls.ShipId == VoyageManager.ActiveVoyageShipId))
                        {
                            ls.IsBlueprintDirty = false;
                        }
                    }
                    if (!isHomeSilent)
                    {
                        LastStatusMessage = $"已将船只「{name}」回写保存至本地跨世界船坞。";
                    }
                    OnBlueprintLibraryChanged?.Invoke();
                }
                catch (Exception ex)
                {
                    LastStatusMessage = "保存回传蓝图失败：" + ex.Message;
                    ModLog.Warning("[CrossWorld] " + LastStatusMessage);
                }
            }
        }

        private static void HandleBlueprintResult(string reqId, bool ok, ushort shipId, string message)
        {
            LastStatusMessage = message;
            ModLog.Info($"[CrossWorld] Blueprint result req={reqId} ok={ok} ship={shipId}: {message}");
            if (reqId != "home")
            {
                if (ok && shipId != 0)
                {
                    OnClientSummonSucceeded?.Invoke(shipId, message);
                }
                else if (!ok)
                {
                    OnClientSummonFailed?.Invoke(message);
                }
            }
        }

        private static void HandleHomeRequestOnHost(Network_UserId remoteId, ushort shipId, bool despawn, bool silent)
        {
            if (!Raft_Network.IsHost || shipId == 0)
            {
                if (!silent) MrNetTransport.SendBlueprintResult(remoteId, "home", false, shipId, "无效的船只编号。");
                return;
            }

            ShipInstance ship = ShipRegistry.GetShip(shipId);
            if (ship == null)
            {
                if (!silent) MrNetTransport.SendBlueprintResult(remoteId, "home", false, shipId, "目标船只不存在。");
                return;
            }

            bool isOwner = ship.OwnerSteamId == remoteId.Id
                || (ship.OwnerSteamId == 0uL && ShipRegistry.GetPlayerShip(remoteId.Id) == shipId);
            if (!isOwner)
            {
                if (!silent) MrNetTransport.SendBlueprintResult(remoteId, "home", false, shipId, "你不是该船的拥有者，无法带走。");
                return;
            }

            ShipBlueprintData bp;
            string err;
            if (!CaptureShipBlueprint(ship, ship.ShipName, requireBeacon: true, out bp, out err))
            {
                if (!silent) MrNetTransport.SendBlueprintResult(remoteId, "home", false, shipId, err);
                return;
            }

            byte[] encoded = ShipBlueprintCodec.Encode(bp);
            string transferPrefix = silent ? "HOME_SILENT:" : "HOME:";
            MrNetTransport.QueueBlueprintToPlayer(remoteId, transferPrefix + bp.Meta.BlueprintId, encoded);

            if (despawn)
            {
                ShipFactory.DestroyGuestShip(shipId);
                MrNetTransport.BroadcastShipDespawn(shipId);
                if (!silent) MrNetTransport.SendBlueprintResult(remoteId, "home", true, shipId, $"已回传船只「{bp.Meta.ShipName}」并从本世界收回。");
            }
            else if (!silent)
            {
                MrNetTransport.SendBlueprintResult(remoteId, "home", true, shipId, $"已将船只「{bp.Meta.ShipName}」回传至你的本地船坞。");
            }
        }

        private static void RestoreBlockSubclass(RGD_Block rgd, Block block, PlantManager plantManager)
        {
            if (rgd == null || block == null)
            {
                return;
            }

            switch (rgd.Type)
            {
                case RGDType.Block_Door:
                {
                    RGD_Door d = rgd as RGD_Door;
                    Door door = block.GetComponent<Door>();
                    if (d != null && door != null) d.Restore(door);
                    break;
                }
                case RGDType.Block_Cropplot:
                {
                    RGD_Cropplot c = rgd as RGD_Cropplot;
                    Cropplot cp = block.GetComponent<Cropplot>();
                    if (c != null && cp != null && plantManager != null) c.RestoreCropplot(cp, plantManager);
                    break;
                }
                case RGDType.Block_CookingStand:
                case RGDType.Block_Electric_CookingStand:
                {
                    RGD_CookingStand cs = rgd as RGD_CookingStand;
                    Block_CookingStand stand = block.GetComponent<Block_CookingStand>();
                    if (cs != null && stand != null) cs.RestoreStand(stand);
                    break;
                }
                case RGDType.Block_Storage:
                {
                    RGD_Storage st = rgd as RGD_Storage;
                    Storage_Small storage = block.GetComponent<Storage_Small>();
                    if (st != null && storage != null) st.RestoreInventory(storage.GetInventoryReference());
                    break;
                }
                case RGDType.Block_ItemCollector:
                {
                    RGD_ItemCollector ic = rgd as RGD_ItemCollector;
                    ItemCollector comp = block.GetComponentInChildren<ItemCollector>();
                    if (ic != null && comp != null) ic.RestoreItemCollector(comp);
                    break;
                }
                case RGDType.Block_Scarecrow:
                {
                    RGD_Scarecrow sc = rgd as RGD_Scarecrow;
                    Scarecrow comp = block.GetComponent<Scarecrow>();
                    if (sc != null && comp != null) sc.RestoreScarecrow(comp);
                    break;
                }
                case RGDType.Block_Brick:
                {
                    RGD_Brick br = rgd as RGD_Brick;
                    Brick_Wet bw = block as Brick_Wet;
                    if (br != null && bw != null) br.RestoreBrick(bw);
                    break;
                }
                case RGDType.Block_BirdsNest:
                {
                    RGD_Birdsnest bn = rgd as RGD_Birdsnest;
                    BirdsNest comp = block.GetComponent<BirdsNest>();
                    if (bn != null && comp != null) bn.RestoreBirdsNest(comp);
                    break;
                }
                case RGDType.Block_ResearchTable:
                {
                    RGD_ResearchTable rt = rgd as RGD_ResearchTable;
                    ResearchTable comp = block.GetComponent<ResearchTable>();
                    if (rt != null && comp != null) rt.RestoreResearchTable(comp);
                    break;
                }
                case RGDType.Block_Sail:
                {
                    RGD_Sail sl = rgd as RGD_Sail;
                    Sail comp = block.GetComponent<Sail>();
                    if (sl != null && comp != null) sl.RestoreSail(comp);
                    break;
                }
                case RGDType.Block_Reciever:
                {
                    RGD_Reciever rv = rgd as RGD_Reciever;
                    Reciever comp = block.GetComponent<Reciever>();
                    if (rv != null && comp != null) comp.Restore(rv);
                    break;
                }
                case RGDType.Block_BioFuelCreator:
                {
                    RGD_Block_BiofuelExtractor bf = rgd as RGD_Block_BiofuelExtractor;
                    Placeable_BiofuelExtractor comp = block.GetComponent<Placeable_BiofuelExtractor>();
                    if (bf != null && comp != null && bf.rgdBioFuelCreator != null) comp.RestoreExtractor(bf.rgdBioFuelCreator);
                    break;
                }
                case RGDType.Block_Recycler:
                {
                    RGD_Block_Recycler rc = rgd as RGD_Block_Recycler;
                    Placeable_RecyclerExtractor comp = block.GetComponent<Placeable_RecyclerExtractor>();
                    if (rc != null && comp != null && rc.rgdRecycler != null) comp.RestoreExtractor(rc.rgdRecycler);
                    break;
                }
                case RGDType.Block_Sprinkler:
                {
                    RGD_Block_Sprinkler sp = rgd as RGD_Block_Sprinkler;
                    Sprinkler comp = block.GetComponentInChildren<Sprinkler>();
                    if (sp != null && comp != null && sp.rgdSprinkler != null) sp.rgdSprinkler.RestoreSprinkler(comp);
                    break;
                }
                case RGDType.Block_Radio:
                {
                    RGD_Block_Radio rd = rgd as RGD_Block_Radio;
                    RadioPlayer comp = block.GetComponentInChildren<RadioPlayer>();
                    if (rd != null && comp != null && rd.rgdRadio != null) comp.RestoreRadio(rd.rgdRadio);
                    break;
                }
                case RGDType.Block_SteeringWheel:
                {
                    RGD_SteeringWheel sw = rgd as RGD_SteeringWheel;
                    SteeringWheel comp = block.GetComponentInChildren<SteeringWheel>();
                    if (sw != null && comp != null) comp.RestoreWheel(sw);
                    break;
                }
                case RGDType.Block_Motor_Wheel:
                {
                    RGD_MotorWheel mw = rgd as RGD_MotorWheel;
                    MotorWheel comp = block.GetComponentInChildren<MotorWheel>();
                    if (mw != null && comp != null) comp.RestoreMotor(mw);
                    break;
                }
                case RGDType.Block_BatteryCharger:
                {
                    RGD_Block_BatteryCharger bc = rgd as RGD_Block_BatteryCharger;
                    BatteryCharger comp = block.GetComponentInChildren<BatteryCharger>();
                    if (bc != null && comp != null && bc.rgdBatteryCharger != null) bc.rgdBatteryCharger.RestoreBatteryCharger(comp);
                    break;
                }
                case RGDType.Block_WindTurbine:
                {
                    RGD_Block_WindTurbine wt = rgd as RGD_Block_WindTurbine;
                    WindTurbine comp = block.GetComponentInChildren<WindTurbine>();
                    if (wt != null && comp != null && wt.rgdWindTurbine != null) wt.rgdWindTurbine.Restore(comp);
                    break;
                }
                case RGDType.ID_TrophyHolder:
                {
                    RGDTrophyHolder th = rgd as RGDTrophyHolder;
                    TrophyHolder comp = block.GetComponentInChildren<TrophyHolder>();
                    if (th != null && comp != null) th.RestoreTrophyHolder(comp);
                    break;
                }
                case RGDType.Block_BeeHive:
                {
                    RGD_Block_BeeHive bh = rgd as RGD_Block_BeeHive;
                    BeeHive comp = block.GetComponentInChildren<BeeHive>();
                    if (bh != null && comp != null) bh.RestoreBeehive(comp);
                    break;
                }
                // Deliberately skip RestoreAnchor / RestoreAnchorThrowable so anchors stay cleanly raised in the target world.
            }
        }

        private static float EstimateShipRadiusXZ(ShipInstance ship)
        {
            if (ship == null)
            {
                return 4.5f;
            }
            if (ship.RaftBounds != null && (ship.RaftBounds.Width > 0.1f || ship.RaftBounds.Length > 0.1f))
            {
                float w = Mathf.Max(ship.RaftBounds.Width, 1.5f);
                float l = Mathf.Max(ship.RaftBounds.Length, 1.5f);
                return Mathf.Max(4.0f, Mathf.Sqrt(w * w + l * l) * 0.5f);
            }
            if (ship.LockedPivot != null && ship.LockedPivot.childCount > 0)
            {
                List<float> xs = new List<float>(ship.LockedPivot.childCount);
                List<float> zs = new List<float>(ship.LockedPivot.childCount);
                for (int i = 0; i < ship.LockedPivot.childCount; i++)
                {
                    Transform child = ship.LockedPivot.GetChild(i);
                    if (child == null) continue;
                    Vector3 lp = child.localPosition;
                    xs.Add(lp.x);
                    zs.Add(lp.z);
                }
                if (xs.Count > 0)
                {
                    return Mathf.Max(4.0f, ShipSpawnPlacement.ComputeBlueprintFootprint(xs, zs).Radius);
                }
            }
            return 4.5f;
        }

        private static bool IsMoreDerived(Type candidate, Type existing)
        {
            if (candidate == existing) return false;
            return candidate.IsSubclassOf(existing);
        }
    }
}
