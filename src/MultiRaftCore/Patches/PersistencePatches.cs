using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.Networking;
using MultiRaftCore.Persistence;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M3: Hooks SaveAndLoad save/restore order and GameManager LeaveGame cleanup.
    /// </summary>
    [HarmonyPatch]
    internal static class PersistencePatches
    {
        [HarmonyPatch(typeof(SaveAndLoad), "SaveWorld")]
        [HarmonyPostfix]
        private static void SaveAndLoad_SaveWorld_Postfix()
        {
            SidecarStorage.SaveCurrentWorld();
        }

        [HarmonyPatch(typeof(SaveAndLoad), nameof(SaveAndLoad.SaveGame))]
        [HarmonyPostfix]
        private static void SaveAndLoad_SaveGame_Postfix()
        {
            VoyageManager.TriggerImmediateShipSave(silent: true, force: true);
        }

        [HarmonyPatch(typeof(StorageManager), nameof(StorageManager.CloseStorage))]
        [HarmonyPostfix]
        private static void StorageManager_CloseStorage_Postfix(Storage_Small storage, bool __result)
        {
            if (__result && storage != null && !SaveAndLoad.IsGameLoading)
            {
                ShipRegistry.MarkShipDirty(ShipRegistry.GetShipId(storage.transform));
            }
        }

        [HarmonyPatch(typeof(SaveAndLoad), nameof(SaveAndLoad.RestoreRGDGame))]
        [HarmonyPrefix]
        private static void SaveAndLoad_RestoreRGDGame_Prefix(RGD_Game game)
        {
            ShipRegistry.ClearAll(destroyGuestObjects: true);
            MrNetTransport.ResetSession();
            CrossWorldTransferService.ResetSession();
            SidecarStorage.PrepareWorldRestore(game);
        }

        [HarmonyPatch(typeof(SaveAndLoad), nameof(SaveAndLoad.RestoreRGDGame))]
        [HarmonyPostfix]
        private static void SaveAndLoad_RestoreRGDGame_Postfix()
        {
            SidecarStorage.FinalizeWorldRestore();
        }

        [HarmonyPatch(typeof(GameManager), "SceneEventInterface.OnSceneEvent")]
        [HarmonyPostfix]
        private static void GameManager_OnSceneEvent_Postfix(SceneEvent sceneEvent)
        {
            if (sceneEvent == SceneEvent.LeaveGame)
            {
                VoyageManager.OnLeaveGame();
                ShipRegistry.ClearAll(destroyGuestObjects: false);
                MrNetTransport.ResetSession();
                CrossWorldTransferService.ResetSession();
            }
            else if (sceneEvent == SceneEvent.JoinGame)
            {
                MrNetTransport.OnJoinGame();
            }
        }
    }
}
