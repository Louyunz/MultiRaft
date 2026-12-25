using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using FMODUnity;
using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.Patches;
using UnityEngine;

namespace MultiRaftCore.Factory
{
    /// <summary>
    /// M0 diagnostic utility: exports the live Raft rig hierarchy and serialized cross-references
    /// to &lt;BepInExRoot&gt;/MultiRaft_HierarchyDump.txt so unified-root vs split-root cloning can be verified in-game.
    /// </summary>
    public static class SceneHierarchyDumper
    {
        public static string LastDumpPath { get; private set; }

        public static string DumpRaftHierarchy(string reason)
        {
            StringBuilder sb = new StringBuilder(4096);
            sb.AppendLine("=== MultiRaftCore Raft Hierarchy Dump ===");
            sb.AppendLine("Timestamp: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Reason: " + (reason ?? "manual"));
            sb.AppendLine();

            GameManager gm = SingletonGeneric<GameManager>.Singleton;
            sb.AppendLine("[GameManager]");
            if (gm == null)
            {
                sb.AppendLine("  (null)");
            }
            else
            {
                AppendRef(sb, "raftTransform", gm.raftTransform);
                AppendRef(sb, "lockedPivot", gm.lockedPivot);
                AppendRef(sb, "buoyancy", gm.buoyancy != null ? gm.buoyancy.transform : null);
                AppendRef(sb, "buoyancyPivot", gm.buoyancyPivot);
                AppendRef(sb, "raftColliderParent", gm.raftColliderParent);
                AppendRef(sb, "raftFollowParent", gm.raftFollowParent);
                AppendRef(sb, "water", gm.water != null ? gm.water.transform : null);
            }

            sb.AppendLine();
            sb.AppendLine("[ComponentManager]");
            Raft raft = ComponentManager<Raft>.Value;
            RaftBounds bounds = ComponentManager<RaftBounds>.Value;
            RaftCollisionManager colMgr = ComponentManager<RaftCollisionManager>.Value;
            BlockCollisionConsolidator consol = ComponentManager<BlockCollisionConsolidator>.Value;

            AppendRef(sb, "Raft", raft != null ? raft.transform : null);
            AppendRef(sb, "RaftBounds", bounds != null ? bounds.transform : null);
            AppendRef(sb, "RaftCollisionManager", colMgr != null ? colMgr.transform : null);
            AppendRef(sb, "BlockCollisionConsolidator", consol != null ? consol.transform : null);

            sb.AppendLine();
            sb.AppendLine("[GameMode]");
            SO_GameModeValue gmVal = GameModeValueManager.GetCurrentGameModeValue();
            if (gmVal == null)
            {
                sb.AppendLine("  (null)");
            }
            else
            {
                sb.AppendLine($"  gameMode={gmVal.gameMode}, isRaftAlwaysAnchored={gmVal.raftSpecificVariables.isRaftAlwaysAnchored}, handleRaftCollision={gmVal.raftSpecificVariables.handleRaftCollision}, usesBuoyancy={gmVal.raftSpecificVariables.usesBuoyancy}");
            }

            sb.AppendLine();
            sb.AppendLine("[Serialized Field Targets]");
            if (raft != null)
            {
                AppendFieldRef<Raft, Rigidbody>(sb, raft, "body", r => r != null ? r.transform : null);
                AppendFieldRef<Raft, Buoyancy>(sb, raft, "buoyancy", b => b != null ? b.transform : null);
                AppendFieldRef<Raft, StudioEventEmitter>(sb, raft, "eventEmitter_idle", e => e != null ? e.transform : null);
                AppendRef(sb, "Raft.blockCollisionConsolidator", raft.blockCollisionConsolidator != null ? raft.blockCollisionConsolidator.transform : null);
            }
            if (colMgr != null)
            {
                AppendFieldRef<RaftCollisionManager, Rigidbody>(sb, colMgr, "body", r => r != null ? r.transform : null);
                AppendFieldRef<RaftCollisionManager, Buoyancy>(sb, colMgr, "buoyancy", b => b != null ? b.transform : null);
                AppendFieldRef<RaftCollisionManager, RaftBounds>(sb, colMgr, "raftBounds", rb => rb != null ? rb.transform : null);
                AppendFieldRef<RaftCollisionManager, Transform>(sb, colMgr, "blockParent", t => t);
            }
            if (gm != null && gm.buoyancy != null)
            {
                Buoyancy buoy = gm.buoyancy;
                AppendFieldRef<Buoyancy, RaftBounds>(sb, buoy, "raftBounds", rb => rb != null ? rb.transform : null);
                AppendFieldRef<Buoyancy, Transform>(sb, buoy, "lockedPivot", t => t);
                AppendFieldRef<Buoyancy, Transform>(sb, buoy, "rotatePivot", t => t);
                AppendFieldRef<Buoyancy, Transform>(sb, buoy, "pointL", t => t);
                AppendFieldRef<Buoyancy, Transform>(sb, buoy, "pointR", t => t);
                AppendFieldRef<Buoyancy, Transform>(sb, buoy, "pointT", t => t);
                AppendFieldRef<Buoyancy, Transform>(sb, buoy, "pointB", t => t);
                AppendFieldRef<Buoyancy, Transform>(sb, buoy, "pointC", t => t);
                FollowTransform ft = buoy.GetComponent<FollowTransform>();
                if (ft != null)
                {
                    AppendFieldRef<FollowTransform, Transform>(sb, ft, "target", t => t);
                }
            }

            sb.AppendLine();
            sb.AppendLine("[MultiRaftCore Active Ships]");
            FieldInfo colBlocksField = AccessTools.Field(typeof(RaftCollisionManager), "blocks");
            FieldInfo buoyRotPivotField = AccessTools.Field(typeof(Buoyancy), "rotatePivot");
            List<ShipInstance> ships = ShipRegistry.GetAllShipsSnapshot();
            for (int i = 0; i < ships.Count; i++)
            {
                ShipInstance s = ships[i];
                FollowTransform sFt = s.Buoyancy != null ? s.Buoyancy.GetComponent<FollowTransform>() : null;
                Transform sFollowTarget = sFt != null ? AccessTools.Field(typeof(FollowTransform), "target")?.GetValue(sFt) as Transform : null;
                Transform sRotPivot = s.Buoyancy != null && buoyRotPivotField != null ? buoyRotPivotField.GetValue(s.Buoyancy) as Transform : null;
                int cmBlocks = -1;
                if (s.CollisionManager != null && colBlocksField != null)
                {
                    List<Vector3> bl = colBlocksField.GetValue(s.CollisionManager) as List<Vector3>;
                    cmBlocks = bl != null ? bl.Count : 0;
                }
                sb.AppendLine($"  Ship #{s.ShipId} (host={s.IsHostShip}): root={GetTransformPath(s.RootObject != null ? s.RootObject.transform : null)}");
                sb.AppendLine($"    Raft={GetTransformPath(s.Raft != null ? s.Raft.transform : null)}");
                sb.AppendLine($"    Body={GetTransformPath(s.Body != null ? s.Body.transform : null)}");
                sb.AppendLine($"    Buoyancy={GetTransformPath(s.Buoyancy != null ? s.Buoyancy.transform : null)} | FollowTarget={GetTransformPath(sFollowTarget)}");
                sb.AppendLine($"    RotatePivot={GetTransformPath(sRotPivot)}");
                sb.AppendLine($"    LockedPivot={GetTransformPath(s.LockedPivot)}");
                sb.AppendLine($"    Bounds: walkable={(s.RaftBounds != null ? s.RaftBounds.WalkableBlocksCount : -1)}, foundations={(s.RaftBounds != null ? s.RaftBounds.FoundationCount : -1)}");
                sb.AppendLine($"    ColMgr: children={(s.CollisionManager != null ? s.CollisionManager.transform.childCount : -1)}, gridBlocks={cmBlocks}");
            }

            sb.AppendLine();
            sb.AppendLine("[LayerMasks & Physics Matrix]");
            sb.AppendLine($"  MASK_GroundMask: {FormatLayerMask(LayerMasks.MASK_GroundMask)}");
            sb.AppendLine($"  MASK_GroundMask_Raft: {FormatLayerMask(LayerMasks.MASK_GroundMask_Raft)}");
            sb.AppendLine($"  MASK_GroundMask_NonRaft: {FormatLayerMask(LayerMasks.MASK_GroundMask_NonRaft)}");
            sb.AppendLine($"  MASK_Block: {FormatLayerMask(LayerMasks.MASK_Block)}");
            int raftColLayer = LayerMask.NameToLayer("RaftCollision");
            sb.AppendLine($"  RaftCollision layer={raftColLayer}, ignoreSelf={((raftColLayer >= 0) ? Physics.GetIgnoreLayerCollision(raftColLayer, raftColLayer).ToString() : "n/a")}");
            if (colMgr != null && colMgr.transform.childCount > 0)
            {
                Transform child = colMgr.transform.GetChild(0);
                int childLayer = child.gameObject.layer;
                sb.AppendLine($"  ColMgr child[0]={child.name} layer={childLayer} ({LayerMask.LayerToName(childLayer)}), ignoreSelf={Physics.GetIgnoreLayerCollision(childLayer, childLayer)}");
            }

            sb.AppendLine();
            sb.AppendLine("[Local Player Boarding]");
            Network_Player lp = ComponentManager<Raft_Network>.Value != null
                ? ComponentManager<Raft_Network>.Value.GetLocalPlayer()
                : null;
            if (lp == null)
            {
                sb.AppendLine("  (local player null)");
            }
            else
            {
                Transform pcPivot = lp.PersonController != null ? BoardingPatches.GetPersonLockedPivot(lp.PersonController) : null;
                sb.AppendLine($"  parent={GetTransformPath(lp.transform.parent)}");
                sb.AppendLine($"  PersonController.lockedPivot={GetTransformPath(pcPivot)}");
                sb.AppendLine($"  HasRaftAsParent={(lp.PersonController != null ? lp.PersonController.HasRaftAsParent.ToString() : "n/a")}, controllerType={(lp.PersonController != null ? lp.PersonController.controllerType.ToString() : "n/a")}, LocalPlayerShipId={ShipRegistry.LocalPlayerShipId}");
            }

            sb.AppendLine();
            sb.AppendLine("[Sample Block Colliders]");
            DumpSampleFoundation(sb, 0);
            for (int i = 0; i < ships.Count; i++)
            {
                if (ships[i].ShipId != 0)
                {
                    DumpSampleFoundation(sb, ships[i].ShipId);
                    break;
                }
            }

            sb.AppendLine();
            sb.AppendLine("[Roots Tree (max depth 4)]");
            if (raft != null)
            {
                Transform root = raft.transform.root;
                sb.AppendLine("  Root of Raft: " + root.name);
                DumpTree(sb, root, 2, 4);
            }
            if (colMgr != null && (raft == null || colMgr.transform.root != raft.transform.root))
            {
                Transform root = colMgr.transform.root;
                sb.AppendLine("  Root of RaftCollisionManager: " + root.name);
                DumpTree(sb, root, 2, 4);
            }
            if (bounds != null && (raft == null || bounds.transform.root != raft.transform.root)
                && (colMgr == null || bounds.transform.root != colMgr.transform.root))
            {
                Transform root = bounds.transform.root;
                sb.AppendLine("  Root of RaftBounds: " + root.name);
                DumpTree(sb, root, 2, 4);
            }
            if (gm != null && gm.buoyancy != null
                && (raft == null || gm.buoyancy.transform.root != raft.transform.root)
                && (colMgr == null || gm.buoyancy.transform.root != colMgr.transform.root)
                && (bounds == null || gm.buoyancy.transform.root != bounds.transform.root))
            {
                Transform root = gm.buoyancy.transform.root;
                sb.AppendLine("  Root of Buoyancy: " + root.name);
                DumpTree(sb, root, 2, 4);
            }

            string text = sb.ToString();
            string outPath = Path.Combine(Paths.BepInExRootPath, "MultiRaft_HierarchyDump.txt");
            try
            {
                File.WriteAllText(outPath, text, Encoding.UTF8);
                LastDumpPath = outPath;
                ModLog.Info("[HierarchyDump] Wrote dump to " + outPath);
            }
            catch (Exception ex)
            {
                ModLog.Warning("[HierarchyDump] Failed to write dump file: " + ex.Message);
            }

            return outPath;
        }

