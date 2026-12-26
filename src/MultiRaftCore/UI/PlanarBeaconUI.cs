using System;
using System.Collections.Generic;
using System.Globalization;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.Items;
using MultiRaftCore.Networking;
using UnityEngine;

namespace MultiRaftCore.UI
{
    /// <summary>
    /// IMGUI menu for the 位面信标 (Planar Beacon):
    /// Tab 0: Steam 好友联机 (plus PlayFab 世界代码) -> 自动存档、退房、加入并携船登舰
    /// Tab 1: TCP 无头服务器直连 (需安装 RaftDirectClient Mod) -> 自动存档、退房、直连并携船登舰
    /// Tab 2: 本地跨世界船坞 (.mrship 档案管理)
    /// Also draws a compact floating Voyage Progress Banner during automated cross-world travel.
    /// </summary>
    public sealed class PlanarBeaconUI : MonoBehaviour
    {
        private static PlanarBeaconUI _instance;
        private static bool _isOpen;
        private static ushort _targetShipId;
        private static string _editShipName = string.Empty;
        private static bool _replaceExistingOwnShip = true;
        private static int _activeTab; // 0=好友联机, 1=TCP服务器, 2=本地船坞

        private static List<ShipBlueprintMeta> _blueprints = new List<ShipBlueprintMeta>();
        private static bool _dirtyBlueprints = true;

        private static List<SteamFriendEntry> _friends = new List<SteamFriendEntry>();
        private static bool _dirtyFriends = true;
        private static string _friendPassword = string.Empty;
        private static string _worldCodeInput = string.Empty;

        private static List<TcpServerEntry> _tcpServers = new List<TcpServerEntry>();
        private static bool _tcpServersLoaded;
        private static string _tcpNameInput = string.Empty;
        private static string _tcpHostInput = string.Empty;
        private static string _tcpPortInput = "27015";
        private static string _tcpPasswordInput = string.Empty;

        private Rect _windowRect = new Rect(110f, 70f, 640f, 520f);
        private Vector2 _scroll;

        public static bool IsOpen => _isOpen;

        private void Awake()
        {
            _instance = this;
            CrossWorldTransferService.OnBlueprintLibraryChanged += MarkBlueprintsDirty;
        }

        private void OnDestroy()
        {
            CrossWorldTransferService.OnBlueprintLibraryChanged -= MarkBlueprintsDirty;
            if (_instance == this)
            {
                _instance = null;
            }
            if (_isOpen)
            {
                Close();
            }
        }

        private static void MarkBlueprintsDirty()
        {
            _dirtyBlueprints = true;
        }

        public static void OpenForShip(ushort shipId, int initialTab = 0)
        {
            _targetShipId = shipId;
            ShipInstance ship = ShipRegistry.GetShip(shipId);
            if (ship != null && !string.IsNullOrEmpty(ship.ShipName))
            {
                _editShipName = ship.ShipName;
            }
            else
            {
                string world = string.IsNullOrEmpty(SaveAndLoad.CurrentGameFileName)
                    ? "Raft"
                    : SaveAndLoad.CurrentGameFileName.Trim();
                _editShipName = shipId == 0 ? $"{world}-主舰" : $"{world}-舰{shipId}";
            }

            _activeTab = Mathf.Clamp(initialTab, 0, 2);
            _dirtyBlueprints = true;
            _dirtyFriends = true;
            EnsureTcpServersLoaded();

            _isOpen = true;
            SetCursorForUI(true);
        }

        public static void Close()
        {
            if (!_isOpen)
            {
                return;
            }
            _isOpen = false;
            SetCursorForUI(false);
        }

