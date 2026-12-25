using UnityEngine;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Read-only ship telemetry snapshot exposed to external adapters (e.g. IndustrialRaft ShipContextCompat).
    /// </summary>
    public struct ShipTelemetryInfo
    {
        public ushort ShipId;
        public ulong OwnerSteamId;
        public byte FactionId;
        public bool IsHostShip;
        public Vector3 Position;
        public float RotationY;
        public Vector3 Velocity;
        public bool IsAnchored;
        public int AnchorCount;
        public int FoundationCount;
        public int WalkableBlockCount;
        public int MotorCount;
        public int SailCount;
        public int OpenSailCount;
        public int SteeringWheelCount;
        public Vector3 MotorDirection;
        public float MotorSpeed;
        public int MotorStrength;
        public float WaterDriftSpeed;
        public float MaxSpeed;
        public Transform LockedPivot;
    }
}
