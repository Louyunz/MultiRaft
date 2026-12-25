using System;
using System.Collections.Generic;
using System.Reflection;
using FMODUnity;
using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.Networking;
using UnityEngine;

namespace MultiRaftCore.Factory
{
    /// <summary>
    /// M0 ShipFactory: clones the vanilla Raft rig (Raft + Rigidbody + Buoyancy + RaftBounds + RaftCollisionManager)
    /// under an inactive holder so Awake/OnEnable are deferred until cloned state is scrubbed and ComponentManager
    /// snapshots are protected. Supports both unified-root and split-root scene hierarchies.
    /// </summary>
    public static class ShipFactory
    {
        private static readonly FieldInfo RaftBodyField = AccessTools.Field(typeof(Raft), "body");
        private static readonly FieldInfo RaftBuoyancyField = AccessTools.Field(typeof(Raft), "buoyancy");
        private static readonly FieldInfo RaftAnchorPosField = AccessTools.Field(typeof(Raft), "anchorPosition");
        private static readonly FieldInfo RaftNetworkPosField = AccessTools.Field(typeof(Raft), "networkPosition");
        private static readonly FieldInfo RaftIdleEmitterField = AccessTools.Field(typeof(Raft), "eventEmitter_idle");

        private static readonly FieldInfo BuoyancyRaftBoundsField = AccessTools.Field(typeof(Buoyancy), "raftBounds");
        private static readonly FieldInfo BuoyancyLockedPivotField = AccessTools.Field(typeof(Buoyancy), "lockedPivot");
        private static readonly FieldInfo BuoyancyRotatePivotField = AccessTools.Field(typeof(Buoyancy), "rotatePivot");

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
                ModLog.Error("[ShipFactory] Host lockedPivot is null; cannot safely detach blocks during clone.");
                return null;
            }

            // Snapshot global ComponentManager<T> values before activating any clone.
            Raft savedRaft = ComponentManager<Raft>.Value;
            RaftBounds savedBounds = ComponentManager<RaftBounds>.Value;
            RaftCollisionManager savedColMgr = ComponentManager<RaftCollisionManager>.Value;
            BlockCollisionConsolidator savedConsol = ComponentManager<BlockCollisionConsolidator>.Value;

            GameObject holder = new GameObject("MR_SpawnHolder_" + shipId);
            holder.SetActive(false);

            Transform origPivotParent = hostLockedPivot.parent;
            Vector3 origPivotLocalPos = hostLockedPivot.localPosition;
            Quaternion origPivotLocalRot = hostLockedPivot.localRotation;
            Vector3 origPivotLocalScale = hostLockedPivot.localScale;
            int origPivotSiblingIndex = hostLockedPivot.GetSiblingIndex();

            GameObject primaryCloneRoot = null;
            List<GameObject> extraCloneRoots = new List<GameObject>();

            Raft cloneRaft = null;
            RaftBounds cloneBounds = null;
            RaftCollisionManager cloneColMgr = null;
            Buoyancy cloneBuoyancy = null;
            Rigidbody cloneBody = null;
            Transform cloneLockedPivot = null;

