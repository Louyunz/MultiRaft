using System;
using System.Collections.Generic;
using System.Reflection;
using FMODUnity;
using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.Networking;
using MultiRaftCore.Patches;
using UnityEngine;

namespace MultiRaftCore.Factory
{
    /// <summary>
    /// M0 ShipFactory: clones the verified vanilla _SP_Raft parent 3-sibling rig
    /// (Raft 2, RaftCollisionGame, BuoyancyScript) under an MR_Ship_&lt;id&gt; wrapper at world origin (0, 0, 0).
    /// Host RotatePivot is detached during Raft cloning so RespawnPointBed, LockedPivot, blocks,
    /// other guest pivots, and players/cameras are never cloned.
    /// </summary>
    public static class ShipFactory
    {
        private static readonly FieldInfo RaftBodyField = AccessTools.Field(typeof(Raft), "body");
        private static readonly FieldInfo RaftBuoyancyField = AccessTools.Field(typeof(Raft), "buoyancy");
        private static readonly FieldInfo RaftAnchorPosField = AccessTools.Field(typeof(Raft), "anchorPosition");
        private static readonly FieldInfo RaftNetworkPosField = AccessTools.Field(typeof(Raft), "networkPosition");
        private static readonly FieldInfo RaftNetworkYRotField = AccessTools.Field(typeof(Raft), "networkYRot");
        private static readonly FieldInfo RaftIdleEmitterField = AccessTools.Field(typeof(Raft), "eventEmitter_idle");

        private static readonly FieldInfo BuoyancyRaftBoundsField = AccessTools.Field(typeof(Buoyancy), "raftBounds");
        private static readonly FieldInfo BuoyancyLockedPivotField = AccessTools.Field(typeof(Buoyancy), "lockedPivot");
        private static readonly FieldInfo BuoyancyRotatePivotField = AccessTools.Field(typeof(Buoyancy), "rotatePivot");

        private static readonly FieldInfo FollowTargetField = AccessTools.Field(typeof(FollowTransform), "target");

        private static readonly FieldInfo ColMgrBodyField = AccessTools.Field(typeof(RaftCollisionManager), "body");
        private static readonly FieldInfo ColMgrBuoyancyField = AccessTools.Field(typeof(RaftCollisionManager), "buoyancy");
        private static readonly FieldInfo ColMgrBoundsField = AccessTools.Field(typeof(RaftCollisionManager), "raftBounds");
        private static readonly FieldInfo ColMgrBlockParentField = AccessTools.Field(typeof(RaftCollisionManager), "blockParent");
        private static readonly FieldInfo ColMgrBlocksListField = AccessTools.Field(typeof(RaftCollisionManager), "blocks");
        private static readonly FieldInfo ColMgrCollidersListField = AccessTools.Field(typeof(RaftCollisionManager), "currentColldiers");

