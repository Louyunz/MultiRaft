using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.Networking;
using Unity.Netcode;
using UnityEngine;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M2: Routes BlockCreator local aiming, ghost reparenting, CreateBlock/UpgradeBlock/Deserialize,
    /// and extends Message_BlockCreator_PlaceBlock with a 2-byte ushort shipId trailer.
    /// </summary>
    [HarmonyPatch]
    internal static class BuildPatches
    {
        /// <summary>
        /// Fired on clients when a BlockCreator_CreateEndMessage batch finishes arriving from the host.
        /// </summary>
        public static event Action OnClientBlockCreateEnded;

        private static readonly FieldInfo PlayerNetworkField = AccessTools.Field(typeof(BlockCreator), "playerNetwork");
        private static readonly FieldInfo CollisionManagerField = AccessTools.Field(typeof(BlockCreator), "collisionManager");

        private struct CreateBlockState
        {
            public ShipScope Scope;
            public ushort ShipId;
        }

        private struct DeserializeState
        {
            public ShipScope Scope;
            public bool PushedPending;
        }

        // --- PlaceBlock message 2-byte shipId trailer (base class covers DetailPlank too) ---

        [HarmonyPatch(typeof(Message_BlockCreator_PlaceBlock), nameof(Message_BlockCreator_PlaceBlock.SerializeFast))]
        [HarmonyPostfix]
        private static void PlaceBlock_SerializeFast_Postfix(Message_BlockCreator_PlaceBlock __instance, FastBufferWriter writer)
        {
            PlaceBlockMessageExt.WriteTrailer(__instance, writer);
        }

        [HarmonyPatch(typeof(Message_BlockCreator_PlaceBlock), nameof(Message_BlockCreator_PlaceBlock.DeserializeFast))]
        [HarmonyPostfix]
        private static void PlaceBlock_DeserializeFast_Postfix(Message_BlockCreator_PlaceBlock __instance, FastBufferReader reader)
        {
            PlaceBlockMessageExt.ReadTrailer(__instance, reader);
        }

        [HarmonyPatch(typeof(Message_BlockCreator_PlaceBlock), MethodType.Constructor,
            new Type[]
            {
                typeof(Messages), typeof(MonoBehaviour_Network), typeof(int), typeof(uint),
                typeof(uint), typeof(uint), typeof(Vector3), typeof(Vector3), typeof(int), typeof(DPS)
            })]
        [HarmonyPostfix]
        private static void PlaceBlock_Ctor_Postfix(Message_BlockCreator_PlaceBlock __instance)
        {
            ushort shipId = ShipScope.CurrentShipId;
            if (shipId == 0 && ShipRegistry.HasExplicitPendingShipId)
            {
                shipId = ShipRegistry.ExplicitPendingShipId;
            }
            if (shipId != 0)
            {
                PlaceBlockMessageExt.SetShipId(__instance, shipId);
            }
        }

        // --- Local aiming & ghost block reparenting ---

        [HarmonyPatch(typeof(BlockCreator), "Update")]
        [HarmonyPrefix]
        private static void BlockCreator_Update_Prefix(BlockCreator __instance, out ShipScope __state)
        {
            __state = default(ShipScope);
            Network_Player player = PlayerNetworkField != null ? PlayerNetworkField.GetValue(__instance) as Network_Player : null;
            if (player == null || !player.IsLocalPlayer || player.CameraTransform == null)
            {
                return;
            }

            ushort aimShipId = ResolveLocalAimShipId(player);
            ShipRegistry.LocalAimShipId = aimShipId;

            ShipInstance aimShip = ShipRegistry.GetShip(aimShipId);
            if (aimShip == null)
            {
                return;
            }

            __state = ShipScope.Enter(aimShip);

            if (__instance.selectedBlock != null && aimShip.LockedPivot != null
                && __instance.selectedBlock.transform.parent != aimShip.LockedPivot)
            {
                __instance.selectedBlock.transform.SetParent(aimShip.LockedPivot, false);
            }

            if (CollisionManagerField != null && aimShip.CollisionManager != null)
            {
                CollisionManagerField.SetValue(__instance, aimShip.CollisionManager);
            }
        }

        [HarmonyPatch(typeof(BlockCreator), "Update")]
        [HarmonyFinalizer]
        private static void BlockCreator_Update_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        private static ushort ResolveLocalAimShipId(Network_Player player)
        {
            int mask = LayerMasks.MASK_BuildQuad.value | LayerMasks.MASK_Block.value;
            RaycastHit hit;
            if (Physics.Raycast(player.CameraTransform.position, player.CameraTransform.forward, out hit, Player.UseDistance * 2f, mask))
            {
                if (hit.transform != null)
                {
                    ShipMarker marker = hit.transform.GetComponentInParent<ShipMarker>();
                    if (marker != null)
                    {
                        return marker.ShipId;
                    }
                }
            }

            if (player.PersonController != null && player.PersonController.HasRaftAsParent)
            {
                return ShipRegistry.GetShipId(player.transform.parent);
            }

            return 0;
        }

        // --- BlockCreator.CreateBlock ---

        [HarmonyPatch(typeof(BlockCreator), nameof(BlockCreator.CreateBlock))]
        [HarmonyPrefix]
        private static void CreateBlock_Prefix(uint blockObjectIndex, out CreateBlockState __state)
        {
            ushort shipId = ShipScope.CurrentShipId;
            if (shipId == 0 && ShipRegistry.HasExplicitPendingShipId)
            {
                shipId = ShipRegistry.ExplicitPendingShipId;
            }
            if (shipId == 0 && blockObjectIndex != 0u)
            {
                shipId = ShipRegistry.LookupBlockShipId(blockObjectIndex);
            }

            ShipInstance ship = ShipRegistry.GetShip(shipId);
            __state = new CreateBlockState
            {
                ShipId = shipId,
                Scope = ShipScope.Enter(ship)
            };
        }

        [HarmonyPatch(typeof(BlockCreator), nameof(BlockCreator.CreateBlock))]
        [HarmonyPostfix]
        private static void CreateBlock_Postfix(Block __result, CreateBlockState __state)
        {
            if (__result != null && __result.ObjectIndex != 0u)
            {
                ShipRegistry.RegisterBlockShip(__result.ObjectIndex, __state.ShipId);
            }
            if (__result != null && !SaveAndLoad.IsGameLoading)
            {
                ShipRegistry.MarkShipDirty(__state.ShipId);
            }

            if (__result != null && __state.ShipId != 0)
            {
                if (__result.blockColliders != null)
                {
                    for (int i = 0; i < __result.blockColliders.Length; i++)
                    {
                        if (__result.blockColliders[i] != null)
                        {
                            __result.blockColliders[i].enabled = true;
                        }
                    }
                }
                if (__result.onoffColliders != null)
                {
                    for (int i = 0; i < __result.onoffColliders.Length; i++)
                    {
                        if (__result.onoffColliders[i] != null)
                        {
                            __result.onoffColliders[i].enabled = true;
                        }
                    }
                }
                Physics.SyncTransforms();
            }
        }

        [HarmonyPatch(typeof(BlockCreator), nameof(BlockCreator.CreateBlock))]
        [HarmonyFinalizer]
        private static void CreateBlock_Finalizer(CreateBlockState __state)
        {
            __state.Scope.Dispose();
        }

        // --- BlockCreator.Deserialize ---

        [HarmonyPatch(typeof(BlockCreator), "Deserialize")]
        [HarmonyPrefix]
        private static void Deserialize_Prefix(Message_NetworkBehaviour msg, out DeserializeState __state)
        {
            __state = default(DeserializeState);
            if (msg == null)
            {
                return;
            }

            if (msg.Type == Messages.BlockCreator_PlaceBlock || msg.Type == Messages.BlockCreator_PlaceBlockDetailPlank)
            {
                ushort shipId = PlaceBlockMessageExt.GetShipId(msg);
                ShipRegistry.PushPendingShipId(shipId);
                __state.PushedPending = true;
                __state.Scope = ShipScope.Enter(shipId);
                return;
            }

            if (msg.Type == Messages.BlockCreator_UpgradeBlock)
            {
                Message_BlockCreator_UpgradeBlock upg = msg as Message_BlockCreator_UpgradeBlock;
                if (upg != null)
                {
                    Block oldBlock = BlockCreator.GetBlockByObjectIndex(upg.removeBlockObjectIndex);
                    ushort shipId = oldBlock != null
                        ? ShipRegistry.GetShipId(oldBlock.transform)
                        : ShipRegistry.LookupBlockShipId(upg.removeBlockObjectIndex);
                    ShipRegistry.PushPendingShipId(shipId);
                    __state.PushedPending = true;
                    __state.Scope = ShipScope.Enter(shipId);
                }
            }
        }

        [HarmonyPatch(typeof(BlockCreator), "Deserialize")]
        [HarmonyPostfix]
        private static void Deserialize_Postfix(Message_NetworkBehaviour msg)
        {
            if (msg != null && msg.Type == Messages.BlockCreator_CreateEndMessage)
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
                if (!Raft_Network.IsHost)
                {
                    OnClientBlockCreateEnded?.Invoke();
                }
            }
        }

        [HarmonyPatch(typeof(BlockCreator), "Deserialize")]
        [HarmonyFinalizer]
        private static void Deserialize_Finalizer(DeserializeState __state)
        {
            __state.Scope.Dispose();
            if (__state.PushedPending)
            {
                ShipRegistry.PopPendingShipId();
            }
        }
    }
}