            try
            {
                // Detach host lockedPivot temporarily so host blocks and players are NOT cloned.
                hostLockedPivot.SetParent(null, true);

                List<Transform> componentRoots = CollectDistinctRigRoots(host);
                if (componentRoots.Count == 1)
                {
                    // Unified-root path
                    Transform srcRoot = componentRoots[0];
                    primaryCloneRoot = UnityEngine.Object.Instantiate(srcRoot.gameObject, holder.transform);
                    primaryCloneRoot.name = $"MR_Ship_{shipId}_{srcRoot.name}";

                    cloneRaft = primaryCloneRoot.GetComponentInChildren<Raft>(true);
                    cloneBounds = primaryCloneRoot.GetComponentInChildren<RaftBounds>(true);
                    cloneColMgr = primaryCloneRoot.GetComponentInChildren<RaftCollisionManager>(true);
                    cloneBuoyancy = primaryCloneRoot.GetComponentInChildren<Buoyancy>(true);
                }
                else
                {
                    // Split-root path: clone each distinct root and rewire serialized references.
                    ModLog.Info($"[ShipFactory] Using split-root clone path ({componentRoots.Count} roots) for ship {shipId}.");
                    for (int i = 0; i < componentRoots.Count; i++)
                    {
                        GameObject cloned = UnityEngine.Object.Instantiate(componentRoots[i].gameObject, holder.transform);
                        cloned.name = $"MR_Ship_{shipId}_Part{i}_{componentRoots[i].name}";
                        if (primaryCloneRoot == null)
                        {
                            primaryCloneRoot = cloned;
                        }
                        else
                        {
                            extraCloneRoots.Add(cloned);
                        }

                        if (cloneRaft == null) cloneRaft = cloned.GetComponentInChildren<Raft>(true);
                        if (cloneBounds == null) cloneBounds = cloned.GetComponentInChildren<RaftBounds>(true);
                        if (cloneColMgr == null) cloneColMgr = cloned.GetComponentInChildren<RaftCollisionManager>(true);
                        if (cloneBuoyancy == null) cloneBuoyancy = cloned.GetComponentInChildren<Buoyancy>(true);
                    }
                }
            }
            finally
            {
                // Always restore host lockedPivot immediately.
                hostLockedPivot.SetParent(origPivotParent, false);
                hostLockedPivot.localPosition = origPivotLocalPos;
                hostLockedPivot.localRotation = origPivotLocalRot;
                hostLockedPivot.localScale = origPivotLocalScale;
                hostLockedPivot.SetSiblingIndex(origPivotSiblingIndex);
            }

            if (cloneRaft == null || cloneBounds == null || cloneColMgr == null || cloneBuoyancy == null)
            {
                ModLog.Error($"[ShipFactory] Cloned rig missing core component (raft={cloneRaft != null}, bounds={cloneBounds != null}, colMgr={cloneColMgr != null}, buoy={cloneBuoyancy != null}).");
                UnityEngine.Object.Destroy(holder);
                return null;
            }

            cloneBody = cloneColMgr.GetComponent<Rigidbody>();
            if (cloneBody == null && RaftBodyField != null)
            {
                cloneBody = RaftBodyField.GetValue(cloneRaft) as Rigidbody;
            }
            if (cloneBody == null)
            {
                cloneBody = primaryCloneRoot.GetComponentInChildren<Rigidbody>(true);
            }

            // Rewire cross-references (essential for split-root layouts, harmless for unified-root).
            if (RaftBodyField != null) RaftBodyField.SetValue(cloneRaft, cloneBody);
            if (RaftBuoyancyField != null) RaftBuoyancyField.SetValue(cloneRaft, cloneBuoyancy);
            if (ColMgrBodyField != null) ColMgrBodyField.SetValue(cloneColMgr, cloneBody);
            if (ColMgrBuoyancyField != null) ColMgrBuoyancyField.SetValue(cloneColMgr, cloneBuoyancy);
            if (ColMgrBoundsField != null) ColMgrBoundsField.SetValue(cloneColMgr, cloneBounds);
            if (BuoyancyRaftBoundsField != null) BuoyancyRaftBoundsField.SetValue(cloneBuoyancy, cloneBounds);

            // Scrub cloned consolidators so guest blocks retain their own colliders.
            BlockCollisionConsolidator[] clonedConsolidators = holder.GetComponentsInChildren<BlockCollisionConsolidator>(true);
            for (int i = 0; i < clonedConsolidators.Length; i++)
            {
                UnityEngine.Object.DestroyImmediate(clonedConsolidators[i]);
            }
            cloneRaft.blockCollisionConsolidator = null;

            // Scrub cloned RaftBounds walkable blocks list.
            if (cloneBounds.walkableBlocks != null)
            {
                cloneBounds.walkableBlocks.Clear();
            }
            else
            {
                cloneBounds.walkableBlocks = new List<Block>();
            }
            cloneBounds.FoundationCount = 0;

            // Destroy cloned pooled BoxCollider children under RaftCollisionManager and clear private lists.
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