        public static ShipInstance CreateGuestShip(
            ushort shipId,
            Vector3 worldPos,
            float rotY,
            ulong ownerSteamId,
            byte factionId,
            bool spawnStarter4x4,
            bool broadcastToNetwork)
        {
            if (shipId == 0)
            {
                ModLog.Error("[ShipFactory] Cannot create guest ship with shipId 0.");
                return null;
            }

            ShipInstance existing = ShipRegistry.GetShip(shipId);
            if (existing != null)
            {
                return existing;
            }

            ShipInstance host = ShipRegistry.EnsureHostShip();
            if (host == null || host.Raft == null || host.CollisionManager == null || host.RaftBounds == null || host.Buoyancy == null)
            {
                ModLog.Error("[ShipFactory] Host ship references are incomplete; cannot clone guest ship.");
                return null;
            }

            Transform hostLockedPivot = host.LockedPivot;
            if (hostLockedPivot == null)
            {
                ModLog.Error("[ShipFactory] Host lockedPivot is null; cannot clone guest ship.");
                return null;
            }

            GameManager gm = SingletonGeneric<GameManager>.Singleton;
            Transform hostRotatePivot = BuoyancyRotatePivotField != null
                ? BuoyancyRotatePivotField.GetValue(host.Buoyancy) as Transform
                : null;
            if (hostRotatePivot == null && gm != null)
            {
                hostRotatePivot = gm.buoyancyPivot;
            }
            if (hostRotatePivot == null)
            {
                hostRotatePivot = hostLockedPivot.parent;
            }
            float rotatePivotLocalY = hostRotatePivot != null ? hostRotatePivot.localPosition.y : -0.4f;

            // Snapshot global ComponentManager<T> values before activating any clone.
            Raft savedRaft = ComponentManager<Raft>.Value;
            RaftBounds savedBounds = ComponentManager<RaftBounds>.Value;
            RaftCollisionManager savedColMgr = ComponentManager<RaftCollisionManager>.Value;
            BlockCollisionConsolidator savedConsol = ComponentManager<BlockCollisionConsolidator>.Value;

            GameObject holder = new GameObject("MR_SpawnHolder_" + shipId);
            holder.SetActive(false);

            GameObject shipRoot = new GameObject("MR_Ship_" + shipId);
            shipRoot.transform.SetParent(holder.transform, false);
            shipRoot.transform.localPosition = Vector3.zero;
            shipRoot.transform.localRotation = Quaternion.identity;
            shipRoot.transform.localScale = Vector3.one;

            GameObject cloneRaftGo = null;
            GameObject cloneColGo = null;
            GameObject cloneBuoyGo = null;

            Transform origRotateParent = hostRotatePivot != null ? hostRotatePivot.parent : null;
            Vector3 origRotateLocalPos = hostRotatePivot != null ? hostRotatePivot.localPosition : Vector3.zero;
            Quaternion origRotateLocalRot = hostRotatePivot != null ? hostRotatePivot.localRotation : Quaternion.identity;
            Vector3 origRotateLocalScale = hostRotatePivot != null ? hostRotatePivot.localScale : Vector3.one;
            int origRotateSiblingIndex = hostRotatePivot != null ? hostRotatePivot.GetSiblingIndex() : 0;

            try
            {
                // Detach host RotatePivot while cloning Raft 2 so RespawnPointBed, LockedPivot,
                // host blocks, other guest pivots, and any players/cameras are NEVER cloned.
                if (hostRotatePivot != null)
                {
                    hostRotatePivot.SetParent(null, true);
                }

                cloneRaftGo = UnityEngine.Object.Instantiate(host.Raft.gameObject, shipRoot.transform);
                cloneRaftGo.name = $"MR_Raft_{shipId}";
            }
            finally
            {
                if (hostRotatePivot != null)
                {
                    hostRotatePivot.SetParent(origRotateParent, false);
                    hostRotatePivot.localPosition = origRotateLocalPos;
                    hostRotatePivot.localRotation = origRotateLocalRot;
                    hostRotatePivot.localScale = origRotateLocalScale;
                    hostRotatePivot.SetSiblingIndex(origRotateSiblingIndex);
                }
            }

            // Clone RaftCollisionGame sibling and BuoyancyScript sibling independently.
            cloneColGo = UnityEngine.Object.Instantiate(host.CollisionManager.gameObject, shipRoot.transform);
            cloneColGo.name = $"MR_RaftCollision_{shipId}";

            cloneBuoyGo = UnityEngine.Object.Instantiate(host.Buoyancy.gameObject, shipRoot.transform);
            cloneBuoyGo.name = $"MR_Buoyancy_{shipId}";

            Raft cloneRaft = cloneRaftGo.GetComponent<Raft>();
            RaftCollisionManager cloneColMgr = cloneColGo.GetComponent<RaftCollisionManager>();
            Rigidbody cloneBody = cloneColGo.GetComponent<Rigidbody>();
            Buoyancy cloneBuoyancy = cloneBuoyGo.GetComponent<Buoyancy>();

            if (cloneRaft == null || cloneColMgr == null || cloneBody == null || cloneBuoyancy == null)
            {
                ModLog.Error($"[ShipFactory] Cloned rig missing core component (raft={cloneRaft != null}, colMgr={cloneColMgr != null}, body={cloneBody != null}, buoy={cloneBuoyancy != null}).");
                UnityEngine.Object.Destroy(holder);
                return null;
            }

            // Strip singleton/host-only components from cloned Raft object.
            DestroyAllComponents<RaftVelocityManager>(cloneRaftGo);
            DestroyAllComponents<RaftWeightManager>(cloneRaftGo);
            DestroyAllComponents<RaftTrail>(cloneRaftGo);
            DestroyAllComponents<BlockCollisionConsolidator>(shipRoot);

            // Ensure Raft.eventEmitter_idle belongs to this clone (not host's emitter).
            StudioEventEmitter srcEmitter = RaftIdleEmitterField != null
                ? RaftIdleEmitterField.GetValue(cloneRaft) as StudioEventEmitter
                : null;
            if (srcEmitter != null && !srcEmitter.transform.IsChildOf(cloneRaftGo.transform))
            {
                GameObject emitterCloneGo = UnityEngine.Object.Instantiate(srcEmitter.gameObject, cloneRaftGo.transform);
                emitterCloneGo.name = $"MR_IdleEmitter_{shipId}";
                emitterCloneGo.transform.localPosition = Vector3.zero;
                emitterCloneGo.transform.localRotation = Quaternion.identity;
                StudioEventEmitter clonedEmitter = emitterCloneGo.GetComponent<StudioEventEmitter>();
                if (RaftIdleEmitterField != null)
                {
                    RaftIdleEmitterField.SetValue(cloneRaft, clonedEmitter);
                }
            }
            else if (srcEmitter != null)
            {
                srcEmitter.transform.localPosition = Vector3.zero;
            }

            // Scrub any stray children cloned under RaftCollisionGame and clear its private lists.
            for (int i = cloneColMgr.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = cloneColMgr.transform.GetChild(i);
                if (child.GetComponent<BoxCollider>() != null || child.name.ToLowerInvariant().Contains("collider"))
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
            }
            ClearPrivateList<Vector3>(ColMgrBlocksListField, cloneColMgr);
            ClearPrivateList<BoxCollider>(ColMgrCollidersListField, cloneColMgr);

            // Build fresh RotatePivot -> MR_LockedPivot_<id> (BakedBlocks) -> Bounds (MapIgnore, fresh RaftBounds).
            GameObject cloneRotatePivotGo = new GameObject("RotatePivot");
            Transform cloneRotatePivot = cloneRotatePivotGo.transform;
            cloneRotatePivot.SetParent(cloneRaft.transform, false);
            cloneRotatePivot.localPosition = new Vector3(0f, rotatePivotLocalY, 0f);
            cloneRotatePivot.localRotation = Quaternion.identity;
            cloneRotatePivot.localScale = Vector3.one;

            GameObject cloneLockedPivotGo = new GameObject("MR_LockedPivot_" + shipId);
            cloneLockedPivotGo.layer = hostLockedPivot.gameObject.layer;
            Transform cloneLockedPivot = cloneLockedPivotGo.transform;
            cloneLockedPivot.SetParent(cloneRotatePivot, false);
            cloneLockedPivot.localPosition = Vector3.zero;
            cloneLockedPivot.localRotation = Quaternion.identity;
            cloneLockedPivot.localScale = Vector3.one;

            GameObject cloneBoundsGo = new GameObject("Bounds");
            cloneBoundsGo.layer = host.RaftBounds.gameObject.layer;
            cloneBoundsGo.transform.SetParent(cloneLockedPivot, false);
            cloneBoundsGo.transform.localPosition = Vector3.zero;
            cloneBoundsGo.transform.localRotation = Quaternion.identity;
            cloneBoundsGo.transform.localScale = Vector3.one;
            RaftBounds cloneBounds = cloneBoundsGo.AddComponent<RaftBounds>();

            // Attach a fresh filtered BlockCollisionConsolidator on MR_LockedPivot_<id> (BakedBlocks layer)
            // so guest ships expose a MeshCollider on MASK_GroundMask just like the host raft.
            BlockCollisionConsolidator cloneConsolidator = cloneLockedPivotGo.AddComponent<BlockCollisionConsolidator>();

            // Rewire all serialized cross-references to the clone's own components.
            if (RaftBodyField != null) RaftBodyField.SetValue(cloneRaft, cloneBody);
            if (RaftBuoyancyField != null) RaftBuoyancyField.SetValue(cloneRaft, cloneBuoyancy);
            cloneRaft.blockCollisionConsolidator = cloneConsolidator;
            cloneRaft.remoteAnchors = new List<Anchor_Stationary>();

            if (ColMgrBodyField != null) ColMgrBodyField.SetValue(cloneColMgr, cloneBody);
            if (ColMgrBuoyancyField != null) ColMgrBuoyancyField.SetValue(cloneColMgr, cloneBuoyancy);
            if (ColMgrBoundsField != null) ColMgrBoundsField.SetValue(cloneColMgr, cloneBounds);
            if (ColMgrBlockParentField != null) ColMgrBlockParentField.SetValue(cloneColMgr, cloneLockedPivot);

            if (BuoyancyRaftBoundsField != null) BuoyancyRaftBoundsField.SetValue(cloneBuoyancy, cloneBounds);
            if (BuoyancyLockedPivotField != null) BuoyancyLockedPivotField.SetValue(cloneBuoyancy, cloneLockedPivot);
            if (BuoyancyRotatePivotField != null) BuoyancyRotatePivotField.SetValue(cloneBuoyancy, cloneRotatePivot);

            // Rewire FollowTransform on BuoyancyScript to track THIS ship's Rigidbody transform (matching vanilla host).
            FollowTransform follow = cloneBuoyGo.GetComponent<FollowTransform>();
            if (follow != null && FollowTargetField != null)
            {
                FollowTargetField.SetValue(follow, cloneBody.transform);
            }

            // Attach ShipMarker to every key transform so GetShip(Transform) resolves cleanly.
            ShipRegistry.AttachMarker(shipRoot.transform, shipId);
            ShipRegistry.AttachMarker(cloneRaft.transform, shipId);
            ShipRegistry.AttachMarker(cloneRotatePivot, shipId);
            ShipRegistry.AttachMarker(cloneLockedPivot, shipId);
            ShipRegistry.AttachMarker(cloneBounds.transform, shipId);
            ShipRegistry.AttachMarker(cloneColMgr.transform, shipId);
            ShipRegistry.AttachMarker(cloneBuoyancy.transform, shipId);

            // Prepare isolated ShipState pointing to the guest ship's own filtered consolidator.
            ShipState state = new ShipState
            {
                LockedBuildPivot = cloneLockedPivot,
                Raft = cloneRaft,
                RaftBounds = cloneBounds,
                RaftCollisionManager = cloneColMgr,
                BlockCollisionConsolidator = cloneConsolidator,
                SteeringWheels = new List<SteeringWheel>(),
                Motors = new List<MotorWheel>(),
                VelocityManagerRaft = cloneRaft,
                MotorDirection = Vector3.zero,
                MotorStrength = 0,
                ExtraMotorStrength = 0,
                MotorSpeed = 0f,
                AllSails = new List<Sail>(),
                WeightManagerRaftBounds = cloneBounds,
                RaftDirection = new Vector3(0f, 0f, 1f),
                ThrowableAnchorRaft = cloneRaft,
                AllEngineControls = new List<EngineControls>(),
                EngineControlsAnchorsAreDown = false,
                PipeGroupAllPipes = new Dictionary<Vector3, Pipe>(),
                BitmaskTiles = new Dictionary<TileBitmaskType, List<BitmaskTile>>()
            };

            ShipInstance ship = new ShipInstance(shipId, ownerSteamId, factionId, state)
            {
                RootObject = shipRoot,
                Raft = cloneRaft,
                Body = cloneBody,
                Buoyancy = cloneBuoyancy,
                RaftBounds = cloneBounds,
                CollisionManager = cloneColMgr,
                Consolidator = cloneConsolidator,
                LockedPivot = cloneLockedPivot
            };

            // Register BEFORE activation so Awake/OnEnable hooks see the correct shipId.
            ShipRegistry.RegisterShip(ship);

            Quaternion rot = Quaternion.Euler(0f, rotY, 0f);
            Vector3 raftPos = new Vector3(worldPos.x, 0.4f, worldPos.z);
            Vector3 bodyPos = new Vector3(worldPos.x, 0.33f, worldPos.z);
            Vector3 buoyPos = new Vector3(worldPos.x, 0f, worldPos.z);

            try
            {
                // Place children BEFORE unparenting so Awake/OnEnable observe final world positions.
                shipRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                cloneRaft.transform.SetPositionAndRotation(raftPos, rot);
                cloneBody.transform.SetPositionAndRotation(bodyPos, rot);
                cloneBuoyancy.transform.SetPositionAndRotation(buoyPos, rot);
                cloneRotatePivot.localPosition = new Vector3(0f, rotatePivotLocalY, 0f);
                cloneRotatePivot.localRotation = Quaternion.identity;
                cloneLockedPivot.localPosition = Vector3.zero;
                cloneLockedPivot.localRotation = Quaternion.identity;
                cloneBounds.transform.localPosition = Vector3.zero;

                if (RaftAnchorPosField != null) RaftAnchorPosField.SetValue(cloneRaft, raftPos);
                if (RaftNetworkPosField != null) RaftNetworkPosField.SetValue(cloneRaft, raftPos);
                if (RaftNetworkYRotField != null) RaftNetworkYRotField.SetValue(cloneRaft, rotY);

                // Unparent wrapper to scene root (stays at world 0,0,0) -> triggers Awake/OnEnable on clones.
                shipRoot.transform.SetParent(null, false);
                shipRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                cloneBody.velocity = Vector3.zero;
                cloneBody.angularVelocity = Vector3.zero;
            }
            finally
            {
                // Always restore vanilla ComponentManager<T>.Value singletons!
                ComponentManager<Raft>.Value = savedRaft;
                ComponentManager<RaftBounds>.Value = savedBounds;
                ComponentManager<RaftCollisionManager>.Value = savedColMgr;
                ComponentManager<BlockCollisionConsolidator>.Value = savedConsol;
                UnityEngine.Object.Destroy(holder);
            }

            ship.LastMotorRecalcRotation = cloneRaft.transform.rotation;
            BoundsAndColliderPatches.EnableRaftCollisionMatrix(cloneColMgr);

            ModLog.Info($"[ShipFactory] Spawned guest ship {shipId} at ({worldPos.x:F1}, {worldPos.z:F1}) rotY={rotY:F1}");

            if (spawnStarter4x4 && Raft_Network.IsHost)
            {
                SpawnStarterFoundationGrid(ship, 4, broadcastToNetwork);
            }

            if (broadcastToNetwork && Raft_Network.IsHost)
            {
                MrNetTransport.BroadcastShipTable();
                MrNetTransport.BroadcastIndexMap();
            }

            return ship;
        }

