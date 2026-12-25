using HarmonyLib;
using MultiRaftCore.Core;
using UnityEngine;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M1: Routes propulsion, sail, anchor, engine-control, and RGD_Block restore methods
    /// into the ShipScope of the owning ship.
    /// </summary>
    [HarmonyPatch]
    internal static class ComponentRoutingPatches
    {
        private static void EnterForTransform(Transform t, out ShipScope state)
        {
            state = t != null ? ShipScope.Enter(ShipRegistry.GetShip(t)) : default(ShipScope);
        }

        // --- RaftVelocityManager add/remove routing ---

        [HarmonyPatch(typeof(RaftVelocityManager), "AddMotor")]
        [HarmonyPrefix]
        private static void AddMotor_Prefix(MotorWheel motor, out ShipScope __state)
        {
            EnterForTransform(motor != null ? motor.transform : null, out __state);
        }

        [HarmonyPatch(typeof(RaftVelocityManager), "AddMotor")]
        [HarmonyFinalizer]
        private static void AddMotor_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(RaftVelocityManager), "AddSteeringWheel")]
        [HarmonyPrefix]
        private static void AddSteeringWheel_Prefix(SteeringWheel steeringWheel, out ShipScope __state)
        {
            EnterForTransform(steeringWheel != null ? steeringWheel.transform : null, out __state);
        }

        [HarmonyPatch(typeof(RaftVelocityManager), "AddSteeringWheel")]
        [HarmonyFinalizer]
        private static void AddSteeringWheel_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(RaftVelocityManager), "RemoveMotor")]
        [HarmonyPrefix]
        private static void RemoveMotor_Prefix(MotorWheel motor, out ShipScope __state)
        {
            EnterForTransform(motor != null ? motor.transform : null, out __state);
        }

        [HarmonyPatch(typeof(RaftVelocityManager), "RemoveMotor")]
        [HarmonyFinalizer]
        private static void RemoveMotor_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(RaftVelocityManager), "RemoveSteeringWheel")]
        [HarmonyPrefix]
        private static void RemoveSteeringWheel_Prefix(SteeringWheel steeringWheel, out ShipScope __state)
        {
            EnterForTransform(steeringWheel != null ? steeringWheel.transform : null, out __state);
        }

        [HarmonyPatch(typeof(RaftVelocityManager), "RemoveSteeringWheel")]
        [HarmonyFinalizer]
        private static void RemoveSteeringWheel_Finalizer(ShipScope __state) { __state.Dispose(); }

        // --- MotorWheel state & direction routing (prevents RecalculateMotors crosstalk onto host ship) ---

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.SendOnMotorDirty))]
        [HarmonyPrefix]
        private static void Motor_SendDirty_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.SendOnMotorDirty))]
        [HarmonyFinalizer]
        private static void Motor_SendDirty_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.InversePushDirection))]
        [HarmonyPrefix]
        private static void Motor_Inverse_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.InversePushDirection))]
        [HarmonyFinalizer]
        private static void Motor_Inverse_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.ToggleEngine))]
        [HarmonyPrefix]
        private static void Motor_Toggle_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.ToggleEngine))]
        [HarmonyFinalizer]
        private static void Motor_Toggle_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.OnButtonPressed_ToggleEngine))]
        [HarmonyPrefix]
        private static void Motor_BtnToggle_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.OnButtonPressed_ToggleEngine))]
        [HarmonyFinalizer]
        private static void Motor_BtnToggle_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.OnButtonPressed_ChangeDirection))]
        [HarmonyPrefix]
        private static void Motor_BtnDir_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.OnButtonPressed_ChangeDirection))]
        [HarmonyFinalizer]
        private static void Motor_BtnDir_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.RestoreMotor))]
        [HarmonyPrefix]
        private static void Motor_Restore_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.RestoreMotor))]
        [HarmonyFinalizer]
        private static void Motor_Restore_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.Deserialize))]
        [HarmonyPrefix]
        private static void Motor_Deserialize_Prefix(MotorWheel __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(MotorWheel), nameof(MotorWheel.Deserialize))]
        [HarmonyFinalizer]
        private static void Motor_Deserialize_Finalizer(ShipScope __state) { __state.Dispose(); }

        // --- Sail ---

        [HarmonyPatch(typeof(Sail), "OnBlockPlaced")]
        [HarmonyPrefix]
        private static void Sail_OnBlockPlaced_Prefix(Sail __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Sail), "OnBlockPlaced")]
        [HarmonyFinalizer]
        private static void Sail_OnBlockPlaced_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Sail), "Start")]
        [HarmonyPrefix]
        private static void Sail_Start_Prefix(Sail __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Sail), "Start")]
        [HarmonyFinalizer]
        private static void Sail_Start_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Sail), "OnDestroy")]
        [HarmonyPrefix]
        private static void Sail_OnDestroy_Prefix(Sail __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Sail), "OnDestroy")]
        [HarmonyFinalizer]
        private static void Sail_OnDestroy_Finalizer(ShipScope __state) { __state.Dispose(); }

        // --- Anchor_Stationary ---

        [HarmonyPatch(typeof(Anchor_Stationary), "Start")]
        [HarmonyPrefix]
        private static void AnchorS_Start_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "Start")]
        [HarmonyFinalizer]
        private static void AnchorS_Start_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Stationary), "OnBlockPlaced")]
        [HarmonyPrefix]
        private static void AnchorS_OnBlockPlaced_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "OnBlockPlaced")]
        [HarmonyFinalizer]
        private static void AnchorS_OnBlockPlaced_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Stationary), "OnDestroy")]
        [HarmonyPrefix]
        private static void AnchorS_OnDestroy_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "OnDestroy")]
        [HarmonyFinalizer]
        private static void AnchorS_OnDestroy_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Stationary), "DropAnchor")]
        [HarmonyPrefix]
        private static void AnchorS_DropAnchor_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "DropAnchor")]
        [HarmonyFinalizer]
        private static void AnchorS_DropAnchor_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Stationary), "WeighAnchor")]
        [HarmonyPrefix]
        private static void AnchorS_WeighAnchor_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "WeighAnchor")]
        [HarmonyFinalizer]
        private static void AnchorS_WeighAnchor_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Stationary), "Deserialize")]
        [HarmonyPrefix]
        private static void AnchorS_Deserialize_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "Deserialize")]
        [HarmonyFinalizer]
        private static void AnchorS_Deserialize_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Stationary), "OnIsRayed")]
        [HarmonyPrefix]
        private static void AnchorS_OnIsRayed_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "OnIsRayed")]
        [HarmonyFinalizer]
        private static void AnchorS_OnIsRayed_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Stationary), "Update")]
        [HarmonyPrefix]
        private static void AnchorS_Update_Prefix(Anchor_Stationary __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Stationary), "Update")]
        [HarmonyFinalizer]
        private static void AnchorS_Update_Finalizer(ShipScope __state) { __state.Dispose(); }

        // --- Anchor_Throwable_Stand ---

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "Start")]
        [HarmonyPrefix]
        private static void AnchorT_Start_Prefix(Anchor_Throwable_Stand __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "Start")]
        [HarmonyFinalizer]
        private static void AnchorT_Start_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "OnDestroy")]
        [HarmonyPrefix]
        private static void AnchorT_OnDestroy_Prefix(Anchor_Throwable_Stand __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "OnDestroy")]
        [HarmonyFinalizer]
        private static void AnchorT_OnDestroy_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "OnAnchorHit")]
        [HarmonyPrefix]
        private static void AnchorT_OnAnchorHit_Prefix(Anchor_Throwable_Stand __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "OnAnchorHit")]
        [HarmonyFinalizer]
        private static void AnchorT_OnAnchorHit_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "Deserialize")]
        [HarmonyPrefix]
        private static void AnchorT_Deserialize_Prefix(Anchor_Throwable_Stand __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(Anchor_Throwable_Stand), "Deserialize")]
        [HarmonyFinalizer]
        private static void AnchorT_Deserialize_Finalizer(ShipScope __state) { __state.Dispose(); }

        // --- EngineControls ---

        [HarmonyPatch(typeof(EngineControls), "Start")]
        [HarmonyPrefix]
        private static void EngCtrl_Start_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "Start")]
        [HarmonyFinalizer]
        private static void EngCtrl_Start_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "OnDestroy")]
        [HarmonyPrefix]
        private static void EngCtrl_OnDestroy_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "OnDestroy")]
        [HarmonyFinalizer]
        private static void EngCtrl_OnDestroy_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "Update")]
        [HarmonyPrefix]
        private static void EngCtrl_Update_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "Update")]
        [HarmonyFinalizer]
        private static void EngCtrl_Update_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "OnBlockPlaced")]
        [HarmonyPrefix]
        private static void EngCtrl_OnBlockPlaced_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "OnBlockPlaced")]
        [HarmonyFinalizer]
        private static void EngCtrl_OnBlockPlaced_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "SetStateAnchorDownStateToAnchors")]
        [HarmonyPrefix]
        private static void EngCtrl_SetAnchorState_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "SetStateAnchorDownStateToAnchors")]
        [HarmonyFinalizer]
        private static void EngCtrl_SetAnchorState_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "ReverseDirection")]
        [HarmonyPrefix]
        private static void EngCtrl_Reverse_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "ReverseDirection")]
        [HarmonyFinalizer]
        private static void EngCtrl_Reverse_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "InvertPower")]
        [HarmonyPrefix]
        private static void EngCtrl_Invert_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "InvertPower")]
        [HarmonyFinalizer]
        private static void EngCtrl_Invert_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "ToggleRemoteAnchorsNetworked")]
        [HarmonyPrefix]
        private static void EngCtrl_ToggleAnchors_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "ToggleRemoteAnchorsNetworked")]
        [HarmonyFinalizer]
        private static void EngCtrl_ToggleAnchors_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(EngineControls), "Deserialize")]
        [HarmonyPrefix]
        private static void EngCtrl_Deserialize_Prefix(EngineControls __instance, out ShipScope __state)
        {
            EnterForTransform(__instance != null ? __instance.transform : null, out __state);
        }

        [HarmonyPatch(typeof(EngineControls), "Deserialize")]
        [HarmonyFinalizer]
        private static void EngCtrl_Deserialize_Finalizer(ShipScope __state) { __state.Dispose(); }

        // --- RGD restore routing ---

        [HarmonyPatch(typeof(RGD_Block), "RestoreBlock")]
        [HarmonyPrefix]
        private static void RGD_Block_Restore_Prefix(Block block, out ShipScope __state)
        {
            EnterForTransform(block != null ? block.transform : null, out __state);
        }

        [HarmonyPatch(typeof(RGD_Block), "RestoreBlock")]
        [HarmonyFinalizer]
        private static void RGD_Block_Restore_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(RGD_AnchorStationary), "RestoreAnchor")]
        [HarmonyPrefix]
        private static void RGD_AnchorS_Restore_Prefix(Anchor_Stationary anchor, out ShipScope __state)
        {
            EnterForTransform(anchor != null ? anchor.transform : null, out __state);
        }

        [HarmonyPatch(typeof(RGD_AnchorStationary), "RestoreAnchor")]
        [HarmonyFinalizer]
        private static void RGD_AnchorS_Restore_Finalizer(ShipScope __state) { __state.Dispose(); }

        [HarmonyPatch(typeof(RGD_AnchorThrowable), "RestoreAnchorThrowable")]
        [HarmonyPrefix]
        private static void RGD_AnchorT_Restore_Prefix(Block block, out ShipScope __state)
        {
            EnterForTransform(block != null ? block.transform : null, out __state);
        }

        [HarmonyPatch(typeof(RGD_AnchorThrowable), "RestoreAnchorThrowable")]
        [HarmonyFinalizer]
        private static void RGD_AnchorT_Restore_Finalizer(ShipScope __state) { __state.Dispose(); }
    }
}
