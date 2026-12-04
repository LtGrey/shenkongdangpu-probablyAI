using System.Collections.Generic;
using System.Text;
using PSInventory.Core;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 液体表的两个工具：生成资产、校验。
    ///
    /// 和 <see cref="ItemCatalogTools"/> 同一个理由 —— 原版最痛的不是硬编码，是"写错了没人拦"。
    /// 液体表尤其明显：颜色写成 5 位十六进制、id 手抄出重复、忘了给水设
    /// <c>canBeRemovedByPurifier = false</c>，这三样在运行时都不会报错，
    /// 只会在某一天表现为"净化机把水也滤没了"。
    /// </summary>
    public static class LiquidCatalogTools
    {
        private const string CatalogPath =
            "Assets/PSInventory/Resources/" + LiquidCatalogAsset.ResourceName + ".asset";

        // ─────────── 生成 ───────────

        [MenuItem("Tools/PSInventory/液体/生成液体目录资产")]
        private static void CreateCatalog()
        {
            var existing = AssetDatabase.LoadAssetAtPath<LiquidCatalogAsset>(CatalogPath);

            if (existing != null)
            {
                bool overwrite = EditorUtility.DisplayDialog(
                    "液体表已存在",
                    "已经有 " + CatalogPath + "\n\n" +
                    "覆盖 = 用代码里的种子数据重写（你调过的数值会丢）。\n" +
                    "取消 = 什么都不做。",
                    "覆盖", "取消");
                if (!overwrite) return;

                Undo.RecordObject(existing, "重新填充液体表");
                existing.liquids = LiquidSeed.Build();
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssets();
                Selection.activeObject = existing;
                Debug.Log("[PSInventory] 已用种子数据覆盖 " + CatalogPath + "（" + existing.liquids.Count + " 条）。");
                return;
            }

            EnsureFolder("Assets/PSInventory/Resources");

            var asset = ScriptableObject.CreateInstance<LiquidCatalogAsset>();
            asset.liquids = LiquidSeed.Build();
            AssetDatabase.CreateAsset(asset, CatalogPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
            Debug.Log("[PSInventory] 已生成 " + CatalogPath + "（" + asset.liquids.Count + " 条）。" +
                      "现在从 Inspector 里改数值，这个文件不用再动了。");
        }

        // ─────────── 校验 ───────────

        [MenuItem("Tools/PSInventory/液体/校验液体表")]
        private static void ValidateCatalog()
        {
            var asset = AssetDatabase.LoadAssetAtPath<LiquidCatalogAsset>(CatalogPath);
            IList<LiquidDefinition> liquids = asset != null ? (IList<LiquidDefinition>)asset.liquids : LiquidSeed.Build();

            var problems = new List<string>();
            var seen = new Dictionary<string, int>();

            for (int i = 0; i < liquids.Count; i++)
            {
                LiquidDefinition d = liquids[i];
                string where = "第 " + (i + 1) + " 条";

                if (d == null) { problems.Add(where + "：null"); continue; }
                if (string.IsNullOrEmpty(d.id)) { problems.Add(where + "：" + (d.displayName ?? "?") + " 没有 id"); continue; }

                where = "「" + d.id + "」";

                if (seen.ContainsKey(d.id)) problems.Add(where + "：id 和 " + seen[d.id] + " 号重复");
                else seen.Add(d.id, i + 1);

                if (string.IsNullOrEmpty(d.displayName)) problems.Add(where + "：没有 displayName");

                // 纯黑几乎一定是十六进制写错了（0 长度、非法字符都会落到黑色）
                if (d.color.r == 0 && d.color.g == 0 && d.color.b == 0)
                    problems.Add(where + "：颜色解析成了纯黑，检查十六进制");

                if (d.particleSize <= 0) problems.Add(where + "：particleSize 必须 > 0");
                if (d.colorWeight <= 0) problems.Add(where + "：colorWeight 必须 >= 1");
                if (d.maxPurityFromMachine < 0) problems.Add(where + "：maxPurityFromMachine 不能是负数");
                if (d.isEvaporative && d.boilingPoint <= 0.0)
                    problems.Add(where + "：标了会挥发却没有沸点");
            }

            if (!seen.ContainsKey(LiquidDirectory.WaterId))
                problems.Add("整张表里没有 '" + LiquidDirectory.WaterId + "' —— 纯度、价格、净化全部以它为基准");

            if (asset == null)
                problems.Add("（资产还没生成，以上校验的是代码里的 LiquidSeed）");

            if (problems.Count == 0)
            {
                Debug.Log("[PSInventory] 液体表校验通过：" + liquids.Count + " 条，id 无重复，颜色/颗粒/沸点都正常。");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("[PSInventory] 液体表有 " + problems.Count + " 个问题：");
            for (int i = 0; i < problems.Count; i++) sb.AppendLine("  · " + problems[i]);

            Debug.LogError(sb.ToString(), asset);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;

            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            string leaf = path.Substring(slash + 1);

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
