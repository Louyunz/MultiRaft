using System;
using System.Collections.Generic;
using MultiRaftCore.Core;
using MultiRaftCore.Items;
using MultiRaftCore.Networking;
using MultiRaftCore.Patches;
using Steamworks;
using UnityEngine;

namespace MultiRaftCore.CrossWorld
{
    public enum VoyagePhase
    {
        Idle = 0,
        PreparingSnapshot = 1,
        LeavingCurrentWorld = 2,
        ConnectingToTarget = 3,
        SummoningShip = 4,
        BoardingSummonedShip = 5
    }

    public enum VoyageTargetKind
    {
        SteamFriend = 0,
        WorldCode = 1,
        TcpServer = 2
    }

    /// <summary>
    /// Orchestrates end-to-end "bring ship + player" cross-world voyages (Steam Friend / World Code / TCP Server)
    /// and manages continuous periodic + event-triggered ship auto-saving during gameplay.
    /// </summary>
    public static class VoyageManager
    {
        private static bool _initialized;

        private static VoyagePhase _phase = VoyagePhase.Idle;
        private static VoyageTargetKind _targetKind;
        private static string _pendingBlueprintId = string.Empty;
        private static string _pendingShipName = string.Empty;
        private static string _pendingPassword = string.Empty;

        private static CSteamID _targetFriendId = CSteamID.Nil;
        private static string _targetDisplayLabel = string.Empty;
        private static string _targetWorldCode = string.Empty;
        private static string _targetTcpHost = string.Empty;
        private static int _targetTcpPort = 27015;

        private static float _phaseTimer;
        private static float _settleTimer;
        private static bool _snapshotArrived;
        private static ushort _targetBoardShipId;
        private static bool _createEndReceived;
        private static float _boardingPostEndDelay;
        private static bool _joinEventsSubscribed;
        private static Raft_Network _subscribedCrossplayNet;
        private static bool _tcpSawConnecting;

        private static float _autoSaveTimer = 30f;
        private static float _lastSaveRealtime = -999f;

        public static ushort ActiveVoyageShipId { get; private set; }
        public static string LastSavedShipName { get; private set; } = string.Empty;
        public static string LastSavedTimeText { get; private set; } = "尚未存档";
        public static string VoyageStatusMessage { get; private set; } = string.Empty;

        public static VoyagePhase Phase => _phase;
        public static bool IsVoyageInProgress => _phase != VoyagePhase.Idle;

        public static void Initialize()
        {
            if (_initialized)
            {
                return;
            }
            _initialized = true;
            CrossWorldTransferService.OnClientSummonSucceeded += HandleClientSummonSucceeded;
            CrossWorldTransferService.OnClientSummonFailed += HandleClientSummonFailed;
            BuildPatches.OnClientBlockCreateEnded += HandleClientBlockCreateEnded;
            _autoSaveTimer = GetConfiguredInterval();
        }

        public static void OnLeaveGame()
        {
            ActiveVoyageShipId = 0;
            _autoSaveTimer = GetConfiguredInterval();
            // Do NOT clear pending voyage when we initiated LeavingCurrentWorld.
            if (_phase != VoyagePhase.LeavingCurrentWorld)
            {
                if (_phase == VoyagePhase.PreparingSnapshot)
                {
                    ResetVoyage("已取消航行。");
                }
            }
        }

        public static void NotifyShipSaved(string shipName, bool silent)
        {
            LastSavedShipName = shipName ?? string.Empty;
            LastSavedTimeText = DateTime.Now.ToString("HH:mm:ss");
            _snapshotArrived = true;
            if (!silent)
            {
                ModLog.Info($"[VoyageManager] Ship '{LastSavedShipName}' archived at {LastSavedTimeText}.");
            }
        }

        public static void CancelVoyage()
        {
            if (_phase == VoyagePhase.Idle)
            {
                return;
            }
            ResetVoyage("已取消跨世界航行。");
        }

        public static bool StartVoyageToFriend(
            ushort sourceShipId,
            string shipName,
            CSteamID friendSteamId,
            string friendName,
            string password,
            out string statusMsg)
        {
            if (!friendSteamId.IsValid())
            {
                statusMsg = "无效的 Steam 好友。";
                return false;
            }
            return BeginVoyage(
                sourceShipId,
                shipName,
                VoyageTargetKind.SteamFriend,
                friendSteamId,
                string.IsNullOrEmpty(friendName) ? friendSteamId.m_SteamID.ToString() : friendName,
                string.Empty,
                string.Empty,
                27015,
                password,
                out statusMsg);
        }

