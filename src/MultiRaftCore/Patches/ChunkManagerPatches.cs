using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MultiRaftCore.Core;
using UnityEngine;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M3: Replaces ExtensionMethods.DistanceXZ calls in ChunkManager.Update and ChunkManager.ClearChunkPoints
    /// with a multi-ship minimum XZ distance helper so any ship can keep islands loaded while chunk
    /// generation remains anchored to the host ship.
    /// </summary>
    [HarmonyPatch]
    internal static class ChunkManagerPatches
    {
        private static readonly MethodInfo VanillaDistanceXZ =
            AccessTools.Method(typeof(ExtensionMethods), nameof(ExtensionMethods.DistanceXZ), new[] { typeof(Vector3), typeof(Vector3) });
        private static readonly MethodInfo ReplacementDistanceXZ =
            AccessTools.Method(typeof(ChunkManagerPatches), nameof(DistanceToClosestShipXZ), new[] { typeof(Vector3), typeof(Vector3) });

        public static float DistanceToClosestShipXZ(Vector3 hostRaftPos, Vector3 chunkWorldPos)
        {
            List<ChunkDistanceMath.PointXZ> extras = ShipRegistry.GetGuestShipPositionsXZ();
            return ChunkDistanceMath.GetMinDistanceXZ(
                chunkWorldPos.x,
                chunkWorldPos.z,
                hostRaftPos.x,
                hostRaftPos.z,
                extras);
        }

        [HarmonyPatch(typeof(ChunkManager), "Update")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ChunkManager_Update_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceDistanceXZ(instructions);
        }

        [HarmonyPatch(typeof(ChunkManager), nameof(ChunkManager.ClearChunkPoints))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ChunkManager_ClearChunkPoints_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceDistanceXZ(instructions);
        }

        private static IEnumerable<CodeInstruction> ReplaceDistanceXZ(IEnumerable<CodeInstruction> instructions)
        {
            if (VanillaDistanceXZ == null || ReplacementDistanceXZ == null)
            {
                ModLog.Warning("[ChunkManagerPatches] DistanceXZ reflection lookup failed; leaving ChunkManager unmodified.");
                foreach (CodeInstruction ci in instructions)
                {
                    yield return ci;
                }
                yield break;
            }

            foreach (CodeInstruction ci in instructions)
            {
                if (ci.Calls(VanillaDistanceXZ))
                {
                    yield return new CodeInstruction(OpCodes.Call, ReplacementDistanceXZ);
                }
                else
                {
                    yield return ci;
                }
            }
        }
    }
}
