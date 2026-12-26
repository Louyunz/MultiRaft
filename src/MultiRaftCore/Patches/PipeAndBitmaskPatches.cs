using System;
using HarmonyLib;
using MultiRaftCore.Core;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// Isolates vanilla PipeGroupManager and TileBitmaskManager per ship so pipes and bitmask tiles
    /// placed on guest ships snap, bend, merge, and validate stability against their own ship's pivot.
    /// </summary>
    [HarmonyPatch]
    internal static class PipeAndBitmaskPatches
    {
        // --- Block_Pipe ---

        [HarmonyPatch(typeof(Block_Pipe), "OnFinishedPlacementLate")]
        [HarmonyPrefix]
        private static void BlockPipe_OnFinishedPlacementLate_Prefix(Block_Pipe __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(Block_Pipe), "OnFinishedPlacementLate")]
        [HarmonyFinalizer]
        private static void BlockPipe_OnFinishedPlacementLate_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(Block_Pipe), "MergeIntoNearbyPipesLate")]
        [HarmonyPrefix]
        private static void BlockPipe_MergeIntoNearbyPipesLate_Prefix(Block_Pipe __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(Block_Pipe), "MergeIntoNearbyPipesLate")]
        [HarmonyFinalizer]
        private static void BlockPipe_MergeIntoNearbyPipesLate_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(Block_Pipe), "OnDestroy")]
        [HarmonyPrefix]
        private static void BlockPipe_OnDestroy_Prefix(Block_Pipe __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(Block_Pipe), "OnDestroy")]
        [HarmonyFinalizer]
        private static void BlockPipe_OnDestroy_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(Block_Pipe), nameof(Block_Pipe.IsPipeStable))]
        [HarmonyPrefix]
        private static void BlockPipe_IsPipeStable_Prefix(Block_Pipe __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(Block_Pipe), nameof(Block_Pipe.IsPipeStable))]
        [HarmonyFinalizer]
        private static void BlockPipe_IsPipeStable_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        // --- Pipe ---

        [HarmonyPatch(typeof(Pipe), nameof(Pipe.OnPipePlaced))]
        [HarmonyPrefix]
        private static void Pipe_OnPipePlaced_Prefix(Pipe __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(Pipe), nameof(Pipe.OnPipePlaced))]
        [HarmonyFinalizer]
        private static void Pipe_OnPipePlaced_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(Pipe), nameof(Pipe.OnPipeRemoved))]
        [HarmonyPrefix]
        private static void Pipe_OnPipeRemoved_Prefix(Pipe __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(Pipe), nameof(Pipe.OnPipeRemoved))]
        [HarmonyFinalizer]
        private static void Pipe_OnPipeRemoved_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(Pipe), nameof(Pipe.GetNearbyPipes))]
        [HarmonyPrefix]
        private static void Pipe_GetNearbyPipes_Prefix(Pipe __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(Pipe), nameof(Pipe.GetNearbyPipes))]
        [HarmonyFinalizer]
        private static void Pipe_GetNearbyPipes_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        // --- BitmaskTile ---

        [HarmonyPatch(typeof(BitmaskTile), nameof(BitmaskTile.GetNeighbours))]
        [HarmonyPrefix]
        private static void BitmaskTile_GetNeighbours_Prefix(BitmaskTile __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(BitmaskTile), nameof(BitmaskTile.GetNeighbours))]
        [HarmonyFinalizer]
        private static void BitmaskTile_GetNeighbours_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(BitmaskTile), nameof(BitmaskTile.Refresh))]
        [HarmonyPrefix]
        private static void BitmaskTile_Refresh_Prefix(BitmaskTile __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(BitmaskTile), nameof(BitmaskTile.Refresh))]
        [HarmonyFinalizer]
        private static void BitmaskTile_Refresh_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(BitmaskTile), "RefreshNeighbours", new Type[0])]
        [HarmonyPrefix]
        private static void BitmaskTile_RefreshNeighbours_Prefix(BitmaskTile __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(BitmaskTile), "RefreshNeighbours", new Type[0])]
        [HarmonyFinalizer]
        private static void BitmaskTile_RefreshNeighbours_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(BitmaskTile), "CanConnectToBitmaskTile", new Type[] { typeof(BitmaskTile) })]
        [HarmonyPrefix]
        private static void BitmaskTile_CanConnectToBitmaskTile_Prefix(BitmaskTile __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(BitmaskTile), "CanConnectToBitmaskTile", new Type[] { typeof(BitmaskTile) })]
        [HarmonyFinalizer]
        private static void BitmaskTile_CanConnectToBitmaskTile_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(BitmaskTile), nameof(BitmaskTile.FloodFillOutdatedVisuals))]
        [HarmonyPrefix]
        private static void BitmaskTile_FloodFillOutdatedVisuals_Prefix(BitmaskTile __instance, out ShipScope __state)
        {
            __state = __instance != null ? ShipScope.Enter(ShipRegistry.GetShip(__instance.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(BitmaskTile), nameof(BitmaskTile.FloodFillOutdatedVisuals))]
        [HarmonyFinalizer]
        private static void BitmaskTile_FloodFillOutdatedVisuals_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        // --- TileBitmaskManager ---

        [HarmonyPatch(typeof(TileBitmaskManager), nameof(TileBitmaskManager.AddTile))]
        [HarmonyPrefix]
        private static void TileBitmaskManager_AddTile_Prefix(BitmaskTile tile, out ShipScope __state)
        {
            __state = tile != null ? ShipScope.Enter(ShipRegistry.GetShip(tile.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(TileBitmaskManager), nameof(TileBitmaskManager.AddTile))]
        [HarmonyFinalizer]
        private static void TileBitmaskManager_AddTile_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(TileBitmaskManager), nameof(TileBitmaskManager.RemoveTile))]
        [HarmonyPrefix]
        private static void TileBitmaskManager_RemoveTile_Prefix(BitmaskTile tile, out ShipScope __state)
        {
            __state = tile != null ? ShipScope.Enter(ShipRegistry.GetShip(tile.transform)) : default(ShipScope);
        }

        [HarmonyPatch(typeof(TileBitmaskManager), nameof(TileBitmaskManager.RemoveTile))]
        [HarmonyFinalizer]
        private static void TileBitmaskManager_RemoveTile_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }
    }
}