        public static void SpawnStarterFoundationGrid(ShipInstance ship, int gridSize, bool broadcastBlocks)
        {
            if (ship == null || gridSize <= 0)
            {
                return;
            }

            Network_Player localPlayer = ComponentManager<Raft_Network>.Value != null
                ? ComponentManager<Raft_Network>.Value.GetLocalPlayer()
                : null;
            if (localPlayer == null || localPlayer.BlockCreator == null)
            {
                ModLog.Warning("[ShipFactory] Cannot spawn starter foundations: local BlockCreator unavailable.");
                return;
            }

            Item_Base foundationItem = ItemManager.GetItemByName("Block_Foundation");
            if (foundationItem == null)
            {
                ModLog.Warning("[ShipFactory] Cannot spawn starter foundations: Block_Foundation item not found.");
                return;
            }

            BlockCreator bc = localPlayer.BlockCreator;
            float offsetStart = -((gridSize - 1) * 1.5f) * 0.5f;

            using (ShipScope.Enter(ship))
            {
                ShipRegistry.PushPendingShipId(ship.ShipId);
                try
                {
                    for (int x = 0; x < gridSize; x++)
                    {
                        for (int z = 0; z < gridSize; z++)
                        {
                            Vector3 localPos = new Vector3(offsetStart + x * 1.5f, 0f, offsetStart + z * 1.5f);
                            uint blockObjIdx = SaveAndLoad.GetUniqueObjectIndex();
                            Block created = bc.CreateBlock(
                                foundationItem,
                                localPos,
                                Vector3.zero,
                                DPS.Default,
                                -1,
                                replicating: true,
                                blockObjIdx,
                                0u,
                                0u);
                            if (created != null)
                            {
                                ShipRegistry.RegisterBlockShip(created.ObjectIndex, ship.ShipId);
                                if (broadcastBlocks && localPlayer.Network != null && localPlayer.Network.PlayerCount > 1)
                                {
                                    Message_BlockCreator_PlaceBlock msg = new Message_BlockCreator_PlaceBlock(
                                        Messages.BlockCreator_PlaceBlock,
                                        bc,
                                        foundationItem.UniqueIndex,
                                        created.ObjectIndex,
                                        0u,
                                        0u,
                                        localPos,
                                        Vector3.zero,
                                        -1,
                                        DPS.Default);
                                    PlaceBlockMessageExt.SetShipId(msg, ship.ShipId);
                                    localPlayer.Network.RPC(
                                        msg,
                                        Target.Other,
                                        Steamworks.EP2PSend.k_EP2PSendReliable,
                                        NetworkChannel.Channel_Game);
                                }
                            }
                        }
                    }

                    if (ship.RaftBounds != null)
                    {
                        ship.RaftBounds.Initialize();
                    }
                    Physics.SyncTransforms();
                }
                finally
                {
                    ShipRegistry.PopPendingShipId();
                }
            }
        }

