using System;
using System.IO;
using System.Text;
using BepInEx;
using HarmonyLib;
using MultiRaftCore.Core;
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
            sb.AppendLine("[Serialized Field Targets]");
            if (raft != null)
            {
                AppendFieldRef<Raft, Rigidbody>(sb, raft, "body", r => r != null ? r.transform : null);
                AppendFieldRef<Raft, Buoyancy>(sb, raft, "buoyancy", b => b != null ? b.transform : null);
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
