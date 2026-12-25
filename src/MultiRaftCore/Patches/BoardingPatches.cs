using System.Reflection;
using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.Networking;
using UnityEngine;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M2 &amp; §9: Handles local player boarding/jumping between ships (alive &amp; dead),
    /// remote player parent ship syncing, and must-handle pivot systems (PaintBrush, Bed, RGD_Player).
    /// </summary>
    [HarmonyPatch]
    internal static class BoardingPatches
    {
        private static readonly FieldInfo PersonPlayerNetworkField = AccessTools.Field(typeof(PersonController), "playerNetwork");
        private static readonly FieldInfo PersonLockedPivotField = AccessTools.Field(typeof(PersonController), "lockedPivot");
        private static readonly FieldInfo PaintBrushLockedPivotField = AccessTools.Field(typeof(PaintBrush), "lockedPivot");
        private static readonly FieldInfo PaintBrushAimedBlockField = AccessTools.Field(typeof(PaintBrush), "aimedAtBlock");

        internal static Transform GetPersonLockedPivot(PersonController pc)
        {
            if (pc == null || PersonLockedPivotField == null)
            {
                return null;
            }
            return PersonLockedPivotField.GetValue(pc) as Transform;
        }

        internal static void SetPersonLockedPivot(PersonController pc, Transform pivot)
        {
            if (pc == null || PersonLockedPivotField == null)
            {
                return;
            }
            PersonLockedPivotField.SetValue(pc, pivot);
        }

        private struct PivotRestoreState
        {
            public bool Changed;
            public Transform PreviousPivot;
        }

        // --- PersonController.SetCorrectGroundParent ---

        [HarmonyPatch(typeof(PersonController), nameof(PersonController.SetCorrectGroundParent))]
        [HarmonyPrefix]
        private static void SetCorrectGroundParent_Prefix(PersonController __instance, ref RaycastHit groundHit)
        {
            if (groundHit.collider == null)
            {
                RaycastHit blockHit;
                if (Physics.SphereCast(__instance.transform.position, 0.5f, Vector3.down, out blockHit, 3.0f, LayerMasks.MASK_Block, QueryTriggerInteraction.Ignore))
                {
                    if (blockHit.collider != null && ShipRegistry.GetShipId(blockHit.transform) != 0)
                    {
                        groundHit = blockHit;
                    }
                }
            }

            if (groundHit.collider == null)
            {
                return;
            }
            if (Helper.ObjectIsOnLayer(groundHit.transform.gameObject, LayerMasks.MASK_GroundMask_NonRaft))
            {
                return;
            }

            ShipInstance hitShip = ShipRegistry.GetShip(groundHit.transform);
            if (hitShip == null || hitShip.LockedPivot == null)
            {
                return;
            }

            if (GetPersonLockedPivot(__instance) != hitShip.LockedPivot)
            {
                if (__instance.transform.parent != null)
                {
                    __instance.transform.SetParent(null, true);
                }
                SetPersonLockedPivot(__instance, hitShip.LockedPivot);
            }

            Network_Player np = PersonPlayerNetworkField != null ? PersonPlayerNetworkField.GetValue(__instance) as Network_Player : null;
            if (np != null && np.IsLocalPlayer)
            {
                MrNetTransport.NotifyLocalPlayerShipChanged(hitShip.ShipId);
            }
        }

        [HarmonyPatch(typeof(PersonController), nameof(PersonController.SetCorrectGroundParent))]
        [HarmonyPostfix]
        private static void SetCorrectGroundParent_Postfix(PersonController __instance)
        {
            Network_Player np = PersonPlayerNetworkField != null ? PersonPlayerNetworkField.GetValue(__instance) as Network_Player : null;
            if (np != null && np.IsLocalPlayer && __instance.transform.parent == null && ShipRegistry.LocalPlayerShipId != 0)
            {
                MrNetTransport.NotifyLocalPlayerShipChanged(0);
            }
        }

        [HarmonyPatch(typeof(ExtensionMethods), nameof(ExtensionMethods.ParentedToRaft))]
        [HarmonyPostfix]
        private static void ExtensionMethods_ParentedToRaft_Postfix(Transform transform, ref bool __result)
        {
            if (!__result && transform != null && transform.parent != null)
            {
                if (transform.parent.GetComponent<ShipMarker>() != null)
                {
                    __result = true;
                }
            }
        }

        // --- Dead player branch in PersonController.Update ---

        [HarmonyPatch(typeof(PersonController), "Update")]
        [HarmonyPrefix]
        private static void PersonController_Update_DeadBranch_Prefix(PersonController __instance)
        {
            Network_Player np = PersonPlayerNetworkField != null ? PersonPlayerNetworkField.GetValue(__instance) as Network_Player : null;
            if (np == null || !np.IsLocalPlayer || np.PlayerScript == null || !np.PlayerScript.IsDead)
            {
                return;
            }

            RaycastHit hit;
            if (Physics.Raycast(__instance.transform.position, Vector3.down, out hit, 1f, LayerMasks.MASK_GroundMask, QueryTriggerInteraction.Ignore))
            {
                if (Helper.ObjectIsOnLayer(hit.transform.gameObject, LayerMasks.MASK_GroundMask_Raft))
                {
                    ShipInstance hitShip = ShipRegistry.GetShip(hit.transform);
                    if (hitShip != null && hitShip.LockedPivot != null && GetPersonLockedPivot(__instance) != hitShip.LockedPivot)
                    {
                        __instance.transform.SetParent(null, true);
                        SetPersonLockedPivot(__instance, hitShip.LockedPivot);
                        MrNetTransport.NotifyLocalPlayerShipChanged(hitShip.ShipId);
                    }
                }
            }
        }

        // --- Remote player initial spawn ---

        [HarmonyPatch(typeof(Network_Player), nameof(Network_Player.OnPlayerCreated))]
        [HarmonyPostfix]
        private static void NetworkPlayer_OnPlayerCreated_Postfix(Network_Player __instance)
        {
            if (__instance == null || __instance.IsLocalPlayer || __instance.PersonController == null)
            {
                return;
            }
            ushort shipId = ShipRegistry.GetPlayerShip(__instance.steamID.Id);
            if (shipId != 0)
            {
                Transform pivot = ShipRegistry.GetShipPivot(shipId);
                if (pivot != null)
                {
                    SetPersonLockedPivot(__instance.PersonController, pivot);
                    __instance.transform.SetParent(pivot, false);
                }
            }
        }

        // --- §9: PaintBrush ---

        [HarmonyPatch(typeof(PaintBrush), "OnToolUse")]
        [HarmonyPrefix]
        private static void PaintBrush_OnToolUse_Prefix(PaintBrush __instance, out PivotRestoreState __state)
        {
            __state = default(PivotRestoreState);
            if (PaintBrushLockedPivotField == null)
            {
                return;
            }
            Block aimed = PaintBrushAimedBlockField != null ? PaintBrushAimedBlockField.GetValue(__instance) as Block : null;
            if (aimed == null)
            {
                return;
            }
            Transform targetPivot = ShipRegistry.GetShipPivot(aimed.transform);
            Transform prev = PaintBrushLockedPivotField.GetValue(__instance) as Transform;
            if (targetPivot != null && targetPivot != prev)
            {
                __state.Changed = true;
                __state.PreviousPivot = prev;
                PaintBrushLockedPivotField.SetValue(__instance, targetPivot);
            }
        }

        [HarmonyPatch(typeof(PaintBrush), "OnToolUse")]
        [HarmonyFinalizer]
        private static void PaintBrush_OnToolUse_Finalizer(PaintBrush __instance, PivotRestoreState __state)
        {
            if (__state.Changed && PaintBrushLockedPivotField != null)
            {
                PaintBrushLockedPivotField.SetValue(__instance, __state.PreviousPivot);
            }
        }

        [HarmonyPatch(typeof(PaintBrush), nameof(PaintBrush.PaintBlock))]
        [HarmonyPrefix]
        private static void PaintBrush_PaintBlock_Prefix(PaintBrush __instance, Block block, out PivotRestoreState __state)
        {
            __state = default(PivotRestoreState);
            if (PaintBrushLockedPivotField == null || block == null)
            {
                return;
            }
            Transform targetPivot = ShipRegistry.GetShipPivot(block.transform);
            Transform prev = PaintBrushLockedPivotField.GetValue(__instance) as Transform;
            if (targetPivot != null && targetPivot != prev)
            {
                __state.Changed = true;
                __state.PreviousPivot = prev;
                PaintBrushLockedPivotField.SetValue(__instance, targetPivot);
            }
        }

        [HarmonyPatch(typeof(PaintBrush), nameof(PaintBrush.PaintBlock))]
        [HarmonyFinalizer]
        private static void PaintBrush_PaintBlock_Finalizer(PaintBrush __instance, PivotRestoreState __state)
        {
            if (__state.Changed && PaintBrushLockedPivotField != null)
            {
                PaintBrushLockedPivotField.SetValue(__instance, __state.PreviousPivot);
            }
        }

        // --- §9: Bed ---

        [HarmonyPatch(typeof(Bed), nameof(Bed.AttachPlayer))]
        [HarmonyPostfix]
        private static void Bed_AttachPlayer_Postfix(Bed __instance, Network_Player player)
        {
            if (__instance == null || player == null)
            {
                return;
            }
            ShipInstance ship = ShipRegistry.GetShip(__instance.transform);
            if (ship == null || ship.ShipId == 0 || ship.LockedPivot == null)
            {
                return;
            }
            player.transform.SetParent(ship.LockedPivot, true);
            if (player.PersonController != null)
            {
                SetPersonLockedPivot(player.PersonController, ship.LockedPivot);
            }
            if (player.IsLocalPlayer)
            {
                MrNetTransport.NotifyLocalPlayerShipChanged(ship.ShipId);
            }
        }

        // --- §9: RGD_Player ---

        [HarmonyPatch(typeof(RGD_Player), nameof(RGD_Player.RestorePlayer))]
        [HarmonyPostfix]
        private static void RGD_Player_RestorePlayer_Postfix(RGD_Player __instance, Network_Player player)
        {
            if (__instance == null || player == null || !__instance.parentedToRaft)
            {
                return;
            }
            ushort savedShipId = ShipRegistry.GetPlayerShip(player.steamID.Id);
            if (savedShipId == 0)
            {
                return;
            }
            Transform pivot = ShipRegistry.GetShipPivot(savedShipId);
            if (pivot != null)
            {
                player.transform.SetParent(pivot, false);
                player.transform.localPosition = __instance.Position.Value;
                if (player.PersonController != null)
                {
                    SetPersonLockedPivot(player.PersonController, pivot);
                }
                if (player.IsLocalPlayer)
                {
                    MrNetTransport.NotifyLocalPlayerShipChanged(savedShipId);
                }
            }
        }
    }
}
