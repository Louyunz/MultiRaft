using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.Networking;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M1 &amp; M3: Intercepts MRNET chat packets, broadcasts guest ship poses at Network_Host.Serialize_Update cadence,
    /// and sends ship table + index map ahead of vanilla world state for joining clients.
    /// </summary>
    [HarmonyPatch]
    internal static class NetworkingPatches
    {
        [HarmonyPatch(typeof(ChatManager), "Deserialize")]
        [HarmonyPrefix]
        private static bool ChatManager_Deserialize_Prefix(Message_NetworkBehaviour msg, Network_UserId remoteID, ref bool __result)
        {
            if (msg == null || msg.Type != Messages.Ingame_Chat_Message)
            {
                return true;
            }

            Message_IngameChat chatMsg = msg as Message_IngameChat;
            if (chatMsg != null && MrNetTransport.TryHandleIncomingPacket(chatMsg.messageText, remoteID))
            {
                // Return false so host NetworkUpdateManager does NOT re-broadcast MRNET packets to all clients.
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(Network_Host), nameof(Network_Host.Serialize_Update))]
        [HarmonyPostfix]
        private static void NetworkHost_SerializeUpdate_Postfix()
        {
            if (Raft_Network.IsHost)
            {
                MrNetTransport.BroadcastGuestShipPoses();
            }
        }

        [HarmonyPatch(typeof(Raft_Network), "SendWorld")]
        [HarmonyPrefix]
        private static void RaftNetwork_SendWorld_Prefix(Network_UserId id)
        {
            if (Raft_Network.IsHost && ShipRegistry.ShipCount > 1)
            {
                MrNetTransport.SendFullSyncToClient(id);
            }
        }
    }
}
