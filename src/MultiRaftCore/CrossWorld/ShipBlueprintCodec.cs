using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MultiRaftCore.CrossWorld
{
    public sealed class ShipBlueprintMeta
    {
        public int Version = ShipBlueprintCodec.CurrentVersion;
        public string BlueprintId = string.Empty;
        public string ShipName = string.Empty;
        public string SourceWorldName = string.Empty;
        public ulong OwnerSteamId;
        public long SavedUtcTicks;
        public int BlockCount;
        public int FoundationCount;
        public int StorageCount;
        public bool HasPlanarBeacon;
    }

    public sealed class ShipBlueprintData
    {
        public ShipBlueprintMeta Meta = new ShipBlueprintMeta();
        public byte[] RgdPayload = new byte[0];
        public Dictionary<string, string> ModSnapshots = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Pure C# binary container codec (.mrship) for cross-world ship blueprints.
    /// Format: Magic("MRBP") + int32 version + int32 headerByteLen + UTF-8 header + GZip body.
    /// </summary>
    public static class ShipBlueprintCodec
    {
        public const int CurrentVersion = 1;
        private static readonly byte[] Magic = new byte[] { (byte)'M', (byte)'R', (byte)'B', (byte)'P' };
        private const int MaxHeaderBytes = 64 * 1024;
        private const int MaxBodyBytes = 64 * 1024 * 1024;

        public static string SanitizeId(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return Guid.NewGuid().ToString("N").Substring(0, 12);
            }
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
            }
            string cleaned = sb.ToString();
            if (cleaned.Length == 0)
            {
                return Guid.NewGuid().ToString("N").Substring(0, 12);
            }
            if (cleaned.Length > 48)
            {
                cleaned = cleaned.Substring(0, 48);
            }
            return cleaned;
        }

        public static byte[] Encode(ShipBlueprintData data)
        {
            if (data == null)
            {
                throw new ArgumentNullException("data");
            }
            ShipBlueprintMeta meta = data.Meta ?? new ShipBlueprintMeta();
            meta.Version = CurrentVersion;

            byte[] headerBytes;
            using (MemoryStream headerMs = new MemoryStream())
            {
                using (BinaryWriter hw = new BinaryWriter(headerMs, Encoding.UTF8))
                {
                    hw.Write(meta.BlueprintId ?? string.Empty);
                    hw.Write(meta.ShipName ?? string.Empty);
                    hw.Write(meta.SourceWorldName ?? string.Empty);
                    hw.Write(meta.OwnerSteamId);
                    hw.Write(meta.SavedUtcTicks);
                    hw.Write(meta.BlockCount);
                    hw.Write(meta.FoundationCount);
                    hw.Write(meta.StorageCount);
                    hw.Write(meta.HasPlanarBeacon);
                    hw.Flush();
                }
                headerBytes = headerMs.ToArray();
            }

            byte[] rawBodyBytes;
            using (MemoryStream bodyMs = new MemoryStream())
            {
                using (BinaryWriter bw = new BinaryWriter(bodyMs, Encoding.UTF8))
                {
                    byte[] rgd = data.RgdPayload ?? new byte[0];
                    bw.Write(rgd.Length);
                    if (rgd.Length > 0)
                    {
                        bw.Write(rgd);
                    }

                    int modCount = data.ModSnapshots != null ? data.ModSnapshots.Count : 0;
                    bw.Write(modCount);
                    if (modCount > 0)
                    {
                        foreach (KeyValuePair<string, string> kv in data.ModSnapshots)
                        {
                            bw.Write(kv.Key ?? string.Empty);
                            bw.Write(kv.Value ?? string.Empty);
                        }
                    }
                    bw.Flush();
                }
                rawBodyBytes = bodyMs.ToArray();
            }

            byte[] compressedBody;
            using (MemoryStream compMs = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(compMs, CompressionMode.Compress))
                {
                    gz.Write(rawBodyBytes, 0, rawBodyBytes.Length);
                }
                compressedBody = compMs.ToArray();
            }

            using (MemoryStream outMs = new MemoryStream(12 + headerBytes.Length + compressedBody.Length))
            {
                using (BinaryWriter ow = new BinaryWriter(outMs, Encoding.UTF8))
                {
                    ow.Write(Magic);
                    ow.Write(CurrentVersion);
                    ow.Write(headerBytes.Length);
                    ow.Write(headerBytes);
                    ow.Write(compressedBody);
                    ow.Flush();
                }
                return outMs.ToArray();
            }
        }

        public static bool TryReadMeta(byte[] bytes, out ShipBlueprintMeta meta)
        {
            int bodyOffset;
            return TryReadHeader(bytes, out meta, out bodyOffset);
        }

        public static bool TryDecode(byte[] bytes, out ShipBlueprintData data)
        {
            data = null;
            ShipBlueprintMeta meta;
            int bodyOffset;
            if (!TryReadHeader(bytes, out meta, out bodyOffset))
            {
                return false;
            }

            try
            {
                byte[] decompressed;
                using (MemoryStream compMs = new MemoryStream(bytes, bodyOffset, bytes.Length - bodyOffset, writable: false))
                using (GZipStream gz = new GZipStream(compMs, CompressionMode.Decompress))
                using (MemoryStream outMs = new MemoryStream())
                {
                    byte[] buffer = new byte[8192];
                    int read;
                    while ((read = gz.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (outMs.Length + read > MaxBodyBytes)
                        {
                            return false;
                        }
                        outMs.Write(buffer, 0, read);
                    }
                    decompressed = outMs.ToArray();
                }

                ShipBlueprintData result = new ShipBlueprintData
                {
                    Meta = meta,
                    ModSnapshots = new Dictionary<string, string>(StringComparer.Ordinal)
                };

                using (MemoryStream bodyMs = new MemoryStream(decompressed, writable: false))
                using (BinaryReader br = new BinaryReader(bodyMs, Encoding.UTF8))
                {
                    int rgdLen = br.ReadInt32();
                    if (rgdLen < 0 || rgdLen > decompressed.Length)
                    {
                        return false;
                    }
                    result.RgdPayload = rgdLen > 0 ? br.ReadBytes(rgdLen) : new byte[0];
                    if (result.RgdPayload.Length != rgdLen)
                    {
                        return false;
                    }

                    int modCount = br.ReadInt32();
                    if (modCount < 0 || modCount > 1024)
                    {
                        return false;
                    }
                    for (int i = 0; i < modCount; i++)
                    {
                        string k = br.ReadString();
                        string v = br.ReadString();
                        if (!string.IsNullOrEmpty(k))
                        {
                            result.ModSnapshots[k] = v ?? string.Empty;
                        }
                    }
                }

                data = result;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryReadHeader(byte[] bytes, out ShipBlueprintMeta meta, out int bodyOffset)
        {
            meta = null;
            bodyOffset = 0;
            if (bytes == null || bytes.Length < 12)
            {
                return false;
            }
            if (bytes[0] != Magic[0] || bytes[1] != Magic[1] || bytes[2] != Magic[2] || bytes[3] != Magic[3])
            {
                return false;
            }

            try
            {
                int version = BitConverter.ToInt32(bytes, 4);
                if (version != CurrentVersion)
                {
                    return false;
                }
                int headerLen = BitConverter.ToInt32(bytes, 8);
                if (headerLen <= 0 || headerLen > MaxHeaderBytes || 12 + headerLen > bytes.Length)
                {
                    return false;
                }

                using (MemoryStream headerMs = new MemoryStream(bytes, 12, headerLen, writable: false))
                using (BinaryReader hr = new BinaryReader(headerMs, Encoding.UTF8))
                {
                    meta = new ShipBlueprintMeta
                    {
                        Version = version,
                        BlueprintId = hr.ReadString(),
                        ShipName = hr.ReadString(),
                        SourceWorldName = hr.ReadString(),
                        OwnerSteamId = hr.ReadUInt64(),
                        SavedUtcTicks = hr.ReadInt64(),
                        BlockCount = hr.ReadInt32(),
                        FoundationCount = hr.ReadInt32(),
                        StorageCount = hr.ReadInt32(),
                        HasPlanarBeacon = hr.ReadBoolean()
                    };
                }

                bodyOffset = 12 + headerLen;
                return true;
            }
            catch
            {
                meta = null;
                bodyOffset = 0;
                return false;
            }
        }
    }
}
