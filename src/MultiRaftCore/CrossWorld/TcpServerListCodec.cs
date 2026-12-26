using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MultiRaftCore.CrossWorld
{
    public sealed class TcpServerEntry
    {
        public string Name = string.Empty;
        public string Host = string.Empty;
        public int Port = 27015;
    }

    /// <summary>
    /// Pure C# codec for saved TCP server entries ("Name@Host:Port;...").
    /// </summary>
    public static class TcpServerListCodec
    {
        public static List<TcpServerEntry> Parse(string raw)
        {
            List<TcpServerEntry> result = new List<TcpServerEntry>();
            if (string.IsNullOrEmpty(raw))
            {
                return result;
            }

            string[] items = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < items.Length; i++)
            {
                string item = items[i].Trim();
                if (item.Length == 0)
                {
                    continue;
                }

                string name = string.Empty;
                string addr = item;
                int at = item.IndexOf('@');
                if (at >= 0)
                {
                    name = item.Substring(0, at).Trim();
                    addr = item.Substring(at + 1).Trim();
                }

                int colon = addr.LastIndexOf(':');
                if (colon <= 0 || colon >= addr.Length - 1)
                {
                    continue;
                }

                string host = addr.Substring(0, colon).Trim();
                int port;
                if (host.Length == 0
                    || !int.TryParse(addr.Substring(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port)
                    || port < 1 || port > 65535)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(name))
                {
                    name = host + ":" + port.ToString(CultureInfo.InvariantCulture);
                }

                result.Add(new TcpServerEntry
                {
                    Name = name,
                    Host = host,
                    Port = port
                });
            }

            return result;
        }

        public static string Serialize(IList<TcpServerEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(128);
            bool first = true;
            for (int i = 0; i < entries.Count; i++)
            {
                TcpServerEntry e = entries[i];
                if (e == null) continue;
                string host = SanitizeField(e.Host);
                if (host.Length == 0 || e.Port < 1 || e.Port > 65535)
                {
                    continue;
                }
                string name = SanitizeField(e.Name);
                if (name.Length == 0)
                {
                    name = host + ":" + e.Port.ToString(CultureInfo.InvariantCulture);
                }

                if (!first) sb.Append(';');
                first = false;
                sb.Append(name).Append('@').Append(host).Append(':').Append(e.Port.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static string SanitizeField(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            return s.Replace('@', ' ')
                    .Replace(';', ' ')
                    .Replace(':', ' ')
                    .Replace('\r', ' ')
                    .Replace('\n', ' ')
                    .Trim();
        }
    }
}