        private static string FormatLayerMask(LayerMask mask)
        {
            int val = mask.value;
            StringBuilder names = new StringBuilder();
            for (int i = 0; i < 32; i++)
            {
                if ((val & (1 << i)) != 0)
                {
                    if (names.Length > 0) names.Append(", ");
                    string name = LayerMask.LayerToName(i);
                    names.Append(string.IsNullOrEmpty(name) ? i.ToString() : $"{name}({i})");
                }
            }
            return names.Length > 0 ? names.ToString() : "(none)";
        }

        private static void DumpSampleFoundation(StringBuilder sb, ushort shipId)
        {
            List<Block> placed = BlockCreator.GetPlacedBlocks();
            if (placed == null)
            {
                sb.AppendLine($"  Ship #{shipId}: placedBlocks is null");
                return;
            }
            Block sample = null;
            for (int i = 0; i < placed.Count; i++)
            {
                Block b = placed[i];
                if (b == null || b.buildableItem == null) continue;
                if (ShipRegistry.GetShipId(b.transform) != shipId) continue;
                if (b.buildableItem.UniqueName == "Block_Foundation")
                {
                    sample = b;
                    break;
                }
            }
            if (sample == null)
            {
                sb.AppendLine($"  Ship #{shipId}: no Block_Foundation found");
                return;
            }
            sb.AppendLine($"  Ship #{shipId} sample={sample.name} pos={sample.transform.position} blockColliders={(sample.blockColliders != null ? sample.blockColliders.Length : -1)} onoffColliders={(sample.onoffColliders != null ? sample.onoffColliders.Length : -1)}");
            Collider[] cols = sample.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider c = cols[i];
                if (c == null) continue;
                sb.AppendLine($"    - {c.name} type={c.GetType().Name} enabled={c.enabled} isTrigger={c.isTrigger} layer={LayerMask.LayerToName(c.gameObject.layer)} center={c.bounds.center} size={c.bounds.size}");
            }
        }