        public static bool StartVoyageToWorldCode(
            ushort sourceShipId,
            string shipName,
            string worldCode,
            string password,
            out string statusMsg)
        {
            string code = (worldCode ?? string.Empty).Trim().ToUpperInvariant();
            if (code.Length < 4)
            {
                statusMsg = "世界代码至少需要 4 位字符。";
                return false;
            }
            return BeginVoyage(
                sourceShipId,
                shipName,
                VoyageTargetKind.WorldCode,
                CSteamID.Nil,
                "世界代码 " + code,
                code,
                string.Empty,
                27015,
                password,
                out statusMsg);
        }

        public static bool StartVoyageToTcpServer(
            ushort sourceShipId,
            string shipName,
            string host,
            int port,
            string password,
            out string statusMsg)
        {
            if (!DirectClientBridge.IsInstalled)
            {
                statusMsg = "未检测到无头服务端客户端 Mod (RaftDirectClient)，无法使用 TCP 服务器直连。";
                return false;
            }
            string cleanHost = (host ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanHost))
            {
                statusMsg = "服务器 IP 或域名不能为空。";
                return false;
            }
            if (port < 1 || port > 65535)
            {
                statusMsg = "TCP 端口必须在 1-65535 之间。";
                return false;
            }
            return BeginVoyage(
                sourceShipId,
                shipName,
                VoyageTargetKind.TcpServer,
                CSteamID.Nil,
                $"{cleanHost}:{port}",
                string.Empty,
                cleanHost,
                port,
                password,
                out statusMsg);
        }

        private static bool BeginVoyage(
            ushort sourceShipId,
            string shipName,
            VoyageTargetKind kind,
            CSteamID friendId,
            string displayLabel,
            string worldCode,
            string tcpHost,
            int tcpPort,
            string password,
            out string statusMsg)
        {
            if (!PlanarBeaconNode.HasBeaconOnShip(sourceShipId))
            {
                statusMsg = "请先在当前船只放置位面信标。";
                return false;
            }

            ShipInstance ship = ShipRegistry.GetShip(sourceShipId);
            if (ship == null)
            {
                statusMsg = "未找到当前船只。";
                return false;
            }

            if (!Raft_Network.IsHost && sourceShipId == 0)
            {
                statusMsg = "不能直接带走房主主舰，请站到你自己的船上或使用本地船坞。";
                return false;
            }

            _targetKind = kind;
            _targetFriendId = friendId;
            _targetDisplayLabel = displayLabel;
            _targetWorldCode = worldCode;
            _targetTcpHost = tcpHost;
            _targetTcpPort = tcpPort;
            _pendingPassword = password ?? string.Empty;
            _targetBoardShipId = 0;
            _snapshotArrived = false;
            _createEndReceived = false;
            _boardingPostEndDelay = 0f;
            _tcpSawConnecting = false;
            _phaseTimer = 0f;
            _settleTimer = 0f;

            if (!string.IsNullOrEmpty(shipName))
            {
                ship.ShipName = shipName.Trim();
            }

            if (Raft_Network.IsHost)
            {
                string saveMsg;
                if (!CrossWorldTransferService.SaveLocalShipBlueprint(sourceShipId, ship.ShipName, out saveMsg))
                {
                    statusMsg = saveMsg;
                    return false;
                }
                _pendingBlueprintId = ship.BlueprintId;
                _pendingShipName = ship.ShipName;
                InitiateLeaveCurrentWorld();
                statusMsg = $"正在保存「{_pendingShipName}」并前往 {displayLabel}...";
                VoyageStatusMessage = statusMsg;
                return true;
            }
            else
            {
                _pendingBlueprintId = ship.BlueprintId ?? string.Empty;
                _pendingShipName = string.IsNullOrEmpty(ship.ShipName) ? $"舰#{sourceShipId}" : ship.ShipName;
                string reqMsg;
                bool readOnly = MultiRaftConfig.CompetitiveReadOnlyHome != null && MultiRaftConfig.CompetitiveReadOnlyHome.Value;
                if (readOnly)
                {
                    if (string.IsNullOrEmpty(_pendingBlueprintId))
                    {
                        statusMsg = "竞技只读模式下未找到本地船只档案，请先关闭竞技只读并存档一次。";
                        return false;
                    }
                    InitiateLeaveCurrentWorld();
                    statusMsg = $"竞技只读：使用本地档案「{_pendingShipName}」前往 {displayLabel}...";
                    VoyageStatusMessage = statusMsg;
                    return true;
                }

                if (!CrossWorldTransferService.BringShipHome(sourceShipId, despawnAfterSave: false, out reqMsg, silent: true))
                {
                    statusMsg = reqMsg;
                    return false;
                }
                _phase = VoyagePhase.PreparingSnapshot;
                statusMsg = $"正在同步「{_pendingShipName}」最新存档，准备前往 {displayLabel}...";
                VoyageStatusMessage = statusMsg;
                return true;
            }
        }

