using System.Reflection;
using HarmonyLib;
using MultiRaftCore.Core;
using UnityEngine;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M0: Prevents cloned guest Raft instances from double-shifting global GameManager
    /// buoyancy, raftFollowParent, and water during WorldShiftManager origin resets.
    /// </summary>
    [HarmonyPatch(typeof(Raft), "OnWorldShift")]
    internal static class WorldShiftPatches
    {
        private static readonly FieldInfo BodyField = AccessTools.Field(typeof(Raft), "body");
        private static readonly FieldInfo BuoyancyField = AccessTools.Field(typeof(Raft), "buoyancy");
        private static readonly FieldInfo AnchorPosField = AccessTools.Field(typeof(Raft), "anchorPosition");
        private static readonly FieldInfo NetworkPosField = AccessTools.Field(typeof(Raft), "networkPosition");

        [HarmonyPrefix]
        private static bool Prefix(Raft __instance, Vector3 shift)
        {
            ShipInstance ship = ShipRegistry.GetShip(__instance);
            if (ship == null || ship.ShipId == 0)
            {
                return true;
            }

            Rigidbody body = BodyField != null ? BodyField.GetValue(__instance) as Rigidbody : null;
            if (body != null)
            {
                body.transform.position -= shift;
            }
            __instance.transform.position -= shift;

            if (AnchorPosField != null)
            {
                Vector3 anchorPos = (Vector3)AnchorPosField.GetValue(__instance);
                AnchorPosField.SetValue(__instance, anchorPos - shift);
            }

            // Only shift buoyancy independently if it isn't already a child of raft or body.
            Buoyancy buoyancy = BuoyancyField != null ? BuoyancyField.GetValue(__instance) as Buoyancy : null;
            if (buoyancy != null
                && !buoyancy.transform.IsChildOf(__instance.transform)
                && (body == null || !buoyancy.transform.IsChildOf(body.transform)))
            {
                buoyancy.transform.position -= shift;
            }

            if (!Raft_Network.IsHost && NetworkPosField != null)
            {
                NetworkPosField.SetValue(__instance, __instance.transform.position);
            }

            return false;
        }
    }
}
