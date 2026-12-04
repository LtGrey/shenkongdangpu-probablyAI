#if UNITY_EDITOR
using PSInventory.Core;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 物品目录资产的<b>自动落地</b>。
    ///
    /// 为什么需要它：整套物品数据平时走的是"代码种子"这条兜底路（<see cref="ItemCatalogSeed.Build"/>），
    /// 不建资产也能玩 —— 但那样 <c>ItemDefinition.sprite</c> 永远是 null，图标全靠运行时
    /// <c>RenderHandler.TryLoadSprite</c> 按文件名去 AssetDatabase 里找。
    /// 那条路<b>打包后就不存在了</b>（AssetDatabase 是编辑器专属），出包会一片色块。
    /// 建资产 + 绑对象引用，图才会被 Unity 当作依赖一起打进包里。
    ///
    /// 为什么是"自动"而不是让用户点菜单：资产只能由 Unity 自己的序列化器写。
    /// 手写 .asset 的 YAML 里，<c>traits</c> 是 <c>[SerializeReference]</c> 多态列表，
    /// 要手填每个 trait 的 <c>rid</c> / <c>type{class,ns,asm}</c> 和全部字段 ——
    /// 少写一个字段不会报错，只会静默变成默认值。几百条定义这么写一遍，
    /// 出错的概率远高于收益。所以交给 Unity 写，我们只负责在它编译完之后推一把。
    ///
    /// <b>只建一次，绝不覆盖</b>：资产一旦存在，这里就永久闭嘴 ——
    /// 用户在 Inspector 里手改过的文本、调过的数值不能被一次重编译抹掉。
    /// 要重建请走菜单 `Tools/PSInventory/物品/生成目录资产`（那里会弹确认框）。
    /// </summary>
    [InitializeOnLoad]
    public static class ItemCatalogAutoBuild
    {
        private const string CatalogPath = "Assets/PSInventory/Resources/" + ItemCatalogAsset.ResourceName + ".asset";

        /// <summary>记一笔"自动建过了"。资产被删掉之后也不该再自动冒出来 —— 那是用户的决定。</summary>
        private const string DoneKey = "PSInventory.ItemCatalog.AutoBuilt.v1";

        static ItemCatalogAutoBuild()
        {
            // 构造器跑在编译刚结束、AssetDatabase 可能还在导入的时候。
            // delayCall 推到这一帧的编辑器循环末尾，等它闲下来再动手。
            EditorApplication.delayCall += Tick;
        }

        private static void Tick()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                // 还在编译/导入，再等一轮。别在这里直接放弃 —— 第一次打开工程时
                // 编译和导入会连着来好几轮，放弃了就永远建不出来。
                EditorApplication.delayCall += Tick;
                return;
            }

            if (EditorPrefs.GetBool(DoneKey, false))
            {
                // 已经跑过一轮了。但资产可能是"建出来但 sprite 没写盘"的坏状态 ——
                // 第一次自动建的那版就踩过：CreateAsset 之后没 SetDirty，
                // SaveAssets 只保存被标脏的对象，于是 38 条绑定全丢，文件里全是 fileID: 0。
                // 所以这里补一次体检：只补"全没绑"的情况，一条都不许覆盖。
                var existing = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
                if (existing != null && NeedsSpriteBinding(existing))
                {
                    int fixedCount = BindSprites(existing);
                    EditorUtility.SetDirty(existing);
                    AssetDatabase.SaveAssets();
                    Debug.Log("[PSInventory] 物品表里一条贴图都没绑，已自动补绑 " + fixedCount + " 条。");
                }
                return;
            }

            if (AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath) != null)
            {
                // 已经有人建过了（可能是手动点的菜单），记一笔免得以后重复检查。
                EditorPrefs.SetBool(DoneKey, true);
                return;
            }

            BuildOnce();
        }

        /// <summary>
        /// 表里一条 sprite 都没绑就返回 true。
        ///
        /// 判据是"全都为空"而不是"有空项"：正常状态本来就允许有 5 件没图（spriteName 是空的），
        /// 那不该触发补绑。只有"一个都没绑上"才说明整批写盘失败了。
        /// </summary>
        private static bool NeedsSpriteBinding(ItemCatalogAsset asset)
        {
            if (asset == null || asset.items == null || asset.items.Count == 0) return false;

            for (int i = 0; i < asset.items.Count; i++)
            {
                ItemDefinition def = asset.items[i];
                if (def != null && def.sprite != null) return false;
            }
            return true;
        }

        private static void BuildOnce()
        {
            EditorPrefs.SetBool(DoneKey, true);

            EnsureFolder("Assets/PSInventory/Resources");

            var asset = ScriptableObject.CreateInstance<ItemCatalogAsset>();
            asset.items = ItemCatalogSeed.Build();

            AssetDatabase.CreateAsset(asset, CatalogPath);
            AssetDatabase.SaveAssets();

            int bound = BindSprites(asset);

            // 这一句不能省。CreateAsset 只是把对象和文件关联起来，
            // 之后往字段里写东西必须标脏，SaveAssets 才会真的落盘 ——
            // 第一次自动建时漏了这行，38 条贴图引用全部写丢，文件里一片 fileID: 0。
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[PSInventory] 已自动生成 " + CatalogPath + "（" + asset.items.Count + " 条，" +
                      bound + " 条绑上了贴图）。" +
                      "以后这张表就是权威数据，改内容请在 Inspector 里改，别再改 ItemCatalogSeed —— " +
                      "种子只在没有资产时才会被用到。");
        }

        /// <summary>
        /// 把 spriteName 指的图绑成对象引用。返回绑上的条数。
        ///
        /// 只绑 <c>sprite == null</c> 的：手拖过图的优先，自动流程不许覆盖人的决定。
        /// </summary>
        private static int BindSprites(ItemCatalogAsset asset)
        {
            if (asset == null || asset.items == null) return 0;

            RenderHandler.ClearSpriteCache();

            int bound = 0;
            var missing = new System.Collections.Generic.List<string>();

            for (int i = 0; i < asset.items.Count; i++)
            {
                ItemDefinition def = asset.items[i];
                if (def == null || def.sprite != null) continue;

                if (string.IsNullOrEmpty(def.spriteName))
                {
                    missing.Add((string.IsNullOrEmpty(def.id) ? "第 " + (i + 1) + " 条" : def.id) + "：spriteName 是空的");
                    continue;
                }

                Sprite sprite = RenderHandler.TryLoadSprite(def.spriteName, warn: false);
                if (sprite == null)
                {
                    missing.Add(def.id + "：找不到 " + def.spriteName);
                    continue;
                }

                def.sprite = sprite;
                bound++;
            }

            // 缺图的逐条列出来。这里<b>不报警告</b>—— 缺图是"美术还没画"，
            // 不是错误；真正的判据是 CatalogValidator 那套（它会区分错误和提示）。
            if (missing.Count > 0)
            {
                Debug.LogWarning("[PSInventory] 有 " + missing.Count + " 条物品没能绑定贴图（会渲染成色块）：\n  " +
                                 string.Join("\n  ", missing.ToArray()));
            }

            return bound;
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

        // ─────────── 一键重建（手动） ───────────

        /// <summary>
        /// 重建整张表并绑图。和"生成目录资产"的区别：这个不弹确认框、还会顺手绑图，
        /// 适合"改了 ItemCatalogSeed 之后整表重刷"。
        /// </summary>
        [MenuItem("Tools/PSInventory/物品/重建并绑定贴图", priority = 1)]
        private static void RebuildAndBind()
        {
            if (!EditorUtility.DisplayDialog(
                    "重建物品表",
                    "会用代码种子整表覆盖 " + CatalogPath + "\n\n" +
                    "在 Inspector 里手改过的文本/数值会丢。\n" +
                    "如果只是想绑图，用「绑定贴图」那个菜单。",
                    "覆盖并重建", "取消")) return;

            var existing = AssetDatabase.LoadAssetAtPath<ItemCatalogAsset>(CatalogPath);
            if (existing == null)
            {
                BuildOnce();
                return;
            }

            Undo.RecordObject(existing, "重建物品表");
            existing.items = ItemCatalogSeed.Build();
            int bound = BindSprites(existing);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();

            Selection.activeObject = existing;
            Debug.Log("[PSInventory] 已重建 " + CatalogPath + "（" + existing.items.Count + " 条，" +
                      bound + " 条绑上了贴图）。");
        }

        /// <summary>
        /// 让自动流程重新跑一次。资产被删掉之后，用户想让它再自动建，用这个。
        /// </summary>
        [MenuItem("Tools/PSInventory/物品/下次编译时自动建表", priority = 2)]
        private static void ResetAutoBuildFlag()
        {
            EditorPrefs.DeleteKey(DoneKey);
            Debug.Log("[PSInventory] 已清除「自动建表」标记。下次脚本重编译时会重新检查一次" +
                      "（资产还在就什么都不做）。");
        }
    }
}
#endif
