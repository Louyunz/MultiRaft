using System;
using System.Collections.Generic;
using MultiRaftCore.Core;
using Steamworks;

namespace MultiRaftCore.CrossWorld
{
    public sealed class SteamFriendEntry
    {
        public CSteamID SteamId;
        public string PersonaName = string.Empty;
        public bool IsHosting;
        public bool PasswordProtected;
        public bool IsPlayingRaft;
        public bool IsOnline;
        public string StatusLabel = string.Empty;
    }

    /// <summary>
    /// Discovers Steam friends (highlighting Raft hosts) and initiates friend/world-code joins.
    /// </summary>
    public static class SteamFriendDiscovery
    {
        private const uint RaftAppId = 648800u;

        public static List<SteamFriendEntry> RefreshFriends()
        {
            List<SteamFriendEntry> list = new List<SteamFriendEntry>();
            if (!SteamManager.Initialized)
            {
                return list;
            }

            try
            {
                int count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
                for (int i = 0; i < count; i++)
                {
                    CSteamID fid = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                    if (!fid.IsValid()) continue;

                    string name = SteamFriends.GetFriendPersonaName(fid);
                    if (string.IsNullOrEmpty(name))
                    {
                        name = fid.m_SteamID.ToString();
                    }

                    EPersonaState state = SteamFriends.GetFriendPersonaState(fid);
                    bool isOnline = state != EPersonaState.k_EPersonaStateOffline;

                    FriendGameInfo_t gameInfo;
                    bool inGame = SteamFriends.GetFriendGamePlayed(fid, out gameInfo);
                    bool playingRaft = inGame && gameInfo.m_gameID.AppID().m_AppId == RaftAppId;

                    if (playingRaft)
                    {
                        SteamFriends.RequestFriendRichPresence(fid);
                    }

                    string rpStatus = SteamFriends.GetFriendRichPresence(fid, Raft_Network.PresenceKeyStatus) ?? string.Empty;
                    bool isHosting = rpStatus.IndexOf(Raft_Network.STATUS_Hosting, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasPassword = rpStatus == Raft_Network.STATUS_Hosting_Password;

                    string label;
                    if (isHosting)
                    {
                        label = hasPassword ? "[正在开房 · 需密码]" : "[正在开房]";
                    }
                    else if (playingRaft)
                    {
                        label = "[正在游玩 Raft]";
                    }
                    else if (isOnline)
                    {
                        label = "[在线]";
                    }
                    else
                    {
                        label = "[离线]";
                    }

                    list.Add(new SteamFriendEntry
                    {
                        SteamId = fid,
                        PersonaName = name,
                        IsHosting = isHosting,
                        PasswordProtected = hasPassword,
                        IsPlayingRaft = playingRaft,
                        IsOnline = isOnline,
                        StatusLabel = label
                    });
                }
            }
            catch (Exception ex)
            {
                ModLog.Warning("[SteamFriendDiscovery] Failed to enumerate Steam friends: " + ex.Message);
            }

            list.Sort((a, b) =>
            {
                if (a.IsHosting != b.IsHosting) return b.IsHosting.CompareTo(a.IsHosting);
                if (a.IsPlayingRaft != b.IsPlayingRaft) return b.IsPlayingRaft.CompareTo(a.IsPlayingRaft);
                if (a.IsOnline != b.IsOnline) return b.IsOnline.CompareTo(a.IsOnline);
                return string.Compare(a.PersonaName, b.PersonaName, StringComparison.OrdinalIgnoreCase);
            });

            return list;
        }

        public static bool TryJoinSteamFriend(CSteamID hostSteamId, string password, out string error)
        {
            error = null;
            if (!hostSteamId.IsValid())
            {
                error = "无效的 Steam 好友 ID。";
                return false;
            }
            if (!SteamManager.Initialized)
            {
                error = "Steam 未初始化。";
                return false;
            }

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net == null)
            {
                error = "Raft_Network 未就绪。";
                return false;
            }

            try
            {
                DirectClientBridge.StopDirectSession();
                net.CleanupState();
                net.TryToJoinGame(hostSteamId, password ?? string.Empty);
                return true;
            }
            catch (Exception ex)
            {
                error = "加入 Steam 好友失败：" + ex.Message;
                ModLog.Warning("[SteamFriendDiscovery] " + error);
                return false;
            }
        }

        public static bool TryJoinWorldCode(string worldCode, string password, out string error)
        {
            error = null;
            string code = (worldCode ?? string.Empty).Trim().ToUpperInvariant();
            if (code.Length < 4)
            {
                error = "世界代码长度不足 4 位。";
                return false;
            }

            PlayFabManager pf = SimpleMonoBehaviourSingleton<PlayFabManager>.Instance;
            if (pf == null)
            {
                error = "PlayFabManager 未就绪。";
                return false;
            }

            try
            {
                DirectClientBridge.StopDirectSession();
                GameManager.Password = password ?? string.Empty;
                pf.JoinWorld(code);
                return true;
            }
            catch (Exception ex)
            {
                error = "加入世界代码失败：" + ex.Message;
                ModLog.Warning("[SteamFriendDiscovery] " + error);
                return false;
            }
        }
    }
}
