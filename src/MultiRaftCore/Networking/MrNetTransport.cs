using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.Factory;
using MultiRaftCore.Patches;
using Steamworks;
using UnityEngine;

namespace MultiRaftCore.Networking
{
    /// <summary>
    /// Silent P2P transport over vanilla Message_IngameChat (prefixed with "\u0001MRNET|")
    /// intercepted in ChatManager.Deserialize so chat stays clean while working across
    /// PlayFab P2P, Steam, and direct servers.
    /// </summary>
    public static class MrNetTransport
    {
        private static readonly FieldInfo ConsolidatorQueuedBlocksField =
            AccessTools.Field(typeof(BlockCollisionConsolidator), "queuedBlocks");
        private static readonly FieldInfo ConsolidatorBlockMapField =
            AccessTools.Field(typeof(BlockCollisionConsolidator), "blockMap");

        private struct OutboundChunk
        {
            public bool ToHost;
            public Network_UserId TargetId;
            public string Packet;
            public string TransferId;
            public int Index;
            public int Total;
        }

        private const int MaxChunksPerTick = 4;

        private static bool _clientRequestedSync;
        private static float _clientRetryTimer = 0.5f;
        private static int _clientRetryCount;
        private static readonly MrNetCodec.ChunkReassembler _blueprintReassembler = new MrNetCodec.ChunkReassembler();
        private static readonly Queue<OutboundChunk> _outboundChunks = new Queue<OutboundChunk>();

        public static string TransferStatusText { get; private set; } = string.Empty;
        public static bool IsTransferBusy => _outboundChunks.Count > 0;

        public static event Action<Network_UserId, string, byte[]> OnBlueprintReceived;
        public static event Action<string, bool, ushort, string> OnBlueprintResult;
        public static event Action<Network_UserId, ushort, bool, bool> OnHomeRequestReceived;

        public static void ResetSession()
        {
            _clientRequestedSync = false;
            _clientRetryTimer = 1.0f;
            _clientRetryCount = 0;
            _blueprintReassembler.Clear();
            _outboundChunks.Clear();
            TransferStatusText = string.Empty;
        }

        public static void OnJoinGame()
        {
            if (!Raft_Network.IsHost && !_clientRequestedSync)
            {
                _clientRetryCount = 0;
                _clientRetryTimer = 0.5f;
            }
        }

        public static void Tick()
        {
            if (Raft_Network.InMenuScene || SaveAndLoad.IsGameLoading)
            {
                return;
            }

            DrainOutboundChunks();

            if (Raft_Network.IsHost || !Raft_Network.WorldHasBeenRecieved)
            {
                return;
            }
            if (!_clientRequestedSync && _clientRetryCount < 5)
            {
                ChatManager chat = ComponentManager<ChatManager>.Value;
                if (chat == null || chat.BehaviourIndex == 0)
                {
                    return;
                }
                _clientRetryTimer -= Time.deltaTime;
                if (_clientRetryTimer <= 0f)
                {
                    _clientRetryCount++;
                    _clientRetryTimer = 2.0f;
                    ModLog.Info($"[MrNetTransport] Client requesting full sync from host (attempt {_clientRetryCount}/5)...");
                    SendToHost("REQ_SYNC");
                }
            }
        }

        public static bool RequestSyncFromHost()
        {
            if (Raft_Network.IsHost || !Raft_Network.WorldHasBeenRecieved)
            {
                return false;
            }
            ChatManager chat = ComponentManager<ChatManager>.Value;
            if (chat == null || chat.BehaviourIndex == 0)
            {
                return false;
            }
            _clientRequestedSync = false;
            SendToHost("REQ_SYNC");
            return true;
        }

        private static void SyncGuestBlockMapFromScene()
        {
            List<Block> placedBlocks = BlockCreator.GetPlacedBlocks();
            if (placedBlocks == null)
            {
                return;
            }
            for (int i = 0; i < placedBlocks.Count; i++)
            {
                Block b = placedBlocks[i];
                if (b == null || b.ObjectIndex == 0u)
                {
                    continue;
                }
                ushort sid = ShipRegistry.GetShipId(b.transform);
                if (sid != 0)
                {
                    ShipRegistry.RegisterBlockShip(b.ObjectIndex, sid);
                }
            }
        }