        private static void InitiateLeaveCurrentWorld()
        {
            _phase = VoyagePhase.LeavingCurrentWorld;
            _phaseTimer = 0f;
            _settleTimer = 0f;
            VoyageStatusMessage = $"正在离开当前世界，前往 {_targetDisplayLabel}...";

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net != null)
            {
                ModLog.Info($"[VoyageManager] Leaving current world for '{_targetDisplayLabel}' (blueprint={_pendingBlueprintId}).");
                net.LeaveGame(DisconnectReason.SelfDisconnected, SceneName.Lobby, saveGame: true, force: true);
            }
            else
            {
                ResetVoyage("Raft_Network 未就绪，航行已取消。");
            }
        }

        public static void Tick()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.25f);

            // 1. Advance active cross-world voyage state machine (runs in Menu AND Game scenes).
            TickVoyage(dt);

            // 2. Periodic in-play ship auto-save.
            if (!Raft_Network.InMenuScene
                && !SaveAndLoad.IsGameLoading
                && Raft_Network.WorldHasBeenRecieved
                && !GameManager.IsLeavingGame)
            {
                float interval = GetConfiguredInterval();
                if (interval > 0f)
                {
                    _autoSaveTimer -= dt;
                    if (_autoSaveTimer <= 0f)
                    {
                        _autoSaveTimer = interval;
                        TriggerImmediateShipSave(silent: true, force: false);
                    }
                }
            }
        }

        private static void TickVoyage(float dt)
        {
            if (_phase == VoyagePhase.Idle)
            {
                return;
            }

            _phaseTimer += dt;

            switch (_phase)
            {
                case VoyagePhase.PreparingSnapshot:
                {
                    if (_snapshotArrived || _phaseTimer >= 4.0f)
                    {
                        if (string.IsNullOrEmpty(_pendingBlueprintId))
                        {
                            // Attempt to use the most recently saved blueprint matching ship name if id was empty.
                            List<ShipBlueprintMeta> metas = ShipBlueprintStorage.ListBlueprintMetas();
                            for (int i = 0; i < metas.Count; i++)
                            {
                                if (metas[i].ShipName == _pendingShipName)
                                {
                                    _pendingBlueprintId = metas[i].BlueprintId;
                                    break;
                                }
                            }
                        }
                        if (string.IsNullOrEmpty(_pendingBlueprintId))
                        {
                            ResetVoyage("未能获取当前船只快照，航行已取消。");
                            return;
                        }
                        InitiateLeaveCurrentWorld();
                    }
                    break;
                }

                case VoyagePhase.LeavingCurrentWorld:
                {
                    if (_phaseTimer > 30f)
                    {
                        ResetVoyage("退出当前世界超时，航行已取消。");
                        return;
                    }
                    if (Raft_Network.InMenuScene && !LoadSceneManager.IsLoadingScene)
                    {
                        _settleTimer += dt;
                        if (_settleTimer >= 0.9f)
                        {
                            string err = null;
                            bool started = false;
                            _tcpSawConnecting = false;
                            SubscribeJoinEvents();
                            if (_targetKind == VoyageTargetKind.SteamFriend)
                            {
                                started = SteamFriendDiscovery.TryJoinSteamFriend(_targetFriendId, _pendingPassword, out err);
                            }
                            else if (_targetKind == VoyageTargetKind.WorldCode)
                            {
                                started = SteamFriendDiscovery.TryJoinWorldCode(_targetWorldCode, _pendingPassword, out err);
                            }
                            else if (_targetKind == VoyageTargetKind.TcpServer)
                            {
                                started = DirectClientBridge.TryStartDirectJoin(_targetTcpHost, _targetTcpPort, _pendingPassword, out err);
                            }

                            if (!started)
                            {
                                ResetVoyage(err ?? "发起连接失败。");
                                return;
                            }

                            _phase = VoyagePhase.ConnectingToTarget;
                            _phaseTimer = 0f;
                            _settleTimer = 0f;
                            VoyageStatusMessage = $"正在连接至 {_targetDisplayLabel}...";
                        }
                    }
                    else
                    {
                        _settleTimer = 0f;
                    }
                    break;
                }

                case VoyagePhase.ConnectingToTarget:
                {
                    if (_targetKind == VoyageTargetKind.TcpServer)
                    {
                        if (DirectClientBridge.IsConnecting)
                        {
                            _tcpSawConnecting = true;
                        }
                        if ((_tcpSawConnecting || _phaseTimer >= 3.0f)
                            && !DirectClientBridge.IsConnecting
                            && !DirectClientBridge.IsDirectActive
                            && Raft_Network.InMenuScene)
                        {
                            string detail = DirectClientBridge.LastStatusMessage;
                            ResetVoyage(string.IsNullOrEmpty(detail)
                                ? $"TCP 服务器 {_targetDisplayLabel} 连接失败。"
                                : $"TCP 连接失败：{detail}");
                            return;
                        }
                    }

                    if (_phaseTimer > 60f)
                    {
                        ResetVoyage($"连接 {_targetDisplayLabel} 超时，请确认对方已开房或服务器可达。");
                        return;
                    }
                    if (!Raft_Network.InMenuScene && !SaveAndLoad.IsGameLoading && Raft_Network.WorldHasBeenRecieved)
                    {
                        ChatManager chat = ComponentManager<ChatManager>.Value;
                        if (chat != null && chat.BehaviourIndex != 0)
                        {
                            _settleTimer += dt;
                            if (_settleTimer >= 0.8f)
                            {
                                UnsubscribeJoinEvents();
                                _createEndReceived = false;
                                _boardingPostEndDelay = 0f;
                                string summonMsg;
                                if (!CrossWorldTransferService.SummonBlueprint(_pendingBlueprintId, replaceExistingOwnShip: true, out summonMsg))
                                {
                                    ResetVoyage("召唤船只失败：" + summonMsg);
                                    return;
                                }
                                _phase = VoyagePhase.SummoningShip;
                                _phaseTimer = 0f;
                                _settleTimer = 0f;
                                VoyageStatusMessage = $"已进入世界，正在传输并召唤「{_pendingShipName}」...";
                            }
                        }
                    }
                    break;
                }

                case VoyagePhase.SummoningShip:
                {
                    if (_phaseTimer > 30f)
                    {
                        ResetVoyage("等待房主重建船只超时，请确认目标世界已安装 MultiRaftCore。");
                        return;
                    }
                    string tx = MrNetTransport.TransferStatusText;
                    if (!string.IsNullOrEmpty(tx))
                    {
                        VoyageStatusMessage = $"正在召唤「{_pendingShipName}」：{tx}";
                    }
                    break;
                }

                case VoyagePhase.BoardingSummonedShip:
                {
                    if (_phaseTimer > 12f)
                    {
                        ResetVoyage($"船只「{_pendingShipName}」已召唤，但自动登舰超时。");
                        return;
                    }
                    ShipInstance ship = ShipRegistry.GetShip(_targetBoardShipId);
                    if (ship != null && ship.LockedPivot != null && ship.LockedPivot.childCount > 1
                        && (_createEndReceived || _phaseTimer >= 4.0f))
                    {
                        _boardingPostEndDelay += dt;
                        if (_boardingPostEndDelay < 0.15f)
                        {
                            break;
                        }
                        TeleportLocalPlayerOntoShip(ship);
                        ActiveVoyageShipId = ship.ShipId;
                        string doneName = string.IsNullOrEmpty(ship.ShipName) ? _pendingShipName : ship.ShipName;
                        ModLog.Info($"[VoyageManager] Arrived and boarded ship #{ship.ShipId} ('{doneName}', createEnd={_createEndReceived}).");
                        ResetVoyage($"已携船「{doneName}」抵达并登舰！(船 #{ship.ShipId})");
                    }
                    break;
                }
            }
        }

        private static void HandleClientSummonSucceeded(ushort shipId, string message)
        {
            if (_phase != VoyagePhase.SummoningShip)
            {
                return;
            }
            _targetBoardShipId = shipId;
            _phase = VoyagePhase.BoardingSummonedShip;
            _phaseTimer = 0f;
            VoyageStatusMessage = $"船只重建完成（#{shipId}），正在登舰...";
        }

        private static void HandleClientSummonFailed(string message)
        {
            if (_phase != VoyagePhase.SummoningShip)
            {
                return;
            }
            ResetVoyage("召唤失败：" + message);
        }

        private static void HandleClientBlockCreateEnded()
        {
            if (_phase == VoyagePhase.SummoningShip || _phase == VoyagePhase.BoardingSummonedShip)
            {
                _createEndReceived = true;
            }
        }

        private static void SubscribeJoinEvents()
        {
            UnsubscribeJoinEvents();
            Raft_Network.OnJoinResult += HandleSteamJoinResult;
            _joinEventsSubscribed = true;

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net != null)
            {
                net.OnCrossplayJoinComplete += HandleCrossplayJoinComplete;
                _subscribedCrossplayNet = net;
            }
        }

        private static void UnsubscribeJoinEvents()
        {
            if (_joinEventsSubscribed)
            {
                Raft_Network.OnJoinResult -= HandleSteamJoinResult;
                _joinEventsSubscribed = false;
            }
            if (_subscribedCrossplayNet != null)
            {
                _subscribedCrossplayNet.OnCrossplayJoinComplete -= HandleCrossplayJoinComplete;
                _subscribedCrossplayNet = null;
            }
        }

        private static void HandleSteamJoinResult(CSteamID remoteId, InitiateResult result)
        {
            if (_phase != VoyagePhase.ConnectingToTarget || _targetKind != VoyageTargetKind.SteamFriend)
            {
                return;
            }
            if (result == InitiateResult.Success || result == InitiateResult.VersionZeroSuccess)
            {
                return;
            }
            ResetVoyage(FormatInitiateResultError(result));
        }

        private static string FormatInitiateResultError(InitiateResult result)
        {
            switch (result)
            {
                case InitiateResult.Fail_WrongPassword:
                    return "连接被拒绝：房间密码错误。";
                case InitiateResult.Fail_NotFriendWithHost:
                case InitiateResult.Fail_AllowNoFriends:
                    return "连接被拒绝：对方未开启好友加入或非好友关系。";
                case InitiateResult.Fail_MissmatchAppBuildID:
                    return "连接被拒绝：双方游戏版本不一致。";
                case InitiateResult.Fail_NotHost:
                    return "连接失败：对方当前未在主持多人世界。";
                case InitiateResult.Fail_AlreadyOnServer:
                case InitiateResult.Fail_AlreadyConnecting:
                    return "连接失败：已在服务器或正在连接中。";
                default:
                    return $"连接被拒绝 ({result})。";
            }
        }

        private static void HandleCrossplayJoinComplete(CrossplayJoinErrorCode err)
        {
            if (_phase != VoyagePhase.ConnectingToTarget || _targetKind != VoyageTargetKind.WorldCode)
            {
                return;
            }
            string msg;
            switch (err)
            {
                case CrossplayJoinErrorCode.PasswordRequired:
                    msg = "该世界需要密码，请填写房间密码后重试。";
                    break;
                case CrossplayJoinErrorCode.PasswordIncorrect:
                    msg = "世界代码密码错误。";
                    break;
                case CrossplayJoinErrorCode.WorldCodeIncorrect:
                    msg = "世界代码无效或房间已关闭。";
                    break;
                default:
                    msg = $"跨平台加入失败 ({err})。";
                    break;
            }
            ResetVoyage(msg);
        }

        public static void TeleportLocalPlayerOntoShip(ShipInstance ship)
        {
            if (ship == null || ship.LockedPivot == null)
            {
                return;
            }
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            Network_Player localPlayer = net != null ? net.GetLocalPlayer() : null;
            if (localPlayer == null)
            {
                return;
            }

            if (ship.RaftBounds != null)
            {
                using (ShipScope.Enter(ship))
                {
                    ship.RaftBounds.Initialize();
                }
            }
            Physics.SyncTransforms();

            Vector3 targetWorldPos;
            List<PlanarBeaconNode> beacons = PlanarBeaconNode.FindBeaconsOnShip(ship.ShipId);
            if (beacons.Count > 0 && beacons[0] != null)
            {
                targetWorldPos = beacons[0].transform.position + ship.LockedPivot.up * 0.45f;
            }
            else if (ship.RaftBounds != null && ship.RaftBounds.walkableBlocks != null && ship.RaftBounds.walkableBlocks.Count > 0)
            {
                Vector3 center = ship.RaftBounds.Center;
                Block bestBlock = null;
                float bestDistSq = float.MaxValue;
                List<Block> walkables = ship.RaftBounds.walkableBlocks;
                for (int i = 0; i < walkables.Count; i++)
                {
                    Block wb = walkables[i];
                    if (wb == null) continue;
                    float dSq = (wb.transform.position - center).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestBlock = wb;
                    }
                }
                targetWorldPos = bestBlock != null
                    ? bestBlock.transform.position + ship.LockedPivot.up * 1.15f
                    : ship.RaftBounds.Center + ship.LockedPivot.up * 1.25f;
            }
            else
            {
                targetWorldPos = ship.LockedPivot.position + ship.LockedPivot.up * 1.25f;
            }

            CharacterController cc = localPlayer.GetComponent<CharacterController>();
            bool ccWasEnabled = cc != null && cc.enabled;
            if (ccWasEnabled)
            {
                cc.enabled = false;
            }

            localPlayer.transform.SetParent(null, true);
            localPlayer.transform.position = targetWorldPos;
            if (localPlayer.PersonController != null)
            {
                BoardingPatches.SetPersonLockedPivot(localPlayer.PersonController, ship.LockedPivot);
            }
            localPlayer.transform.SetParent(ship.LockedPivot, true);

            if (ccWasEnabled)
            {
                cc.enabled = true;
            }

            Physics.SyncTransforms();
            MrNetTransport.NotifyLocalPlayerShipChanged(ship.ShipId);
        }

        public static void TriggerImmediateShipSave(bool silent, bool force = false)
        {
            if (Raft_Network.InMenuScene || SaveAndLoad.IsGameLoading || !Raft_Network.WorldHasBeenRecieved)
            {
                return;
            }
            if (MultiRaftConfig.CompetitiveReadOnlyHome != null && MultiRaftConfig.CompetitiveReadOnlyHome.Value)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (silent && !force && now - _lastSaveRealtime < 2.0f)
            {
                return;
            }
            _lastSaveRealtime = now;

            if (Raft_Network.IsHost)
            {
                CrossWorldTransferService.AutoSaveLocalBeaconShips(onlyDirty: !force);
                return;
            }

            if (MrNetTransport.IsTransferBusy)
            {
                return;
            }

            ushort targetShipId = FindLocalClientBeaconShipId();
            if (targetShipId == 0)
            {
                return;
            }

            if (!force)
            {
                ShipInstance s = ShipRegistry.GetShip(targetShipId);
                if (s != null && !s.IsBlueprintDirty)
                {
                    return;
                }
            }

            string unused;
            CrossWorldTransferService.BringShipHome(targetShipId, despawnAfterSave: false, out unused, silent: silent);
        }

        private static ushort FindLocalClientBeaconShipId()
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            ulong localId = net != null ? net.LocalSteamID.Id : 0uL;

            // 1. Active voyage ship
            if (ActiveVoyageShipId != 0 && PlanarBeaconNode.HasBeaconOnShip(ActiveVoyageShipId))
            {
                return ActiveVoyageShipId;
            }

            // 2. Any guest ship explicitly owned by local player with a Planar Beacon
            List<ShipInstance> guests = ShipRegistry.GetGuestShipsSnapshot();
            for (int i = 0; i < guests.Count; i++)
            {
                ShipInstance g = guests[i];
                if (g != null && g.OwnerSteamId != 0uL && g.OwnerSteamId == localId && PlanarBeaconNode.HasBeaconOnShip(g.ShipId))
                {
                    return g.ShipId;
                }
            }

            // 3. Guest ship the local player is currently standing on (if unowned or owned by self)
            ushort aboard = ShipRegistry.LocalPlayerShipId;
            if (aboard != 0 && PlanarBeaconNode.HasBeaconOnShip(aboard))
            {
                ShipInstance ship = ShipRegistry.GetShip(aboard);
                if (ship != null && (ship.OwnerSteamId == 0uL || ship.OwnerSteamId == localId))
                {
                    return aboard;
                }
            }

            return 0;
        }

        private static float GetConfiguredInterval()
        {
            return MultiRaftConfig.VoyageAutoSaveIntervalSeconds != null
                ? Mathf.Max(0f, MultiRaftConfig.VoyageAutoSaveIntervalSeconds.Value)
                : 60f;
        }

        private static void ResetVoyage(string message)
        {
            UnsubscribeJoinEvents();
            _phase = VoyagePhase.Idle;
            _phaseTimer = 0f;
            _settleTimer = 0f;
            _targetBoardShipId = 0;
            _snapshotArrived = false;
            _createEndReceived = false;
            _boardingPostEndDelay = 0f;
            _tcpSawConnecting = false;
            VoyageStatusMessage = message ?? string.Empty;
        }
    }
}
