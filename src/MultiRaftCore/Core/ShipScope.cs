using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Swaps Raft's verified global static state to the target ship's isolated <see cref="ShipState"/>
    /// for the duration of a synchronous call, writing mutations back and restoring the previous state on Dispose.
    /// Uses cached <see cref="AccessTools.FieldRef{T}"/> delegates so each switch is pure field assignments.
    /// </summary>
    public readonly struct ShipScope : IDisposable
    {
        private sealed class StaticBindings
        {
            public AccessTools.FieldRef<Transform> LockedBuildPivot;

            public AccessTools.FieldRef<List<SteeringWheel>> SteeringWheels;
            public AccessTools.FieldRef<List<MotorWheel>> Motors;
            public AccessTools.FieldRef<Raft> VelocityManagerRaft;
            public AccessTools.FieldRef<Vector3> MotorDirection;
            public AccessTools.FieldRef<int> MotorStrength;
            public AccessTools.FieldRef<int> ExtraMotorStrength;
            public AccessTools.FieldRef<float> MotorSpeed;

            public AccessTools.FieldRef<List<Sail>> AllSails;
            public AccessTools.FieldRef<RaftBounds> WeightManagerRaftBounds;

            public AccessTools.FieldRef<Vector3> RaftDirection;
            public AccessTools.FieldRef<Raft> ThrowableAnchorRaft;
            public AccessTools.FieldRef<List<EngineControls>> AllEngineControls;
            public AccessTools.FieldRef<bool> EngineControlsAnchorsAreDown;

            public AccessTools.FieldRef<Dictionary<Vector3, Pipe>> PipeGroupAllPipes;
            public AccessTools.FieldRef<Dictionary<TileBitmaskType, List<BitmaskTile>>> BitmaskTiles;

            private static AccessTools.FieldRef<T> Bind<T>(Type type, string fieldName)
            {
                FieldInfo fi = AccessTools.Field(type, fieldName);
                if (fi == null)
                {
                    ModLog.Warning($"[ShipScope] Missing static field {type.FullName}.{fieldName}");
                    return null;
                }
                try
                {
                    return AccessTools.StaticFieldRefAccess<T>(fi);
                }
                catch (Exception ex)
                {
                    ModLog.Warning($"[ShipScope] Failed to bind {type.FullName}.{fieldName}: {ex.Message}");
                    return null;
                }
            }

            public static StaticBindings Create()
            {
                return new StaticBindings
                {
                    LockedBuildPivot = Bind<Transform>(typeof(BlockCreator), "lockedBuildPivot"),

                    SteeringWheels = Bind<List<SteeringWheel>>(typeof(RaftVelocityManager), "steeringWheels"),
                    Motors = Bind<List<MotorWheel>>(typeof(RaftVelocityManager), "motors"),
                    VelocityManagerRaft = Bind<Raft>(typeof(RaftVelocityManager), "raft"),
                    MotorDirection = Bind<Vector3>(typeof(RaftVelocityManager), "motorDirection"),
                    MotorStrength = Bind<int>(typeof(RaftVelocityManager), "motorStrength"),
                    ExtraMotorStrength = Bind<int>(typeof(RaftVelocityManager), "extraMotorStrength"),
                    MotorSpeed = Bind<float>(typeof(RaftVelocityManager), "motorSpeed"),

                    AllSails = Bind<List<Sail>>(typeof(Sail), "AllSails"),
                    WeightManagerRaftBounds = Bind<RaftBounds>(typeof(RaftWeightManager), "raftBounds"),

                    RaftDirection = Bind<Vector3>(typeof(Raft), "direction"),
                    ThrowableAnchorRaft = Bind<Raft>(typeof(Anchor_Throwable_Stand), "raft"),
                    AllEngineControls = Bind<List<EngineControls>>(typeof(EngineControls), "AllEngineControls"),
                    EngineControlsAnchorsAreDown = Bind<bool>(typeof(EngineControls), "AnchorsAreDown"),
                    PipeGroupAllPipes = Bind<Dictionary<Vector3, Pipe>>(typeof(PipeGroupManager), "allPipes"),
                    BitmaskTiles = Bind<Dictionary<TileBitmaskType, List<BitmaskTile>>>(typeof(TileBitmaskManager), "tileDictionary")
                };
            }
        }

        private sealed class UnityBackend : ShipScopeStack<ShipState>.IBackend
        {
            private readonly StaticBindings _b;

            public UnityBackend(StaticBindings bindings)
            {
                _b = bindings;
            }

            public ShipState CaptureGlobals()
            {
                ShipState s = new ShipState();
                if (_b.LockedBuildPivot != null) s.LockedBuildPivot = _b.LockedBuildPivot();
                if (s.LockedBuildPivot == null)
                {
                    GameManager gm = SingletonGeneric<GameManager>.Singleton;
                    if (gm != null) s.LockedBuildPivot = gm.lockedPivot;
                }
                s.Raft = ComponentManager<Raft>.Value;
                s.RaftBounds = ComponentManager<RaftBounds>.Value;
                s.RaftCollisionManager = ComponentManager<RaftCollisionManager>.Value;
                s.BlockCollisionConsolidator = ComponentManager<BlockCollisionConsolidator>.Value;
                if (_b.SteeringWheels != null) s.SteeringWheels = _b.SteeringWheels();
                if (_b.Motors != null) s.Motors = _b.Motors();
                if (_b.VelocityManagerRaft != null) s.VelocityManagerRaft = _b.VelocityManagerRaft();
                if (_b.MotorDirection != null) s.MotorDirection = _b.MotorDirection();
                if (_b.MotorStrength != null) s.MotorStrength = _b.MotorStrength();
                if (_b.ExtraMotorStrength != null) s.ExtraMotorStrength = _b.ExtraMotorStrength();
                if (_b.MotorSpeed != null) s.MotorSpeed = _b.MotorSpeed();
                if (_b.AllSails != null) s.AllSails = _b.AllSails();
                if (_b.WeightManagerRaftBounds != null) s.WeightManagerRaftBounds = _b.WeightManagerRaftBounds();
                if (_b.RaftDirection != null) s.RaftDirection = _b.RaftDirection();
                if (_b.ThrowableAnchorRaft != null) s.ThrowableAnchorRaft = _b.ThrowableAnchorRaft();
                if (_b.AllEngineControls != null) s.AllEngineControls = _b.AllEngineControls();
                if (_b.EngineControlsAnchorsAreDown != null) s.EngineControlsAnchorsAreDown = _b.EngineControlsAnchorsAreDown();
                if (_b.PipeGroupAllPipes != null) s.PipeGroupAllPipes = _b.PipeGroupAllPipes();
                if (_b.BitmaskTiles != null) s.BitmaskTiles = _b.BitmaskTiles();
                return s;
            }

            public void ApplyGlobals(ShipState s)
            {
                if (_b.LockedBuildPivot != null) _b.LockedBuildPivot() = s.LockedBuildPivot;
                GameManager gm = SingletonGeneric<GameManager>.Singleton;
                if (gm != null && s.LockedBuildPivot != null)
                {
                    gm.lockedPivot = s.LockedBuildPivot;
                }
                ComponentManager<Raft>.Value = s.Raft;
                ComponentManager<RaftBounds>.Value = s.RaftBounds;
                ComponentManager<RaftCollisionManager>.Value = s.RaftCollisionManager;
                ComponentManager<BlockCollisionConsolidator>.Value = s.BlockCollisionConsolidator;
                if (_b.SteeringWheels != null) _b.SteeringWheels() = s.SteeringWheels ?? new List<SteeringWheel>();
                if (_b.Motors != null) _b.Motors() = s.Motors ?? new List<MotorWheel>();
                if (_b.VelocityManagerRaft != null) _b.VelocityManagerRaft() = s.VelocityManagerRaft;
                if (_b.MotorDirection != null) _b.MotorDirection() = s.MotorDirection;
                if (_b.MotorStrength != null) _b.MotorStrength() = s.MotorStrength;
                if (_b.ExtraMotorStrength != null) _b.ExtraMotorStrength() = s.ExtraMotorStrength;
                if (_b.MotorSpeed != null) _b.MotorSpeed() = s.MotorSpeed;
                if (_b.AllSails != null) _b.AllSails() = s.AllSails ?? new List<Sail>();
                if (_b.WeightManagerRaftBounds != null) _b.WeightManagerRaftBounds() = s.WeightManagerRaftBounds;
                if (_b.RaftDirection != null) _b.RaftDirection() = s.RaftDirection;
                if (_b.ThrowableAnchorRaft != null) _b.ThrowableAnchorRaft() = s.ThrowableAnchorRaft;
                if (_b.AllEngineControls != null) _b.AllEngineControls() = s.AllEngineControls ?? new List<EngineControls>();
                if (_b.EngineControlsAnchorsAreDown != null) _b.EngineControlsAnchorsAreDown() = s.EngineControlsAnchorsAreDown;
                if (_b.PipeGroupAllPipes != null) _b.PipeGroupAllPipes() = s.PipeGroupAllPipes ?? new Dictionary<Vector3, Pipe>();
                if (_b.BitmaskTiles != null) _b.BitmaskTiles() = s.BitmaskTiles ?? new Dictionary<TileBitmaskType, List<BitmaskTile>>();
            }

            public void WriteBack(ShipState liveSnapshot, ShipState targetShipState)
            {
                targetShipState.CopyFrom(liveSnapshot);
            }
        }

        private static StaticBindings _bindings;
        private static UnityBackend _backend;
        private static ShipScopeStack<ShipState> _stack;

        private readonly int _token;
        private readonly bool _active;

        public static ushort CurrentShipId => _stack != null ? _stack.CurrentShipId : (ushort)0;
        public static bool IsInsideGuestScope => _stack != null && _stack.FrameCount > 0 && _stack.CurrentShipId != 0;

        public static void EnsureInitialized()
        {
            if (_stack != null)
            {
                return;
            }
            _bindings = StaticBindings.Create();
            _backend = new UnityBackend(_bindings);
            _stack = new ShipScopeStack<ShipState>(_backend);
        }

        public static ShipState CaptureCurrentGlobals()
        {
            EnsureInitialized();
            return _backend.CaptureGlobals();
        }

        public static void ApplyGlobals(ShipState state)
        {
            EnsureInitialized();
            if (state != null)
            {
                _backend.ApplyGlobals(state);
            }
        }

        public static ShipScope Enter(ShipInstance ship)
        {
            EnsureInitialized();
            if (ship == null)
            {
                if (_stack.FrameCount == 0)
                {
                    return default(ShipScope);
                }
                ShipInstance host = ShipRegistry.GetHostShip();
                if (host == null)
                {
                    return default(ShipScope);
                }
                ship = host;
            }

            if (ship.ShipId == 0 && _stack.FrameCount == 0)
            {
                return default(ShipScope);
            }

            // Keep ship 0's snapshot refreshed when entering a guest ship from outside any scope.
            if (ship.ShipId != 0 && _stack.FrameCount == 0)
            {
                ShipInstance host = ShipRegistry.GetHostShip();
                if (host != null)
                {
                    host.State.CopyFrom(_backend.CaptureGlobals());
                }
            }

            int token = _stack.Enter(ship.ShipId, ship.State);
            return token >= 0 ? new ShipScope(token, true) : default(ShipScope);
        }

        public static ShipScope Enter(ushort shipId)
        {
            if (shipId == 0 && (_stack == null || _stack.FrameCount == 0))
            {
                return default(ShipScope);
            }
            ShipInstance ship = ShipRegistry.GetShip(shipId);
            return Enter(ship);
        }

        public static void ResetStack()
        {
            if (_stack != null)
            {
                _stack.Clear();
            }
        }

        private ShipScope(int token, bool active)
        {
            _token = token;
            _active = active;
        }

        public void Dispose()
        {
            if (_active && _stack != null)
            {
                _stack.Exit(_token);
            }
        }
    }
}
