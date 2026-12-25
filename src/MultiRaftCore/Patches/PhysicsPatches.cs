using System;
using System.Collections.Generic;
using System.Reflection;
using FMODUnity;
using HarmonyLib;
using MultiRaftCore.Core;
using UnityEngine;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M1: Runs vanilla Raft.FixedUpdate/Update, MotorWheel.Update, and guest-ship RecalculateMotors
    /// inside each ship's isolated ShipScope.
    /// </summary>
    [HarmonyPatch]
    internal static class PhysicsPatches
    {
        private static readonly MethodInfo RecalculateMotorsMethod =
            AccessTools.Method(typeof(RaftVelocityManager), "RecalculateMotors");
        private static readonly FieldInfo IdleEmitterField =
            AccessTools.Field(typeof(Raft), "eventEmitter_idle");
        private static readonly FieldInfo RaftBodyField =
            AccessTools.Field(typeof(Raft), "body");
        private static readonly FieldInfo RaftSpeedField =
            AccessTools.Field(typeof(Raft), "speed");

        [HarmonyPatch(typeof(Raft), "FixedUpdate")]
        [HarmonyPrefix]
        private static void Raft_FixedUpdate_Prefix(Raft __instance, out ShipScope __state)
        {
            ShipInstance ship = ShipRegistry.GetShip(__instance);
            __state = ShipScope.Enter(ship);
        }

        [HarmonyPatch(typeof(Raft), "FixedUpdate")]
        [HarmonyPostfix]
        private static void Raft_FixedUpdate_Postfix(Raft __instance)
        {
            if (!Raft_Network.IsHost || __instance == null || __instance.IsAnchored)
            {
                return;
            }
            if (GameModeValueManager.GetCurrentGameModeValue().raftSpecificVariables.isRaftAlwaysAnchored)
            {
                return;
            }
            if (!Raft_Network.WorldHasBeenRecieved && !GameManager.IsInNewGame)
            {
                return;
            }
            if (RaftVelocityManager.MotorDirection != Vector3.zero)
            {
                return;
            }

            float bonusCfg = MultiRaftConfig.SailDownwindSpeedBonus != null
                ? MultiRaftConfig.SailDownwindSpeedBonus.Value
                : 0.40f;
            if (bonusCfg <= 0f)
            {
                return;
            }

            float speed = RaftSpeedField != null ? (float)RaftSpeedField.GetValue(__instance) : 0f;
            if (speed <= 0f)
            {
                return;
            }

            Rigidbody body = RaftBodyField != null ? RaftBodyField.GetValue(__instance) as Rigidbody : null;
            if (body == null)
            {
                return;
            }

            List<Sail> allSails = Sail.AllSails;
            if (allSails == null || allSails.Count == 0)
            {
                return;
            }

            Vector3 sailDir = Vector3.zero;
            bool anyOpen = false;
            for (int i = 0; i < allSails.Count; i++)
            {
                Sail sail = allSails[i];
                if (sail != null && sail.open)
                {
                    sailDir += sail.GetNormalizedDirection();
                    anyOpen = true;
                }
            }

            if (anyOpen && sailDir.sqrMagnitude > 0.001f)
            {
                Vector3 dir = sailDir.normalized;
                if (dir.z > 0f)
                {
                    float ramp = Mathf.Clamp01(speed / Mathf.Max(0.01f, __instance.waterDriftSpeed));
                    float extraForce = bonusCfg * dir.z * ramp;
                    body.AddForce(dir * extraForce);
                    if (body.velocity.sqrMagnitude > __instance.maxVelocity)
                    {
                        body.velocity = Vector3.ClampMagnitude(body.velocity, __instance.maxVelocity);
                    }
                }
            }
        }

        [HarmonyPatch(typeof(Raft), "FixedUpdate")]
        [HarmonyFinalizer]
        private static void Raft_FixedUpdate_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(Raft), "Update")]
        [HarmonyPrefix]
        private static void Raft_Update_Prefix(Raft __instance, out ShipScope __state)
        {
            ShipInstance ship = ShipRegistry.GetShip(__instance);
            __state = ShipScope.Enter(ship);
        }

        [HarmonyPatch(typeof(Raft), "Update")]
        [HarmonyPostfix]
        private static void Raft_Update_Postfix(Raft __instance)
        {
            ShipInstance ship = ShipRegistry.GetShip(__instance);
            if (ship == null || ship.ShipId == 0 || IdleEmitterField == null)
            {
                return;
            }

            // Keep guest ship idle audio attached to its own hull when the local player isn't aboard it.
            if (ShipRegistry.LocalPlayerShipId != ship.ShipId)
            {
                StudioEventEmitter emitter = IdleEmitterField.GetValue(__instance) as StudioEventEmitter;
                if (emitter != null && emitter.transform.parent != __instance.transform)
                {
                    emitter.transform.SetParent(__instance.transform, false);
                    emitter.transform.localPosition = Vector3.zero;
                }
            }
        }

        [HarmonyPatch(typeof(Raft), "Update")]
        [HarmonyFinalizer]
        private static void Raft_Update_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }

        [HarmonyPatch(typeof(RaftVelocityManager), "Update")]
        [HarmonyPostfix]
        private static void RaftVelocityManager_Update_Postfix()
        {
            if (RecalculateMotorsMethod == null)
            {
                return;
            }

            List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
            for (int i = 0; i < guests.Count; i++)
            {
                ShipInstance ship = guests[i];
                if (ship.Raft == null)
                {
                    continue;
                }

                Quaternion curRot = ship.Raft.transform.rotation;
                if (ship.NeedsMotorRecalc || Quaternion.Angle(ship.LastMotorRecalcRotation, curRot) > 10f)
                {
                    using (ShipScope.Enter(ship))
                    {
                        try
                        {
                            RecalculateMotorsMethod.Invoke(null, null);
                        }
                        catch (Exception ex)
                        {
                            ModLog.Warning($"[PhysicsPatches] RecalculateMotors failed for ship {ship.ShipId}: {ex.Message}");
                        }
                    }
                    ship.LastMotorRecalcRotation = curRot;
                    ship.NeedsMotorRecalc = false;
                }
            }
        }

        [HarmonyPatch(typeof(MotorWheel), "Update")]
        [HarmonyPrefix]
        private static void MotorWheel_Update_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            ShipInstance ship = ShipRegistry.GetShip(__instance.transform);
            __state = ShipScope.Enter(ship);
        }

        [HarmonyPatch(typeof(MotorWheel), "Update")]
        [HarmonyFinalizer]
        private static void MotorWheel_Update_Finalizer(ShipScope __state)
        {
            __state.Dispose();
        }
    }
}
