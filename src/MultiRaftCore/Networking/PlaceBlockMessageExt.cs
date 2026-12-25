using System.Runtime.CompilerServices;
using Unity.Netcode;

namespace MultiRaftCore.Networking
{
    /// <summary>
    /// Attaches a 2-byte ushort shipId to Message_BlockCreator_PlaceBlock (and derived DetailPlank)
    /// without altering vanilla class definitions.
    /// </summary>
    public static class PlaceBlockMessageExt
    {
        private sealed class ShipIdBox
        {
            public ushort ShipId;
        }

        private static readonly ConditionalWeakTable<Message, ShipIdBox> _table =
            new ConditionalWeakTable<Message, ShipIdBox>();

        public static void SetShipId(Message msg, ushort shipId)
        {
            if (msg == null)
            {
                return;
            }
            ShipIdBox box;
            if (_table.TryGetValue(msg, out box))
            {
                box.ShipId = shipId;
            }
            else
            {
                _table.Add(msg, new ShipIdBox { ShipId = shipId });
            }
        }

        public static ushort GetShipId(Message msg)
        {
            if (msg == null)
            {
                return 0;
            }
            ShipIdBox box;
            return _table.TryGetValue(msg, out box) ? box.ShipId : (ushort)0;
        }

        public static void WriteTrailer(Message msg, FastBufferWriter writer)
        {
            ushort shipId = GetShipId(msg);
            writer.WriteByteSafe((byte)(shipId & 0xFF));
            writer.WriteByteSafe((byte)((shipId >> 8) & 0xFF));
        }

        public static void ReadTrailer(Message msg, FastBufferReader reader)
        {
            if (reader.Position + 2 > reader.Length)
            {
                return;
            }
            byte lo;
            byte hi;
            reader.ReadByteSafe(out lo);
            reader.ReadByteSafe(out hi);
            ushort shipId = (ushort)(lo | (hi << 8));
            if (shipId != 0)
            {
                SetShipId(msg, shipId);
            }
        }
    }
}
