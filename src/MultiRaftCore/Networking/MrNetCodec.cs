using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MultiRaftCore.Networking
{
    /// <summary>
    /// Pure C# codec for MRNET packets and 8 KB chunking/reassembly (M4 cross-world transfer foundation).
    /// </summary>
    public static class MrNetCodec
    {
        public const string PacketPrefix = "\u0001MRNET|";
        public const int DefaultChunkBytes = 6000;
        public const int BlueprintChunkBytes = 8192;

        public sealed class ShipTableEntry
        {
            public ushort ShipId;
            public ulong OwnerSteamId;
            public byte FactionId;
            public float PosX;
            public float PosY;
            public float PosZ;
            public float RotY;
            public bool Anchored;
            public string BlueprintId;
            public string ShipName;
        }

        public struct ShipPoseEntry
        {
            public ushort ShipId;
            public float X;
            public float Z;
            public float RotY;
            public float VelSqr;
        }

        public sealed class ChunkReassembler
        {
            private sealed class TransferBuffer
            {
                public int TotalChunks;
                public int ReceivedCount;
                public byte[][] Chunks;
            }

            private readonly Dictionary<string, TransferBuffer> _pending = new Dictionary<string, TransferBuffer>();

            public bool AddChunk(string transferId, int chunkIndex, int totalChunks, byte[] data, out byte[] completePayload)
            {
                completePayload = null;
                if (string.IsNullOrEmpty(transferId) || totalChunks <= 0 || chunkIndex < 0 || chunkIndex >= totalChunks || data == null)
                {
                    return false;
                }

                TransferBuffer buf;
                if (!_pending.TryGetValue(transferId, out buf) || buf.TotalChunks != totalChunks)
                {
                    buf = new TransferBuffer
                    {
                        TotalChunks = totalChunks,
                        Chunks = new byte[totalChunks][]
                    };
                    _pending[transferId] = buf;
                }

                if (buf.Chunks[chunkIndex] == null)
                {
                    buf.ReceivedCount++;
                }
                buf.Chunks[chunkIndex] = data;

                if (buf.ReceivedCount < buf.TotalChunks)
                {
                    return false;
                }

                int totalLen = 0;
                for (int i = 0; i < buf.Chunks.Length; i++)
                {
                    totalLen += buf.Chunks[i].Length;
                }

                byte[] assembled = new byte[totalLen];
                int offset = 0;
                for (int i = 0; i < buf.Chunks.Length; i++)
                {
                    byte[] c = buf.Chunks[i];
                    Buffer.BlockCopy(c, 0, assembled, offset, c.Length);
                    offset += c.Length;
                }

                _pending.Remove(transferId);
                completePayload = assembled;
                return true;
            }

            public void Clear()
            {
                _pending.Clear();
            }
        }

        public static string EncodeShipTable(IList<ShipTableEntry> entries)
        {
            StringBuilder sb = new StringBuilder(128);
            int count = entries != null ? entries.Count : 0;
            sb.Append("SHIP_TBL|").Append(count).Append('|');
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(';');
                ShipTableEntry e = entries[i];
                sb.Append(e.ShipId).Append(',')
                  .Append(e.OwnerSteamId.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(e.FactionId).Append(',')
                  .Append(Fmt(e.PosX)).Append(',')
                  .Append(Fmt(e.PosY)).Append(',')
                  .Append(Fmt(e.PosZ)).Append(',')
                  .Append(Fmt(e.RotY)).Append(',')
                  .Append(e.Anchored ? '1' : '0').Append(',')
                  .Append(EscapeMeta(e.BlueprintId)).Append(',')
                  .Append(EscapeMeta(e.ShipName));
            }
            return sb.ToString();
        }

        public static bool TryDecodeShipTable(string body, out List<ShipTableEntry> entries)
        {
            entries = new List<ShipTableEntry>();
            if (body == null)
            {
                return false;
            }
            if (body.Length == 0)
            {
                return true;
            }
            string[] rows = body.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rows.Length; i++)
            {
                string[] f = rows[i].Split(',');
                if (f.Length < 8) continue;
                ushort shipId;
                ulong owner;
                byte faction;
                float px, py, pz, ry;
                if (!ushort.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId)) continue;
                ulong.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out owner);
                byte.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out faction);
                float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out px);
                float.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out py);
                float.TryParse(f[5], NumberStyles.Float, CultureInfo.InvariantCulture, out pz);
                float.TryParse(f[6], NumberStyles.Float, CultureInfo.InvariantCulture, out ry);
                entries.Add(new ShipTableEntry
                {
                    ShipId = shipId,
                    OwnerSteamId = owner,
                    FactionId = faction,
                    PosX = px,
                    PosY = py,
                    PosZ = pz,
                    RotY = ry,
                    Anchored = f[7] == "1",
                    BlueprintId = f.Length >= 10 ? UnescapeMeta(f[8]) : string.Empty,
                    ShipName = f.Length >= 10 ? UnescapeMeta(f[9]) : string.Empty
                });
            }
            return true;
        }

        private static string EscapeMeta(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            return s.Replace("%", "%25")
                    .Replace(",", "%2C")
                    .Replace(";", "%3B")
                    .Replace("|", "%7C");
        }

        private static string UnescapeMeta(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            return s.Replace("%7C", "|")
                    .Replace("%3B", ";")
                    .Replace("%2C", ",")
                    .Replace("%25", "%");
        }

        public static string EncodeShipPoses(IList<ShipPoseEntry> poses)
        {
            StringBuilder sb = new StringBuilder(64);
            sb.Append("SHIP_POS|");
            for (int i = 0; i < poses.Count; i++)
            {
                if (i > 0) sb.Append(';');
                ShipPoseEntry p = poses[i];
                sb.Append(p.ShipId).Append(',')
                  .Append(Fmt(p.X)).Append(',')
                  .Append(Fmt(p.Z)).Append(',')
                  .Append(Fmt(p.RotY)).Append(',')
                  .Append(Fmt(p.VelSqr));
            }
            return sb.ToString();
        }

        public static bool TryDecodeShipPoses(string body, out List<ShipPoseEntry> poses)
        {
            poses = new List<ShipPoseEntry>();
            if (string.IsNullOrEmpty(body))
            {
                return false;
            }
            string[] rows = body.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rows.Length; i++)
            {
                string[] f = rows[i].Split(',');
                if (f.Length < 5) continue;
                ushort shipId;
                float x, z, ry, v;
                if (!ushort.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId)) continue;
                float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x);
                float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z);
                float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out ry);
                float.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out v);
                poses.Add(new ShipPoseEntry { ShipId = shipId, X = x, Z = z, RotY = ry, VelSqr = v });
            }
            return true;
        }

        public static List<string> EncodeIndexMapChunks(IList<KeyValuePair<uint, ushort>> pairs, int maxBodyChars = DefaultChunkBytes)
        {
            List<string> bodies = new List<string>();
            if (pairs == null || pairs.Count == 0)
            {
                bodies.Add(string.Empty);
            }
            else
            {
                StringBuilder cur = new StringBuilder();
                for (int i = 0; i < pairs.Count; i++)
                {
                    string token = pairs[i].Key.ToString(CultureInfo.InvariantCulture) + ":" + pairs[i].Value.ToString(CultureInfo.InvariantCulture);
                    if (cur.Length > 0 && cur.Length + 1 + token.Length > maxBodyChars)
                    {
                        bodies.Add(cur.ToString());
                        cur.Clear();
                    }
                    if (cur.Length > 0) cur.Append(',');
                    cur.Append(token);
                }
                if (cur.Length > 0)
                {
                    bodies.Add(cur.ToString());
                }
            }

            List<string> packets = new List<string>(bodies.Count);
            int total = bodies.Count;
            for (int i = 0; i < total; i++)
            {
                packets.Add($"IDX_MAP|{i}/{total}|{bodies[i]}");
            }
            return packets;
        }

        public static bool TryDecodeIndexMapChunk(string body, out List<KeyValuePair<uint, ushort>> pairs)
        {
            pairs = new List<KeyValuePair<uint, ushort>>();
            if (string.IsNullOrEmpty(body))
            {
                return true;
            }
            string[] tokens = body.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                int sep = tokens[i].IndexOf(':');
                if (sep <= 0) continue;
                uint objIdx;
                ushort shipId;
                if (uint.TryParse(tokens[i].Substring(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out objIdx)
                    && ushort.TryParse(tokens[i].Substring(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId))
                {
                    pairs.Add(new KeyValuePair<uint, ushort>(objIdx, shipId));
                }
            }
            return true;
        }

        public static List<string> EncodeBlueprintChunks(string transferId, byte[] rawPayload, int chunkBytes = BlueprintChunkBytes)
        {
            if (rawPayload == null)
            {
                rawPayload = new byte[0];
            }
            if (chunkBytes <= 0)
            {
                chunkBytes = BlueprintChunkBytes;
            }

            int total = rawPayload.Length == 0 ? 1 : (rawPayload.Length + chunkBytes - 1) / chunkBytes;
            List<string> packets = new List<string>(total);
            for (int i = 0; i < total; i++)
            {
                int offset = i * chunkBytes;
                int len = Math.Min(chunkBytes, rawPayload.Length - offset);
                string b64 = len > 0 ? Convert.ToBase64String(rawPayload, offset, len) : string.Empty;
                packets.Add($"BP_CHUNK|{transferId}|{i}/{total}|{b64}");
            }
            return packets;
        }

        public static bool TryParseChunkHeader(string header, out int index, out int total)
        {
            index = 0;
            total = 0;
            if (string.IsNullOrEmpty(header))
            {
                return false;
            }
            int slash = header.IndexOf('/');
            if (slash <= 0 || slash >= header.Length - 1)
            {
                return false;
            }
            return int.TryParse(header.Substring(0, slash), NumberStyles.Integer, CultureInfo.InvariantCulture, out index)
                && int.TryParse(header.Substring(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out total)
                && total > 0 && index >= 0 && index < total;
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
