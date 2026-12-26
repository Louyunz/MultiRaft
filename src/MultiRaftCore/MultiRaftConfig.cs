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
        public static ConfigEntry<bool> AllowClientShipImport { get; private set; }
        public static ConfigEntry<bool> AutoSaveBeaconShips { get; private set; }
        public static ConfigEntry<int> MaxBlueprintBlocks { get; private set; }
        public static ConfigEntry<int> MaxGuestShipsPerPlayer { get; private set; }
        public static ConfigEntry<bool> CompetitiveReadOnlyHome { get; private set; }
        public static ConfigEntry<float> VoyageAutoSaveIntervalSeconds { get; private set; }
        public static ConfigEntry<bool> DespawnGuestShipsOnDisconnect { get; private set; }
        public static ConfigEntry<float> DisconnectDespawnGraceSeconds { get; private set; }
        public static ConfigEntry<string> SavedTcpServers { get; private set; }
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

            AllowClientShipImport = config.Bind(
                "CrossWorld",
                "AllowClientShipImport",
                true,
                "Allow joining clients to summon their own cross-world ship blueprints onto the host server.");

            AutoSaveBeaconShips = config.Bind(
                "CrossWorld",
                "AutoSaveBeaconShips",
                true,
                "Automatically save a cross-world .mrship blueprint when saving a world or placing a Planar Beacon on an owned ship.");

            MaxBlueprintBlocks = config.Bind(
                "CrossWorld",
                "MaxBlueprintBlocks",
                1500,
                "Maximum number of blocks permitted when importing a cross-world ship blueprint.");

            MaxGuestShipsPerPlayer = config.Bind(
                "CrossWorld",
                "MaxGuestShipsPerPlayer",
                1,
                "Maximum number of active summoned guest ships allowed per player owner.");

            CompetitiveReadOnlyHome = config.Bind(
                "CrossWorld",
                "CompetitiveReadOnlyHome",
                false,
                "When enabled, protects local .mrship blueprints from being overwritten when bringing a ship home from multiplayer sessions.");

            VoyageAutoSaveIntervalSeconds = config.Bind(
                "CrossWorld",
                "VoyageAutoSaveIntervalSeconds",
                60f,
                "Interval in seconds for automatic background saving of your beacon-equipped ship during gameplay (0 disables timer).");

            DespawnGuestShipsOnDisconnect = config.Bind(
                "CrossWorld",
                "DespawnGuestShipsOnDisconnect",
                true,
                "Automatically despawn a client's guest ship(s) on the host/headless server after they disconnect.");

            DisconnectDespawnGraceSeconds = config.Bind(
                "CrossWorld",
                "DisconnectDespawnGraceSeconds",
                15f,
                "Grace delay (seconds) before despawning a disconnected client's guest ship(s), cancelled if they reconnect.");

            SavedTcpServers = config.Bind(
                "CrossWorld",
                "SavedTcpServers",
                string.Empty,
                "Semicolon-separated favorite TCP servers (Name@Host:Port) shown in the Planar Beacon menu when RaftDirectClient is installed.");

            VerboseLogging = config.Bind(
                "Diagnostics",
                "VerboseLogging",
                false,
                "Enable verbose diagnostic logging for ShipScope, cloning, and MRNET packets.");
        }
    }
}
