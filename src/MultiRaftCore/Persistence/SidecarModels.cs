using System.Collections.Generic;

namespace MultiRaftCore.Persistence
{
    public sealed class SidecarShipRecord
    {
        public ushort ShipId;
        public ulong OwnerSteamId;
        public byte FactionId;
        public float PosX;
        public float PosY;
        public float PosZ;
        public float RotY;
        public bool Anchored;
    }

    public sealed class SidecarBlockRecord
    {
        public uint BlockObjectIndex;
        public ushort ShipId;
    }

    public sealed class SidecarPlayerRecord
    {
        public ulong SteamId;
        public ushort ShipId;
    }

    public sealed class SidecarBeaconRecord
    {
        public ushort ShipId;
        public string BlueprintId;
        public string ShipName;
    }

    public sealed class SidecarWorldData
    {
        public int Version = 1;
        public List<SidecarShipRecord> Ships = new List<SidecarShipRecord>();
        public List<SidecarBlockRecord> GuestBlocks = new List<SidecarBlockRecord>();
        public List<SidecarPlayerRecord> Players = new List<SidecarPlayerRecord>();
        public List<SidecarBeaconRecord> Beacons = new List<SidecarBeaconRecord>();
    }
}