        public static void InjectSyncIntoWorldMessages(List<Message> messages)
        {
            if (!Raft_Network.IsHost || ShipRegistry.ShipCount <= 1 || messages == null || messages.Count == 0)
            {
                return;
            }

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ChatManager chat = ComponentManager<ChatManager>.Value ?? UnityEngine.Object.FindObjectOfType<ChatManager>();
            if (net == null || chat == null)
            {
                ModLog.Warning("[MrNetTransport] Cannot inject sync into GetWorld(): Raft_Network or ChatManager unavailable.");
                return;
            }

            SyncGuestBlockMapFromScene();

            int chatCreateIdx = -1;
            int firstBlockCreateIdx = -1;
            for (int i = 0; i < messages.Count; i++)
            {
                Message m = messages[i];
                if (m == null) continue;
                if (chatCreateIdx < 0 && m.Type == Messages.Create_Chat_Manager)
                {
                    chatCreateIdx = i;
                }
                else if (firstBlockCreateIdx < 0 && m.Type == Messages.BlockCreator_Create)
                {
                    firstBlockCreateIdx = i;
                }
            }

            if (chatCreateIdx < 0)
            {
                ModLog.Warning("[MrNetTransport] Cannot inject sync into GetWorld(): Messages.Create_Chat_Manager not found.");
                return;
            }

            if (firstBlockCreateIdx >= 0 && chatCreateIdx > firstBlockCreateIdx)
            {
                Message chatCreateMsg = messages[chatCreateIdx];
                messages.RemoveAt(chatCreateIdx);
                messages.Insert(firstBlockCreateIdx, chatCreateMsg);
                chatCreateIdx = firstBlockCreateIdx;
            }

            List<Message> preBlock = new List<Message>();
            preBlock.Add(new Message_IngameChat(
                Messages.Ingame_Chat_Message, chat, net.LocalSteamID, MrNetCodec.PacketPrefix + BuildShipTablePacket()));

            List<KeyValuePair<uint, ushort>> guestBlocks = ShipRegistry.SnapshotGuestBlocks();
            List<string> idxPackets = MrNetCodec.EncodeIndexMapChunks(guestBlocks);
            for (int i = 0; i < idxPackets.Count; i++)
            {
                preBlock.Add(new Message_IngameChat(
                    Messages.Ingame_Chat_Message, chat, net.LocalSteamID, MrNetCodec.PacketPrefix + idxPackets[i]));
            }

            messages.InsertRange(chatCreateIdx + 1, preBlock);

            List<KeyValuePair<ulong, ushort>> players = ShipRegistry.SnapshotGuestPlayers();
            if (players.Count > 0)
            {
                int worldReceivedIdx = messages.Count;
                for (int i = 0; i < messages.Count; i++)
                {
                    if (messages[i] != null && messages[i].Type == Messages.WorldReceived)
                    {
                        worldReceivedIdx = i;
                        break;
                    }
                }
                List<Message> playerMsgs = new List<Message>(players.Count);
                for (int i = 0; i < players.Count; i++)
                {
                    playerMsgs.Add(new Message_IngameChat(
                        Messages.Ingame_Chat_Message,
                        chat,
                        net.LocalSteamID,
                        MrNetCodec.PacketPrefix + $"P_SHIP|{players[i].Key.ToString("X")}|{players[i].Value}"));
                }
                messages.InsertRange(worldReceivedIdx, playerMsgs);
            }

            ModLog.Info($"[MrNetTransport] Injected {ShipRegistry.ShipCount - 1} guest ship(s) and {guestBlocks.Count} guest block mapping(s) into GetWorld().");
        }

        public static void SendFullSyncToClient(Network_UserId targetId)
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
            CrossWorldTransferService.NotifyClientConnected(targetId.Id);
            SendShipTableTo(targetId);
            SendIndexMapTo(targetId);
            SendPlayerShipsTo(targetId);
        }

