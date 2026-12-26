using System;
using System.Collections.Generic;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.Items;
using MultiRaftCore.Networking;
using UnityEngine;

namespace MultiRaftCore.UI
{
    /// <summary>
    /// IMGUI panel for the 位面信标 (Planar Beacon) Cross-World Shipyard.
    /// Opened by pressing E on a placed Planar Beacon or via the F7 debug overlay.
    /// </summary>
    public sealed class PlanarBeaconUI : MonoBehaviour
    {
        private static PlanarBeaconUI _instance;
        private static bool _isOpen;
        private static ushort _targetShipId;
        private static string _editShipName = string.Empty;
        private static bool _replaceExistingOwnShip = true;
        private static List<ShipBlueprintMeta> _blueprints = new List<ShipBlueprintMeta>();
        private static bool _dirtyList = true;

        private Rect _windowRect = new Rect(120f, 80f, 580f, 470f);
        private Vector2 _scroll;

        public static bool IsOpen => _isOpen;

        private void Awake()
        {
            _instance = this;
            CrossWorldTransferService.OnBlueprintLibraryChanged += MarkListDirty;
        }

        private void OnDestroy()
        {
            CrossWorldTransferService.OnBlueprintLibraryChanged -= MarkListDirty;
            if (_instance == this)
            {
                _instance = null;
            }
            if (_isOpen)
            {
                Close();
            }
        }

        private static void MarkListDirty()
        {
            _dirtyList = true;
        }

        public static void OpenForShip(ushort shipId)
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

            _dirtyList = true;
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
            if (!_isOpen)
            {
                return;
            }
            if (_dirtyList)
            {
                _blueprints = ShipBlueprintStorage.ListBlueprintMetas();
                _dirtyList = false;
            }
            _windowRect = GUI.Window(940183, _windowRect, DrawWindow, "位面信标 · 跨世界船坞");
        }

        private void DrawWindow(int windowId)
        {
            ShipInstance currentShip = ShipRegistry.GetShip(_targetShipId);
            bool hasBeacon = PlanarBeaconNode.HasBeaconOnShip(_targetShipId);

            GUILayout.BeginVertical("box");
            GUILayout.Label($"当前船只：#{_targetShipId} {(currentShip != null && currentShip.IsHostShip ? "[主机主舰]" : "[客船]")}  |  状态：{(hasBeacon ? "已部署位面信标" : "未部署位面信标")}");

            GUILayout.BeginHorizontal();
            GUILayout.Label("船只名称：", GUILayout.Width(72f));
            _editShipName = GUILayout.TextField(_editShipName ?? string.Empty, 32);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (Raft_Network.IsHost)
            {
                if (GUILayout.Button("保存/更新船只档案", GUILayout.Height(26f)))
                {
                    string msg;
                    CrossWorldTransferService.SaveLocalShipBlueprint(_targetShipId, _editShipName, out msg);
                    _dirtyList = true;
                }
                if (_targetShipId != 0 && GUILayout.Button("保存并收回客船", GUILayout.Height(26f)))
                {
                    string msg;
                    CrossWorldTransferService.BringShipHome(_targetShipId, despawnAfterSave: true, out msg);
                    _dirtyList = true;
                }
            }
            else
            {
                if (GUILayout.Button("带船回家 (回写本地)", GUILayout.Height(26f)))
                {
                    string msg;
                    CrossWorldTransferService.BringShipHome(_targetShipId, despawnAfterSave: false, out msg);
                }
                if (GUILayout.Button("带船回家并收回", GUILayout.Height(26f)))
                {
                    string msg;
                    CrossWorldTransferService.BringShipHome(_targetShipId, despawnAfterSave: true, out msg);
                }
            }
            GUILayout.EndHorizontal();

            if (MultiRaftConfig.CompetitiveReadOnlyHome != null)
            {
                bool cur = MultiRaftConfig.CompetitiveReadOnlyHome.Value;
                bool next = GUILayout.Toggle(cur, "竞技只读（禁止回写覆盖本地档案）");
                if (next != cur)
                {
                    MultiRaftConfig.CompetitiveReadOnlyHome.Value = next;
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            GUILayout.Label($"本地跨世界船坞档案 ({_blueprints.Count})", GUILayout.Width(200f));
            _replaceExistingOwnShip = GUILayout.Toggle(_replaceExistingOwnShip, "替换我当前已召唤的船");
            if (GUILayout.Button("刷新", GUILayout.Width(60f)))
            {
                _dirtyList = true;
            }
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(225f));
            if (_blueprints.Count == 0)
            {
                GUILayout.Label("暂无已保存的船只档案。在船上放置「位面信标」后点击“保存/更新船只档案”即可。");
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
                        _dirtyList = true;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                }
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4f);
            string tx = MrNetTransport.TransferStatusText;
            GUILayout.Label($"状态：{CrossWorldTransferService.LastStatusMessage}");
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
    }
}
