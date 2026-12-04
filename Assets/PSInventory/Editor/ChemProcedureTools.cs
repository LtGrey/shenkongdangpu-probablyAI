using System.Collections.Generic;
using System.Text;
using PSInventory.Core;
using UnityEditor;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 化学流程表的两个工具：生成资产、校验。
    ///
    /// 和 <see cref="ItemCatalogTools"/> / <see cref="LiquidCatalogTools"/> 同一条路：
    /// 数据先写在代码种子（<see cref="ChemProcedureSeed"/>）里，菜单一键写成资产，
    /// 之后就在 Inspector 里改，不再回头动代码。
    ///
    /// 为什么要这一步而不是直接把种子当数据用：种子是"出厂设置"，
    /// 资产是"你调过的" —— 两者混在一起，改一次配方就得改代码、重新编译。
    /// </summary>
    public static class ChemProcedureTools
    {
        private const string CatalogPath =
            "Assets/PSInventory/Resources/" + ChemProcedureCatalog.ResourceName + ".asset";

        // ─────────── 生成 ───────────

        [MenuItem("Tools/PSInventory/化学/生成流程资产", false, 20)]
        private static void CreateCatalog()
        {
            var existing = AssetDatabase.LoadAssetAtPath<ChemProcedureCatalog>(CatalogPath);

            if (existing != null)
            {
                bool overwrite = EditorUtility.DisplayDialog(
                    "流程表已存在",
                    "已经有 " + CatalogPath + "\n\n" +
                    "覆盖 = 用代码里的种子数据重写（你调过的数值会丢）。\n" +
                    "取消 = 什么都不做。",
                    "覆盖", "取消");
                if (!overwrite) return;

                Undo.RecordObject(existing, "重新填充化学流程表");
                existing.procedures = ChemProcedureSeed.Build();
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssets();
                Selection.activeObject = existing;
                Debug.Log("[PSInventory] 已用种子数据覆盖 " + CatalogPath +
                          "（" + existing.procedures.Count + " 条流程）。");
                return;
            }

            EnsureFolder("Assets/PSInventory/Resources");

            var asset = ScriptableObject.CreateInstance<ChemProcedureCatalog>();
            asset.procedures = ChemProcedureSeed.Build();
            AssetDatabase.CreateAsset(asset, CatalogPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
            Debug.Log("[PSInventory] 已生成 " + CatalogPath + "（" + asset.procedures.Count + " 条流程）。" +
                      "现在从 Inspector 里改配方，这个文件不用再动了。");
        }

        // ─────────── 校验 ───────────

        [MenuItem("Tools/PSInventory/化学/校验流程", false, 21)]
        private static void ValidateCatalog()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ChemProcedureCatalog>(CatalogPath);
            IEnumerable<ChemProcedure> procedures =
                asset != null ? (IEnumerable<ChemProcedure>)asset.procedures : ChemProcedureSeed.Build();

            List<CatalogValidator.Issue> issues = ChemProcedureValidator.Validate(procedures);

            int count = 0;
            foreach (ChemProcedure p in procedures) count++;

            if (issues.Count == 0)
            {
                Debug.Log("[PSInventory] 流程校验通过：" + count + " 条，引用的机器/液体/产物全部对得上。" +
                          (asset == null ? "（校验的是代码里的 ChemProcedureSeed，资产还没生成）" : ""));
                return;
            }

            int errors = 0;
            var sb = new StringBuilder();
            sb.AppendLine("[PSInventory] 流程表有 " + issues.Count + " 个问题（共 " + count + " 条流程）：");
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].isError) errors++;
                sb.AppendLine("  · " + (issues[i].isError ? "【错误】" : "【提示】") +
                              issues[i].itemId + " —— " + issues[i].message);
            }

            // 只有错误才红，全是提示就黄 —— 否则"提示"会被当成噪音一起忽略。
            if (errors > 0) Debug.LogError(sb.ToString(), asset);
            else Debug.LogWarning(sb.ToString(), asset);
        }

        /// <summary>
        /// 把流程按"手册排版"打出来看一眼。数据和手册对不对得上，肉眼比断言快。
        /// </summary>
        [MenuItem("Tools/PSInventory/化学/打印流程清单", false, 22)]
        private static void PrintProcedures()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ChemProcedureCatalog>(CatalogPath);
            IEnumerable<ChemProcedure> procedures =
                asset != null ? (IEnumerable<ChemProcedure>)asset.procedures : ChemProcedureSeed.Build();

            var sb = new StringBuilder();
            sb.AppendLine("[PSInventory] 化学流程（" + (asset != null ? "来自资产" : "来自代码种子") + "）：");

            foreach (ChemProcedure p in procedures)
            {
                if (p == null) continue;

                sb.AppendLine();
                sb.AppendLine("■ " + p.displayName + "（" + p.id + "）　" + (p.sourceNote ?? ""));
                sb.AppendLine("  成型：" + (p.requiredVolumeUl / 1000f).ToString("0.###") + "ml　" +
                              (p.requireDry ? "要干透" : "不用干透") +
                              "　活性成分 " + p.activeLiquidId + "　→ " + p.productItemId);

                for (int i = 0; i < p.steps.Count; i++)
                {
                    ChemStep s = p.steps[i];
                    if (s == null) continue;
                    sb.AppendLine("  " + (i + 1) + ". " + s.Describe());
                    if (!string.IsNullOrEmpty(s.note)) sb.AppendLine("     " + s.note);
                }
            }

            Debug.Log(sb.ToString(), asset);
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
