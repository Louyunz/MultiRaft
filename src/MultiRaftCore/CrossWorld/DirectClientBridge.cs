using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using MultiRaftCore.Core;

namespace MultiRaftCore.CrossWorld
{
    /// <summary>
    /// Soft-reflection bridge to RaftDirectClient (com.raft.directclient) with zero compile-time dependency.
    /// </summary>
    public static class DirectClientBridge
    {
        public const string DirectClientGuid = "com.raft.directclient";

        private static bool _probed;
        private static bool _bound;
        private static MethodInfo _startJoinMethod;
        private static MethodInfo _stopSessionMethod;
        private static PropertyInfo _isDirectActiveProp;
        private static PropertyInfo _isConnectingProp;
        private static PropertyInfo _lastStatusProp;

        public static bool IsInstalled
        {
            get
            {
                EnsureBound();
                return _bound;
            }
        }

        public static bool IsDirectActive
        {
            get
            {
                EnsureBound();
                if (!_bound || _isDirectActiveProp == null) return false;
                try
                {
                    return (bool)_isDirectActiveProp.GetValue(null, null);
                }
                catch
                {
                    return false;
                }
            }
        }

        public static bool IsConnecting
        {
            get
            {
                EnsureBound();
                if (!_bound || _isConnectingProp == null) return false;
                try
                {
                    return (bool)_isConnectingProp.GetValue(null, null);
                }
                catch
                {
                    return false;
                }
            }
        }

        public static string LastStatusMessage
        {
            get
            {
                EnsureBound();
                if (!_bound || _lastStatusProp == null) return string.Empty;
                try
                {
                    return _lastStatusProp.GetValue(null, null) as string ?? string.Empty;
                }
                catch
                {
                    return string.Empty;
                }
            }
        }

        private static void EnsureBound()
        {
            if (_bound || _probed)
            {
                return;
            }
            _probed = true;

            try
            {
                bool pluginLoaded = Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(DirectClientGuid);
                if (!pluginLoaded)
                {
                    // Double-check assemblies in case plugin metadata differs.
                    bool foundAsm = false;
                    Assembly[] check = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < check.Length; i++)
                    {
                        if (check[i] != null && check[i].GetType("RaftDirectTransport.DirectTransportManager", false) != null)
                        {
                            foundAsm = true;
                            break;
                        }
                    }
                    if (!foundAsm)
                    {
                        return;
                    }
                }

                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    if (asm == null) continue;
                    Type mgrType = asm.GetType("RaftDirectTransport.DirectTransportManager", false);
                    if (mgrType == null) continue;

                    MethodInfo startMi = mgrType.GetMethod(
                        "StartDirectClientJoin",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new Type[] { typeof(string), typeof(int), typeof(string) },
                        null);
                    MethodInfo stopMi = mgrType.GetMethod(
                        "StopDirectSession",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        Type.EmptyTypes,
                        null);

                    if (startMi != null && stopMi != null)
                    {
                        _startJoinMethod = startMi;
                        _stopSessionMethod = stopMi;
                        _isDirectActiveProp = mgrType.GetProperty("IsDirectActive", BindingFlags.Public | BindingFlags.Static);
                        _isConnectingProp = mgrType.GetProperty("IsConnecting", BindingFlags.Public | BindingFlags.Static);
                        _lastStatusProp = mgrType.GetProperty("LastStatusMessage", BindingFlags.Public | BindingFlags.Static);
                        _bound = true;
                        ModLog.Info("[DirectClientBridge] Bound to RaftDirectClient (DirectTransportManager).");
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                ModLog.Warning("[DirectClientBridge] Failed to bind RaftDirectClient: " + ex.Message);
            }
        }

        public static bool TryStartDirectJoin(string host, int port, string password, out string error)
        {
            error = null;
            EnsureBound();
            if (!_bound || _startJoinMethod == null)
            {
                error = "未检测到无头服务端客户端 Mod (RaftDirectClient)。";
                return false;
            }
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(host.Trim()))
            {
                error = "服务器地址不能为空。";
                return false;
            }
            if (port < 1 || port > 65535)
            {
                error = "TCP 端口必须在 1-65535 之间。";
                return false;
            }

            try
            {
                _startJoinMethod.Invoke(null, new object[] { host.Trim(), port, password ?? string.Empty });
                return true;
            }
            catch (Exception ex)
            {
                error = "启动 TCP 直连失败：" + (ex.InnerException != null ? ex.InnerException.Message : ex.Message);
                ModLog.Warning("[DirectClientBridge] " + error);
                return false;
            }
        }

        public static void StopDirectSession()
        {
            EnsureBound();
            if (!_bound || _stopSessionMethod == null)
            {
                return;
            }
            try
            {
                _stopSessionMethod.Invoke(null, null);
            }
            catch (Exception ex)
            {
                ModLog.Warning("[DirectClientBridge] StopDirectSession error: " + ex.Message);
            }
        }

        public static bool TryReadDirectClientDefaultServer(out string host, out int port)
        {
            host = string.Empty;
            port = 27015;
            try
            {
                string cfgPath = Path.Combine(Paths.ConfigPath, DirectClientGuid + ".cfg");
                if (!File.Exists(cfgPath))
                {
                    return false;
                }

                string[] lines = File.ReadAllLines(cfgPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == '[') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (string.Equals(key, "LastHost", StringComparison.OrdinalIgnoreCase))
                    {
                        host = val;
                    }
                    else if (string.Equals(key, "LastPort", StringComparison.OrdinalIgnoreCase))
                    {
                        int p;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out p) && p >= 1 && p <= 65535)
                        {
                            port = p;
                        }
                    }
                }
                return !string.IsNullOrEmpty(host);
            }
            catch
            {
                return false;
            }
        }
    }
}