        private static void EnsureTcpServersLoaded()
        {
            if (_tcpServersLoaded)
            {
                return;
            }
            _tcpServersLoaded = true;

            string raw = MultiRaftConfig.SavedTcpServers != null ? MultiRaftConfig.SavedTcpServers.Value : string.Empty;
            _tcpServers = TcpServerListCodec.Parse(raw);

            string defHost;
            int defPort;
            if (DirectClientBridge.TryReadDirectClientDefaultServer(out defHost, out defPort))
            {
                if (string.IsNullOrEmpty(_tcpHostInput))
                {
                    _tcpHostInput = defHost;
                    _tcpPortInput = defPort.ToString(CultureInfo.InvariantCulture);
                }
                if (_tcpServers.Count == 0)
                {
                    _tcpServers.Add(new TcpServerEntry
                    {
                        Name = "默认 TCP 服务器",
                        Host = defHost,
                        Port = defPort
                    });
                }
            }
        }

        private static void PersistTcpServers()
        {
            if (MultiRaftConfig.SavedTcpServers != null)
            {
                MultiRaftConfig.SavedTcpServers.Value = TcpServerListCodec.Serialize(_tcpServers);
            }
        }

        private static void SetCursorForUI(bool uiOpen)
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            Network_Player localPlayer = net != null ? net.GetLocalPlayer() : null;
            if (uiOpen)
            {
                if (localPlayer != null && localPlayer.PlayerScript != null)
                {
                    localPlayer.PlayerScript.SetMouseLookScripts(false);
                }
                Helper.SetCursorVisibleAndLockState(true, CursorLockMode.None);
            }
            else if (CanvasHelper.ActiveMenu == MenuType.None && !Raft_Network.InMenuScene)
            {
                if (localPlayer != null && localPlayer.PlayerScript != null)
                {
                    localPlayer.PlayerScript.SetMouseLookScripts(true);
                }
                Helper.SetCursorVisibleAndLockState(false, CursorLockMode.Locked);
            }
        }

        private void Update()
        {
            if (!_isOpen)
            {
                return;
            }
            if (Raft_Network.InMenuScene || GameManager.IsLeavingGame || Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }
        }

        private void OnGUI()
        {
            DrawVoyageBanner();

            if (!_isOpen)
            {
                return;
            }
            if (_dirtyBlueprints)
            {
                _blueprints = ShipBlueprintStorage.ListBlueprintMetas();
                _dirtyBlueprints = false;
            }
            if (_dirtyFriends)
            {
                _friends = SteamFriendDiscovery.RefreshFriends();
                _dirtyFriends = false;
            }
            _windowRect = GUI.Window(940183, _windowRect, DrawWindow, "位面信标 · 跨世界航行与船坞");
        }