        private static void AppendRef(StringBuilder sb, string label, Transform t)
        {
            sb.AppendLine($"  {label}: {GetTransformPath(t)}");
        }

        private static void AppendFieldRef<TOwner, TField>(
            StringBuilder sb,
            TOwner owner,
            string fieldName,
            Func<TField, Transform> selector)
            where TField : class
        {
            try
            {
                var f = AccessTools.Field(typeof(TOwner), fieldName);
                if (f == null)
                {
                    sb.AppendLine($"  {typeof(TOwner).Name}.{fieldName}: <field missing>");
                    return;
                }
                TField val = f.GetValue(owner) as TField;
                sb.AppendLine($"  {typeof(TOwner).Name}.{fieldName}: {GetTransformPath(selector(val))}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  {typeof(TOwner).Name}.{fieldName}: <error: {ex.Message}>");
            }
        }

        private static string GetTransformPath(Transform t)
        {
            if (t == null)
            {
                return "(null)";
            }
            string path = t.name;
            Transform cur = t.parent;
            while (cur != null)
            {
                path = cur.name + "/" + path;
                cur = cur.parent;
            }
            return $"{path} [pos={t.position}, localPos={t.localPosition}, layer={LayerMask.LayerToName(t.gameObject.layer)}]";
        }

        private static void DumpTree(StringBuilder sb, Transform node, int indent, int maxDepth)
        {
            if (node == null || maxDepth < 0)
            {
                return;
            }
            string pad = new string(' ', indent * 2);
            Component[] comps = node.GetComponents<Component>();
            StringBuilder compList = new StringBuilder();
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] == null) continue;
                if (compList.Length > 0) compList.Append(", ");
                compList.Append(comps[i].GetType().Name);
            }
            sb.AppendLine($"{pad}- {node.name} [{compList}] (children={node.childCount})");

            // Avoid dumping thousands of placed block children.
            if (node.name.ToLowerInvariant().Contains("locked") && node.childCount > 12)
            {
                sb.AppendLine($"{pad}  ... ({node.childCount} children skipped)");
                return;
            }

            int limit = Math.Min(node.childCount, 24);
            for (int i = 0; i < limit; i++)
            {
                DumpTree(sb, node.GetChild(i), indent + 1, maxDepth - 1);
            }
            if (node.childCount > limit)
            {
                sb.AppendLine($"{pad}  ... (+{node.childCount - limit} more children)");
            }
        }
    }
}
