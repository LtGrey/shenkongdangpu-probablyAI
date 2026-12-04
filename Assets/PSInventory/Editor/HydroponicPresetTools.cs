using System.Collections.Generic;
using System.Text;
using PSInventory.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 水培预设的生成器 + 校验器。
    ///
    /// 为什么用工具生成而不是手建 SO 再一个个填：
    ///   · 一关要摆 1 台机器 + 5 个水槽 + 7 种种子 + 7 种产物 + 1 支探针，共 21 条，
    ///     手抄 itemId 抄错一条就是"那件东西静默消失"（BuildItem 查不到就返回 null）。
    ///   · 水量单位容易写错：WaterHelper 原版用 ml，我们用 µl，10000µl = 10ml。
    ///     工具里把每个数标清楚，且集中在一处，改一次全表生效。
    ///
    /// 生成后挂到 SampleScene 的 InventoryPanel 上 —— 不挂就等于没生效。
    /// </summary>
    public static class HydroponicPresetTools
    {
        // 2026-12-01 挪进 Resources：关卡表用 Resources.Load 按路径找配货单
        // （见 CargoScreen.ApplyLevelContent），放在 Data/ 下会 Load 成 null。
        // 因为是移动而不是重建，.meta 跟着走，guid 没变，老场景/预制体上的引用不会断。
        private const string Folder = "Assets/PSInventory/Resources/Hydroponics";
        private const string AssetName = "HydroponicPreset_Demo";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string CatalogPath = "Assets/PSInventory/Resources/" + ItemCatalogAsset.ResourceName + ".asset";

        // 演示关的初始水量：HydroDemo 场景1 的配方（10000µl 水 + 250µl 矿 → 健康 71% 熟）
        private const int DemoWaterUl = 10000;
        private const int DemoMineralUl = 250;
        private const int ContainerCapacityUl = 100000; // 100ml 量筒

        [MenuItem("Tools/PSInventory/水培/生成演示预设并挂到场景")]
        public static void Generate()
        {
            // 校验用的目录：资产在就用资产的，否则回落到种子表（和 ItemsBootstrap 一致）
            var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            IList<ItemDefinition> items = (catalog != null && catalog.items != null && catalog.items.Count > 0)
                ? (IList<ItemDefinition>)catalog.items
                : ItemCatalogSeed.Build();
            ItemDirectory.Load(items);

            var missing = new List<string>();
            var preset = ScriptableObject.CreateInstance<HydroponicPreset>();
            preset.presetName = "水培演示关";

            // ── 机器：1 台，开局就装好水和梦帽菇种子 ──
            Add(ref preset.machines, "hydroponic", 1, missing);

            // ── 水槽：满配 100ml 量筒，倒好水+矿。BuildReadyMachine 取第一条装进机器 ──
            var waterPlacement = new LevelPreset.ItemPlacement
            {
                itemId = "100ml_cylinder",
                count = 1,
                contents = new List<LiquidAmount>
                {
                    new LiquidAmount("water", DemoWaterUl),
                    new LiquidAmount("mineral", DemoMineralUl),
                },
            };
            if (ItemDirectory.Get("100ml_cylinder") == null) missing.Add("100ml_cylinder");
            preset.waterContainers.Add(waterPlacement);
            // 备用水源：750ml / 2L 各一瓶，玩家自己往量筒里倒
            Add(ref preset.waterContainers, "bottled_water", 1, missing);
            Add(ref preset.waterContainers, "large_bottled_water", 1, missing);

            // ── 种子：7 种各一份 ──
            string[] seeds = { "nutrifruit_seed", "kotton_seed", "dream_cap_seed", "coffee_bean",
                               "fillerweed_seed", "hydroreed_seed", "bloomberry_seed" };
            for (int i = 0; i < seeds.Length; i++) Add(ref preset.seeds, seeds[i], 1, missing);

            // ── 产物展示：7 种各一份，让玩家认色块 ──
            string[] produce = { "nutrifruit", "kotton_fiber", "dream_cap", "coffee_bean",
                                 "fillerweed", "hydroreed", "bloomberry" };
            for (int i = 0; i < produce.Length; i++) Add(ref preset.produceDisplay, produce[i], 1, missing);

            // ── 工具：水分检测器 ──
            Add(ref preset.tools, "analyzer", 1, missing);

            // ── 保存资产 ──
            EnsureFolder(Folder);
            string path = Folder + "/" + AssetName + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<HydroponicPreset>(path);
            if (existing != null)
            {
                // 覆盖已有资产但保留引用：删了重建会换 fileID，已经挂到场景上的引用会指向空的。
                Undo.RecordObject(existing, "重新生成水培预设");
                CopyInto(preset, existing);
                Object.DestroyImmediate(preset);
                preset = existing;
                EditorUtility.SetDirty(preset);
            }
            else
            {
                AssetDatabase.CreateAsset(preset, path);
            }
            AssetDatabase.SaveAssets();

            // ── 挂到场景 ──
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            InventoryPanel[] panels = Object.FindObjectsByType<InventoryPanel>(FindObjectsSortMode.None);
            int hooked = 0;
            for (int i = 0; i < panels.Length; i++)
            {
                Undo.RecordObject(panels[i], "挂水培预设");
                panels[i].hydroponicPreset = preset;
                panels[i].levelPreset = null; // 二选一：避免主货舱被两套逻辑各灌一遍
                EditorUtility.SetDirty(panels[i]);
                hooked++;
            }
            if (hooked > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }

            Selection.activeObject = preset;
            EditorGUIUtility.PingObject(preset);

            var sb = new StringBuilder();
            sb.Append("[水培] 已生成 ").Append(path).Append("\n");
            sb.Append("  ").Append(Count(preset.machines)).Append(" 台机器 / ")
              .Append(Count(preset.waterContainers)).Append(" 个水槽 / ")
              .Append(Count(preset.seeds)).Append(" 种种子 / ")
              .Append(Count(preset.produceDisplay)).Append(" 种产物 / ")
              .Append(Count(preset.tools)).Append(" 件工具\n");
            sb.Append("  初始水质: 水 ").Append(DemoWaterUl).Append("µl + 矿 ").Append(DemoMineralUl)
              .Append("µl（容量 ").Append(ContainerCapacityUl).Append("µl）\n");
            sb.Append("  已挂到 ").Append(hooked).Append(" 个 InventoryPanel");
            if (hooked == 0) sb.Append(" —— 没找到，请手动把资产拖进场景的 InventoryPanel");

            if (missing.Count > 0)
            {
                sb.Append("\n[警告] 以下 id 在物品表里查不到，运行时会静默少一件：");
                for (int i = 0; i < missing.Count; i++) sb.Append("\n  · ").Append(missing[i]);
                Debug.LogWarning(sb.ToString(), preset);
            }
            else
            {
                Debug.Log(sb.ToString(), preset);
            }
        }

        [MenuItem("Tools/PSInventory/水培/校验当前预设")]
        public static void Validate()
        {
            var preset = Selection.activeObject as HydroponicPreset;
            if (preset == null)
            {
                EditorUtility.DisplayDialog("先选预设", "在 Project 里选中一个 HydroponicPreset 资产再点这里。", "好");
                return;
            }

            var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            if (catalog != null && catalog.items != null && catalog.items.Count > 0)
                ItemDirectory.Load(catalog.items);
            else
                ItemDirectory.Load(ItemCatalogSeed.Build());

            var issues = new List<string>();
            var seen = new HashSet<string>();
            foreach (var p in preset.AllPlacements())
            {
                if (string.IsNullOrEmpty(p.itemId)) { issues.Add("有条目 itemId 为空"); continue; }
                if (ItemDirectory.Get(p.itemId) == null) issues.Add("查不到物品 id: " + p.itemId);
                if (!seen.Add(p.itemId)) issues.Add("重复摆放: " + p.itemId + "（会堆成一摞，注意 count）");
                for (int i = 0; i < (p.contents != null ? p.contents.Count : 0); i++)
                {
                    var a = p.contents[i];
                    if (a == null || string.IsNullOrEmpty(a.id)) { issues.Add(p.itemId + " 有空液体条目"); continue; }
                    if (LiquidDirectory.Get(a.id) == null) issues.Add(p.itemId + " 装了查不到的液体: " + a.id);
                    if (a.microLiters < 0) issues.Add(p.itemId + " 的 " + a.id + " 是负量");
                }
            }

            if (issues.Count == 0)
                Debug.Log("[水培] 预设校验通过：" + preset.presetName, preset);
            else
            {
                var sb = new StringBuilder("[水培] 预设校验 " + issues.Count + " 条问题：");
                for (int i = 0; i < issues.Count; i++) sb.Append("\n  · ").Append(issues[i]);
                Debug.LogWarning(sb.ToString(), preset);
            }
        }

        // ── 小工具 ──

        private static void Add(ref List<LevelPreset.ItemPlacement> list, string id, int count, List<string> missing)
        {
            if (ItemDirectory.Get(id) == null) missing.Add(id);
            list.Add(new LevelPreset.ItemPlacement { itemId = id, count = count });
        }

        private static int Count(List<LevelPreset.ItemPlacement> list) { return list != null ? list.Count : 0; }

        private static void CopyInto(HydroponicPreset src, HydroponicPreset dst)
        {
            dst.presetName = src.presetName;
            dst.machines = src.machines;
            dst.waterContainers = src.waterContainers;
            dst.seeds = src.seeds;
            dst.produceDisplay = src.produceDisplay;
            dst.tools = src.tools;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            string leaf = path.Substring(slash + 1);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
