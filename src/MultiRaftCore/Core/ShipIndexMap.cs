using System.Collections.Generic;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Pure C# bidirectional-safe mapping for block ObjectIndex -> shipId (guest ships only)
    /// and player Steam/PlayFab userId -> shipId.
    /// </summary>
    public sealed class ShipIndexMap
    {
        private readonly Dictionary<uint, ushort> _blockToShip = new Dictionary<uint, ushort>();
        private readonly Dictionary<ulong, ushort> _playerToShip = new Dictionary<ulong, ushort>();

        public int GuestBlockCount => _blockToShip.Count;
        public int TrackedPlayerCount => _playerToShip.Count;

        public void SetBlockShip(uint blockObjectIndex, ushort shipId)
        {
            if (blockObjectIndex == 0u)
            {
                return;
            }

            if (shipId == 0)
            {
                _blockToShip.Remove(blockObjectIndex);
            }
            else
            {
                _blockToShip[blockObjectIndex] = shipId;
            }
        }

        public ushort GetBlockShip(uint blockObjectIndex)
        {
            if (blockObjectIndex == 0u)
            {
                return 0;
            }
            ushort shipId;
            return _blockToShip.TryGetValue(blockObjectIndex, out shipId) ? shipId : (ushort)0;
        }

        public bool RemoveBlock(uint blockObjectIndex)
        {
            return _blockToShip.Remove(blockObjectIndex);
        }

        public void SetPlayerShip(ulong userId, ushort shipId)
        {
            if (userId == 0uL)
            {
                return;
            }
            if (shipId == 0)
            {
                _playerToShip.Remove(userId);
            }
            else
            {
                _playerToShip[userId] = shipId;
            }
        }

        public ushort GetPlayerShip(ulong userId)
        {
            if (userId == 0uL)
            {
                return 0;
            }
            ushort shipId;
            return _playerToShip.TryGetValue(userId, out shipId) ? shipId : (ushort)0;
        }

        public List<KeyValuePair<uint, ushort>> SnapshotGuestBlocks()
        {
            return new List<KeyValuePair<uint, ushort>>(_blockToShip);
        }

        public List<KeyValuePair<ulong, ushort>> SnapshotGuestPlayers()
        {
            return new List<KeyValuePair<ulong, ushort>>(_playerToShip);
        }

        public void Clear()
        {
            _blockToShip.Clear();
            _playerToShip.Clear();
        }
    }
}
