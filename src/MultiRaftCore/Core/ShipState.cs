using System.Collections.Generic;
using UnityEngine;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Snapshot of all vanilla global static fields switched by <see cref="ShipScope"/>.
    /// Each ship owns an isolated instance; ship 0 mirrors the live vanilla globals outside any scope.
    /// </summary>
    public sealed class ShipState
    {
        // BlockCreator
        public Transform LockedBuildPivot;

        // ComponentManager<T>.Value
        public Raft Raft;
        public RaftBounds RaftBounds;
        public RaftCollisionManager RaftCollisionManager;
        public BlockCollisionConsolidator BlockCollisionConsolidator;

        // RaftVelocityManager statics
        public List<SteeringWheel> SteeringWheels = new List<SteeringWheel>();
        public List<MotorWheel> Motors = new List<MotorWheel>();
        public Raft VelocityManagerRaft;
        public Vector3 MotorDirection = Vector3.zero;
        public int MotorStrength;
        public int ExtraMotorStrength;
        public float MotorSpeed;

        // Sail.AllSails
        public List<Sail> AllSails = new List<Sail>();

        // RaftWeightManager.raftBounds
        public RaftBounds WeightManagerRaftBounds;

        // Extra verified statics from decompiled Assembly-CSharp
        public Vector3 RaftDirection = new Vector3(0f, 0f, 1f);
        public Raft ThrowableAnchorRaft;
        public List<EngineControls> AllEngineControls = new List<EngineControls>();
        public bool EngineControlsAnchorsAreDown;

        // Pipe & Bitmask registries (isolated per ship so guest pipes never collide with host pipes)
        public Dictionary<Vector3, Pipe> PipeGroupAllPipes = new Dictionary<Vector3, Pipe>();
        public Dictionary<TileBitmaskType, List<BitmaskTile>> BitmaskTiles = new Dictionary<TileBitmaskType, List<BitmaskTile>>();

        public void CopyFrom(ShipState other)
        {
            if (other == null)
            {
                return;
            }

            LockedBuildPivot = other.LockedBuildPivot;
            Raft = other.Raft;
            RaftBounds = other.RaftBounds;
            RaftCollisionManager = other.RaftCollisionManager;
            BlockCollisionConsolidator = other.BlockCollisionConsolidator;
            SteeringWheels = other.SteeringWheels;
            Motors = other.Motors;
            VelocityManagerRaft = other.VelocityManagerRaft;
            MotorDirection = other.MotorDirection;
            MotorStrength = other.MotorStrength;
            ExtraMotorStrength = other.ExtraMotorStrength;
            MotorSpeed = other.MotorSpeed;
            AllSails = other.AllSails;
            WeightManagerRaftBounds = other.WeightManagerRaftBounds;
            RaftDirection = other.RaftDirection;
            ThrowableAnchorRaft = other.ThrowableAnchorRaft;
            AllEngineControls = other.AllEngineControls;
            EngineControlsAnchorsAreDown = other.EngineControlsAnchorsAreDown;
            PipeGroupAllPipes = other.PipeGroupAllPipes;
            BitmaskTiles = other.BitmaskTiles;
        }
    }
}