        public static void BroadcastShipTable()
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
            string payload = BuildShipTablePacket();
            BroadcastToClients(payload);
        }

        public static void SendShipTableTo(Network_UserId targetId)
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
            SendToPlayer(targetId, BuildShipTablePacket());
        }

        public static void BroadcastIndexMap()
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
            SyncGuestBlockMapFromScene();
            List<string> packets = MrNetCodec.EncodeIndexMapChunks(ShipRegistry.SnapshotGuestBlocks());
            for (int i = 0; i < packets.Count; i++)
            {
                BroadcastToClients(packets[i]);
            }
        }

        public static void SendIndexMapTo(Network_UserId targetId)
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
            SyncGuestBlockMapFromScene();
            List<string> packets = MrNetCodec.EncodeIndexMapChunks(ShipRegistry.SnapshotGuestBlocks());
            for (int i = 0; i < packets.Count; i++)
            {
                SendToPlayer(targetId, packets[i]);
            }
        }

        public static void SendPlayerShipsTo(Network_UserId targetId)
        {
            List<KeyValuePair<ulong, ushort>> players = ShipRegistry.SnapshotGuestPlayers();
            for (int i = 0; i < players.Count; i++)
            {
                SendToPlayer(targetId, $"P_SHIP|{players[i].Key.ToString("X")}|{players[i].Value}");
            }
        }

        public static void BroadcastGuestShipPoses()
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net == null || net.PlayerCount <= 1)
            {
                return;
            }

            List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
            if (guests.Count == 0)
            {
                return;
            }

            List<MrNetCodec.ShipPoseEntry> poses = new List<MrNetCodec.ShipPoseEntry>(guests.Count);
            for (int i = 0; i < guests.Count; i++)
            {
                ShipInstance s = guests[i];
                if (s.Raft == null || s.CollisionManager == null)
                {
                    continue;
                }
                poses.Add(new MrNetCodec.ShipPoseEntry
                {
                    ShipId = s.ShipId,
                    X = s.CollisionManager.transform.position.x,
                    Z = s.CollisionManager.transform.position.z,
                    RotY = s.CollisionManager.transform.eulerAngles.y,
                    VelSqr = s.Raft.Velocity.sqrMagnitude
                });
            }

            if (poses.Count > 0)
            {
                BroadcastToClientsUnreliable(MrNetCodec.EncodeShipPoses(poses));
            }
        }

        public static void NotifyLocalPlayerShipChanged(ushort shipId)
        {
            if (ShipRegistry.LocalPlayerShipId == shipId)
            {
                return;
            }
            ShipRegistry.LocalPlayerShipId = shipId;

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net == null)
            {
                return;
            }
            ulong localId = net.LocalSteamID.Id;
            ShipRegistry.SetPlayerShip(localId, shipId);

            string payload = $"P_SHIP|{localId.ToString("X")}|{shipId}";
            if (Raft_Network.IsHost)
            {
                BroadcastToClients(payload);
            }
            else
            {
                SendToHost(payload);
            }
        }

        public static void QueueBlueprintToHost(string transferId, byte[] rawPayload)
        {
            if (Raft_Network.IsHost)
            {
                return;
            }
            List<string> packets = MrNetCodec.EncodeBlueprintChunks(transferId, rawPayload, MrNetCodec.BlueprintChunkBytes);
            for (int i = 0; i < packets.Count; i++)
            {
                _outboundChunks.Enqueue(new OutboundChunk
                {
                    ToHost = true,
                    Packet = packets[i],
                    TransferId = transferId,
                    Index = i + 1,
                    Total = packets.Count
                });
            }
            TransferStatusText = $"正在上传蓝图... (0/{packets.Count})";
        }

        public static void QueueBlueprintToPlayer(Network_UserId targetId, string transferId, byte[] rawPayload)
        {
            List<string> packets = MrNetCodec.EncodeBlueprintChunks(transferId, rawPayload, MrNetCodec.BlueprintChunkBytes);
            for (int i = 0; i < packets.Count; i++)
            {
                _outboundChunks.Enqueue(new OutboundChunk
                {
                    ToHost = false,
                    TargetId = targetId,
                    Packet = packets[i],
                    TransferId = transferId,
                    Index = i + 1,
                    Total = packets.Count
                });
            }
            TransferStatusText = $"正在下发蓝图... (0/{packets.Count})";
        }

        public static void SendBlueprintResult(Network_UserId targetId, string reqId, bool ok, ushort shipId, string message)
        {
            string safeMsg = string.IsNullOrEmpty(message)
                ? string.Empty
                : message.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ');
            string payload = $"BP_RESULT|{reqId}|{(ok ? "OK" : "ERR")}|{shipId}|{safeMsg}";
            SendToPlayer(targetId, payload);
        }

        public static void SendHomeRequestToHost(ushort shipId, bool despawn, bool silent = false)
        {
            if (Raft_Network.IsHost)
            {
                return;
            }
            SendToHost($"BP_HOME_REQ|{shipId}|{(despawn ? 1 : 0)}|{(silent ? 1 : 0)}");
        }

        public static void BroadcastShipDespawn(ushort shipId)
        {
            if (!Raft_Network.IsHost || shipId == 0)
            {
                return;
            }
            BroadcastToClients($"SHIP_DESPAWN|{shipId}");
        }

        private static void DrainOutboundChunks()
        {
            if (_outboundChunks.Count == 0)
            {
                return;
            }
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ChatManager chat = ComponentManager<ChatManager>.Value;
            if (net == null || chat == null || chat.BehaviourIndex == 0)
            {
                return;
            }

            int sent = 0;
            while (sent < MaxChunksPerTick && _outboundChunks.Count > 0)
            {
                OutboundChunk c = _outboundChunks.Dequeue();
                if (c.ToHost)
                {
                    SendToHost(c.Packet);
                }
                else
                {
                    SendToPlayer(c.TargetId, c.Packet);
                }
                TransferStatusText = _outboundChunks.Count > 0
                    ? $"正在传输蓝图分片 ({c.Index}/{c.Total})..."
                    : $"蓝图传输完成 ({c.Total}/{c.Total})";
                sent++;
            }
        }

        public static bool TryHandleIncomingPacket(string rawMessage, Network_UserId remoteId)
        {
            if (string.IsNullOrEmpty(rawMessage) || !rawMessage.StartsWith(MrNetCodec.PacketPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                string payload = rawMessage.Substring(MrNetCodec.PacketPrefix.Length);
                int firstPipe = payload.IndexOf('|');
                string op = firstPipe >= 0 ? payload.Substring(0, firstPipe) : payload;
                string rest = firstPipe >= 0 ? payload.Substring(firstPipe + 1) : string.Empty;

                switch (op)
                {
                    case "REQ_SYNC":
                        if (Raft_Network.IsHost)
                        {
                            SendFullSyncToClient(remoteId);
                        }
                        break;

                    case "SHIP_TBL":
                        if (!Raft_Network.IsHost)
                        {
                            HandleShipTable(rest);
                        }
                        break;

                    case "SHIP_POS":
                        if (!Raft_Network.IsHost)
                        {
                            HandleShipPoses(rest);
                        }
                        break;

                    case "IDX_MAP":
                        if (!Raft_Network.IsHost)
                        {
                            HandleIndexMapChunk(rest);
                        }
                        break;

                    case "P_SHIP":
                        HandlePlayerShip(rest, remoteId);
                        break;

                    case "BP_CHUNK":
                        HandleBlueprintChunk(rest, remoteId);
                        break;

                    case "BP_RESULT":
                        if (!Raft_Network.IsHost)
                        {
                            HandleBlueprintResult(rest);
                        }
                        break;

                    case "BP_HOME_REQ":
                        if (Raft_Network.IsHost)
                        {
                            HandleHomeRequest(rest, remoteId);
                        }
                        break;

                    case "SHIP_DESPAWN":
                        if (!Raft_Network.IsHost)
                        {
                            HandleShipDespawn(rest);
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                ModLog.Warning("[MrNetTransport] Error handling packet: " + ex);
            }

            return true;
        }

        private static string BuildShipTablePacket()
        {
            List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
            List<MrNetCodec.ShipTableEntry> entries = new List<MrNetCodec.ShipTableEntry>(guests.Count);
            for (int i = 0; i < guests.Count; i++)
            {
                ShipInstance s = guests[i];
                Vector3 pos = s.Position;
                entries.Add(new MrNetCodec.ShipTableEntry
                {
                    ShipId = s.ShipId,
                    OwnerSteamId = s.OwnerSteamId,
                    FactionId = s.FactionId,
                    PosX = pos.x,
                    PosY = pos.y,
                    PosZ = pos.z,
                    RotY = s.RotationY,
                    Anchored = s.IsAnchored,
                    BlueprintId = s.BlueprintId,
                    ShipName = s.ShipName
                });
            }
            return MrNetCodec.EncodeShipTable(entries);
        }

        private static void HandleShipTable(string rest)
        {
            _clientRequestedSync = true;
            int sep = rest.IndexOf('|');
            if (sep < 0)
            {
                return;
            }
            string body = rest.Substring(sep + 1);
            List<MrNetCodec.ShipTableEntry> entries;
            if (!MrNetCodec.TryDecodeShipTable(body, out entries))
            {
                return;
            }

            HashSet<ushort> allGuestIds = new HashSet<ushort>();
            for (int i = 0; i < entries.Count; i++)
            {
                MrNetCodec.ShipTableEntry e = entries[i];
                if (e.ShipId == 0) continue;
                allGuestIds.Add(e.ShipId);
                ShipInstance ship = ShipRegistry.GetShip(e.ShipId);
                Vector3 pos = new Vector3(e.PosX, e.PosY, e.PosZ);
                if (ship == null)
                {
                    ship = ShipFactory.CreateGuestShip(
                        e.ShipId, pos, e.RotY, e.OwnerSteamId, e.FactionId,
                        spawnStarter4x4: false, broadcastToNetwork: false);
                }
                else
                {
                    ship.OwnerSteamId = e.OwnerSteamId;
                    ship.FactionId = e.FactionId;
                }
                if (ship != null)
                {
                    if (!string.IsNullOrEmpty(e.BlueprintId))
                    {
                        ship.BlueprintId = e.BlueprintId;
                    }
                    if (!string.IsNullOrEmpty(e.ShipName))
                    {
                        ship.ShipName = e.ShipName;
                    }
                }
                if (ship != null && ship.Raft != null)
                {
                    Message_Raft mr = new Message_Raft
                    {
                        PositionX = e.PosX,
                        PositionZ = e.PosZ,
                        RotationY = e.RotY,
                        Velocity = 0f
                    };
                    ship.Raft.SetNetworkProperties(mr);
                }
            }

            ModLog.Info($"[MrNetTransport] Applied SHIP_TBL ({entries.Count} guest ship(s), total active={ShipRegistry.ShipCount}).");
            if (allGuestIds.Count > 0)
            {
                ReconcileMisparentedBlocks(allGuestIds);
            }
        }

        private static void HandleShipPoses(string rest)
        {
            List<MrNetCodec.ShipPoseEntry> poses;
            if (!MrNetCodec.TryDecodeShipPoses(rest, out poses))
            {
                return;
            }

            for (int i = 0; i < poses.Count; i++)
            {
                MrNetCodec.ShipPoseEntry p = poses[i];
                ShipInstance ship = ShipRegistry.GetShip(p.ShipId);
                if (ship == null || ship.Raft == null)
                {
                    continue;
                }
                // Reuse vanilla Raft.SetNetworkProperties interpolation!
                Message_Raft msg = new Message_Raft
                {
                    PositionX = p.X,
                    PositionZ = p.Z,
                    RotationY = p.RotY,
                    Velocity = p.VelSqr
                };
                ship.Raft.SetNetworkProperties(msg);
            }
        }

        private static void HandleIndexMapChunk(string rest)
        {
            int sep = rest.IndexOf('|');
            if (sep < 0)
            {
                return;
            }
            string body = rest.Substring(sep + 1);
            List<KeyValuePair<uint, ushort>> pairs;
            if (!MrNetCodec.TryDecodeIndexMapChunk(body, out pairs))
            {
                return;
            }

            HashSet<ushort> touchedShips = new HashSet<ushort>();
            for (int i = 0; i < pairs.Count; i++)
            {
                ShipRegistry.RegisterBlockShip(pairs[i].Key, pairs[i].Value);
                if (pairs[i].Value != 0)
                {
                    touchedShips.Add(pairs[i].Value);
                }
            }

            ModLog.Info($"[MrNetTransport] Applied IDX_MAP chunk ({pairs.Count} block(s), total guest blocks={ShipRegistry.GuestBlockCount}).");

            // Out-of-order resilience: reparent any already-instantiated blocks that landed on ship 0.
            ReconcileMisparentedBlocks(touchedShips);
        }

        private static void RemoveBlockCompletely(BlockCollisionConsolidator consolidator, Block b)
        {
            if (consolidator == null || b == null)
            {
                return;
            }
            consolidator.RemoveBlock(b);
            bool removedExtra = false;
            if (ConsolidatorQueuedBlocksField != null)
            {
                Dictionary<Block, BoxCollider[]> queued =
                    ConsolidatorQueuedBlocksField.GetValue(consolidator) as Dictionary<Block, BoxCollider[]>;
                if (queued != null && queued.Remove(b))
                {
                    removedExtra = true;
                }
            }
            if (ConsolidatorBlockMapField != null)
            {
                Dictionary<int, List<Block>> blockMap =
                    ConsolidatorBlockMapField.GetValue(consolidator) as Dictionary<int, List<Block>>;
                if (blockMap != null)
                {
                    foreach (KeyValuePair<int, List<Block>> kv in blockMap)
                    {
                        if (kv.Value != null && kv.Value.Remove(b))
                        {
                            removedExtra = true;
                        }
                    }
                }
            }
            if (removedExtra)
            {
                consolidator.isDirty = true;
            }
        }

        private static void ReconcileMisparentedBlocks(HashSet<ushort> touchedShips)
        {
            if (touchedShips.Count == 0)
            {
                return;
            }
            List<Block> allBlocks = BlockCreator.GetPlacedBlocks();
            if (allBlocks == null)
            {
                return;
            }

            ShipInstance hostShip = ShipRegistry.GetShip(0);
            BlockCollisionConsolidator hostConsolidator = hostShip != null && hostShip.Consolidator != null
                ? hostShip.Consolidator
                : ComponentManager<BlockCollisionConsolidator>.Value;
            HashSet<ushort> needsBoundsRefresh = new HashSet<ushort>();
            int movedCount = 0;
            bool anyMovedFromHost = false;

            for (int i = 0; i < allBlocks.Count; i++)
            {
                Block b = allBlocks[i];
                if (b == null) continue;
                ushort expectedShipId = ShipRegistry.LookupBlockShipId(b.ObjectIndex);
                if (expectedShipId == 0) continue;

                ShipInstance targetShip = ShipRegistry.GetShip(expectedShipId);
                if (targetShip == null || targetShip.LockedPivot == null) continue;

                if (b.transform.parent != targetShip.LockedPivot)
                {
                    bool wasOnHost = ShipRegistry.GetShipId(b.transform) == 0;
                    MotorWheel motor = b.GetComponentInChildren<MotorWheel>(true);
                    SteeringWheel wheel = b.GetComponentInChildren<SteeringWheel>(true);
                    Sail sail = b.GetComponentInChildren<Sail>(true);

                    if (wasOnHost)
                    {
                        using (ShipScope.Enter(hostShip))
                        {
                            if (motor != null) RaftVelocityManager.RemoveMotor(motor);
                            if (wheel != null) RaftVelocityManager.RemoveSteeringWheel(wheel);
                            if (sail != null && Sail.AllSails != null) Sail.AllSails.Remove(sail);
                        }
                        if (hostConsolidator != null)
                        {
                            RemoveBlockCompletely(hostConsolidator, b);
                        }
                    }

                    Vector3 lp = b.transform.localPosition;
                    Quaternion lr = b.transform.localRotation;
                    b.transform.SetParent(targetShip.LockedPivot, false);
                    b.transform.localPosition = lp;
                    b.transform.localRotation = lr;

                    // Ensure colliders remain enabled on guest ship blocks.
                    if (b.blockColliders != null)
                    {
                        for (int c = 0; c < b.blockColliders.Length; c++)
                        {
                            if (b.blockColliders[c] != null) b.blockColliders[c].enabled = true;
                        }
                    }
                    if (targetShip.Consolidator != null)
                    {
                        targetShip.Consolidator.AddBlock(b);
                    }

                    // Re-register propulsion/sail components under the target ship scope.
                    using (ShipScope.Enter(targetShip))
                    {
                        if (motor != null && !targetShip.State.Motors.Contains(motor))
                        {
                            RaftVelocityManager.RemoveMotor(motor);
                            RaftVelocityManager.AddMotor(motor);
                        }
                        if (wheel != null && !targetShip.State.SteeringWheels.Contains(wheel))
                        {
                            RaftVelocityManager.RemoveSteeringWheel(wheel);
                            RaftVelocityManager.AddSteeringWheel(wheel);
                        }
                        if (sail != null && !targetShip.State.AllSails.Contains(sail))
                        {
                            Sail.AllSails.Add(sail);
                        }
                    }
                    movedCount++;
                    anyMovedFromHost |= wasOnHost;
                    needsBoundsRefresh.Add(expectedShipId);
                }
            }

            if (anyMovedFromHost && hostShip != null && hostShip.RaftBounds != null)
            {
                hostShip.RaftBounds.Initialize();
            }
            foreach (ushort sid in needsBoundsRefresh)
            {
                ShipInstance ship = ShipRegistry.GetShip(sid);
                if (ship != null && ship.RaftBounds != null)
                {
                    ship.RaftBounds.Initialize();
                }
            }
            if (movedCount > 0)
            {
                Physics.SyncTransforms();
                ModLog.Info($"[MrNetTransport] Reconciled {movedCount} misparented guest block(s).");
            }
        }

        private static void HandlePlayerShip(string rest, Network_UserId senderId)
        {
            string[] parts = rest.Split('|');
            if (parts.Length < 2)
            {
                return;
            }
            ulong userId;
            ushort shipId;
            if (!ulong.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out userId)
                || !ushort.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId))
            {
                return;
            }

            ShipRegistry.SetPlayerShip(userId, shipId);
            ApplyRemotePlayerShip(userId, shipId);

            if (Raft_Network.IsHost)
            {
                BroadcastToClients($"P_SHIP|{userId.ToString("X")}|{shipId}");
            }
        }

        public static void ApplyRemotePlayerShip(ulong userId, ushort shipId)
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net == null)
            {
                return;
            }
            Network_Player player = net.GetPlayerFromID(new Network_UserId(userId));
            if (player == null || player.IsLocalPlayer || player.PersonController == null)
            {
                return;
            }

            Transform targetPivot = ShipRegistry.GetShipPivot(shipId);
            if (targetPivot == null)
            {
                return;
            }

            if (BoardingPatches.GetPersonLockedPivot(player.PersonController) != targetPivot)
            {
                bool wasParented = player.PersonController.HasRaftAsParent;
                BoardingPatches.SetPersonLockedPivot(player.PersonController, targetPivot);
                if (wasParented)
                {
                    player.transform.SetParent(null, true);
                    player.transform.SetParent(targetPivot, true);
                }
            }
        }

        private static void HandleBlueprintChunk(string rest, Network_UserId remoteId)
        {
            if (Raft_Network.IsHost)
            {
                CrossWorldTransferService.NotifyClientConnected(remoteId.Id);
            }
            string[] parts = rest.Split('|');
            if (parts.Length < 3)
            {
                return;
            }
            string transferId = parts[0];
            int chunkIdx, totalChunks;
            if (!MrNetCodec.TryParseChunkHeader(parts[1], out chunkIdx, out totalChunks))
            {
                return;
            }
            bool isSilent = transferId.StartsWith("HOME_SILENT:", StringComparison.Ordinal);
            if (!isSilent)
            {
                TransferStatusText = $"正在接收蓝图分片 ({chunkIdx + 1}/{totalChunks})...";
            }
            byte[] data = string.IsNullOrEmpty(parts[2]) ? new byte[0] : Convert.FromBase64String(parts[2]);
            byte[] complete;
            if (_blueprintReassembler.AddChunk(transferId, chunkIdx, totalChunks, data, out complete))
            {
                if (!isSilent)
                {
                    TransferStatusText = "蓝图接收完成";
                }
                OnBlueprintReceived?.Invoke(remoteId, transferId, complete);
            }
        }

        private static void HandleBlueprintResult(string rest)
        {
            string[] parts = rest.Split(new[] { '|' }, 4);
            if (parts.Length < 4)
            {
                return;
            }
            string reqId = parts[0];
            bool ok = parts[1] == "OK";
            ushort shipId;
            ushort.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId);
            string msg = parts[3];
            OnBlueprintResult?.Invoke(reqId, ok, shipId, msg);
        }

        private static void HandleHomeRequest(string rest, Network_UserId remoteId)
        {
            if (Raft_Network.IsHost)
            {
                CrossWorldTransferService.NotifyClientConnected(remoteId.Id);
            }
            string[] parts = rest.Split('|');
            if (parts.Length < 2)
            {
                return;
            }
            ushort shipId;
            if (!ushort.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId))
            {
                return;
            }
            bool despawn = parts[1] == "1";
            bool silent = parts.Length >= 3 && parts[2] == "1";
            OnHomeRequestReceived?.Invoke(remoteId, shipId, despawn, silent);
        }

        private static void HandleShipDespawn(string rest)
        {
            ushort shipId;
            if (ushort.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId) && shipId != 0)
            {
                ShipFactory.DestroyGuestShip(shipId);
            }
        }

        private static void SendToHost(string payload)
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ChatManager chat = ComponentManager<ChatManager>.Value;
            if (net == null || chat == null || chat.BehaviourIndex == 0 || Raft_Network.IsHost)
            {
                return;
            }
            Message_IngameChat msg = new Message_IngameChat(
                Messages.Ingame_Chat_Message, chat, net.LocalSteamID, MrNetCodec.PacketPrefix + payload);
            net.SendP2P(net.HostID, msg, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
        }

        private static void SendToPlayer(Network_UserId targetId, string payload)
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ChatManager chat = ComponentManager<ChatManager>.Value;
            if (net == null || chat == null || chat.BehaviourIndex == 0)
            {
                return;
            }
            Message_IngameChat msg = new Message_IngameChat(
                Messages.Ingame_Chat_Message, chat, net.LocalSteamID, MrNetCodec.PacketPrefix + payload);
            net.SendP2P(targetId, msg, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
        }

        private static void BroadcastToClients(string payload)
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ChatManager chat = ComponentManager<ChatManager>.Value;
            if (net == null || chat == null || chat.BehaviourIndex == 0 || !Raft_Network.IsHost || net.PlayerCount <= 1)
            {
                return;
            }
            Message_IngameChat msg = new Message_IngameChat(
                Messages.Ingame_Chat_Message, chat, net.LocalSteamID, MrNetCodec.PacketPrefix + payload);
            net.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
        }

        private static void BroadcastToClientsUnreliable(string payload)
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ChatManager chat = ComponentManager<ChatManager>.Value;
            if (net == null || chat == null || chat.BehaviourIndex == 0 || !Raft_Network.IsHost || net.PlayerCount <= 1)
            {
                return;
            }
            Message_IngameChat msg = new Message_IngameChat(
                Messages.Ingame_Chat_Message, chat, net.LocalSteamID, MrNetCodec.PacketPrefix + payload);
            net.RPC(msg, Target.Other, EP2PSend.k_EP2PSendUnreliable, NetworkChannel.Channel_Game);
        }
    }
}