        public static bool DestroyGuestShip(ushort shipId)
        {
            if (shipId == 0)
            {
                return false;
            }
            ShipInstance ship = ShipRegistry.GetShip(shipId);
            if (ship == null)
            {
                return false;
            }

            ShipInstance host = ShipRegistry.EnsureHostShip();
            Transform hostPivot = host != null ? host.LockedPivot : null;

            // Safely unparent any local/remote players standing on this guest ship.
            Network_Player[] allPlayers = UnityEngine.Object.FindObjectsOfType<Network_Player>();
            if (allPlayers != null)
            {
                for (int i = 0; i < allPlayers.Length; i++)
                {
                    Network_Player p = allPlayers[i];
                    if (p == null) continue;
                    ushort pShip = ShipRegistry.GetShipId(p.transform);
                    if (pShip == shipId)
                    {
                        p.transform.SetParent(null, true);
                        if (p.PersonController != null && hostPivot != null)
                        {
                            BoardingPatches.SetPersonLockedPivot(p.PersonController, hostPivot);
                        }
                        if (p.IsLocalPlayer)
                        {
                            ShipRegistry.LocalPlayerShipId = 0;
                        }
                        ShipRegistry.SetPlayerShip(p.steamID.Id, 0);
                    }
                }
            }

            // Destroy blocks belonging to this guest ship and prune placedBlocks.
            List<Block> placed = BlockCreator.GetPlacedBlocks();
            int removedBlocks = 0;
            if (placed != null)
            {
                for (int i = placed.Count - 1; i >= 0; i--)
                {
                    Block b = placed[i];
                    if (b == null)
                    {
                        placed.RemoveAt(i);
                        continue;
                    }
                    ushort bShip = ShipRegistry.GetShipId(b.transform);
                    if (bShip == 0)
                    {
                        bShip = ShipRegistry.LookupBlockShipId(b.ObjectIndex);
                    }
                    if (bShip == shipId)
                    {
                        if (b.networkedBehaviour != null)
                        {
                            NetworkUpdateManager.RemoveBehaviour(b.networkedBehaviour);
                        }
                        ShipRegistry.RemoveBlockShip(b.ObjectIndex);
                        placed.RemoveAt(i);
                        UnityEngine.Object.Destroy(b.gameObject);
                        removedBlocks++;
                    }
                }
            }

            if (ship.RootObject != null)
            {
                UnityEngine.Object.Destroy(ship.RootObject);
            }
            for (int j = 0; j < ship.ExtraOwnedRoots.Count; j++)
            {
                if (ship.ExtraOwnedRoots[j] != null)
                {
                    UnityEngine.Object.Destroy(ship.ExtraOwnedRoots[j]);
                }
            }

            ShipRegistry.UnregisterShip(shipId);
            Physics.SyncTransforms();
            ModLog.Info($"[ShipFactory] Destroyed guest ship #{shipId} ({removedBlocks} block(s)).");
            return true;
        }

