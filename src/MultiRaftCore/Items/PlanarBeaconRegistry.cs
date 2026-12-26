using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MultiRaftCore.Core;
using UnityEngine;

namespace MultiRaftCore.Items
{
    /// <summary>
    /// Registers the craftable, placeable 位面信标 (Planar Beacon) item and its procedural prefab/icon.
    /// </summary>
    public static class PlanarBeaconRegistry
    {
        private static readonly FieldInfo AllAvailableItemsField =
            AccessTools.Field(typeof(ItemManager), "allAvailableItems");

        private static GameObject _prefabVault;
        private static Item_Base _planarBeaconItem;
        private static readonly List<Item_Base> _placementTemplates = new List<Item_Base>();
        private static bool _initialized;

        public static Item_Base PlanarBeaconItem => _planarBeaconItem;

        public static int ResolveInteractLayer()
        {
            int byName = LayerMask.NameToLayer("RaycastInteractable");
            if (byName >= 0)
            {
                return byName;
            }
            int mask = LayerMasks.MASK_RaycastInteractable.value;
            if (mask != 0)
            {
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((mask & (1 << bit)) != 0)
                    {
                        return bit;
                    }
                }
            }
            return 0;
        }

        public static void EnsureRegistered()
        {
            if (AllAvailableItemsField == null)
            {
                return;
            }
            List<Item_Base> allItems = AllAvailableItemsField.GetValue(null) as List<Item_Base>;
            if (allItems == null || allItems.Count == 0)
            {
                return;
            }

            if (!_initialized)
            {
                EnsurePrefabVault();
                _planarBeaconItem = BuildPlanarBeaconItem(allItems);
                _initialized = true;
            }

            if (_planarBeaconItem != null)
            {
                EnsureRecipeContract(_planarBeaconItem);
                InjectIfMissing(allItems, _planarBeaconItem);
                RefreshLocalization();
            }
        }

        public static void RefreshLocalization()
        {
            if (_planarBeaconItem != null && _planarBeaconItem.settings_Inventory != null)
            {
                _planarBeaconItem.settings_Inventory.DisplayName = "位面信标";
                _planarBeaconItem.settings_Inventory.Description =
                    "可放置于木筏甲板的跨位面锚点装置。放置后会将所在船只登记为可携带的跨世界船只档案；按 E 打开跨世界船坞，可保存、召唤或带船回家。";
            }
        }

        public static bool TryGetPlacementTemplates(Item_Base customItem, out List<Item_Base> templates)
        {
            templates = null;
            if (customItem == null || customItem.UniqueIndex != PluginInfo.ItemIndexPlanarBeacon)
            {
                return false;
            }
            if (_placementTemplates.Count == 0)
            {
                return false;
            }
            templates = _placementTemplates;
            return true;
        }

