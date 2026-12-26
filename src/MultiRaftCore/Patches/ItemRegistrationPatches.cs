using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using MultiRaftCore.Items;

namespace MultiRaftCore.Patches
{
    /// <summary>
    /// M4: Injects the craftable 位面信标 (Planar Beacon) item into ItemManager and delegates
    /// placement quad/collision checks to its vanilla template.
    /// </summary>
    [HarmonyPatch]
    internal static class ItemRegistrationPatches
    {
        [HarmonyPatch(typeof(ItemManager), "LoadAllItems")]
        [HarmonyPostfix]
        private static void ItemManager_LoadAllItems_Postfix()
        {
            PlanarBeaconRegistry.EnsureRegistered();
        }

        [HarmonyPatch(typeof(ItemManager), "PreloadAllItems")]
        [HarmonyPostfix]
        private static void ItemManager_PreloadAllItems_Postfix(ref IEnumerator __result)
        {
            __result = WrapPreloadCoroutine(__result);
        }

        private static IEnumerator WrapPreloadCoroutine(IEnumerator original)
        {
            while (original != null && original.MoveNext())
            {
                yield return original.Current;
            }
            PlanarBeaconRegistry.EnsureRegistered();
        }

        [HarmonyPatch(typeof(ItemManager), "GetAllItems")]
        [HarmonyPostfix]
        private static void ItemManager_GetAllItems_Postfix()
        {
            PlanarBeaconRegistry.EnsureRegistered();
        }

        [HarmonyPatch(typeof(Settings), "LocalizeItemsDirectly")]
        [HarmonyPostfix]
        private static void Settings_LocalizeItemsDirectly_Postfix()
        {
            PlanarBeaconRegistry.RefreshLocalization();
        }

        [HarmonyPatch(typeof(SO_BlockQuadType), "AcceptsBlock")]
        [HarmonyPostfix]
        private static void SO_BlockQuadType_AcceptsBlock_Postfix(SO_BlockQuadType __instance, Item_Base block, ref bool __result)
        {
            if (__result || __instance == null || block == null)
            {
                return;
            }
            List<Item_Base> templates;
            if (PlanarBeaconRegistry.TryGetPlacementTemplates(block, out templates))
            {
                for (int i = 0; i < templates.Count; i++)
                {
                    if (__instance.AcceptsBlock(templates[i]))
                    {
                        __result = true;
                        return;
                    }
                }
            }
        }

        [HarmonyPatch(typeof(SO_BlockCollisionMask), "IgnoresBlock")]
        [HarmonyPostfix]
        private static void SO_BlockCollisionMask_IgnoresBlock_Postfix(SO_BlockCollisionMask __instance, Item_Base itemToCheck, ref bool __result)
        {
            if (__result || __instance == null || itemToCheck == null)
            {
                return;
            }
            List<Item_Base> templates;
            if (PlanarBeaconRegistry.TryGetPlacementTemplates(itemToCheck, out templates))
            {
                for (int i = 0; i < templates.Count; i++)
                {
                    if (__instance.IgnoresBlock(templates[i]))
                    {
                        __result = true;
                        return;
                    }
                }
            }
        }
    }
}
