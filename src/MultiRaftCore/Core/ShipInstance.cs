using System.Collections.Generic;
using UnityEngine;

namespace MultiRaftCore.Core
{
    public sealed class ShipInstance
    {
        public ushort ShipId { get; }
        public ulong OwnerSteamId { get; set; }
        public byte FactionId { get; set; }
        public string BlueprintId { get; set; }
        public string ShipName { get; set; }
        public bool IsBlueprintDirty { get; set; } = true;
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
            ShipState src = (IsHostShip && !ShipScope.IsInsideGuestScope)
                ? ShipScope.CaptureCurrentGlobals()
                : State;
            int openSails = 0;
            if (src.AllSails != null)
            {
                for (int i = 0; i < src.AllSails.Count; i++)
                {
                    if (src.AllSails[i] != null && src.AllSails[i].open)
                    {
                        openSails++;
                    }
                }
            }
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
                MotorCount = src.Motors != null ? src.Motors.Count : 0,
                SailCount = src.AllSails != null ? src.AllSails.Count : 0,
                OpenSailCount = openSails,
                SteeringWheelCount = src.SteeringWheels != null ? src.SteeringWheels.Count : 0,
                MotorDirection = src.MotorDirection,
                MotorSpeed = src.MotorSpeed,
                MotorStrength = src.MotorStrength,
                WaterDriftSpeed = Raft != null ? Raft.waterDriftSpeed : 0f,
                MaxSpeed = Raft != null ? Raft.maxSpeed : 0f,
                LockedPivot = LockedPivot
            };
        }
    }
}
