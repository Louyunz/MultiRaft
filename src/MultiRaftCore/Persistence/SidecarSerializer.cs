using System;
using System.Globalization;
using System.Text;

namespace MultiRaftCore.Persistence
{
    /// <summary>
    /// Pure C# text serializer/deserializer for &lt;world&gt;.multiraft sidecar files.
    /// </summary>
    public static class SidecarSerializer
    {
        public const int CurrentVersion = 1;

        public static string Serialize(SidecarWorldData data)
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append("MR_VER|").Append(CurrentVersion).Append('\n');
            if (data == null)
            {
                return sb.ToString();
            }

            for (int i = 0; i < data.Ships.Count; i++)
            {
                SidecarShipRecord s = data.Ships[i];
                sb.Append("SHIP|")
                  .Append(s.ShipId).Append('|')
                  .Append(s.OwnerSteamId.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(s.FactionId).Append('|')
                  .Append(Fmt(s.PosX)).Append('|')
                  .Append(Fmt(s.PosY)).Append('|')
                  .Append(Fmt(s.PosZ)).Append('|')
                  .Append(Fmt(s.RotY)).Append('|')
                  .Append(s.Anchored ? '1' : '0')
                  .Append('\n');
            }

            for (int i = 0; i < data.GuestBlocks.Count; i++)
            {
                SidecarBlockRecord b = data.GuestBlocks[i];
                if (b.BlockObjectIndex == 0u || b.ShipId == 0) continue;
                sb.Append("BLK|")
                  .Append(b.BlockObjectIndex.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(b.ShipId)
                  .Append('\n');
            }

            for (int i = 0; i < data.Players.Count; i++)
            {
                SidecarPlayerRecord p = data.Players[i];
                if (p.SteamId == 0uL || p.ShipId == 0) continue;
                sb.Append("PLR|")
                  .Append(p.SteamId.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(p.ShipId)
                  .Append('\n');
            }

            for (int i = 0; i < data.Beacons.Count; i++)
            {
                SidecarBeaconRecord b = data.Beacons[i];
                if (string.IsNullOrEmpty(b.BlueprintId) && string.IsNullOrEmpty(b.ShipName)) continue;
                sb.Append("BCN|")
                  .Append(b.ShipId).Append('|')
                  .Append(SanitizeField(b.BlueprintId)).Append('|')
                  .Append(SanitizeField(b.ShipName))
                  .Append('\n');
            }

            return sb.ToString();
        }

        public static SidecarWorldData Deserialize(string content)
        {
            SidecarWorldData data = new SidecarWorldData();
            if (string.IsNullOrEmpty(content))
            {
                return data;
            }

            string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;

                string[] parts = line.Split('|');
                if (parts.Length < 2) continue;

                switch (parts[0])
                {
                    case "MR_VER":
                    {
                        int v;
                        if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                        {
                            data.Version = v;
                        }
                        break;
                    }
                    case "SHIP":
                    {
                        if (parts.Length < 9) break;
                        ushort shipId;
                        ulong owner;
                        byte faction;
                        float px, py, pz, ry;
                        if (!ushort.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId) || shipId == 0) break;
                        ulong.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out owner);
                        byte.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out faction);
                        float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out px);
                        float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out py);
                        float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out pz);
                        float.TryParse(parts[7], NumberStyles.Float, CultureInfo.InvariantCulture, out ry);
                        data.Ships.Add(new SidecarShipRecord
                        {
                            ShipId = shipId,
                            OwnerSteamId = owner,
                            FactionId = faction,
                            PosX = px,
                            PosY = py,
                            PosZ = pz,
                            RotY = ry,
                            Anchored = parts[8] == "1"
                        });
                        break;
                    }
                    case "BLK":
                    {
                        if (parts.Length < 3) break;
                        uint objIdx;
                        ushort shipId;
                        if (uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out objIdx)
                            && ushort.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId)
                            && objIdx != 0u && shipId != 0)
                        {
                            data.GuestBlocks.Add(new SidecarBlockRecord { BlockObjectIndex = objIdx, ShipId = shipId });
                        }
                        break;
                    }
                    case "PLR":
                    {
                        if (parts.Length < 3) break;
                        ulong steamId;
                        ushort shipId;
                        if (ulong.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out steamId)
                            && ushort.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId)
                            && steamId != 0uL && shipId != 0)
                        {
                            data.Players.Add(new SidecarPlayerRecord { SteamId = steamId, ShipId = shipId });
                        }
                        break;
                    }
                    case "BCN":
                    {
                        if (parts.Length < 4) break;
                        ushort shipId;
                        if (ushort.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out shipId))
                        {
                            data.Beacons.Add(new SidecarBeaconRecord
                            {
                                ShipId = shipId,
                                BlueprintId = parts[2],
                                ShipName = parts[3]
                            });
                        }
                        break;
                    }
                }
            }

            return data;
        }

        private static string SanitizeField(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            return s.Replace('|', '_').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        private static string Fmt(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
