#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace PSInventory.Editor
{
    /// <summary>
    /// 一次性把「粗宋」做成 TextMeshPro 的 Font Asset，并设为 TMP 默认字体。
    ///
    /// 为什么不是手工点菜单：这活儿只在导入字体时做一次，脚本比截图步骤可靠；
    /// 为什么带 [InitializeOnLoad]：字体和 meta 可以从外部写进项目，但只有编辑器
    /// 自己跑的时候才能创建 ScriptableObject / 改 TMP Settings。切回 Unity 就会自动执行。
    ///
    /// 幂等：目标 Font Asset 已存在就直接退出，重编译多少次都不会重复建资源。
    /// 想重建（比如改采样大小），先手动删掉 Chusung SDF.asset 再点菜单项。
    ///
    /// Dynamic 模式：中文几千字不适合静态烘进图集。Dynamic 会在运行时按需把用到的字
    /// 塞进图集，所以不需要预生成整本字表，代价是首次出现某字会有一帧开销。
    /// </summary>
    [InitializeOnLoad]
    public static class ChusungFontAssetSetup
    {
        private const string FontPath = "Assets/PSInventory/Fonts/Chusung/Chusung-210529.ttf";
        private const string AssetPath = "Assets/PSInventory/Fonts/Chusung/Chusung SDF.asset";

        private const int SamplingPointSize = 64;
        private const int AtlasPadding = 5;
        private const int AtlasSize = 1024;

        static ChusungFontAssetSetup()
        {
            // 延迟到脚本导入/资源刷新结束再动手，避免在 AssetDatabase 锁定期间建资源。
            EditorApplication.delayCall += TryCreate;
        }

        [MenuItem("Tools/PSInventory/重建粗宋 TMP 字体资源")]
        public static void TryCreate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            TMP_FontAsset chusung = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
            if (chusung == null)
            {
                chusung = CreateChusungAsset();
                if (chusung == null) return;
            }

            EnsureFallback(chusung);
        }

        private static TMP_FontAsset CreateChusungAsset()
        {
            Font font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            if (font == null)
            {
                Debug.LogError("[粗宋] 找不到字体：" + FontPath);
                return null;
            }

            TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(
                font,
                SamplingPointSize,
                AtlasPadding,
                GlyphRenderMode.SDFAA,
                AtlasSize,
                AtlasSize,
                AtlasPopulationMode.Dynamic,
                true);

            if (asset == null)
            {
                Debug.LogError("[粗宋] TMP 建字体资源失败。检查字体的 Include Font Data 是否开启。", font);
                return null;
            }

            asset.name = "Chusung SDF";
            AssetDatabase.CreateAsset(asset, AssetPath);

            // CreateFontAsset 里的图集和材质是 new 出来的，不挂进 .asset 就会丢。
            Texture2D atlas = asset.atlasTextures != null && asset.atlasTextures.Length > 0
                ? asset.atlasTextures[0] : null;
            if (atlas != null)
            {
                atlas.name = "Chusung SDF Atlas";
                AssetDatabase.AddObjectToAsset(atlas, asset);
            }
            if (asset.material != null)
            {
                asset.material.name = "Chusung SDF Material";
                AssetDatabase.AddObjectToAsset(asset.material, asset);
            }

            TMP_Settings.defaultFontAsset = asset;
            if (TMP_Settings.instance != null) EditorUtility.SetDirty(TMP_Settings.instance);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[粗宋] TMP 字体资源已建好并设为默认：" + AssetPath);
            return asset;
        }

        // ─────────── 缺字形回退 ───────────

        private const string SimHeiFontPath = "Assets/PSInventory/Resources/PSFont.ttf";
        private const string SimHeiAssetPath = "Assets/PSInventory/Fonts/PSFont SDF.asset";

        /// <summary>
        /// 把黑体（PSFont.ttf）挂进粗宋的 fallback 表。
        ///
        /// 为什么必须有这一步：粗宋是展示字体，字符集窄 —— "·"（间隔号）、"—"（破折号）
        /// 这类符号在 TTF 里**没有字形**。TMP 的 Dynamic 图集按需烘字，但字体文件里没有的
        /// 字形烘不出来，屏幕上就是一块空。挂了 fallback 之后 TMP 渲染时逐级查表：
        /// 主字体有就用主字体（粗宋的味道不丢），没有就退到黑体补 —— 黑体是全字符集的正文
        /// 字体，这些符号都有。
        ///
        /// 为什么不在 TryCreate 里顺手做：字体资产已经在的时候原脚本直接退出，
        /// 而 fallback 是后补的需求 —— 单独一个幂等步骤，每次域刷新都检查一遍，缺就补。
        /// </summary>
        private static void EnsureFallback(TMP_FontAsset chusung)
        {
            TMP_FontAsset simhei = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(SimHeiAssetPath);
            if (simhei == null) simhei = CreateSimHeiAsset();
            if (simhei == null) return;

            if (chusung.fallbackFontAssetTable != null && chusung.fallbackFontAssetTable.Contains(simhei))
                return;

            if (chusung.fallbackFontAssetTable == null)
                chusung.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>();
            chusung.fallbackFontAssetTable.Add(simhei);
            EditorUtility.SetDirty(chusung);
            AssetDatabase.SaveAssets();
            Debug.Log("[粗宋] 已把黑体挂进 fallback：缺字形（· — 等）退到黑体补。");
        }

        private static TMP_FontAsset CreateSimHeiAsset()
        {
            Font font = AssetDatabase.LoadAssetAtPath<Font>(SimHeiFontPath);
            if (font == null)
            {
                Debug.LogError("[粗宋] 找不到黑体：" + SimHeiFontPath);
                return null;
            }

            // 采样/图集给得比粗宋大一号：黑体是 fallback，什么字都可能落进来，
            // 图集太小会频繁开多页；Dynamic 模式照旧按需烘。
            TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(
                font,
                SamplingPointSize,
                AtlasPadding,
                GlyphRenderMode.SDFAA,
                AtlasSize * 2,
                AtlasSize * 2,
                AtlasPopulationMode.Dynamic,
                true);

            if (asset == null)
            {
                Debug.LogError("[粗宋] 黑体 TMP 建字体资源失败。", font);
                return null;
            }

            asset.name = "PSFont SDF";
            AssetDatabase.CreateAsset(asset, SimHeiAssetPath);

            Texture2D atlas = asset.atlasTextures != null && asset.atlasTextures.Length > 0
                ? asset.atlasTextures[0] : null;
            if (atlas != null)
            {
                atlas.name = "PSFont SDF Atlas";
                AssetDatabase.AddObjectToAsset(atlas, asset);
            }
            if (asset.material != null)
            {
                asset.material.name = "PSFont SDF Material";
                AssetDatabase.AddObjectToAsset(asset.material, asset);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[粗宋] 黑体 TMP 字体资源已建好：" + SimHeiAssetPath);
            return asset;
        }
    }
}
#endif
