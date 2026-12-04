using System.Collections.Generic;
using System.Text;
using PSInventory.Core;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 关卡预设的两个工具：从现有 Prefab 生成、校验。
    ///
    /// 「生成」存在的理由很实际：迁移那天，一个货舱里有十几条 id 躺在 prefab 里，
    /// 手抄进 SO 会抄错、且抄错了没人拦。让它自己数一遍，每个 id 照搬成一条记录
    /// —— 没有堆叠，一件就是一条。
    ///
    /// 「校验」是这套东西真正的价值所在：原来拼错一个 id 是静默的
    /// （<c>if (def == null) continue;</c>），现在能在编辑器里变成红字。
    /// </summary>
    public static class LevelPresetTools
    {
        // 必须放在 Resources 下：关卡表只存路径字符串，运行时靠 Resources.Load 拿
        // （见 CargoScreen.ApplyLevelContent）。放 Data/ 下的话，工具生成得很成功，
        // 进游戏却是空货舱 —— 而且不报错，只是 Load 返回 null。
        private const string Folder = "Assets/PSInventory/Resources/Levels";

        /// <summary>和 ItemCatalogTools 里那份是同一个路径；那边是 private，这里照抄一份，不为一根字符串建公共类。</summary>
        private const string CatalogPath = "Assets/PSInventory/Resources/" + ItemCatalogAsset.ResourceName + ".asset";

        // ─────────── 生成 ───────────

        [MenuItem("Tools/PSInventory/关卡/从选中 Prefab 生成预设")]
        private static void CreateFromSelection()
        {
            var go = Selection.activeObject as GameObject;
            if (go == null)
            {
                EditorUtility.DisplayDialog("先选一个对象",
                    "在 Hierarchy 或 Project 里选中挂着 InventoryWindow 的 Prefab / 节点，再点这个菜单。", "好");
                return;
            }

            InventoryWindow[] windows = go.GetComponentsInChildren<InventoryWindow>(true);
            if (windows == null || windows.Length == 0)
            {
                EditorUtility.DisplayDialog("没找到窗口",
                    "\"" + go.name + "\" 下面一个 InventoryWindow 都没有。", "好");
                return;
            }

            // 物品表得从"运行时真正会用的那张表"里读，否则校验出来的 id 跟游戏里不是一套。
            // 资产在就用资产，不在就用种子表 —— 和 ItemsBootstrap 的选择顺序一致。
            var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            IList<ItemDefinition> items = (catalog != null && catalog.items != null && catalog.items.Count > 0)
                ? (IList<ItemDefinition>)catalog.items
                : ItemCatalogSeed.Build();

            var byId = new Dictionary<string, ItemDefinition>();
            for (int i = 0; i < items.Count; i++)
            {
                ItemDefinition def = items[i];
                if (def != null && !string.IsNullOrEmpty(def.id)) byId[def.id] = def;
            }

            var preset = ScriptableObject.CreateInstance<LevelPreset>();
            preset.levelName = go.name;

            var byContainer = new Dictionary<string, LevelPreset.ContainerSetup>();
            var missing = new List<string>();
            var merged = new List<string>();
            int total = 0;

            for (int i = 0; i < windows.Length; i++)
            {
                InventoryWindow w = windows[i];
                if (w == null) continue;

                // 没填 containerId 的按默认名走 —— 和 InventoryWindow 上的默认值一致。
                string id = string.IsNullOrEmpty(w.containerId) ? "cargo" : w.containerId;

                LevelPreset.ContainerSetup setup;
                if (!byContainer.TryGetValue(id, out setup))
                {
                    setup = new LevelPreset.ContainerSetup { containerId = id };
                    byContainer.Add(id, setup);
                    preset.containers.Add(setup);
                }
                else if (w.initialItems != null && w.initialItems.Length > 0)
                {
                    // 两扇窗撞了同一个 id。合并进一组的话，运行时两边会各灌一份 ——
                    // 不一定是玩家想要的，所以先说出来。
                    merged.Add(w.name + " → \"" + id + "\"");
                }

                if (w.initialItems == null) continue;

                for (int j = 0; j < w.initialItems.Length; j++)
                {
                    string itemId = w.initialItems[j];

                    ItemDefinition def;
                    if (string.IsNullOrEmpty(itemId) || !byId.TryGetValue(itemId, out def))
                    {
                        missing.Add(w.name + " → \"" + itemId + "\"");
                        continue;
                    }

                    // 旧 prefab 的 string[] 里每个 id 就是一件 —— 没有堆叠，一条一条照搬。
                    setup.items.Add(new LevelPreset.ItemPlacement { itemId = itemId, count = 1 });
                    total++;
                }
            }

            EnsureFolder(Folder);

            string fileName = "LevelPreset_" + Sanitize(go.name) + ".asset";
            string path = Folder + "/" + fileName;

            var existing = AssetDatabase.LoadAssetAtPath<LevelPreset>(path);
            if (existing != null)
            {
                if (!EditorUtility.DisplayDialog("预设已存在",
                        path + " 已经存在。\n\n覆盖 = 用现在这份 Prefab 重新生成（你在 SO 里手改过的会丢）。",
                        "覆盖", "取消"))
                {
                    Object.DestroyImmediate(preset);
                    return;
                }

                // 真覆盖：把刚生成的内容灌进已有资产，而不是删文件重建 ——
                // 删了重建会换引用，已经挂在总装上的那个引用就指向一个没了的东西。
                Undo.RecordObject(existing, "重新生成关卡预设");
                existing.levelName = preset.levelName;
                existing.containers = preset.containers;
                EditorUtility.SetDirty(existing);

                Object.DestroyImmediate(preset);
                preset = existing;
            }
            else
            {
                AssetDatabase.CreateAsset(preset, path);
            }

            AssetDatabase.SaveAssets();

            // 顺手挂到总装上 —— 不挂这一步就等于没生效，用户还得自己找。
            var panel = go.GetComponentInChildren<InventoryPanel>(true);
            if (panel != null)
            {
                Undo.RecordObject(panel, "挂关卡预设");
                panel.levelPreset = preset;
                EditorUtility.SetDirty(panel);
                AssetDatabase.SaveAssets();
            }
            else
            {
                Debug.LogWarning("[PSInventory] \"" + go.name + "\" 下面没有 InventoryPanel，预设没自动挂上。");
            }

            Selection.activeObject = preset;
            EditorGUIUtility.PingObject(preset);

            var sb = new StringBuilder();
            sb.Append("[PSInventory] 已生成 ").Append(path)
              .Append("：").Append(preset.containers.Count).Append(" 个容器，")
              .Append(total).Append(" 条摆放。");
            if (panel != null) sb.Append(" 已挂到 \"").Append(panel.name).Append("\" 的关卡内容上。");

            if (missing.Count > 0)
            {
                sb.Append("\n有 ").Append(missing.Count).Append(" 条 id 在物品表里查不到，没搬过来：");
                for (int i = 0; i < missing.Count; i++) sb.Append("\n  · ").Append(missing[i]);
                Debug.LogWarning(sb.ToString(), preset);
            }
            else
            {
                Debug.Log(sb.ToString(), preset);
            }

            if (merged.Count > 0)
            {
                var msb = new StringBuilder("[PSInventory] 下面这些窗口撞了同一个 containerId，已合并成一组（运行时两边各灌一份）：");
                for (int i = 0; i < merged.Count; i++) msb.Append("\n  · ").Append(merged[i]);
                Debug.LogWarning(msb.ToString(), preset);
            }
        }

        // ─────────── 校验 ───────────

        [MenuItem("Tools/PSInventory/关卡/校验预设")]
        private static void ValidateSelected()
        {
            LevelPreset preset = ResolveSelection();
            if (preset == null)
            {
                EditorUtility.DisplayDialog("先选一份预设",
                    "选中一个 LevelPreset 资产（或者挂着 InventoryPanel 的 Prefab），再点这个菜单。", "好");
                return;
            }

            // 校验器读的是全局目录。编辑器里那份可能是种子表兜底来的，
            // 和运行时真正加载的资产不是一回事 —— 先对齐，否则校验的是另一个世界。
            var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            if (catalog != null && catalog.items != null && catalog.items.Count > 0)
            {
                ItemDirectory.Load(catalog.items);
            }

            List<CatalogValidator.Issue> issues = LevelPresetValidator.Validate(preset);

            if (issues.Count == 0)
            {
                Debug.Log("[PSInventory] 预设校验通过：" + preset.levelName + "（" + preset.containers.Count + " 个容器）。", preset);
                return;
            }

            string report = CatalogValidator.Report(issues);

            bool hasError = false;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].isError) { hasError = true; break; }
            }

            if (hasError) Debug.LogError("[PSInventory] 预设校验：" + preset.levelName + "\n" + report, preset);
            else Debug.LogWarning("[PSInventory] 预设校验：" + preset.levelName + "\n" + report, preset);
        }

        private static LevelPreset ResolveSelection()
        {
            var preset = Selection.activeObject as LevelPreset;
            if (preset != null) return preset;

            var go = Selection.activeObject as GameObject;
            if (go == null) return null;

            var panel = go.GetComponentInChildren<InventoryPanel>(true);
            return panel != null ? panel.levelPreset : null;
        }

        // ─────────── 小工具 ───────────

        /// <summary>文件名里不能带 Unity 不认的字符（Prefab 名偶尔会带空格和括号）。</summary>
        private static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Level";

            char[] bad = { '/', '\\', ':', '*', '?', '"', '<', '>', '|', ' ' };
            var chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                for (int j = 0; j < bad.Length; j++)
                {
                    if (chars[i] == bad[j]) { chars[i] = '_'; break; }
                }
            }
            return new string(chars);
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