        private void DrawVoyageBanner()
        {
            if (!VoyageManager.IsVoyageInProgress)
            {
                return;
            }

            float w = 520f;
            float h = 58f;
            Rect rect = new Rect((Screen.width - w) * 0.5f, 16f, w, h);
            GUI.Box(rect, string.Empty);

            GUILayout.BeginArea(new Rect(rect.x + 12f, rect.y + 8f, rect.width - 24f, rect.height - 16f));
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label($"<b>位面航行中</b>  [{VoyageManager.Phase}]");
            GUILayout.Label(VoyageManager.VoyageStatusMessage);
            GUILayout.EndVertical();
            if (GUILayout.Button("取消航行", GUILayout.Width(84f), GUILayout.Height(34f)))
            {
                VoyageManager.CancelVoyage();
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawWindow(int windowId)
        {
            ShipInstance currentShip = ShipRegistry.GetShip(_targetShipId);
            bool hasBeacon = PlanarBeaconNode.HasBeaconOnShip(_targetShipId);

            // --- Persistent top ship status & save bar ---
            GUILayout.BeginVertical("box");
            string shipKind = currentShip != null && currentShip.IsHostShip ? "[主机主舰]" : "[客船]";
            string beaconText = hasBeacon ? "已部署位面信标" : "未部署位面信标";
            float autoSec = MultiRaftConfig.VoyageAutoSaveIntervalSeconds != null ? MultiRaftConfig.VoyageAutoSaveIntervalSeconds.Value : 60f;
            string autoLabel = autoSec > 0f ? $"自动存档: {autoSec:0}s" : "自动存档: 关闭";
            GUILayout.Label($"当前船只：#{_targetShipId} {shipKind}  |  {beaconText}  |  {autoLabel}  |  上次存档：{VoyageManager.LastSavedTimeText}");

            GUILayout.BeginHorizontal();
            GUILayout.Label("船只名称：", GUILayout.Width(68f));
            _editShipName = GUILayout.TextField(_editShipName ?? string.Empty, 32);
            if (GUILayout.Button("立即存档此船", GUILayout.Width(108f), GUILayout.Height(24f)))
            {
                string msg;
                if (Raft_Network.IsHost)
                {
                    CrossWorldTransferService.SaveLocalShipBlueprint(_targetShipId, _editShipName, out msg);
                }
                else
                {
                    CrossWorldTransferService.BringShipHome(_targetShipId, despawnAfterSave: false, out msg, silent: false);
                }
                _dirtyBlueprints = true;
            }
            GUILayout.EndHorizontal();

            if (MultiRaftConfig.CompetitiveReadOnlyHome != null)
            {
                bool cur = MultiRaftConfig.CompetitiveReadOnlyHome.Value;
                bool next = GUILayout.Toggle(cur, "竞技只读（禁止回写覆盖本地船只档案）");
                if (next != cur)
                {
                    MultiRaftConfig.CompetitiveReadOnlyHome.Value = next;
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(4f);

            // --- 3-tab navigation bar ---
            GUILayout.BeginHorizontal();
            if (DrawTabButton("好友联机", _activeTab == 0))
            {
                _activeTab = 0;
                _dirtyFriends = true;
            }
            if (DrawTabButton("TCP 服务器", _activeTab == 1))
            {
                _activeTab = 1;
                EnsureTcpServersLoaded();
            }
            if (DrawTabButton("本地船坞", _activeTab == 2))
            {
                _activeTab = 2;
                _dirtyBlueprints = true;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // --- Active tab body ---
            if (_activeTab == 0)
            {
                DrawFriendsTab(hasBeacon);
            }
            else if (_activeTab == 1)
            {
                DrawTcpServersTab(hasBeacon);
            }
            else
            {
                DrawShipyardTab();
            }

            GUILayout.Space(4f);

            // --- Status footer ---
            string statusLine = !string.IsNullOrEmpty(VoyageManager.VoyageStatusMessage)
                ? VoyageManager.VoyageStatusMessage
                : CrossWorldTransferService.LastStatusMessage;
            GUILayout.Label($"状态：{statusLine}");
            string tx = MrNetTransport.TransferStatusText;
            if (!string.IsNullOrEmpty(tx))
            {
                GUILayout.Label($"传输：{tx}");
            }

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("关闭 (ESC)", GUILayout.Width(100f), GUILayout.Height(26f)))
            {
                Close();
            }
            GUILayout.EndHorizontal();

            GUI.DragWindow();
        }

        private static bool DrawTabButton(string label, bool selected)
        {
            Color prev = GUI.color;
            if (selected)
            {
                GUI.color = new Color(0.55f, 0.90f, 1.0f, 1f);
            }
            bool clicked = GUILayout.Button(label, GUILayout.Height(28f));
            GUI.color = prev;
            return clicked;
        }

        private void DrawFriendsTab(bool hasBeacon)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Steam 好友列表 ({_friends.Count}) — 选定后将自动存档、退房、携船加入并登舰");
            if (GUILayout.Button("刷新好友", GUILayout.Width(80f)))
            {
                _dirtyFriends = true;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("房间密码(可选)：", GUILayout.Width(104f));
            _friendPassword = GUILayout.PasswordField(_friendPassword ?? string.Empty, '*', GUILayout.Width(180f));
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(215f));
            if (!SteamManager.Initialized)
            {
                GUILayout.Label("Steam 未初始化，无法获取好友列表。");
            }
            else if (_friends.Count == 0)
            {
                GUILayout.Label("未发现 Steam 好友，请点击「刷新好友」或使用下方世界代码加入。");
            }
            else
            {
                for (int i = 0; i < _friends.Count; i++)
                {
                    SteamFriendEntry f = _friends[i];
                    GUILayout.BeginHorizontal("box");
                    GUILayout.Label($"{f.PersonaName}  {f.StatusLabel}");
                    GUI.enabled = hasBeacon && !VoyageManager.IsVoyageInProgress;
                    if (GUILayout.Button("带船加入", GUILayout.Width(90f), GUILayout.Height(24f)))
                    {
                        string msg;
                        if (VoyageManager.StartVoyageToFriend(_targetShipId, _editShipName, f.SteamId, f.PersonaName, _friendPassword, out msg))
                        {
                            Close();
                        }
                        else
                        {
                            CrossWorldTransferService.LastStatusMessage = msg;
                        }
                    }
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal("box");
            GUILayout.Label("跨平台世界代码：", GUILayout.Width(108f));
            _worldCodeInput = GUILayout.TextField(_worldCodeInput ?? string.Empty, 12, GUILayout.Width(140f));
            GUI.enabled = hasBeacon && !VoyageManager.IsVoyageInProgress;
            if (GUILayout.Button("带船加入代码", GUILayout.Height(24f)))
            {
                string msg;
                if (VoyageManager.StartVoyageToWorldCode(_targetShipId, _editShipName, _worldCodeInput, _friendPassword, out msg))
                {
                    Close();
                }
                else
                {
                    CrossWorldTransferService.LastStatusMessage = msg;
                }
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void DrawTcpServersTab(bool hasBeacon)
        {
            bool directInstalled = DirectClientBridge.IsInstalled;
            if (!directInstalled)
            {
                GUILayout.BeginVertical("box");
                GUILayout.Label("<b>无头服务端客户端 Mod 检测：未安装</b>");
                GUILayout.Label("未检测到无头服务端客户端 Mod (RaftDirectClient)，无法使用 TCP 服务器直连。");
                GUILayout.Label("请先安装 RaftDirectClient.dll 并重启游戏后再使用此功能。");
                GUILayout.EndVertical();
                return;
            }

            GUILayout.Label("<b>无头服务端客户端 Mod 检测：已就绪 (RaftDirectClient)</b>");

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(155f));
            if (_tcpServers.Count == 0)
            {
                GUILayout.Label("暂无常用 TCP 服务器，可在下方填写并保存。");
            }
            else
            {
                for (int i = 0; i < _tcpServers.Count; i++)
                {
                    TcpServerEntry srv = _tcpServers[i];
                    GUILayout.BeginHorizontal("box");
                    GUILayout.Label($"{srv.Name}  ({srv.Host}:{srv.Port})");
                    GUI.enabled = hasBeacon && !VoyageManager.IsVoyageInProgress;
                    if (GUILayout.Button("带船加入", GUILayout.Width(86f), GUILayout.Height(24f)))
                    {
                        string msg;
                        if (VoyageManager.StartVoyageToTcpServer(_targetShipId, _editShipName, srv.Host, srv.Port, _tcpPasswordInput, out msg))
                        {
                            Close();
                        }
                        else
                        {
                            CrossWorldTransferService.LastStatusMessage = msg;
                        }
                    }
                    GUI.enabled = true;
                    if (GUILayout.Button("删除", GUILayout.Width(50f), GUILayout.Height(24f)))
                    {
                        _tcpServers.RemoveAt(i);
                        PersistTcpServers();
                        break;
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndScrollView();

            GUILayout.BeginVertical("box");
            GUILayout.Label("直连 / 添加 TCP 服务器：");
            GUILayout.BeginHorizontal();
            GUILayout.Label("名称：", GUILayout.Width(42f));
            _tcpNameInput = GUILayout.TextField(_tcpNameInput ?? string.Empty, 24, GUILayout.Width(120f));
            GUILayout.Label("地址：", GUILayout.Width(42f));
            _tcpHostInput = GUILayout.TextField(_tcpHostInput ?? string.Empty, 64);
            GUILayout.Label("端口：", GUILayout.Width(42f));
            _tcpPortInput = GUILayout.TextField(_tcpPortInput ?? "27015", 6, GUILayout.Width(64f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("密码：", GUILayout.Width(42f));
            _tcpPasswordInput = GUILayout.PasswordField(_tcpPasswordInput ?? string.Empty, '*', GUILayout.Width(160f));
            if (GUILayout.Button("保存到列表", GUILayout.Width(96f), GUILayout.Height(24f)))
            {
                int port;
                if (!string.IsNullOrEmpty(_tcpHostInput) && int.TryParse(_tcpPortInput, out port) && port >= 1 && port <= 65535)
                {
                    _tcpServers.Add(new TcpServerEntry
                    {
                        Name = string.IsNullOrEmpty(_tcpNameInput) ? $"{_tcpHostInput.Trim()}:{port}" : _tcpNameInput.Trim(),
                        Host = _tcpHostInput.Trim(),
                        Port = port
                    });
                    PersistTcpServers();
                }
            }
            GUI.enabled = hasBeacon && !VoyageManager.IsVoyageInProgress;
            if (GUILayout.Button("带船直连此服务器", GUILayout.Height(24f)))
            {
                int port;
                if (int.TryParse(_tcpPortInput, out port))
                {
                    string msg;
                    if (VoyageManager.StartVoyageToTcpServer(_targetShipId, _editShipName, _tcpHostInput, port, _tcpPasswordInput, out msg))
                    {
                        Close();
                    }
                    else
                    {
                        CrossWorldTransferService.LastStatusMessage = msg;
                    }
                }
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private void DrawShipyardTab()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"本地跨世界船坞档案 ({_blueprints.Count})", GUILayout.Width(200f));
            _replaceExistingOwnShip = GUILayout.Toggle(_replaceExistingOwnShip, "替换我当前已召唤的船");
            if (GUILayout.Button("刷新", GUILayout.Width(60f)))
            {
                _dirtyBlueprints = true;
            }
            GUILayout.EndHorizontal();

            if (_targetShipId != 0)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("带船回家并收回当前客船", GUILayout.Height(24f)))
                {
                    string msg;
                    CrossWorldTransferService.BringShipHome(_targetShipId, despawnAfterSave: true, out msg, silent: false);
                    _dirtyBlueprints = true;
                }
                GUILayout.EndHorizontal();
            }

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(215f));
            if (_blueprints.Count == 0)
            {
                GUILayout.Label("暂无已保存的船只档案。在船上放置「位面信标」后点击上方“立即存档此船”即可。");
            }
            else
            {
                for (int i = 0; i < _blueprints.Count; i++)
                {
                    ShipBlueprintMeta meta = _blueprints[i];
                    GUILayout.BeginVertical("box");
                    string savedAt = meta.SavedUtcTicks > 0
                        ? new DateTime(meta.SavedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                        : "未知时间";
                    GUILayout.Label($"【{(string.IsNullOrEmpty(meta.ShipName) ? meta.BlueprintId : meta.ShipName)}】  来源：{meta.SourceWorldName}");
                    GUILayout.Label($"  方块: {meta.BlockCount}  地基: {meta.FoundationCount}  储物箱: {meta.StorageCount}  |  保存: {savedAt}");

                    GUILayout.BeginHorizontal();
                    GUI.enabled = !MrNetTransport.IsTransferBusy;
                    if (GUILayout.Button("召唤到此世界", GUILayout.Height(24f)))
                    {
                        string msg;
                        CrossWorldTransferService.SummonBlueprint(meta.BlueprintId, _replaceExistingOwnShip, out msg);
                    }
                    GUI.enabled = true;
                    if (GUILayout.Button("删除", GUILayout.Width(58f), GUILayout.Height(24f)))
                    {
                        ShipBlueprintStorage.DeleteBlueprint(meta.BlueprintId);
                        _dirtyBlueprints = true;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                }
            }
            GUILayout.EndScrollView();
        }
    }
}
