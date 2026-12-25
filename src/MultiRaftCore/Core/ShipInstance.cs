using System.Collections.Generic;
using UnityEngine;

namespace MultiRaftCore.Core
{
    public sealed class ShipInstance
    {
        public ushort ShipId { get; }
        public ulong OwnerSteamId { get; set; }
        public byte FactionId { get; set; }
        public bool IsHostShip => ShipId == 0;

        public GameObject RootObject { get; set; }
        public List<GameObject> ExtraOwnedRoots { get; } = new List<GameObject>();

        public Raft Raft { get; set; }
        public Rigidbody Body { get; set; }
        public Buoyancy Buoyancy { get; set; }
        public RaftBounds RaftBounds { get; set; }
        public RaftCollisionManager CollisionManager { get; set; }
        public BlockCollisionConsolidator Consolidator { get; set; }
        public Transform LockedPivot { get; set; }

        public ShipState State { get; }

        public Quaternion LastMotorRecalcRotation { get; set; } = Quaternion.identity;
        public bool NeedsMotorRecalc { get; set; }
        public bool InitialAnchoredState { get; set; }

        public Vector3 Position => Body != null ? Body.transform.position : (Raft != null ? Raft.transform.position : Vector3.zero);
        public float RotationY => Body != null ? Body.transform.eulerAngles.y : (Raft != null ? Raft.transform.eulerAngles.y : 0f);
        public bool IsAnchored => Raft != null && Raft.IsAnchored;

        public ShipInstance(ushort shipId, ulong ownerSteamId, byte factionId, ShipState state)
        {
            ShipId = shipId;
            OwnerSteamId = ownerSteamId;
            FactionId = factionId;
            State = state ?? new ShipState();
        }

        public ShipTelemetryInfo ToTelemetry()
        {
            return new ShipTelemetryInfo
            {
                ShipId = ShipId,
                OwnerSteamId = OwnerSteamId,
                FactionId = FactionId,
                IsHostShip = IsHostShip,
                Position = Position,
                RotationY = RotationY,
                Velocity = Raft != null ? Raft.Velocity : Vector3.zero,
                IsAnchored = IsAnchored,
                AnchorCount = Raft != null ? Raft.AnchorCount : 0,
                FoundationCount = RaftBounds != null ? RaftBounds.FoundationCount : 0,
                WalkableBlockCount = RaftBounds != null ? RaftBounds.WalkableBlocksCount : 0,
                MotorCount = State.Motors != null ? State.Motors.Count : 0,
                SailCount = State.AllSails != null ? State.AllSails.Count : 0,
                SteeringWheelCount = State.SteeringWheels != null ? State.SteeringWheels.Count : 0,
                LockedPivot = LockedPivot
            };
        }
    }
}