            // Create a clean empty lockedPivot under cloneBuoyancy.rotatePivot.
            Transform rotatePivot = BuoyancyRotatePivotField != null
                ? BuoyancyRotatePivotField.GetValue(cloneBuoyancy) as Transform
                : cloneBuoyancy.transform;
            if (rotatePivot == null)
            {
                rotatePivot = cloneBuoyancy.transform;
            }

            // Remove any stray cloned lockedPivot placeholder that wasn't the detached host pivot.
            Transform existingClonedPivot = BuoyancyLockedPivotField != null
                ? BuoyancyLockedPivotField.GetValue(cloneBuoyancy) as Transform
                : null;
            if (existingClonedPivot != null && existingClonedPivot != hostLockedPivot
                && existingClonedPivot.IsChildOf(holder.transform))
            {
                UnityEngine.Object.DestroyImmediate(existingClonedPivot.gameObject);
            }

            GameObject pivotGo = new GameObject("MR_LockedPivot_" + shipId);
            cloneLockedPivot = pivotGo.transform;
            cloneLockedPivot.SetParent(rotatePivot, false);
            cloneLockedPivot.localPosition = Vector3.zero;
            cloneLockedPivot.localRotation = Quaternion.identity;
            cloneLockedPivot.localScale = Vector3.one;

            if (BuoyancyLockedPivotField != null) BuoyancyLockedPivotField.SetValue(cloneBuoyancy, cloneLockedPivot);
            if (ColMgrBlockParentField != null) ColMgrBlockParentField.SetValue(cloneColMgr, cloneLockedPivot);

            cloneRaft.remoteAnchors = new List<Anchor_Stationary>();

            // Attach ShipMarker to every key transform so GetShip(Transform) resolves cleanly from any child.
            ShipRegistry.AttachMarker(cloneLockedPivot, shipId);
            ShipRegistry.AttachMarker(cloneRaft.transform, shipId);
            ShipRegistry.AttachMarker(cloneBounds.transform, shipId);
            ShipRegistry.AttachMarker(cloneColMgr.transform, shipId);
            ShipRegistry.AttachMarker(cloneBuoyancy.transform, shipId);

            // Prepare isolated ShipState (Consolidator deliberately null so guest blocks keep colliders).
            ShipState state = new ShipState
            {
                LockedBuildPivot = cloneLockedPivot,
                Raft = cloneRaft,
                RaftBounds = cloneBounds,
                RaftCollisionManager = cloneColMgr,
                BlockCollisionConsolidator = null,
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
                EngineControlsAnchorsAreDown = false
            };

            ShipInstance ship = new ShipInstance(shipId, ownerSteamId, factionId, state)
            {
                RootObject = primaryCloneRoot,
                Raft = cloneRaft,
                Body = cloneBody,
                Buoyancy = cloneBuoyancy,
                RaftBounds = cloneBounds,
                CollisionManager = cloneColMgr,
                LockedPivot = cloneLockedPivot
            };
            ship.ExtraOwnedRoots.AddRange(extraCloneRoots);

            // Register BEFORE activation so Awake/OnEnable hooks see the correct shipId.
            ShipRegistry.RegisterShip(ship);

            Quaternion rot = Quaternion.Euler(0f, rotY, 0f);
            Vector3 flatPos = new Vector3(worldPos.x, 0f, worldPos.z);

