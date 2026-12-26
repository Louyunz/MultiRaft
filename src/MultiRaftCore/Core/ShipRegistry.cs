using System.Collections.Generic;
using UnityEngine;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Central registry for active ships, block ObjectIndex -> shipId mappings, and player boarding state.
    /// Exposes the public API surface consumed by IndustrialRaft's ShipContextCompat (M5).
    /// </summary>
    public static class ShipRegistry
    {
        private static readonly Dictionary<ushort, ShipInstance> _ships = new Dictionary<ushort, ShipInstance>();
        private static readonly Dictionary<Raft, ShipInstance> _raftToShip = new Dictionary<Raft, ShipInstance>();
        private static readonly Dictionary<RaftBounds, ShipInstance> _boundsToShip = new Dictionary<RaftBounds, ShipInstance>();
        private static readonly ShipIndexMap _indexMap = new ShipIndexMap();
        private static readonly Stack<ushort> _pendingShipStack = new Stack<ushort>();

        private static ushort _nextShipId = 1;

        public static ushort LocalAimShipId { get; set; }
        public static ushort LocalPlayerShipId { get; set; }

        public static ushort ExplicitPendingShipId => _pendingShipStack.Count > 0 ? _pendingShipStack.Peek() : (ushort)0;
        public static bool HasExplicitPendingShipId => _pendingShipStack.Count > 0;

        public static int ShipCount => _ships.Count;
        public static int GuestBlockCount => _indexMap.GuestBlockCount;

        public static void PushPendingShipId(ushort shipId)
        {
            _pendingShipStack.Push(shipId);
        }

        public static void PopPendingShipId()
        {
            if (_pendingShipStack.Count > 0)
            {
                _pendingShipStack.Pop();
            }
        }

        public static ShipInstance EnsureHostShip()
        {
            ShipInstance existing;
            if (_ships.TryGetValue(0, out existing))
            {
                RefreshHostReferences(existing);
                return existing;
            }

            if (ShipScope.IsInsideGuestScope)
            {
                return null;
            }

            GameManager gm = SingletonGeneric<GameManager>.Singleton;
            Raft hostRaft = ComponentManager<Raft>.Value;
            if (gm == null && hostRaft == null)
            {
                return null;
            }

            ShipState hostState = ShipScope.CaptureCurrentGlobals();
            ShipInstance host = new ShipInstance(0, 0uL, 0, hostState);
            RefreshHostReferences(host);
            RegisterShip(host);
            return host;
        }

        private static void RefreshHostReferences(ShipInstance host)
        {
            if (ShipScope.IsInsideGuestScope)
            {
                return;
            }

            GameManager gm = SingletonGeneric<GameManager>.Singleton;
            if (host.Raft == null) host.Raft = ComponentManager<Raft>.Value;
            if (host.RaftBounds == null) host.RaftBounds = ComponentManager<RaftBounds>.Value;
            if (host.CollisionManager == null) host.CollisionManager = ComponentManager<RaftCollisionManager>.Value;
            if (host.Buoyancy == null && gm != null) host.Buoyancy = gm.buoyancy;
            if (host.LockedPivot == null && gm != null) host.LockedPivot = gm.lockedPivot;
            if (host.State != null && host.State.LockedBuildPivot == null && host.LockedPivot != null)
            {
                host.State.LockedBuildPivot = host.LockedPivot;
            }
            if (host.Body == null && host.CollisionManager != null)
            {
                host.Body = host.CollisionManager.GetComponent<Rigidbody>();
            }
            if (host.RootObject == null && host.Raft != null) host.RootObject = host.Raft.gameObject;

            AttachMarker(host.LockedPivot, 0);
            AttachMarker(host.Raft != null ? host.Raft.transform : null, 0);
            AttachMarker(host.RaftBounds != null ? host.RaftBounds.transform : null, 0);
            AttachMarker(host.CollisionManager != null ? host.CollisionManager.transform : null, 0);
            AttachMarker(host.Buoyancy != null ? host.Buoyancy.transform : null, 0);

            if (host.Raft != null && !_raftToShip.ContainsKey(host.Raft))
            {
                _raftToShip[host.Raft] = host;
            }
            if (host.RaftBounds != null && !_boundsToShip.ContainsKey(host.RaftBounds))
            {
                _boundsToShip[host.RaftBounds] = host;
            }
        }

        public static void AttachMarker(Transform t, ushort shipId)
        {
            if (t == null || !t || t.gameObject == null)
            {
                return;
            }
            ShipMarker marker = t.GetComponent<ShipMarker>();
            if (marker == null)
            {
                marker = t.gameObject.AddComponent<ShipMarker>();
            }
            marker.ShipId = shipId;
        }

        public static ShipInstance GetHostShip()
        {
            return EnsureHostShip();
        }

        public static ushort AllocateShipId()
        {
            while (_nextShipId == 0 || _ships.ContainsKey(_nextShipId))
            {
                _nextShipId++;
            }
            return _nextShipId++;
        }

        public static void RegisterShip(ShipInstance ship)
        {
            if (ship == null)
            {
                return;
            }

            _ships[ship.ShipId] = ship;
            if (ship.Raft != null)
            {
                _raftToShip[ship.Raft] = ship;
            }
            if (ship.RaftBounds != null)
            {
                _boundsToShip[ship.RaftBounds] = ship;
            }
            if (ship.ShipId >= _nextShipId)
            {
                _nextShipId = (ushort)(ship.ShipId + 1);
            }
        }

        public static void UnregisterShip(ushort shipId)
        {
            if (shipId == 0)
            {
                return;
            }

            ShipInstance ship;
            if (_ships.TryGetValue(shipId, out ship))
            {
                if (ship.Raft != null) _raftToShip.Remove(ship.Raft);
                if (ship.RaftBounds != null) _boundsToShip.Remove(ship.RaftBounds);
                _ships.Remove(shipId);
            }
        }

        public static ShipInstance GetShip(ushort shipId)
        {
            if (shipId == 0)
            {
                return EnsureHostShip();
            }
            ShipInstance ship;
            return _ships.TryGetValue(shipId, out ship) ? ship : null;
        }

        public static void MarkShipDirty(ushort shipId)
        {
            ShipInstance ship;
            if (_ships.TryGetValue(shipId, out ship) && ship != null)
            {
                ship.IsBlueprintDirty = true;
            }
        }

        public static void ClearShipDirty(ushort shipId)
        {
            ShipInstance ship;
            if (_ships.TryGetValue(shipId, out ship) && ship != null)
            {
                ship.IsBlueprintDirty = false;
            }
        }

        public static ShipInstance GetShip(Raft raft)
        {
            if (raft == null)
            {
                return EnsureHostShip();
            }
            ShipInstance ship;
            if (_raftToShip.TryGetValue(raft, out ship))
            {
                return ship;
            }
            ushort id = GetShipId(raft.transform);
            return GetShip(id);
        }

        public static ShipInstance GetShip(RaftBounds bounds)
        {
            if (bounds == null)
            {
                return EnsureHostShip();
            }
            ShipInstance ship;
            if (_boundsToShip.TryGetValue(bounds, out ship))
            {
                return ship;
            }
            ushort id = GetShipId(bounds.transform);
            return GetShip(id);
        }

        public static ShipInstance GetShip(Transform node)
        {
            return GetShip(GetShipId(node));
        }

        // --- Public M5 ShipContextCompat API ---

        public static ushort GetShipId(Transform node)
        {
            if (node == null)
            {
                return 0;
            }
            ShipMarker marker = node.GetComponentInParent<ShipMarker>();
            return marker != null ? marker.ShipId : (ushort)0;
        }

        public static Transform GetShipPivot(Transform node)
        {
            return GetShipPivot(GetShipId(node));
        }

        public static Transform GetShipPivot(ushort shipId)
        {
            ShipInstance ship = GetShip(shipId);
            if (ship != null && ship.LockedPivot != null)
            {
                return ship.LockedPivot;
            }
            GameManager gm = SingletonGeneric<GameManager>.Singleton;
            return gm != null ? gm.lockedPivot : null;
        }

        public static Vector3 WorldToShipLocal(Transform node, Vector3 worldPos)
        {
            Transform pivot = GetShipPivot(node);
            return pivot != null ? pivot.InverseTransformPoint(worldPos) : worldPos;
        }

        public static Vector3 ShipLocalToWorld(Transform node, Vector3 localPos)
        {
            Transform pivot = GetShipPivot(node);
            return pivot != null ? pivot.TransformPoint(localPos) : localPos;
        }

        public static IReadOnlyList<ShipTelemetryInfo> GetActiveShips()
        {
            EnsureHostShip();
            List<ShipTelemetryInfo> result = new List<ShipTelemetryInfo>(_ships.Count);
            List<ushort> ids = new List<ushort>(_ships.Keys);
            ids.Sort();
            for (int i = 0; i < ids.Count; i++)
            {
                ShipInstance s = _ships[ids[i]];
                if (s != null)
                {
                    result.Add(s.ToTelemetry());
                }
            }
            return result;
        }

        public static List<ShipInstance> GetGuestShipsSnapshot()
        {
            List<ShipInstance> list = new List<ShipInstance>();
            foreach (KeyValuePair<ushort, ShipInstance> kv in _ships)
            {
                if (kv.Key != 0 && kv.Value != null)
                {
                    list.Add(kv.Value);
                }
            }
            list.Sort((a, b) => a.ShipId.CompareTo(b.ShipId));
            return list;
        }

        public static List<ShipInstance> GetAllShipsSnapshot()
        {
            EnsureHostShip();
            List<ShipInstance> list = new List<ShipInstance>(_ships.Values);
            list.Sort((a, b) => a.ShipId.CompareTo(b.ShipId));
            return list;
        }

        // --- ObjectIndex & Player Tracking ---

        public static void RegisterBlockShip(uint blockObjectIndex, ushort shipId)
        {
            _indexMap.SetBlockShip(blockObjectIndex, shipId);
        }

        public static ushort LookupBlockShipId(uint blockObjectIndex)
        {
            return _indexMap.GetBlockShip(blockObjectIndex);
        }

        public static void RemoveBlockShip(uint blockObjectIndex)
        {
            _indexMap.RemoveBlock(blockObjectIndex);
        }

        public static List<KeyValuePair<uint, ushort>> SnapshotGuestBlocks()
        {
            return _indexMap.SnapshotGuestBlocks();
        }

        public static void SetPlayerShip(ulong userId, ushort shipId)
        {
            _indexMap.SetPlayerShip(userId, shipId);
        }

        public static ushort GetPlayerShip(ulong userId)
        {
            return _indexMap.GetPlayerShip(userId);
        }

        public static List<KeyValuePair<ulong, ushort>> SnapshotGuestPlayers()
        {
            return _indexMap.SnapshotGuestPlayers();
        }

        public static List<ChunkDistanceMath.PointXZ> GetGuestShipPositionsXZ()
        {
            List<ChunkDistanceMath.PointXZ> positions = null;
            foreach (KeyValuePair<ushort, ShipInstance> kv in _ships)
            {
                if (kv.Key == 0 || kv.Value == null)
                {
                    continue;
                }
                if (positions == null)
                {
                    positions = new List<ChunkDistanceMath.PointXZ>();
                }
                Vector3 p = kv.Value.Position;
                positions.Add(new ChunkDistanceMath.PointXZ(p.x, p.z));
            }
            return positions;
        }

        public static void ClearAll(bool destroyGuestObjects)
        {
            if (destroyGuestObjects)
            {
                List<ShipInstance> guests = GetGuestShipsSnapshot();
                for (int i = 0; i < guests.Count; i++)
                {
                    ShipInstance g = guests[i];
                    if (g.RootObject != null)
                    {
                        Object.Destroy(g.RootObject);
                    }
                    for (int j = 0; j < g.ExtraOwnedRoots.Count; j++)
                    {
                        if (g.ExtraOwnedRoots[j] != null)
                        {
                            Object.Destroy(g.ExtraOwnedRoots[j]);
                        }
                    }
                }
            }

            _ships.Clear();
            _raftToShip.Clear();
            _boundsToShip.Clear();
            _indexMap.Clear();
            _pendingShipStack.Clear();
            _nextShipId = 1;
            LocalAimShipId = 0;
            LocalPlayerShipId = 0;
            ShipScope.ResetStack();
        }
    }
}
