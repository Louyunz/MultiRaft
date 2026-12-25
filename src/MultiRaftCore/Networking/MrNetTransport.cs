using System;
using System.Collections.Generic;
using System.Globalization;
using MultiRaftCore.Core;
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
        private static bool _clientRequestedSync;
        private static float _clientRetryTimer;
        private static int _clientRetryCount;
        private static readonly MrNetCodec.ChunkReassembler _blueprintReassembler = new MrNetCodec.ChunkReassembler();

        public static event Action<string, byte[]> OnBlueprintReceived;

        public static void ResetSession()
        {
            _clientRequestedSync = false;
            _clientRetryTimer = 1.0f;
            _clientRetryCount = 0;
            _blueprintReassembler.Clear();
        }

        public static void Tick()
        {
            if (Raft_Network.InMenuScene || SaveAndLoad.IsGameLoading)
            {
                return;
            }
            if (Raft_Network.IsHost)
            {
                return;
            }
            if (!_clientRequestedSync && _clientRetryCount < 5)
            {
                _clientRetryTimer -= Time.deltaTime;
                if (_clientRetryTimer <= 0f)
                {
                    _clientRetryCount++;
                    _clientRetryTimer = 2.0f;
                    SendToHost("REQ_SYNC");
                }
            }
        }

        public static void SendFullSyncToClient(Network_UserId targetId)
        {
            if (!Raft_Network.IsHost)
            {
                return;
            }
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
                        HandleBlueprintChunk(rest);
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
                    Anchored = s.IsAnchored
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

            for (int i = 0; i < entries.Count; i++)
            {
                MrNetCodec.ShipTableEntry e = entries[i];
                if (e.ShipId == 0) continue;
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

            // Out-of-order resilience: reparent any already-instantiated blocks that landed on ship 0.
            ReconcileMisparentedBlocks(touchedShips);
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

            BlockCollisionConsolidator hostConsolidator = ComponentManager<BlockCollisionConsolidator>.Value;
            HashSet<ushort> needsBoundsRefresh = new HashSet<ushort>();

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
                    b.transform.SetParent(targetShip.LockedPivot, false);
                    if (hostConsolidator != null)
                    {
                        hostConsolidator.RemoveBlock(b);
                    }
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
                        MotorWheel motor = b.GetComponentInChildren<MotorWheel>(true);
                        if (motor != null && !targetShip.State.Motors.Contains(motor))
                        {
                            RaftVelocityManager.RemoveMotor(motor);
                            RaftVelocityManager.AddMotor(motor);
                        }
                        SteeringWheel wheel = b.GetComponentInChildren<SteeringWheel>(true);
                        if (wheel != null && !targetShip.State.SteeringWheels.Contains(wheel))
                        {
                            RaftVelocityManager.RemoveSteeringWheel(wheel);
                            RaftVelocityManager.AddSteeringWheel(wheel);
                        }
                        Sail sail = b.GetComponentInChildren<Sail>(true);
                        if (sail != null && !targetShip.State.AllSails.Contains(sail))
                        {
                            Sail.AllSails.Add(sail);
                        }
                    }
                    needsBoundsRefresh.Add(expectedShipId);
                }
            }

            foreach (ushort sid in needsBoundsRefresh)
            {
                ShipInstance ship = ShipRegistry.GetShip(sid);
                if (ship != null && ship.RaftBounds != null)
                {
                    ship.RaftBounds.Initialize();
                }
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

        private static void HandleBlueprintChunk(string rest)
        {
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
            byte[] data = string.IsNullOrEmpty(parts[2]) ? new byte[0] : Convert.FromBase64String(parts[2]);
            byte[] complete;
            if (_blueprintReassembler.AddChunk(transferId, chunkIdx, totalChunks, data, out complete))
            {
                OnBlueprintReceived?.Invoke(transferId, complete);
            }
        }

        private static void SendToHost(string payload)
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ChatManager chat = ComponentManager<ChatManager>.Value;
            if (net == null || chat == null || Raft_Network.IsHost)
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
            if (net == null || chat == null)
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
            if (net == null || chat == null || !Raft_Network.IsHost || net.PlayerCount <= 1)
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
            if (net == null || chat == null || !Raft_Network.IsHost || net.PlayerCount <= 1)
            {
                return;
            }
            Message_IngameChat msg = new Message_IngameChat(
                Messages.Ingame_Chat_Message, chat, net.LocalSteamID, MrNetCodec.PacketPrefix + payload);
            net.RPC(msg, Target.Other, EP2PSend.k_EP2PSendUnreliable, NetworkChannel.Channel_Game);
        }
    }
}
