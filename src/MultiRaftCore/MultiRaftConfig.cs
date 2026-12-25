using BepInEx.Configuration;
using UnityEngine;

namespace MultiRaftCore
{
    public static class MultiRaftConfig
    {
        public static ConfigEntry<KeyCode> DebugOverlayKey { get; private set; }
        public static ConfigEntry<bool> FilterCrossShipStability { get; private set; }
        public static ConfigEntry<float> DefaultSpawnOffsetMeters { get; private set; }
        public static ConfigEntry<float> MaxRecommendedShipDistance { get; private set; }
        public static ConfigEntry<float> SailDownwindSpeedBonus { get; private set; }
        public static ConfigEntry<bool> VerboseLogging { get; private set; }

        public static void Bind(ConfigFile config)
        {
            DebugOverlayKey = config.Bind(
                "UI",
                "DebugOverlayKey",
                KeyCode.F7,
                "Hotkey to toggle the MultiRaftCore debug overlay.");

            FilterCrossShipStability = config.Bind(
                "Building",
                "FilterCrossShipStability",
                true,
                "Prevent blocks on one ship from gaining stability support from another ship's colliders when ships touch.");

            DefaultSpawnOffsetMeters = config.Bind(
                "Spawning",
                "DefaultSpawnOffsetMeters",
                18f,
                "Starboard offset (meters) from the host ship when spawning a test guest ship from the debug overlay.");

            MaxRecommendedShipDistance = config.Bind(
                "World",
                "MaxRecommendedShipDistance",
                1000f,
                "Soft recommended maximum distance between a guest ship and the host ship.");

            SailDownwindSpeedBonus = config.Bind(
                "Physics",
                "SailDownwindSpeedBonus",
                0.00f,
                "Extra thrust force added to a ship with an open sail pointing downwind (+Z) when no engine is active (0 restores vanilla behavior where downwind sails match bare drift speed).");

            VerboseLogging = config.Bind(
                "Diagnostics",
                "VerboseLogging",
                false,
                "Enable verbose diagnostic logging for ShipScope, cloning, and MRNET packets.");
        }
    }
}
