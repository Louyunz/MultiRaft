using BepInEx;
using HarmonyLib;
using MultiRaftCore.Core;
using MultiRaftCore.CrossWorld;
using MultiRaftCore.Networking;
using MultiRaftCore.UI;

namespace MultiRaftCore
{
    [BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
    public sealed class MultiRaftPlugin : BaseUnityPlugin
    {
        private Harmony _harmony;

        private void Awake()
        {
            ModLog.Init(Logger);
            MultiRaftConfig.Bind(Config);
            ShipScope.EnsureInitialized();
            CrossWorldTransferService.Initialize();
            VoyageManager.Initialize();

            _harmony = new Harmony(PluginInfo.Guid);
            try
            {
                _harmony.PatchAll(typeof(MultiRaftPlugin).Assembly);
            }
            catch (System.Exception ex)
            {
                ModLog.Error("[MultiRaftCore] Harmony PatchAll failed: " + ex);
            }

            gameObject.AddComponent<MultiRaftDebugOverlay>();
            gameObject.AddComponent<PlanarBeaconUI>();

            ModLog.Info($"[{PluginInfo.Name}] v{PluginInfo.Version} initialized (ShipScope v2 architecture).");
        }

        private void Update()
        {
            MrNetTransport.Tick();
            VoyageManager.Tick();
            CrossWorldTransferService.TickHostCleanup(UnityEngine.Mathf.Min(UnityEngine.Time.unscaledDeltaTime, 0.25f));
        }

        private void OnDestroy()
        {
            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }
    }
}
