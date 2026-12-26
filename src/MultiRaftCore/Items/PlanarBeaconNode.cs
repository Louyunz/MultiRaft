using System.Collections.Generic;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.UI;
using UnityEngine;

namespace MultiRaftCore.Items
{
    /// <summary>
    /// Live runtime component attached to every placed 位面信标 (Planar Beacon) block.
    /// Registers the ship as portable across worlds and animates the crystal/rings.
    /// </summary>
    public sealed class PlanarBeaconNode : MonoBehaviour
    {
        private static readonly List<PlanarBeaconNode> _activeBeacons = new List<PlanarBeaconNode>();

        public Transform CrystalTransform;
        public Transform OuterRingTransform;
        public Transform InnerRingTransform;

        private float _crystalBaseY = 0.90f;
        private bool _baseYCaptured;

        private void OnEnable()
        {
            if (!_activeBeacons.Contains(this))
            {
                _activeBeacons.Add(this);
            }
            if (!_baseYCaptured && CrystalTransform != null)
            {
                _crystalBaseY = CrystalTransform.localPosition.y;
                _baseYCaptured = true;
            }
        }

        private void OnDisable()
        {
            _activeBeacons.Remove(this);
        }

        private void OnDestroy()
        {
            _activeBeacons.Remove(this);
        }

        private void Update()
        {
            float t = Time.time;
            if (CrystalTransform != null)
            {
                Vector3 lp = CrystalTransform.localPosition;
                lp.y = _crystalBaseY + Mathf.Sin(t * 2.1f) * 0.06f;
                CrystalTransform.localPosition = lp;
                CrystalTransform.Rotate(0f, 38f * Time.deltaTime, 0f, Space.Self);
            }
            if (OuterRingTransform != null)
            {
                OuterRingTransform.Rotate(0f, 26f * Time.deltaTime, 0f, Space.Self);
            }
            if (InnerRingTransform != null)
            {
                InnerRingTransform.Rotate(0f, -44f * Time.deltaTime, 0f, Space.Self);
            }
        }

        /// <summary>
        /// Called via SendMessage("OnBlockPlaced") by vanilla Block.OnFinishedPlacement().
        /// </summary>
        private void OnBlockPlaced()
        {
            ShipInstance ship = ShipRegistry.GetShip(transform);
            if (ship == null)
            {
                return;
            }

            if (string.IsNullOrEmpty(ship.BlueprintId))
            {
                ship.BlueprintId = ShipBlueprintCodec.SanitizeId(System.Guid.NewGuid().ToString("N").Substring(0, 12));
            }
            if (string.IsNullOrEmpty(ship.ShipName))
            {
                string worldName = string.IsNullOrEmpty(SaveAndLoad.CurrentGameFileName)
                    ? "Raft"
                    : SaveAndLoad.CurrentGameFileName.Trim();
                ship.ShipName = ship.IsHostShip ? $"{worldName}-主舰" : $"{worldName}-舰{ship.ShipId}";
            }

            if (!SaveAndLoad.IsGameLoading && Raft_Network.WorldHasBeenRecieved)
            {
                CrossWorldTransferService.OnPlanarBeaconPlaced(ship);
            }
        }

        public static bool HasBeaconOnShip(ushort shipId)
        {
            return CountBeaconsOnShip(shipId) > 0;
        }

        public static int CountBeaconsOnShip(ushort shipId)
        {
            int count = 0;
            for (int i = _activeBeacons.Count - 1; i >= 0; i--)
            {
                PlanarBeaconNode node = _activeBeacons[i];
                if (node == null)
                {
                    _activeBeacons.RemoveAt(i);
                    continue;
                }
                Block b = node.GetComponent<Block>();
                if (b != null && !b.hasBeenPlaced)
                {
                    continue;
                }
                if (ShipRegistry.GetShipId(node.transform) == shipId)
                {
                    count++;
                }
            }
            return count;
        }

        public static List<PlanarBeaconNode> FindBeaconsOnShip(ushort shipId)
        {
            List<PlanarBeaconNode> result = new List<PlanarBeaconNode>();
            for (int i = _activeBeacons.Count - 1; i >= 0; i--)
            {
                PlanarBeaconNode node = _activeBeacons[i];
                if (node == null)
                {
                    _activeBeacons.RemoveAt(i);
                    continue;
                }
                Block b = node.GetComponent<Block>();
                if (b != null && !b.hasBeenPlaced)
                {
                    continue;
                }
                if (ShipRegistry.GetShipId(node.transform) == shipId)
                {
                    result.Add(node);
                }
            }
            return result;
        }
    }

    /// <summary>
    /// IRaycastable interaction zone on the Planar Beacon block so pressing E opens the cross-world UI.
    /// </summary>
    public sealed class PlanarBeaconInteractZone : MonoBehaviour, IRaycastable
    {
        private PlanarBeaconNode _owner;

        private void Awake()
        {
            _owner = GetComponentInParent<PlanarBeaconNode>();
            int layer = PlanarBeaconRegistry.ResolveInteractLayer();
            if (layer >= 0)
            {
                gameObject.layer = layer;
            }
        }

        public void OnRayEnter()
        {
            ShowPrompt();
        }

        public void OnIsRayed()
        {
            if (CanvasHelper.ActiveMenu != MenuType.None || PlanarBeaconUI.IsOpen)
            {
                HidePrompt();
                return;
            }
            ShowPrompt();
            if (MyInput.GetButtonDown("Interact") || Input.GetKeyDown(KeyCode.E))
            {
                ushort shipId = ShipRegistry.GetShipId(_owner != null ? _owner.transform : transform);
                HidePrompt();
                PlanarBeaconUI.OpenForShip(shipId);
            }
        }

        public void OnRayExit()
        {
            HidePrompt();
        }

        private void ShowPrompt()
        {
            if (CanvasHelper.ActiveMenu != MenuType.None || PlanarBeaconUI.IsOpen)
            {
                return;
            }
            DisplayTextManager dtm = ComponentManager<DisplayTextManager>.Value;
            if (dtm == null)
            {
                return;
            }
            ushort shipId = ShipRegistry.GetShipId(_owner != null ? _owner.transform : transform);
            ShipInstance ship = ShipRegistry.GetShip(shipId);
            string label = (ship != null && !string.IsNullOrEmpty(ship.ShipName))
                ? ship.ShipName
                : (shipId == 0 ? "主舰" : $"舰 #{shipId}");
            dtm.ShowText($"位面信标 ({label})", KeyCode.E, 0, 0, true);
        }

        private void HidePrompt()
        {
            DisplayTextManager dtm = ComponentManager<DisplayTextManager>.Value;
            if (dtm != null)
            {
                dtm.HideDisplayTexts(0);
            }
        }
    }
}
