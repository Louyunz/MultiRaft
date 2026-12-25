using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MultiRaftCore.Core;
using UnityEngine;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M2: Isolates RaftBounds per ship, forwards RemovedWalkableBlocks to guest ships,
    /// prevents guest blocks from entering the host BlockCollisionConsolidator, and optionally
    /// filters cross-ship collider support in GizmoBox.IsColliding during stability checks.
    /// </summary>
    [HarmonyPatch]
    internal static class BoundsAndColliderPatches
    {
        private static bool _forwardingRemove;

        [HarmonyPatch(typeof(RaftBounds), "OnCreateBlock")]
        [HarmonyPrefix]
        private static bool RaftBounds_OnCreateBlock_Prefix(RaftBounds __instance, Block block)
        {
            if (block == null)
            {
                return false;
            }
            ushort myShipId = ShipRegistry.GetShipId(__instance.transform);
            ushort blockShipId = ShipRegistry.GetShipId(block.transform);
            return myShipId == blockShipId;
        }

        [HarmonyPatch(typeof(RaftBounds), nameof(RaftBounds.Initialize))]
        [HarmonyPrefix]
        private static bool RaftBounds_Initialize_Prefix(RaftBounds __instance)
        {
            ushort myShipId = ShipRegistry.GetShipId(__instance.transform);
            List<Block> placedBlocks = BlockCreator.GetPlacedBlocks();
            if (placedBlocks == null)
            {
                return false;
            }

            __instance.ClearWalkableBlocks();
            for (int i = 0; i < placedBlocks.Count; i++)
            {
                Block block = placedBlocks[i];
                if (block != null && block.IsWalkable() && ShipRegistry.GetShipId(block.transform) == myShipId)
                {
                    __instance.AddWalkableBlock(block, replicating: false, updateBounds: false);
                }
            }
            __instance.UpdateBounds();
            return false;
        }

        [HarmonyPatch(typeof(RaftBounds), nameof(RaftBounds.RemovedWalkableBlocks))]
        [HarmonyPostfix]
        private static void RaftBounds_RemovedWalkableBlocks_Postfix(RaftBounds __instance, List<Block> removedBlocks)
        {
            if (_forwardingRemove || removedBlocks == null || removedBlocks.Count == 0)
            {
                return;
            }

            // Only forward from the host RaftBounds (which RemoveBlockCoroutine calls directly).
            if (ShipRegistry.GetShipId(__instance.transform) != 0)
            {
                return;
            }

            _forwardingRemove = true;
            try
            {
                List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
                for (int i = 0; i < guests.Count; i++)
                {
                    ShipInstance ship = guests[i];
                    if (ship.RaftBounds != null && ship.RaftBounds != __instance)
                    {
                        using (ShipScope.Enter(ship))
                        {
                            ship.RaftBounds.RemovedWalkableBlocks(removedBlocks);
                        }
                    }
                }

                for (int i = 0; i < removedBlocks.Count; i++)
                {
                    if (removedBlocks[i] != null && removedBlocks[i].ObjectIndex != 0u)
                    {
                        ShipRegistry.RemoveBlockShip(removedBlocks[i].ObjectIndex);
                    }
                }
            }
            finally
            {
                _forwardingRemove = false;
            }
        }

        [HarmonyPatch(typeof(BlockCollisionConsolidator), nameof(BlockCollisionConsolidator.AddBlock))]
        [HarmonyPrefix]
        private static bool Consolidator_AddBlock_Prefix(Block block)
        {
            if (block == null)
            {
                return false;
            }
            return ShipRegistry.GetShipId(block.transform) == 0;
        }

        // Optional cross-ship stability filtering: ignore colliders belonging to other ships.
        [HarmonyPatch(typeof(StableComponent), "GetOverlapCount")]
        [HarmonyPrefix]
        private static bool StableComponent_GetOverlapCount_Prefix(StableComponent __instance, ref int __result)
        {
            if (MultiRaftConfig.FilterCrossShipStability == null || !MultiRaftConfig.FilterCrossShipStability.Value)
            {
                return true;
            }
            if (ShipRegistry.ShipCount <= 1)
            {
                return true;
            }

            ushort myShipId = ShipRegistry.GetShipId(__instance.transform);
            int count = 0;
            GizmoBox[] boxes = __instance.requiredGizmoColliders;
            if (boxes != null)
            {
                for (int i = 0; i < boxes.Length; i++)
                {
                    GizmoBox box = boxes[i];
                    if (box == null) continue;
                    IEnumerable<Collider> overlaps = box.GetOverlaps(false, LayerMasks.MASK_Block, 0.99f);
                    if (overlaps == null) continue;

                    bool hitSameShip = false;
                    foreach (Collider c in overlaps)
                    {
                        if (c == null) continue;
                        if (ShipRegistry.GetShipId(c.transform) == myShipId)
                        {
                            hitSameShip = true;
                            break;
                        }
                    }
                    if (hitSameShip)
                    {
                        count++;
                    }
                }
            }

            __result = count;
            return false;
        }
    }
}
