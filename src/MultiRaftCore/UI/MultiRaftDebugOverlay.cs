using System.Collections.Generic;
using MultiRaftCore.Core;
using MultiRaftCore.Factory;
using MultiRaftCore.Networking;
using UnityEngine;

namespace MultiRaftCore.UI
{
    public sealed class MultiRaftDebugOverlay : MonoBehaviour
    {
        private bool _visible;
        private Rect _windowRect = new Rect(20f, 20f, 520f, 360f);
        private Vector2 _scroll;
        private string _statusMessage = "Ready";

        private void Update()
        {
            if (MultiRaftConfig.DebugOverlayKey != null && Input.GetKeyDown(MultiRaftConfig.DebugOverlayKey.Value))
            {
                _visible = !_visible;
            }
        }

        private void OnGUI()
        {
            if (!_visible)
            {
                return;
            }
            _windowRect = GUI.Window(940182, _windowRect, DrawWindow, "MultiRaftCore Debug (F7)");
        }

        private void DrawWindow(int windowId)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Dump Hierarchy", GUILayout.Height(26f)))
            {
                string path = SceneHierarchyDumper.DumpRaftHierarchy("debug-overlay");
                _statusMessage = "Dumped: " + path;
            }
            if (GUILayout.Button("Spawn 4x4 Ship", GUILayout.Height(26f)))
            {
                SpawnGuestShip(withStarter4x4: true);
            }
            if (GUILayout.Button("Spawn Empty Ship", GUILayout.Height(26f)))
            {
                SpawnGuestShip(withStarter4x4: false);
            }
            if (GUILayout.Button("Clear Guest Ships", GUILayout.Height(26f)))
            {
                if (Raft_Network.IsHost)
                {
                    int removed = ShipFactory.DestroyAllGuestShips();
                    MrNetTransport.BroadcastShipTable();
                    MrNetTransport.BroadcastIndexMap();
                    _statusMessage = $"Cleared {removed} guest ship(s).";
                }
                else
                {
                    _statusMessage = "Only host can clear guest ships.";
                }
            }
            if (GUILayout.Button("Sync Now", GUILayout.Height(26f)))
            {
                if (Raft_Network.IsHost)
                {
                    MrNetTransport.BroadcastShipTable();
                    MrNetTransport.BroadcastIndexMap();
                    _statusMessage = "Broadcasted ship table & index map.";
                }
                else
                {
                    _statusMessage = MrNetTransport.RequestSyncFromHost()
                        ? "Requested sync from host."
                        : "ChatManager not ready yet.";
                }
            }
            if (GUILayout.Button("跨世界船坞", GUILayout.Height(26f)))
            {
                PlanarBeaconUI.OpenForShip(ShipRegistry.LocalPlayerShipId);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label($"Status: {_statusMessage}");
            GUILayout.Label($"Role: {(Raft_Network.IsHost ? "Host" : "Client")} | PlayerShip: {ShipRegistry.LocalPlayerShipId} | AimShip: {ShipRegistry.LocalAimShipId} | GuestBlocks: {ShipRegistry.GuestBlockCount}");
            GUILayout.Space(4f);

            IReadOnlyList<ShipTelemetryInfo> ships = ShipRegistry.GetActiveShips();
            _scroll = GUILayout.BeginScrollView(_scroll);
            for (int i = 0; i < ships.Count; i++)
            {
                ShipTelemetryInfo s = ships[i];
                GUILayout.BeginVertical("box");
                GUILayout.Label(
                    $"Ship #{s.ShipId} {(s.IsHostShip ? "[HOST]" : "[GUEST]")} | Pos=({s.Position.x:F1}, {s.Position.z:F1}) RotY={s.RotationY:F1}° | Vel={s.Velocity.magnitude:F2} m/s");
                GUILayout.Label(
                    $"  Blocks: Fnd={s.FoundationCount} Walk={s.WalkableBlockCount} | Motors={s.MotorCount} Sails={s.SailCount}({s.OpenSailCount} open) Wheels={s.SteeringWheelCount} | Anchors={s.AnchorCount} ({(s.IsAnchored ? "ANCHORED" : "FREE")})");
                GUILayout.Label(
                    $"  Prop: mDir=({s.MotorDirection.x:F2}, {s.MotorDirection.z:F2}) mSpd={s.MotorSpeed:F2} mStr={s.MotorStrength} drift={s.WaterDriftSpeed:F2} max={s.MaxSpeed:F2}");
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();

            GUI.DragWindow();
        }

        private void SpawnGuestShip(bool withStarter4x4)
        {
            if (Raft_Network.InMenuScene)
            {
                _statusMessage = "Load into a world before spawning a ship.";
                return;
            }
            if (!Raft_Network.IsHost)
            {
                _statusMessage = "Only the host can spawn guest ships.";
                return;
            }

            ShipInstance host = ShipRegistry.EnsureHostShip();
            if (host == null || host.Raft == null)
            {
                _statusMessage = "Host raft not found.";
                return;
            }

            float offset = MultiRaftConfig.DefaultSpawnOffsetMeters != null
                ? MultiRaftConfig.DefaultSpawnOffsetMeters.Value
                : 18f;
            int count = ShipRegistry.ShipCount;
            Vector3 spawnPos = host.Position + host.Raft.transform.right * (offset * count);
            ushort newId = ShipRegistry.AllocateShipId();
            ulong owner = ComponentManager<Raft_Network>.Value != null
                ? ComponentManager<Raft_Network>.Value.LocalSteamID.Id
                : 0uL;

            ShipInstance created = ShipFactory.CreateGuestShip(
                newId, spawnPos, host.RotationY, owner, 0,
                spawnStarter4x4: withStarter4x4,
                broadcastToNetwork: true);
            _statusMessage = created != null
                ? $"Spawned Ship #{created.ShipId} at ({spawnPos.x:F1}, {spawnPos.z:F1})"
                : "Failed to spawn ship (check BepInEx log).";
        }
    }
}