        private static void EnsurePrefabVault()
        {
            if (_prefabVault != null)
            {
                return;
            }
            _prefabVault = new GameObject("MultiRaft_PrefabVault");
            _prefabVault.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_prefabVault);
        }

        private static void InjectIfMissing(List<Item_Base> allItems, Item_Base item)
        {
            for (int i = 0; i < allItems.Count; i++)
            {
                Item_Base existing = allItems[i];
                if (existing == null) continue;
                if (ReferenceEquals(existing, item)) return;
                if (existing.UniqueIndex == item.UniqueIndex)
                {
                    if (existing.UniqueName != item.UniqueName)
                    {
                        ModLog.Error($"[PlanarBeaconRegistry] Item index {item.UniqueIndex} collides with '{existing.UniqueName}'. Skipping injection.");
                    }
                    return;
                }
            }
            allItems.Add(item);
            ModLog.Info($"[PlanarBeaconRegistry] Registered '{item.UniqueName}' (UniqueIndex={item.UniqueIndex}).");
        }

        private static void EnsureRecipeContract(Item_Base item)
        {
            if (item.settings_recipe == null)
            {
                ItemInstance_Recipe empty = new ItemInstance_Recipe(CraftingCategory.Navigation, true, true, string.Empty, 0);
                empty.NewCost = new CostMultiple[0];
                item.settings_recipe = empty;
            }
            else if (item.settings_recipe.NewCost == null)
            {
                item.settings_recipe.NewCost = new CostMultiple[0];
            }
        }

        private static Item_Base BuildPlanarBeaconItem(List<Item_Base> allItems)
        {
            Item_Base item = ScriptableObject.CreateInstance<Item_Base>();
            item.name = PluginInfo.ItemNamePlanarBeacon;
            item.Initialize(PluginInfo.ItemIndexPlanarBeacon, PluginInfo.ItemNamePlanarBeacon, 1);

            item.settings_cookable = new ItemInstance_Cookable(1, 1f, new Cost());
            item.settings_consumeable = new ItemInstance_Consumeable(0f, 0f, 0f, 0f, false, new Cost(), FoodType.None, FoodForm.None);
            item.settings_equipment = new ItemInstance_Equipment(EquipSlotType.None);

            Sprite icon = CreateProceduralIcon();
            item.settings_Inventory = new ItemInstance_Inventory(icon, "MR/Item/PlanarBeacon", 5);
            item.settings_Inventory.DisplayName = "位面信标";
            item.settings_Inventory.Description =
                "可放置于木筏甲板的跨位面锚点装置。放置后会将所在船只登记为可携带的跨世界船只档案；按 E 打开跨世界船坞，可保存、召唤或带船回家。";

            Item_Base templateItem;
            Block template = FindCleanPlaceableTemplate(allItems, out templateItem);
            if (templateItem != null && !_placementTemplates.Contains(templateItem))
            {
                _placementTemplates.Add(templateItem);
            }

            Block prefab = CreateBeaconPrefab(template, item);
            item.settings_buildable = new ItemInstance_Buildable(prefab, true, true, false);
            item.settings_usable = new ItemInstance_Usable(
                "LMB",
                0.2f,
                0,
                true,
                false,
                PlayerAnimation.Index_1_Point,
                PlayerAnimation.None,
                false,
                false,
                false,
                string.Empty);

            ItemInstance_Recipe recipe = new ItemInstance_Recipe(CraftingCategory.Navigation, true, true, string.Empty, 0);
            List<CostMultiple> costs = new List<CostMultiple>();
            AddCost(allItems, costs, "Plank", 6);
            AddCost(allItems, costs, "MetalIngot", 4);
            AddCost(allItems, costs, "CircuitBoard", 2);
            AddCost(allItems, costs, "Glass", 2);
            recipe.NewCost = costs.ToArray();
            item.settings_recipe = recipe;

            return item;
        }

        private static void AddCost(List<Item_Base> allItems, List<CostMultiple> costs, string itemName, int amount)
        {
            Item_Base mat = FindVanillaItem(allItems, itemName);
            if (mat != null && amount > 0)
            {
                costs.Add(new CostMultiple(new Item_Base[] { mat }, amount));
            }
            else
            {
                ModLog.Warning($"[PlanarBeaconRegistry] Recipe ingredient '{itemName}' not found.");
            }
        }

        private static Item_Base FindVanillaItem(List<Item_Base> allItems, string uniqueName)
        {
            for (int i = 0; i < allItems.Count; i++)
            {
                if (allItems[i] != null && allItems[i].UniqueName == uniqueName)
                {
                    return allItems[i];
                }
            }
            return null;
        }

        private static Block FindCleanPlaceableTemplate(List<Item_Base> allItems, out Item_Base templateItem)
        {
            templateItem = null;
            string[] preferred = new string[]
            {
                "Placeable_Table_Square_Small",
                "Placeable_Table_Basic",
                "Placeable_Chair_Stool_Small",
                "Placeable_Bookpile",
                "Placeable_Clock_Basic"
            };
            for (int i = 0; i < preferred.Length; i++)
            {
                Item_Base candidate = FindVanillaItem(allItems, preferred[i]);
                if (candidate != null && candidate.settings_buildable != null && candidate.settings_buildable.HasBuildablePrefabs)
                {
                    Block prefab = candidate.settings_buildable.GetBlockPrefab(DPS.Floor);
                    if (prefab == null) prefab = candidate.settings_buildable.GetBlockPrefab(0);
                    if (prefab != null && prefab.GetType() == typeof(Block))
                    {
                        templateItem = candidate;
                        return prefab;
                    }
                }
            }

            for (int i = 0; i < allItems.Count; i++)
            {
                Item_Base candidate = allItems[i];
                if (candidate != null && candidate.settings_buildable != null
                    && candidate.settings_buildable.Placeable && candidate.settings_buildable.HasBuildablePrefabs)
                {
                    Block prefab = candidate.settings_buildable.GetBlockPrefab(DPS.Floor);
                    if (prefab != null && prefab.GetType() == typeof(Block))
                    {
                        templateItem = candidate;
                        return prefab;
                    }
                }
            }
            return null;
        }

        private static Block CreateBeaconPrefab(Block template, Item_Base item)
        {
            GameObject rootObj;
            Block block;

            if (template != null)
            {
                rootObj = UnityEngine.Object.Instantiate(template.gameObject, _prefabVault.transform);
                rootObj.name = "MR_Prefab_PlanarBeacon";
                block = rootObj.GetComponent<Block>();
                StripTemplateVisuals(rootObj);
            }
            else
            {
                rootObj = new GameObject("MR_Prefab_PlanarBeacon");
                rootObj.transform.SetParent(_prefabVault.transform, false);
                rootObj.AddComponent<OccupyingComponent>();
                block = rootObj.AddComponent<Block>();
            }

            block.buildableItem = item;
            block.itemToReturnOnDestroy = item;
            block.networkType = NetworkType.None;
            block.networkedBehaviour = null;
            block.networkedIDBehaviour = null;
            block.canBeRemoved = true;
            block.snapsToQuads = true;
            block.isRotateable = true;
            block.canRotateFreely = false;
            block.forceRotationToQuadDirection = false;
            block.perpendicularAxis = Axis.Y;
            block.rotateAmount = 90f;
            block.snapRotateAmount = 90f;
            block.dpsType = DPS.Floor;
            block.colliderPrefab = null;

            StripCollidersAndRaycasts(rootObj, block);
            ConfigureStabilityGizmo(rootObj, block);

            int blockLayer = LayerMask.NameToLayer("Block");
            int ignoreRayLayer = LayerMask.NameToLayer("Ignore Raycast");
            if (ignoreRayLayer < 0) ignoreRayLayer = 2;
            int interactLayer = ResolveInteractLayer();

            // Solid body collider (Block layer)
            GameObject solidObj = new GameObject("BeaconSolidCollider");
            solidObj.transform.SetParent(rootObj.transform, false);
            if (blockLayer >= 0) solidObj.layer = blockLayer;
            BoxCollider solidCol = solidObj.AddComponent<BoxCollider>();
            solidCol.center = new Vector3(0f, 0.55f, 0f);
            solidCol.size = new Vector3(0.72f, 1.10f, 0.72f);

            // Placement overlap trigger (Ignore Raycast layer so it never blocks E raycasts)
            GameObject overlapObj = new GameObject("BeaconOverlapBox");
            overlapObj.transform.SetParent(rootObj.transform, false);
            overlapObj.layer = ignoreRayLayer;
            BoxCollider overlapCol = overlapObj.AddComponent<BoxCollider>();
            overlapCol.isTrigger = true;
            overlapCol.center = new Vector3(0f, 0.60f, 0f);
            overlapCol.size = new Vector3(0.78f, 1.18f, 0.78f);
            overlapObj.AddComponent<AdvancedCollision>();

            // Interact trigger zone (Interact layer)
            GameObject interactObj = new GameObject("Zone_PlanarBeaconInteract");
            interactObj.transform.SetParent(rootObj.transform, false);
            interactObj.layer = interactLayer;
            interactObj.transform.localPosition = new Vector3(0f, 0.75f, 0f);
            interactObj.AddComponent<PlanarBeaconInteractZone>();
            RaycastInteractable rc = interactObj.AddComponent<RaycastInteractable>();
            rc.InitRaycastables();
            BoxCollider interactCol = interactObj.AddComponent<BoxCollider>();
            interactCol.isTrigger = true;
            interactCol.center = Vector3.zero;
            interactCol.size = new Vector3(0.85f, 1.35f, 0.85f);

            // Visuals + animated node
            PlanarBeaconNode node = rootObj.AddComponent<PlanarBeaconNode>();
            BuildProceduralVisual(rootObj.transform, node);

            block.blockColliders = new BoxCollider[] { solidCol };
            block.onoffColliders = new Collider[] { solidCol, interactCol };

            OccupyingComponent occ = block.GetComponent<OccupyingComponent>();
            if (occ != null)
            {
                occ.FindRenderers();
            }

            return block;
        }

        private static void StripTemplateVisuals(GameObject rootObj)
        {
            MeshRenderer rootMr = rootObj.GetComponent<MeshRenderer>();
            if (rootMr != null) UnityEngine.Object.DestroyImmediate(rootMr);
            MeshFilter rootMf = rootObj.GetComponent<MeshFilter>();
            if (rootMf != null) UnityEngine.Object.DestroyImmediate(rootMf);

            for (int i = rootObj.transform.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.DestroyImmediate(rootObj.transform.GetChild(i).gameObject);
            }
        }

        private static void StripCollidersAndRaycasts(GameObject rootObj, Block block)
        {
            AdvancedCollision[] oldOverlaps = rootObj.GetComponentsInChildren<AdvancedCollision>(true);
            for (int i = 0; i < oldOverlaps.Length; i++)
            {
                if (oldOverlaps[i] != null) UnityEngine.Object.DestroyImmediate(oldOverlaps[i]);
            }
            Collider[] oldCols = rootObj.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < oldCols.Length; i++)
            {
                if (oldCols[i] != null) UnityEngine.Object.DestroyImmediate(oldCols[i]);
            }
            RaycastInteractable[] oldRays = rootObj.GetComponents<RaycastInteractable>();
            for (int i = 0; i < oldRays.Length; i++)
            {
                if (oldRays[i] != null) UnityEngine.Object.DestroyImmediate(oldRays[i]);
            }
            RaycastInteractable_Redirect[] oldRedirs = rootObj.GetComponents<RaycastInteractable_Redirect>();
            for (int i = 0; i < oldRedirs.Length; i++)
            {
                if (oldRedirs[i] != null) UnityEngine.Object.DestroyImmediate(oldRedirs[i]);
            }
            block.blockColliders = new BoxCollider[0];
            block.onoffColliders = new Collider[0];
        }

        private static void ConfigureStabilityGizmo(GameObject rootObj, Block block)
        {
            StableComponent stable = rootObj.GetComponent<StableComponent>();
            if (stable == null)
            {
                stable = rootObj.AddComponent<StableComponent>();
            }
            GameObject gizmoObj = new GameObject("BeaconStableGizmo");
            gizmoObj.transform.SetParent(rootObj.transform, false);
            gizmoObj.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            GizmoBox gizmo = gizmoObj.AddComponent<GizmoBox>();
            gizmo.size = new Vector3(0.28f, 0.14f, 0.28f);

            stable.requireAll = true;
            stable.requiredHitCount = 1;
            stable.requiredGizmoColliders = new GizmoBox[] { gizmo };
            block.stableComponent = stable;
        }

        private static void BuildProceduralVisual(Transform parent, PlanarBeaconNode node)
        {
            GameObject visualRoot = new GameObject("VisualRoot");
            visualRoot.transform.SetParent(parent, false);

            Material darkMetal = CreateMaterial(new Color(0.18f, 0.22f, 0.28f), Color.black, 0.7f, 0.45f);
            Material trimGold = CreateMaterial(new Color(0.76f, 0.62f, 0.30f), new Color(0.12f, 0.08f, 0.02f), 0.8f, 0.6f);
            Material cyanGlow = CreateMaterial(new Color(0.18f, 0.86f, 1.0f), new Color(0.15f, 0.78f, 1.0f) * 1.4f, 0.2f, 0.9f);

            // Base pedestal
            CreatePart(PrimitiveType.Cube, "BaseLower", visualRoot.transform,
                new Vector3(0f, 0.08f, 0f), Vector3.zero, new Vector3(0.68f, 0.16f, 0.68f), darkMetal);
            CreatePart(PrimitiveType.Cylinder, "BaseUpper", visualRoot.transform,
                new Vector3(0f, 0.20f, 0f), Vector3.zero, new Vector3(0.46f, 0.06f, 0.46f), trimGold);

            // Central emitter pillar
            CreatePart(PrimitiveType.Cylinder, "EmitterColumn", visualRoot.transform,
                new Vector3(0f, 0.36f, 0f), Vector3.zero, new Vector3(0.20f, 0.16f, 0.20f), darkMetal);
            CreatePart(PrimitiveType.Cylinder, "EmitterCap", visualRoot.transform,
                new Vector3(0f, 0.52f, 0f), Vector3.zero, new Vector3(0.28f, 0.025f, 0.28f), cyanGlow);

            // 4 corner struts
            float offset = 0.24f;
            float[] sx = { -offset, offset, -offset, offset };
            float[] sz = { -offset, -offset, offset, offset };
            for (int i = 0; i < 4; i++)
            {
                Vector3 pos = new Vector3(sx[i], 0.36f, sz[i]);
                Vector3 rot = new Vector3(sz[i] > 0 ? -18f : 18f, 0f, sx[i] > 0 ? 18f : -18f);
                CreatePart(PrimitiveType.Cube, "Strut_" + i, visualRoot.transform,
                    pos, rot, new Vector3(0.06f, 0.40f, 0.06f), darkMetal);
            }

            // Hovering diamond crystal
            GameObject crystal = CreatePart(PrimitiveType.Cube, "Crystal", visualRoot.transform,
                new Vector3(0f, 0.90f, 0f), new Vector3(45f, 0f, 45f), new Vector3(0.22f, 0.22f, 0.22f), cyanGlow);
            node.CrystalTransform = crystal.transform;

            // Two tilted phase rings built from lightweight segmented hoops
            GameObject outerRing = new GameObject("OuterPhaseRing");
            outerRing.transform.SetParent(visualRoot.transform, false);
            outerRing.transform.localPosition = new Vector3(0f, 0.90f, 0f);
            outerRing.transform.localEulerAngles = new Vector3(22f, 0f, 15f);
            BuildRingSegments(outerRing.transform, 0.34f, 0.03f, 12, trimGold);
            node.OuterRingTransform = outerRing.transform;

            GameObject innerRing = new GameObject("InnerPhaseRing");
            innerRing.transform.SetParent(visualRoot.transform, false);
            innerRing.transform.localPosition = new Vector3(0f, 0.90f, 0f);
            innerRing.transform.localEulerAngles = new Vector3(-35f, 30f, -20f);
            BuildRingSegments(innerRing.transform, 0.24f, 0.022f, 10, cyanGlow);
            node.InnerRingTransform = innerRing.transform;
        }

        private static void BuildRingSegments(Transform ringParent, float radius, float thickness, int segments, Material mat)
        {
            float segLen = (2f * Mathf.PI * radius / segments) * 1.08f;
            for (int i = 0; i < segments; i++)
            {
                float angleRad = (2f * Mathf.PI * i) / segments;
                float angleDeg = angleRad * Mathf.Rad2Deg;
                Vector3 pos = new Vector3(Mathf.Cos(angleRad) * radius, 0f, Mathf.Sin(angleRad) * radius);
                Vector3 rot = new Vector3(0f, -angleDeg, 0f);
                CreatePart(PrimitiveType.Cube, "Seg_" + i, ringParent,
                    pos, rot, new Vector3(thickness, thickness, segLen), mat);
            }
        }

        private static GameObject CreatePart(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localEuler,
            Vector3 localScale,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                UnityEngine.Object.DestroyImmediate(col);
            }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.transform.localScale = localScale;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
            }
            return go;
        }

        private static Material CreateMaterial(Color baseColor, Color emissionColor, float metallic, float gloss)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            if (shader == null) shader = Shader.Find("Diffuse");
            if (shader == null) return null;

            Material mat = new Material(shader);
            mat.color = baseColor;
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", gloss);
            if (emissionColor.maxColorComponent > 0.001f && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionColor);
            }
            return mat;
        }

        private static Sprite CreateProceduralIcon()
        {
            const int size = 128;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[size * size];

            Color bgNavy = new Color(0.06f, 0.14f, 0.24f, 1f);
            Color bgRim = new Color(0.20f, 0.72f, 0.88f, 1f);
            Color goldRing = new Color(0.88f, 0.72f, 0.34f, 1f);
            Color cyanCore = new Color(0.28f, 0.94f, 1.0f, 1f);
            Color whiteHot = new Color(0.88f, 1f, 1f, 1f);

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = Color.clear;

                    if (dist <= 0.94f)
                    {
                        float grad = Mathf.Clamp01(1f - dist * 0.7f);
                        c = new Color(bgNavy.r * grad + 0.02f, bgNavy.g * grad + 0.05f, bgNavy.b * grad + 0.10f, 1f);
                        if (dist > 0.86f)
                        {
                            c = Color.Lerp(c, bgRim, 0.75f);
                        }
                    }

                    // Orbital ring (tilted ellipse)
                    float ex = dx * 0.92f + dy * 0.38f;
                    float ey = (-dx * 0.38f + dy * 0.92f) * 2.6f;
                    float ed = Mathf.Sqrt(ex * ex + ey * ey);
                    if (Mathf.Abs(ed - 0.62f) < 0.065f)
                    {
                        c = Color.Lerp(c, goldRing, 0.95f);
                    }

                    // Central glowing diamond crystal
                    float diamond = Mathf.Abs(dx) * 1.45f + Mathf.Abs(dy) * 0.95f;
                    if (diamond < 0.55f)
                    {
                        float core = Mathf.Clamp01(1f - diamond / 0.55f);
                        c = Color.Lerp(cyanCore, whiteHot, core * core * 0.8f);
                    }
                    else if (diamond < 0.72f)
                    {
                        float glow = Mathf.Clamp01(1f - (diamond - 0.55f) / 0.17f);
                        c = Color.Lerp(c, cyanCore, glow * 0.55f);
                    }

                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