            try
            {
                // Unparent clones from inactive holder -> triggers Awake/OnEnable.
                primaryCloneRoot.transform.SetParent(null, false);
                for (int i = 0; i < extraCloneRoots.Count; i++)
                {
                    extraCloneRoots[i].transform.SetParent(null, false);
                }

                // Place ship at desired world position and rotation.
                cloneRaft.transform.SetPositionAndRotation(flatPos, rot);
                if (cloneBody != null)
                {
                    cloneBody.transform.SetPositionAndRotation(flatPos, rot);
                    cloneBody.velocity = Vector3.zero;
                    cloneBody.angularVelocity = Vector3.zero;
                }
                cloneBounds.transform.SetPositionAndRotation(flatPos, rot);
                if (!cloneBuoyancy.transform.IsChildOf(cloneRaft.transform) &&
                    (cloneBody == null || !cloneBuoyancy.transform.IsChildOf(cloneBody.transform)))
                {
                    cloneBuoyancy.transform.SetPositionAndRotation(flatPos, rot);
                }
                rotatePivot.SetPositionAndRotation(flatPos, rot);
                cloneLockedPivot.localPosition = Vector3.zero;
                cloneLockedPivot.localRotation = Quaternion.identity;

                if (RaftAnchorPosField != null) RaftAnchorPosField.SetValue(cloneRaft, flatPos);
                if (RaftNetworkPosField != null) RaftNetworkPosField.SetValue(cloneRaft, flatPos);

                // Keep idle emitter attached to guest ship transform instead of hijacking local player audio.
                StudioEventEmitter emitter = RaftIdleEmitterField != null
                    ? RaftIdleEmitterField.GetValue(cloneRaft) as StudioEventEmitter
                    : null;
                if (emitter != null)
                {
                    emitter.transform.SetParent(cloneRaft.transform, false);
                    emitter.transform.localPosition = Vector3.zero;
                }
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

            ModLog.Info($"[ShipFactory] Spawned guest ship {shipId} at ({flatPos.x:F1}, {flatPos.z:F1}) rotY={rotY:F1}");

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
                    if (ship.CollisionManager != null)
                    {
                        ship.CollisionManager.Initialize();
                    }
                }
                finally
                {
                    ShipRegistry.PopPendingShipId();
                }
            }
        }

        private static List<Transform> CollectDistinctRigRoots(ShipInstance host)
        {
            List<Transform> candidates = new List<Transform>();
            AddIfValid(candidates, host.Raft != null ? host.Raft.transform : null);
            AddIfValid(candidates, host.CollisionManager != null ? host.CollisionManager.transform : null);
            AddIfValid(candidates, host.RaftBounds != null ? host.RaftBounds.transform : null);
            AddIfValid(candidates, host.Buoyancy != null ? host.Buoyancy.transform : null);

            // Try to find the lowest common non-manager ancestor if all components share a root.
            if (candidates.Count > 1)
            {
                Transform lca = FindLowestCommonAncestor(candidates);
                if (lca != null && lca.GetComponent<GameManager>() == null)
                {
                    return new List<Transform> { lca };
                }
            }

            // Otherwise keep the top-most non-manager roots that aren't ancestors of each other.
            List<Transform> distinct = new List<Transform>();
            for (int i = 0; i < candidates.Count; i++)
            {
                Transform t = candidates[i];
                bool covered = false;
                for (int j = 0; j < distinct.Count; j++)
                {
                    if (t == distinct[j] || t.IsChildOf(distinct[j]))
                    {
                        covered = true;
                        break;
                    }
                    if (distinct[j].IsChildOf(t))
                    {
                        distinct[j] = t;
                        covered = true;
                        break;
                    }
                }
                if (!covered)
                {
                    distinct.Add(t);
                }
            }
            return distinct;
        }

        private static void AddIfValid(List<Transform> list, Transform t)
        {
            if (t != null && !list.Contains(t))
            {
                list.Add(t);
            }
        }

        private static Transform FindLowestCommonAncestor(List<Transform> transforms)
        {
            if (transforms.Count == 0)
            {
                return null;
            }
            List<Transform> chain = GetAncestorChain(transforms[0]);
            for (int i = 1; i < transforms.Count; i++)
            {
                Transform cur = transforms[i];
                Transform match = null;
                while (cur != null)
                {
                    if (chain.Contains(cur))
                    {
                        match = cur;
                        break;
                    }
                    cur = cur.parent;
                }
                if (match == null)
                {
                    return null;
                }
                int idx = chain.IndexOf(match);
                chain.RemoveRange(0, idx);
            }
            return chain.Count > 0 ? chain[0] : null;
        }

        private static List<Transform> GetAncestorChain(Transform t)
        {
            List<Transform> chain = new List<Transform>();
            while (t != null)
            {
                chain.Add(t);
                t = t.parent;
            }
            return chain;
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
