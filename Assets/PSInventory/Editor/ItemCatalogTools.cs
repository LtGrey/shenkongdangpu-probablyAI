using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    // 这条 using 故意写在命名空间里面，不是文件顶上。
    //
    // 工程里有两个同名 GridShape：Core 里这个，和 Assets/Scripts/Inventory 那份
    // 挂在全局命名空间的旧版。名字查找时，全局命名空间的类型排在文件顶部的
    // using 前面 —— 写在顶上，下面的 GridShape 会解析成旧版（CS0029）。
    // 写在命名空间里，这一层先命中 PSInventory.Core，才拿到对的那个。
    // 顺带说一句：用 using 别名绕不行，会和全局同名类型撞（CS0576）。
    using PSInventory.Core;

    /// <summary>
    /// 物品表的几个工具：生成资产、补充缺失、校验、绑定贴图。
    ///
    /// 生成 vs 补充的分工：<b>加物品走「补充」</b>，只有第一次建表或者表被搞坏了才「生成」。
    /// 前者只 append 缺的 id，后者整表覆盖 —— 覆盖会把 Inspector 里手填的文案冲掉。
    ///
    /// 校验这件事比架构本身更重要。原版最痛的不是硬编码，是"写错了没人拦"：
    /// 本地化 key 写错到运行时才 LogError，id 重复只 LogWarning 然后静默忽略，
    /// 形状和图不符要跑起来才看得出来。这里把能静态查的全查掉。
    /// </summary>
    public static class ItemCatalogTools
    {
        private const string CatalogPath = "Assets/PSInventory/Resources/" + ItemCatalogAsset.ResourceName + ".asset";

        // ─────────── 生成 ───────────

        [MenuItem("Tools/PSInventory/物品/生成目录资产")]
        private static void CreateCatalog()
        {
            var existing = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);

            if (existing != null)
            {
                bool overwrite = EditorUtility.DisplayDialog(
                    "物品目录已存在",
                    "已经有 " + CatalogPath + "\n\n" +
                    "覆盖 = 用代码里的种子数据重写（你手填的内容会丢）。\n" +
                    "取消 = 什么都不做。",
                    "覆盖", "取消");
                if (!overwrite) return;

                Undo.RecordObject(existing, "重新填充物品目录");
                existing.items = ItemCatalogSeed.Build();
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssets();
                Selection.activeObject = existing;
                Debug.Log("[PSInventory] 已用种子数据覆盖 " + CatalogPath + "（" + existing.items.Count + " 条）。");
                return;
            }

            EnsureFolder("Assets/PSInventory/Resources");

            var asset = ScriptableObject.CreateInstance<ItemCatalogAsset>();
            asset.items = ItemCatalogSeed.Build();
            AssetDatabase.CreateAsset(asset, CatalogPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
            Debug.Log("[PSInventory] 已生成 " + CatalogPath + "（" + asset.items.Count + " 条）。" +
                      "现在从 Inspector 里改，这个文件不用再动了。");
        }

        // ─────────── 补充 ───────────

        /// <summary>
        /// 把种子里有、资产里没有的那几条补进去。<b>已有的条目一个字都不动</b>。
        ///
        /// 为什么需要它而不是直接"生成目录资产"：
        /// 那个菜单是<b>整表覆盖</b>，会把 Inspector 里手填的 flavorText、拖好的 sprite、
        /// 调过的 tint 全冲掉 —— 加两件新物品的代价是重做整张表，于是没人愿意加新物品。
        /// （sprite 还算能靠「绑定贴图」按 spriteName 找回来，手写文案找不回来。）
        ///
        /// 这里按 id 做差集，只 append。去重按 id 而不是按名字：名字会改，id 不会。
        /// </summary>
        [MenuItem("Tools/PSInventory/物品/补充缺失物品")]
        private static void MergeMissingItems()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            if (asset == null)
            {
                EditorUtility.DisplayDialog("没有物品目录",
                    "还没建 " + CatalogPath + "。\n先点「生成目录资产」。", "好");
                return;
            }

            List<ItemDefinition> seed = ItemCatalogSeed.Build();

            var existingIds = new HashSet<string>();
            for (int i = 0; i < asset.items.Count; i++)
            {
                if (asset.items[i] != null && !string.IsNullOrEmpty(asset.items[i].id))
                    existingIds.Add(asset.items[i].id);
            }

            var added = new List<string>();
            Undo.RecordObject(asset, "补充缺失物品");

            for (int i = 0; i < seed.Count; i++)
            {
                ItemDefinition def = seed[i];
                if (def == null || string.IsNullOrEmpty(def.id)) continue;
                if (existingIds.Contains(def.id)) continue;

                asset.items.Add(def);
                existingIds.Add(def.id);
                added.Add(def.id);
            }

            if (added.Count == 0)
            {
                Debug.Log("[PSInventory] 没有缺失的物品，表还是 " + asset.items.Count + " 条。");
                return;
            }

            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Selection.activeObject = asset;

            var sb = new StringBuilder();
            sb.Append("[PSInventory] 补进 ").Append(added.Count).Append(" 条（现在共 ")
              .Append(asset.items.Count).Append(" 条）：");
            for (int i = 0; i < added.Count; i++) sb.Append(' ').Append(added[i]);
            Debug.Log(sb.ToString());

            // 补完条目立刻绑图，省得再点一次「绑定贴图」。
            // 这一步是幂等的：spriteName 空着 / 图还没画的条目只会进 warning 列表，不会写坏什么。
            BindSprites();
        }

        // ─────────── 校验 ───────────

        [MenuItem("Tools/PSInventory/物品/校验目录")]
        private static void ValidateCatalog()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            string source;
            IList<ItemDefinition> items;

            if (asset != null)
            {
                source = CatalogPath;
                items = asset.items;
            }
            else
            {
                source = "代码里的种子数据（" + CatalogPath + " 还没建）";
                items = ItemCatalogSeed.Build();
            }

            if (items == null || items.Count == 0)
            {
                Debug.LogWarning("[PSInventory] 物品表是空的：" + source);
                return;
            }

            // 检查项全在 CatalogValidator 里，这里只管选数据源和把结果打到 Console。
            // 不在这里另写一份 —— 两份必然会漂移，漂移之后运行时拦住的问题编辑器放过去、
            // 编辑器拦住的问题运行时看不见，等于两个都不可信。
            List<CatalogValidator.Issue> issues = CatalogValidator.Validate(items);
            AppendSpriteShapeIssues(items, issues);
            if (asset != null) AppendSeedDriftIssues(items, issues);

            if (issues.Count == 0)
            {
                Debug.Log("[PSInventory] 物品表校验通过：" + source + "，共 " + items.Count + " 条。");
                return;
            }

            var sb = new StringBuilder();
            sb.Append("[PSInventory] 物品表校验：").Append(source)
              .Append("，共 ").Append(items.Count).Append(" 条，")
              .Append(issues.Count).Append(" 个问题\n");
            for (int i = 0; i < issues.Count; i++)
            {
                sb.Append("  · ").Append(issues[i]).Append('\n');
            }

            bool hasError = false;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].isError) { hasError = true; break; }
            }

            // 有错误就红，全是提示就黄 —— 红色日志会打断"是否进入 Play"的流程，别滥用。
            if (asset != null)
            {
                if (hasError) Debug.LogError(sb.ToString(), asset);
                else Debug.LogWarning(sb.ToString(), asset);
            }
            else
            {
                if (hasError) Debug.LogError(sb.ToString());
                else Debug.LogWarning(sb.ToString());
            }
        }

        /// <summary>
        /// 贴图像素和形状对不上就报错。
        ///
        /// 形状管的是"占几格"，贴图管的是"画多大"——两者一旦不同，物品会顶出格子、
        /// 或者缩在格子角落。净水器就踩过这个坑：贴图是 48×64（3 格宽 4 格高），
        /// 形状却只写了 3×2，机器上下各露出一截。
        ///
        /// 这条查不到 <see cref="CatalogValidator"/> 里，因为那边的规矩是不碰贴图
        /// （纯数据、连资源都不加载）。编辑器这边能拿到 sprite，补在这里最合适。
        /// </summary>
        private static void AppendSpriteShapeIssues(IList<ItemDefinition> items,
                                                    List<CatalogValidator.Issue> issues)
        {
            int cell = UISettingsAsset.CellSize;

            for (int i = 0; i < items.Count; i++)
            {
                ItemDefinition def = items[i];
                if (def == null || def.sprite == null) continue;   // 没绑图的不查，「绑定贴图」管那一头

                GridShape shape = def.Shape;
                int wantW = shape.width * cell;
                int wantH = shape.height * cell;
                int haveW = Mathf.RoundToInt(def.sprite.rect.width);
                int haveH = Mathf.RoundToInt(def.sprite.rect.height);

                if (wantW == haveW && wantH == haveH) continue;

                issues.Add(new CatalogValidator.Issue(def.id,
                    "贴图 " + haveW + "×" + haveH + " 和形状 " + shape.width + "×" + shape.height +
                    "（" + wantW + "×" + wantH + "）对不上，物品会顶出格子或缩在角落。", true));
            }
        }

        /// <summary>
        /// 资产里的形状和代码种子对不上就提示。
        ///
        /// 为什么值得单查一条：<see cref="ItemsBootstrap.LoadItems"/> 里资产一旦存在就<b>完全不读种子</b>，
        /// 所以「改了种子的形状、忘了重建资产」在编辑器里一点动静都没有，只有进游戏才发现格子还是老样子。
        /// 净水器就是这么漏的：种子已经是 3×4，资产还停在 3×2。
        ///
        /// 报 warning 不报 error：形状在 Inspector 里手改也是合法操作，那种情况下两者本来就该不同，
        /// 判成错误等于逼人去点「生成目录资产」，反而把手改的内容整表冲掉。
        /// </summary>
        private static void AppendSeedDriftIssues(IList<ItemDefinition> items,
                                                  List<CatalogValidator.Issue> issues)
        {
            List<ItemDefinition> seed = ItemCatalogSeed.Build();
            var seedShapes = new Dictionary<string, string>();
            for (int i = 0; i < seed.Count; i++)
            {
                ItemDefinition s = seed[i];
                if (s == null || string.IsNullOrEmpty(s.id)) continue;
                seedShapes[s.id] = JoinRows(s.shapeRows);
            }

            for (int i = 0; i < items.Count; i++)
            {
                ItemDefinition def = items[i];
                if (def == null || string.IsNullOrEmpty(def.id)) continue;

                string want;
                if (!seedShapes.TryGetValue(def.id, out want)) continue;   // 只比对两边都有的条目

                string have = JoinRows(def.shapeRows);
                if (have == want) continue;

                issues.Add(new CatalogValidator.Issue(def.id,
                    "资产形状（" + have + "）和代码种子（" + want + "）不一致。资产存在时运行时只读资产，" +
                    "改了种子不重建资产等于没改；如果这是你在 Inspector 里手改的，这条忽略即可。", false));
            }
        }

        private static string JoinRows(string[] rows)
        {
            return rows == null || rows.Length == 0 ? "(空)" : string.Join("/", rows);
        }

        // ─────────── 绑定贴图 ───────────
        /// <summary>
        /// 把 def.spriteName 指向的图，实打实绑进 def.sprite（对象引用）。
        ///
        /// 为什么要绑：运行时按名字找图靠的是 Resources 和 AssetDatabase，
        /// 而 AssetDatabase 打包后不存在。绑成对象引用之后，打包时 Unity 会把图一起带上，
        /// 不依赖任何路径 —— 这是 ScriptableObject 相对 JSON 的核心优势。
        ///
        /// 已经拖过的（sprite != null）不会被覆盖，手填的优先。
        /// </summary>
        [MenuItem("Tools/PSInventory/物品/绑定贴图")]
        private static void BindSprites()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            if (asset == null)
            {
                EditorUtility.DisplayDialog("没有物品目录",
                    "还没建 " + CatalogPath + "。\n先点「生成目录资产」。", "好");
                return;
            }

            // 换过图之后旧缓存会指向老对象
            RenderHandler.ClearSpriteCache();

            // 必须在改之前记录，否则撤销回不去
            Undo.RecordObject(asset, "绑定物品贴图");

            var missing = new List<string>();
            int alreadySet = 0;
            int bindable = 0;

            for (int i = 0; i < asset.items.Count; i++)
            {
                ItemDefinition def = asset.items[i];
                if (def == null) continue;

                if (def.sprite != null)
                {
                    alreadySet++;
                    continue;
                }

                if (string.IsNullOrEmpty(def.spriteName))
                {
                    missing.Add((string.IsNullOrEmpty(def.id) ? "第 " + (i + 1) + " 条" : def.id) + "：spriteName 是空的");
                    continue;
                }

                Sprite sprite = RenderHandler.TryLoadSprite(def.spriteName);
                if (sprite == null)
                {
                    missing.Add(def.id + "：找不到 " + def.spriteName);
                    continue;
                }

                bindable++;
                def.sprite = sprite;
            }

            if (bindable > 0)
            {
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssets();
            }

            Debug.Log("[PSInventory] 贴图绑定：" + bindable + " 件新绑定，" + alreadySet + " 件已有（跳过），" +
                      missing.Count + " 件没找到。" + (bindable > 0 ? " 记得 Ctrl+S 存一下。" : ""));

            for (int i = 0; i < missing.Count; i++) Debug.LogWarning("[PSInventory] " + missing[i], asset);
        }

        // ─────────── 清表 ───────────

        [MenuItem("Tools/PSInventory/物品/清空物品表")]
        private static void ClearCatalog()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            if (asset == null)
            {
                EditorUtility.DisplayDialog("没有物品目录", "还没建 " + CatalogPath + "。", "好");
                return;
            }

            if (!EditorUtility.DisplayDialog(
                    "清空物品表",
                    "把 " + asset.items.Count + " 条定义全部移除？\n" +
                    "（资产文件还在，只是变成空表。）",
                    "清空", "取消")) return;

            Undo.RecordObject(asset, "清空物品表");
            asset.items.Clear();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Debug.Log("[PSInventory] 物品表已清空：" + CatalogPath);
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