        public static int DestroyAllGuestShips()
        {
            List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
            if (guests.Count == 0)
            {
                return 0;
            }

            ShipInstance host = ShipRegistry.EnsureHostShip();
            Transform hostPivot = host != null ? host.LockedPivot : null;

            // Safely unparent any local/remote players standing on guest ships.
            Network_Player[] allPlayers = UnityEngine.Object.FindObjectsOfType<Network_Player>();
            if (allPlayers != null)
            {
                for (int i = 0; i < allPlayers.Length; i++)
                {
                    Network_Player p = allPlayers[i];
                    if (p == null) continue;
                    ushort pShip = ShipRegistry.GetShipId(p.transform);
                    if (pShip != 0)
                    {
                        p.transform.SetParent(null, true);
                        if (p.PersonController != null && hostPivot != null)
                        {
                            BoardingPatches.SetPersonLockedPivot(p.PersonController, hostPivot);
                        }
                        if (p.IsLocalPlayer)
                        {
                            ShipRegistry.LocalPlayerShipId = 0;
                        }
                        ShipRegistry.SetPlayerShip(p.steamID.Id, 0);
                    }
                }
            }

            // Destroy blocks belonging to guest ships and prune placedBlocks.
            List<Block> placed = BlockCreator.GetPlacedBlocks();
            if (placed != null)
            {
                for (int i = placed.Count - 1; i >= 0; i--)
                {
                    Block b = placed[i];
                    if (b == null)
                    {
                        placed.RemoveAt(i);
                        continue;
                    }
                    ushort bShip = ShipRegistry.GetShipId(b.transform);
                    if (bShip == 0)
                    {
                        bShip = ShipRegistry.LookupBlockShipId(b.ObjectIndex);
                    }
                    if (bShip != 0)
                    {
                        if (b.networkedBehaviour != null)
                        {
                            NetworkUpdateManager.RemoveBehaviour(b.networkedBehaviour);
                        }
                        ShipRegistry.RemoveBlockShip(b.ObjectIndex);
                        placed.RemoveAt(i);
                        UnityEngine.Object.Destroy(b.gameObject);
                    }
                }
            }

            int removed = guests.Count;
            ShipRegistry.ClearAll(destroyGuestObjects: true);
            ShipRegistry.EnsureHostShip();
            ModLog.Info($"[ShipFactory] Destroyed {removed} guest ship(s).");
            return removed;
        }

        private static void DestroyAllComponents<T>(GameObject root) where T : Component
        {
            if (root == null) return;
            T[] comps = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(comps[i]);
                }
            }
        }

        private static void ClearPrivateList<T>(FieldInfo field, object instance)
        {
            if (field == null || instance == null)
            {
                return;
            }
            List<T> list = field.GetValue(instance) as List<T>;
            if (list != null)
            {
                list.Clear();
            }
        }
    }
}
