namespace MultiRaftCore
{
    public static class PluginInfo
    {
        public const string Guid = "com.multiraft.core";
        public const string Name = "MultiRaftCore";
        public const string Version = "0.3.1";

        // Short-safe RGD_Slot item index (1000..32766), avoiding vanilla & IndustrialRaft (29001..29099).
        public const int ItemIndexPlanarBeacon = 30101;
        public const string ItemNamePlanarBeacon = "Placeable_PlanarBeacon";
    }
}
